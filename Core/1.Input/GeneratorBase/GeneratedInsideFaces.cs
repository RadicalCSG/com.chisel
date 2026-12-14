using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core
{
    // The faces a generator's brushes have against each other are inside it, so they are never output, however the
    // generator is cut afterwards: a brush that cuts along one of them draws its own face there. Each remembers the brush that
    // hides it (InternalChiselSurface.hiddenBy), for the CSG to check that it does with the planes it gives them both
    static class GeneratedInsideFaces
    {
        struct Face : System.IComparable<Face>
        {
            public ulong hash;
            public int   node, polygon;

            public readonly int CompareTo(Face other)
            {
                if (hash != other.hash) return hash.CompareTo(other.hash);
                if (node != other.node) return node.CompareTo(other.node);
                return polygon.CompareTo(other.polygon);
            }
        }

        // Hides every face that has the same corners as another brush's face the other way round, or is inside a brush or
        // against a bigger face of one
        public static void Hide(NativeArray<GeneratedNode> nodes)
        {
            // Only between brushes that are added one after another: when one is cut before the other is added, the other's
            // face can be seen where the first is gone
            var start = 0;
            while (start < nodes.Length)
            {
                var end = start;
                while (end < nodes.Length && nodes[end].brushMesh.IsCreated && nodes[end].operation == CSGOperationType.Additive &&
                       nodes[end].parentIndex == nodes[start].parentIndex)
                    end++;
                if (end - start > 1)
                {
                    HideBetween(nodes, start, end);
                    HideWithin(nodes, start, end);
                }
                start = math.max(end, start + 1);
            }
        }

        static void HideBetween(NativeArray<GeneratedNode> nodes, int start, int end)
        {
            var faceCount = 0;
            for (int n = start; n < end; n++)
                faceCount += nodes[n].brushMesh.Value.polygons.Length;

            using var faces = new NativeList<Face>(faceCount, Allocator.Temp);
            for (int n = start; n < end; n++)
            {
                ref var mesh = ref nodes[n].brushMesh.Value;
                for (int p = 0; p < mesh.polygons.Length; p++)
                    faces.Add(new Face { hash = CornerHash(ref mesh, p), node = n, polygon = p });
            }
            faces.Sort();

            for (int a = 0; a < faces.Length; a++)
            {
                for (int b = a + 1; b < faces.Length && faces[b].hash == faces[a].hash; b++)
                {
                    GeneratedNode nodeA = nodes[faces[a].node], nodeB = nodes[faces[b].node];
                    if (faces[a].node == faces[b].node || !nodeA.transformation.Equals(nodeB.transformation))
                        continue;
                    ref var meshA = ref nodeA.brushMesh.Value;
                    ref var meshB = ref nodeB.brushMesh.Value;
                    if (!AreReversed(ref meshA, faces[a].polygon, ref meshB, faces[b].polygon))
                        continue;
                    meshA.polygons[faces[a].polygon].surface.hiddenBy = faces[b].node - faces[a].node;
                    meshB.polygons[faces[b].polygon].surface.hiddenBy = faces[a].node - faces[b].node;
                }
            }
        }

        // Hides every face that is all inside one other brush, or against a face of it, along its axes: there a corner is on
        // a plane exactly, or it isn't
        static void HideWithin(NativeArray<GeneratedNode> nodes, int start, int end)
        {
            for (int n = start; n < end; n++)
            {
                ref var brush = ref nodes[n].brushMesh.Value;
                if (!HasFaceAlongAxis(ref brush))
                    continue;
                for (int other = start; other < end; other++)
                {
                    ref var mesh = ref nodes[other].brushMesh.Value;
                    if (other == n || !nodes[other].transformation.Equals(nodes[n].transformation) ||
                        math.any(mesh.localBounds.Min > brush.localBounds.Max) || math.any(mesh.localBounds.Max < brush.localBounds.Min))
                        continue;
                    for (int p = 0; p < mesh.polygons.Length; p++)
                    {
                        ref var polygon = ref mesh.polygons[p];
                        if (polygon.surface.hiddenBy != 0 || !IsWithin(ref mesh, p, ref brush))
                            continue;
                        polygon.surface.hiddenBy = n - other;
                    }
                }
            }
        }

        static bool IsAlongAxis(float4 plane) => math.cmax(math.abs(plane.xyz)) == 1;

        static bool HasFaceAlongAxis(ref BrushMeshBlob brush)
        {
            for (int p = 0; p < brush.polygons.Length; p++)
            {
                if (IsAlongAxis(brush.localPlanes[p]))
                    return true;
            }
            return false;
        }

        // Whether a face is all inside a brush, or on a face of it that faces the other way. One on a face that faces the same
        // way is on its outside
        static bool IsWithin(ref BrushMeshBlob mesh, int polygonIndex, ref BrushMeshBlob brush)
        {
            const double kClearlyInside = 1e-4;     // how far inside a plane that isn't along an axis a corner must be
            var polygon = mesh.polygons[polygonIndex];
            for (int p = 0; p < brush.polygons.Length; p++)
            {
                double4 plane = brush.localPlanes[p];
                var limit     = IsAlongAxis(brush.localPlanes[p]) ? 0 : -kClearlyInside;
                var deepest   = 0.0;
                for (int e = 0; e < polygon.edgeCount; e++)
                {
                    var distance = math.dot(plane.xyz, Corner(ref mesh, polygon, e)) + plane.w;
                    if (distance > limit)
                        return false;
                    deepest = math.min(deepest, distance);
                }
                if (deepest > -kClearlyInside && math.dot(plane.xyz, mesh.localPlanes[polygonIndex].xyz) > 0)
                    return false;
            }
            return true;
        }

        static float3 Corner(ref BrushMeshBlob mesh, in BrushMeshBlob.Polygon polygon, int index)
        {
            return mesh.localVertices[mesh.halfEdges[polygon.firstEdge + index].vertexIndex];
        }

        // The same whichever corner is first and whichever way round they go
        static ulong CornerHash(ref BrushMeshBlob mesh, int polygonIndex)
        {
            var polygon = mesh.polygons[polygonIndex];
            var sum = new uint2((uint)polygon.edgeCount);
            for (int e = 0; e < polygon.edgeCount; e++)
                sum += math.hashwide(Corner(ref mesh, polygon, e) + 0.0f).xy;   // -0 becomes 0
            return ((ulong)sum.y << 32) | sum.x;
        }

        // Whether two faces have the same corners, the one's in the other order
        static bool AreReversed(ref BrushMeshBlob meshA, int polygonA, ref BrushMeshBlob meshB, int polygonB)
        {
            var a = meshA.polygons[polygonA];
            var b = meshB.polygons[polygonB];
            if (a.edgeCount != b.edgeCount)
                return false;
            var first = Corner(ref meshA, a, 0);
            for (int s = 0; s < b.edgeCount; s++)
            {
                if (!first.Equals(Corner(ref meshB, b, s)))
                    continue;
                for (int e = 1; e < a.edgeCount; e++)
                {
                    if (!Corner(ref meshA, a, e).Equals(Corner(ref meshB, b, (s + b.edgeCount - e) % b.edgeCount)))
                        return false;
                }
                return true;
            }
            return false;
        }
    }
}
