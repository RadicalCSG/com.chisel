using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The sides of an extruded shape are textured as one strip along its path: u the length along the shape's outline, v
    // the length along the path, at the shape's corners, so the texture goes on from one face, piece and brush to the next
    [TestFixture]
    public class ChiselExtrudedShapeSideMapTests
    {
        const float kEpsilon = 1e-4f;

        // a point of the outline at more than one matrix of the path: on the line the steps between them turn round
        const int kPole = -2;

        struct Face
        {
            public int      brush;
            public int      surface;
            public uint     smoothingGroup;
            public float4   plane;
            public UVMatrix uv0;
            public float3[] corners;
            // the uvs its own mapping (uv0) gives its corners
            public float2[] uvs;
            // its middle is on the surface the sides of an extruded shape's outline sweep along its path
            public bool     onOutline;
            // for each corner, the matrix of the path at which it is a point of the outline (-1: none, kPole: more than one),
            // and the sides of the outline it is on there (their first corners in the shape's pieces, -1: none)
            public int[]    rings;
            public int2[]   sides;
        }

        // the length of the outline of an extruded shape (its sides that aren't cuts between its pieces), and where each
        // matrix of its path is
        struct Sweep
        {
            public float    outline;
            public float3[] path;
        }

        // every face of every brush of a generator, with the uvs its own mapping gives its corners, and its sweep
        static List<Face> Faces<T>(SerializedBranchGenerator<T> definition, out Sweep sweep) where T : unmanaged, IBranchGenerator
        {
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            var surfaces = DefaultSurfaces(definition.RequiredSurfaceCount);
            var nodes    = default(NativeList<GeneratedNode>);
            try
            {
                var count = settings.PrepareAndCountRequiredBrushMeshes();
                sweep = default;
                if (settings is ChiselExtrudedShape extruded)
                {
                    sweep.outline = OutlineLength(extruded);
                    sweep.path    = new float3[extruded.pathMatrices.Length];
                    for (int r = 0; r < sweep.path.Length; r++)
                        sweep.path[r] = extruded.pathMatrices[r].c3.xyz;
                }
                nodes = new NativeList<GeneratedNode>(count, Allocator.Temp);
                nodes.Resize(count, NativeArrayOptions.ClearMemory);
                Assert.That(settings.GenerateNodes(surfaces, nodes, Allocator.Temp), Is.True, "generated");
                var faces = new List<Face>();
                var brush = 0;
                foreach (var node in nodes)
                {
                    if (!node.brushMesh.IsCreated)
                        continue;
                    brush++;
                    ref var mesh   = ref node.brushMesh.Value;
                    for (int p = 0; p < mesh.polygons.Length; p++)
                    {
                        ref var polygon = ref mesh.polygons[p];
                        var face = new Face
                        {
                            brush   = brush,
                            surface = polygon.descriptionIndex,
                            smoothingGroup = polygon.surface.details.smoothingGroup,
                            plane   = mesh.localPlanes[p],
                            uv0     = polygon.surface.details.UV0,
                            corners = new float3[polygon.edgeCount],
                            uvs     = new float2[polygon.edgeCount]
                        };
                        for (int e = 0; e < polygon.edgeCount; e++)
                        {
                            var edge = polygon.firstEdge + e;
                            face.corners[e] = mesh.localVertices[mesh.halfEdges[edge].vertexIndex];
                            face.uvs[e]     = Planar(face, face.corners[e]);
                        }
                        faces.Add(face);
                    }
                    node.brushMesh.Dispose();
                }
                if (settings is ChiselExtrudedShape shape)
                    FindFacesOnOutline(in shape, faces);
                return faces;
            }
            finally
            {
                if (nodes.IsCreated) nodes.Dispose();
                surfaces.Dispose();
                settings.Dispose();
            }
        }

        // surfaces with the default details: a mapping of scale 1, offset by kOffset
        static readonly float2 kOffset = new float2(UVMatrix.Centered.U.w, UVMatrix.Centered.V.w);

        static BlobAssetReference<InternalChiselSurfaceArray> DefaultSurfaces(int count)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<InternalChiselSurfaceArray>();
            var surfaces = builder.Allocate(ref root.surfaces, count);
            for (int i = 0; i < count; i++)
                surfaces[i] = InternalChiselSurface.Default;
            return builder.CreateBlobAssetReference<InternalChiselSurfaceArray>(Allocator.TempJob);
        }

        // The texture starts round each outline at a corner of it, whichever way the outline goes round (a mirror image goes
        // the other way): not partway a curved side, where it would show
        [Test]
        public void TheTexture_StartsAtACorner_OfAnOutlineAndOfItsMirrorImage([Values] bool clockwise)
        {
            var points = new[]
            {
                new CurveControlPoint2D(1, 0) { constraint2 = ControlPointConstraint.Broken, tangent2 = new Vector2(0, 1) },
                new CurveControlPoint2D(4, 0) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(0, 1) },
                new CurveControlPoint2D(4, 3), new CurveControlPoint2D(1, 3)
            };
            if (clockwise)
            {
                // the other way round from the same point, the curved side still the first
                points = new[] { points[1], points[0], points[3], points[2] };
                (points[0].constraint1, points[0].constraint2, points[0].tangent1, points[0].tangent2) = (points[0].constraint2, points[0].constraint1, points[0].tangent2, points[0].tangent1);
                (points[1].constraint1, points[1].constraint2, points[1].tangent1, points[1].tangent2) = (points[1].constraint2, points[1].constraint1, points[1].tangent2, points[1].tangent1);
            }
            var curve    = ChiselCurve2DBlob.Convert(new Curve2D(points).WithSymmetry(0, ShapeSymmetry.Horizontal), Allocator.Temp);
            var matrices = new UnsafeList<float4x4>(2, Allocator.Temp) { float4x4.identity, float4x4.Translate(new float3(0, 0, 2)) };
            Assert.That(curve.Value.ConvexPartition(8, out var vertices, out var segments, Allocator.Temp), Is.True);
            Assume.That(vertices.Length, Is.GreaterThan(16), "its curved sides are cut into parts");
            var map = BrushMeshFactory.SideMap.Create(in vertices, in segments, in matrices, in curve, Allocator.Temp);
            try
            {
                // the first place round each of the two outlines
                var starts = new Dictionary<bool, (int place, Vector2 position)>();
                for (int v = 0; v < vertices.Length; v++)
                {
                    var place = map.PlaceOf(v);
                    var left  = vertices[v].position.x < 0;
                    if (place >= 0 && (!starts.TryGetValue(left, out var first) || place < first.place))
                        starts[left] = (place, vertices[v].position);
                }
                var corners = System.Array.ConvertAll(points, point => point.position);
                foreach (var left in new[] { false, true })
                    Assert.That(corners, Has.Member(new Vector2(Mathf.Abs(starts[left].position.x), starts[left].position.y)), left ? "the mirror image" : "the outline");
            }
            finally
            {
                map.Dispose();
                vertices.Dispose();
                segments.Dispose();
                matrices.Dispose();
                curve.Dispose();
            }
        }

        static string Describe(in Face face)
        {
            var text = new System.Text.StringBuilder();
            for (int c = 0; c < face.corners.Length; c++)
                text.Append($" {face.corners[c]}: {face.uvs[c]}");
            return text.ToString();
        }

        // A face is on the outline's surface when its corners are points of the surface a side sweeps along a step (each
        // point of the side going straight from one end of the step to the other: its corners are the shape's at the ends
        // of the step, or on the edges between them), and its middle is no further from it than a flat face through points
        // of it can be, a quarter of how far the side twists. A face between the shape's pieces has its middle inside
        static void FindFacesOnOutline(in ChiselExtrudedShape shape, List<Face> faces)
        {
            const float kOnSurface = 1e-3f;
            var vertices = shape.polygonVerticesList;
            var segments = shape.polygonVerticesSegments;
            var matrices = shape.pathMatrices;
            var map = BrushMeshFactory.SideMap.Create(in vertices, in segments, in matrices, in shape.curveBlob, Allocator.Temp);
            try
            {
                // each side along each step: its place, how far it twists, and the box it is in
                var sides = new List<(int step, int place, float twist, float3 min, float3 max)>();
                for (int p = 0; p < segments.Length; p++)
                {
                    var start = p == 0 ? 0 : segments[p - 1];
                    for (int i = start; i < segments[p]; i++)
                    {
                        if (vertices[i].cut)
                            continue;
                        var next = i + 1 < segments[p] ? i + 1 : start;
                        for (int step = 0; step + 1 < matrices.Length; step++)
                        {
                            float3 At(int ring, int corner) => math.transform(matrices[ring], new float3(vertices[corner].position, 0));
                            float3 a0 = At(step, i), b0 = At(step, next), a1 = At(step + 1, i), b1 = At(step + 1, next);
                            var twist  = math.length(a0 - b0 - a1 + b1);
                            var margin = twist * 0.25f + kOnSurface;
                            sides.Add((step, map.PlaceOf(i), twist,
                                       math.min(math.min(a0, b0), math.min(a1, b1)) - margin,
                                       math.max(math.max(a0, b0), math.max(a1, b1)) + margin));
                        }
                    }
                }

                bool On(float3 point, float within, bool twisted)
                {
                    foreach (var side in sides)
                    {
                        if (math.any(point < side.min) || math.any(point > side.max))
                            continue;
                        map.OnSide(side.place, side.step, point, out var distance);
                        if (distance <= within + (twisted ? side.twist * 0.25f : 0))
                            return true;
                    }
                    return false;
                }

                // the matrix at which a point is on the outline (on a side between its corners there), and the sides it is on
                int RingOf(float3 point, out int2 on)
                {
                    var ring = -1;
                    on = -1;
                    for (int r = 0; r < matrices.Length; r++)
                    {
                        for (int p = 0; p < segments.Length; p++)
                        {
                            var start = p == 0 ? 0 : segments[p - 1];
                            for (int i = start; i < segments[p]; i++)
                            {
                                if (vertices[i].cut)
                                    continue;
                                var a = math.transform(matrices[r], new float3(vertices[i].position, 0));
                                var b = math.transform(matrices[r], new float3(vertices[i + 1 < segments[p] ? i + 1 : start].position, 0));
                                var t = math.saturate(math.dot(point - a, b - a) / math.lengthsq(b - a));
                                if (math.distance(point, math.lerp(a, b, t)) > kEpsilon)
                                    continue;
                                if (ring >= 0 && ring != r)
                                    return kPole;
                                ring = r;
                                if (on.x < 0) on.x = i; else on.y = i;
                            }
                        }
                    }
                    return ring;
                }

                for (int f = 0; f < faces.Count; f++)
                {
                    var face   = faces[f];
                    var middle = float3.zero;
                    var on     = true;
                    foreach (var corner in face.corners)
                    {
                        middle += corner;
                        on = on && On(corner, kOnSurface, false);
                    }
                    face.onOutline = on && On(middle / face.corners.Length, kEpsilon, true);
                    face.rings     = new int[face.corners.Length];
                    face.sides     = new int2[face.corners.Length];
                    for (int c = 0; c < face.corners.Length; c++)
                    {
                        face.rings[c] = -1;
                        face.sides[c] = -1;
                        if (face.surface >= 2)
                            face.rings[c] = RingOf(face.corners[c], out face.sides[c]);
                    }
                    faces[f] = face;
                }
            }
            finally
            {
                map.Dispose();
            }
        }

        static float OutlineLength(in ChiselExtrudedShape settings)
        {
            var vertices = settings.polygonVerticesList;
            var segments = settings.polygonVerticesSegments;
            var length   = 0f;
            for (int p = 0; p < segments.Length; p++)
            {
                var start = p == 0 ? 0 : segments[p - 1];
                for (int i = start; i < segments[p]; i++)
                {
                    if (!vertices[i].cut)
                        length += math.distance(vertices[i].position, vertices[i + 1 < segments[p] ? i + 1 : start].position);
                }
            }
            return length;
        }

        // the uv the surface's own mapping gives a point of a face, in the frame of the face's plane
        static float2 Planar(in Face face, float3 point)
        {
            var onPlane = math.transform(MathExtensions.GenerateLocalToPlaneSpaceMatrix(face.plane), point);
            return new float2(math.dot((float4)face.uv0.U, new float4(onPlane, 1)), math.dot((float4)face.uv0.V, new float4(onPlane, 1)));
        }

        // which way round a mapping is on a face: the sign of the cross of the ways u and v go, along its plane's normal
        static float Handedness(in Face face, System.Func<float3, float2> uv)
        {
            var normal = math.normalize(face.plane.xyz);
            CalculateFrame(normal, out var x, out var y);
            var origin = face.corners[0];
            var at  = uv(origin);
            var dx  = uv(origin + x) - at;
            var dy  = uv(origin + y) - at;
            return math.sign(dx.x * dy.y - dx.y * dy.x);
        }

        static void CalculateFrame(float3 normal, out float3 x, out float3 y)
        {
            x = math.normalize(math.cross(normal, math.abs(normal.y) < 0.9f ? new float3(0, 1, 0) : new float3(1, 0, 0)));
            y = math.cross(normal, x);
        }

        // the flat mapping of a face from its corners' uvs (its first three that aren't on one line)
        static System.Func<float3, float2> CornerMapping(Face face)
        {
            for (int i = 2; i < face.corners.Length; i++)
            {
                var e1 = face.corners[1] - face.corners[0];
                var e2 = face.corners[i] - face.corners[0];
                float a11 = math.dot(e1, e1), a12 = math.dot(e1, e2), a22 = math.dot(e2, e2);
                var det = a11 * a22 - a12 * a12;
                if (math.abs(det) < 1e-8f)
                    continue;
                var du1 = face.uvs[1] - face.uvs[0];
                var du2 = face.uvs[i] - face.uvs[0];
                var alpha = (du1 * a22 - du2 * a12) / det;
                var beta  = (du2 * a11 - du1 * a12) / det;
                var gu = alpha.x * e1 + beta.x * e2;
                var gv = alpha.y * e1 + beta.y * e2;
                var origin = face.corners[0]; var uv = face.uvs[0];
                return point => uv + new float2(math.dot(gu, point - origin), math.dot(gv, point - origin));
            }
            Assert.Fail("a face with an area");
            return null;
        }

        static ChiselExtrudedShapeDefinition AlongAStraightPath(bool scaled)
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            var end = new ChiselPathPoint(new Vector3(0, 3, 0));
            if (scaled)
                end.scale = 2;
            definition.path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), end });
            return definition;
        }

        // Along a straight path, a side's corners at either end get v the length the outline has gone on average (each side
        // as far as it goes across itself, as wide as it is), and u the length along the outline (as wide as the path's
        // scale makes it there) from where it starts, each face by its own mapping; the texture is no more mirrored than the
        // surface's own mapping is. The ends keep their own mapping
        [Test]
        public void ASideAlongAStraightPath_IsTexturedAlongTheOutlineAndThePath([Values] bool scaled)
        {
            var faces = Faces(AlongAStraightPath(scaled), out var sweep);
            // the shape is 2 by 2, scaled to 4 by 4 at the path's end (y = 3): over each step every side goes from 2 s0 to
            // 2 s1 wide (s, the scale where the step starts and ends), and up and out by the change of scale
            float VAt(int ring)
            {
                var v = 0f;
                for (int r = 1; r <= ring; r++)
                {
                    float y0 = sweep.path[r - 1].y, y1 = sweep.path[r].y;
                    float s0 = scaled ? 1 + y0 / 3 : 1, s1 = scaled ? 1 + y1 / 3 : 1;
                    v += math.sqrt((s1 - s0) * (s1 - s0) + (y1 - y0) * (y1 - y0));
                }
                return v;
            }
            var sides = 0;
            foreach (var face in faces)
            {
                if (face.surface < 2)
                {
                    Assert.That(Mapped(face), Is.False, $"end {face.surface} keeps its mapping");
                    continue;
                }
                sides++;
                for (int c = 0; c < face.corners.Length; c++)
                {
                    Assert.That(face.rings[c], Is.GreaterThanOrEqualTo(0), $"side {face.surface}: corner {face.corners[c]} at a matrix of the path");
                    Assert.That(face.uvs[c].y, Is.EqualTo(VAt(face.rings[c]) + kOffset.y).Within(kEpsilon), $"side {face.surface}: v along the path");
                    for (int d = c + 1; d < face.corners.Length; d++)
                    {
                        if (math.abs(face.corners[c].y - face.corners[d].y) > kEpsilon)
                            continue;
                        Assert.That(math.abs(face.uvs[c].x - face.uvs[d].x), Is.EqualTo(math.distance(face.corners[c], face.corners[d])).Within(kEpsilon),
                                    $"side {face.surface}: u along the outline, {Describe(face)}");
                    }
                }
                // as the surface's own mapping is, before the side's is put in it
                var own = face;
                own.uv0 = UVMatrix.Identity;
                Assert.That(Handedness(face, CornerMapping(face)), Is.EqualTo(Handedness(own, point => Planar(own, point))), $"side {face.surface} isn't mirrored");
            }
            // one step: it doesn't roll the shape, and the square's sides stay flat as it grows
            Assert.That(sides, Is.EqualTo(4), "faces of sides");
            AssertOneStrip(faces, corner => scaled ? 8 + 8 * corner.y / 3 : 8, VAt);
        }

        // whether a face's corners are on the strip of the sides: its mapping is the one fitted to them, not its surface's own
        static bool Mapped(in Face face)
        {
            return math.any((float4)face.uv0.U != (float4)UVMatrix.Centered.U) || math.any((float4)face.uv0.V != (float4)UVMatrix.Centered.V);
        }

        static float Area(in Face face)
        {
            var normal = float3.zero;
            for (int c = 1; c + 1 < face.corners.Length; c++)
                normal += math.cross(face.corners[c] - face.corners[0], face.corners[c + 1] - face.corners[0]);
            return math.length(normal) * 0.5f;
        }

        // The faces on the outline's surface are on the strip, but for slivers (along the line a step turns round, between
        // the parts it is built of): all but a thousandth of their area. Where the path starts the outline has one v all
        // round (at every matrix, vAt, where given), and along each side u goes as far as the side does. Where the path
        // only turns (ownLength), each corner of the outline goes on in v as far as it goes itself, the inside of a turn
        // less than its outside. Where the faces on the strip meet (across brushes, pieces and folds, and at points steps
        // turn round), their corners have one uv: the same v, and the same u but where the outline starts again (the
        // length of the whole outline at that corner, outlineAt, further). Each face's uvs are what its own mapping gives
        static void AssertOneStrip(List<Face> faces, System.Func<float3, float> outlineAt, System.Func<int, float> vAt = null, bool ownLength = false)
        {
            float onOutline = 0, offStrip = 0;
            foreach (var face in faces)
            {
                if (face.surface < 2 || !face.onOutline)
                    continue;
                var area = Area(face);
                onOutline += area;
                if (!Mapped(face))
                    offStrip += area;
            }
            Assert.That(onOutline, Is.GreaterThan(0), "faces on the outline");
            Assert.That(offStrip, Is.LessThanOrEqualTo(onOutline * 1e-3f), $"area on the outline off the strip, of {onOutline}");

            var corners = new List<(float3 position, float2 uv, int face, bool pole)>();
            // for each matrix of the path, the first corner of the strip found at it
            var atRing  = new SortedDictionary<int, int2>();
            string Where(int2 corner) => $"{faces[corner.x].corners[corner.y]} at matrix {faces[corner.x].rings[corner.y]}: side {faces[corner.x].surface}{Describe(faces[corner.x])}";
            var alongSides = 0;
            var alongPath  = 0;
            for (int f = 0; f < faces.Count; f++)
            {
                if (faces[f].surface < 2 || !Mapped(faces[f]))
                    continue;
                var face = faces[f];
                for (int c = 0; c < face.corners.Length; c++)
                {
                    corners.Add((face.corners[c], face.uvs[c], f, face.rings[c] == kPole));
                    var ring = face.rings[c];
                    if (ring < 0)
                        continue;
                    if (!atRing.TryGetValue(ring, out var first))
                        atRing.Add(ring, new int2(f, c));
                    else if (ring == 0 && math.abs(face.uvs[c].y - faces[first.x].uvs[first.y].y) > 1e-3f)
                        Assert.Fail($"v all round the outline where the path starts: {face.uvs[c].y} at {Where(new int2(f, c))}, and {Where(first)}");
                    if (vAt != null && math.abs(face.uvs[c].y - (vAt(ring) + kOffset.y)) > 1e-3f)
                        Assert.Fail($"v along the path {face.uvs[c].y}, not {vAt(ring) + kOffset.y}: {Where(new int2(f, c))}");
                    var next = (c + 1) % face.corners.Length;
                    int2 sides = face.sides[c], nextSides = face.sides[next];
                    // a corner of the outline from one matrix to the next goes on in v as far as it goes
                    if (ownLength && math.all(sides >= 0) && math.abs(face.rings[next] - ring) == 1 &&
                        math.all(sides.xy == nextSides.xy | sides.xy == nextSides.yx))
                    {
                        alongPath++;
                        var dv     = (face.uvs[next].y - face.uvs[c].y) * (face.rings[next] - ring);
                        var gone   = math.distance(face.corners[c], face.corners[next]);
                        if (math.abs(dv - gone) > 1e-3f)
                            Assert.Fail($"v along the path {dv}, not {gone} as far as the corner goes, from {Where(new int2(f, c))}");
                    }
                    // along a side of the outline at the matrix, u goes as far as the side does
                    if (face.rings[next] != ring || !math.any(sides >= 0 & (sides == nextSides.x | sides == nextSides.y)))
                        continue;
                    alongSides++;
                    var du = math.abs(face.uvs[next].x - face.uvs[c].x);
                    var length = math.distance(face.corners[c], face.corners[next]);
                    if (math.abs(du - length) > 1e-3f)
                        Assert.Fail($"u along the outline {du}, not {length}, from {Where(new int2(f, c))}");
                }
            }
            Assert.That(alongSides, Is.GreaterThan(0), "edges of the strip along the outline");
            if (ownLength)
                Assert.That(alongPath, Is.GreaterThan(0), "edges of the strip along the path");
            Assert.That(atRing.Count, Is.GreaterThan(1), "matrices of the path the strip's corners are on");
            Assert.That(atRing.ContainsKey(0), Is.True, "the strip's corners where the path starts");
            corners.Sort((a, b) => a.position.x.CompareTo(b.position.x));
            var shared = 0;
            for (int i = 0; i < corners.Count; i++)
            {
                for (int j = i + 1; j < corners.Count && corners[j].position.x - corners[i].position.x <= kEpsilon; j++)
                {
                    if (corners[i].face == corners[j].face || math.distance(corners[i].position, corners[j].position) > kEpsilon)
                        continue;
                    shared++;
                    var a = corners[i]; var b = corners[j];
                    Assert.That(a.uv.y, Is.EqualTo(b.uv.y).Within(1e-3f), $"v at {a.position}: side {faces[a.face].surface}{Describe(faces[a.face])}, side {faces[b.face].surface}{Describe(faces[b.face])}");
                    var du = math.abs(a.uv.x - b.uv.x);
                    var whole = outlineAt(a.position);
                    Assert.That(du < 1e-3f || math.abs(du - whole) < 1e-3f, Is.True,
                                $"u at {a.position}: {a.uv.x} and {b.uv.x} (a whole outline is {whole})");
                }
            }
            Assert.That(shared, Is.GreaterThan(0), "faces that meet");
        }

        // The same along a curve, where its steps are built as pieces folded and cut across their sides
        [Test]
        public void ASideAlongACurve_IsTexturedAsOneStrip()
        {
            var faces = Faces(ChiselPathCurveTests.AWideShapeAlongACurve(), out var sweep);
            foreach (var face in faces)
            {
                if (face.surface < 2)
                    Assert.That(Mapped(face), Is.False, $"end {face.surface} keeps its mapping");
            }
            AssertOneStrip(faces, _ => sweep.outline);
        }

        // A face in the plane the path starts in is of the start, even where corners of the step's other end are on it (the
        // line the step turns round): it has an end's surface, not a side's
        [Test]
        public void AFaceInThePlaneOfTheStart_IsOfTheStart()
        {
            var definition = ChiselPathCurveTests.AWideShapeAlongACurve();
            var start  = ChiselPathBlob.Resolve(definition.path, withRoll: true)[0].ToMatrix();
            var normal = math.normalize(math.cross(start.c0.xyz, start.c1.xyz));
            var faces  = Faces(definition, out _);
            var inPlane = 0;
            foreach (var face in faces)
            {
                var onStart = true;
                foreach (var corner in face.corners)
                    onStart &= math.abs(math.dot(corner - start.c3.xyz, normal)) <= kEpsilon;
                if (!onStart)
                    continue;
                inPlane++;
                Assert.That(face.surface, Is.LessThan(2), $"a face in the start's plane is of the start, not side {face.surface}:{Describe(face)}");
            }
            Assert.That(inPlane, Is.GreaterThan(0), "faces in the start's plane");
        }

        // Next to the line a step turns round, a side of a rolled shape goes round that line, climbing along it as a ramp round
        // a pole. Where it climbs it is in the plane of an end of the step, and still part of the side: it has the side's
        // surface and texture, only the shape itself is an end
        [Test]
        public void ARolledSideClimbingItsTurn_IsOfTheSide()
        {
            var definition = ChiselPathCurveTests.AWideShapeRolledAlongAQuarterCircle();
            var faces = Faces(definition, out _);
            var settings = definition.GetBranchGenerator();
            int climbing = 0, ofAnEnd = 0;
            var report = new System.Text.StringBuilder();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                foreach (var face in faces)
                {
                    foreach (var matrix in settings.pathMatrices)
                    {
                        var toRing = math.inverse(matrix);
                        var middle = float2.zero;
                        var inPlane = true;
                        foreach (var corner in face.corners)
                        {
                            var local = math.transform(toRing, corner);
                            inPlane &= math.abs(local.z) <= kEpsilon;
                            middle  += local.xy / face.corners.Length;
                        }
                        if (!inPlane || IsInShape(in settings.polygonVerticesList, in settings.polygonVerticesSegments, middle))
                            continue;
                        climbing++;
                        if (face.surface < 2 && ofAnEnd++ < 5)
                            report.Append(Describe(face));
                    }
                }
            }
            finally
            {
                settings.Dispose();
            }
            Assert.That(climbing, Is.GreaterThan(0), "faces where a side climbs the line a step turns round");
            Assert.That(ofAnEnd, Is.Zero, $"of an end, of {climbing}:{report}");
        }

        static bool IsInShape(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, float2 point)
        {
            for (int p = 0; p < segments.Length; p++)
            {
                var first = p == 0 ? 0 : segments[p - 1];
                var left = true; var right = true;
                for (int i = first; i < segments[p]; i++)
                {
                    var a = vertices[i].position;
                    var b = vertices[i + 1 < segments[p] ? i + 1 : first].position;
                    var side = (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);
                    left  &= side >= -kEpsilon;
                    right &= side <=  kEpsilon;
                }
                if (left || right)
                    return true;
            }
            return false;
        }

        // Along a quarter circle each step turns the square round a line across the circle's plane, so each corner of it
        // goes as far as it is from that line: v is each corner's own length along the path, the inside of the turn less
        [Test]
        public void ASideAlongACurve_IsTexturedByTheLengthAlongThePath()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = ChiselPathCurveTests.QuarterCircle();
            definition.path.curveSegments = 6;
            var faces = Faces(definition, out var sweep);
            AssertOneStrip(faces, _ => sweep.outline, ownLength: true);
        }

        // A revolved shape keeps its surfaces' own mapping and smoothing
        [Test]
        public void ARevolvedShape_KeepsItsOwnMapping()
        {
            foreach (var face in Faces(ChiselRevolvedShapeBrushTests.Revolved(null), out _))
            {
                Assert.That(Mapped(face), Is.False);
            }
        }
    }
}
