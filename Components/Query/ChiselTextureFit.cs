using System.Collections.Generic;
using Chisel.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Components
{
    // Which way a texture is fitted: that way it's on the surface once. Fitted one way, nothing changes the other way
    public enum TextureFitAxes
    {
        U,
        V,
        UV
    }

    // Fitting a texture to a surface
    public static class ChiselTextureFit
    {
        /// <summary>
        /// The mapping that fits the texture to the surfaces as they were last drawn. They're all of one surface
        /// definition, and so have the same mapping. False when nothing of them is drawn
        /// </summary>
        public static bool TryFit(IEnumerable<SurfaceReference> surfaces, TextureFitAxes axes, out UVMatrix fitted)
        {
            fitted = UVMatrix.Identity;
            var points = new List<float2>();
            var scale  = new float2(1);
            var uncounted = new float2(0);
            var turned = false;
            foreach (var surface in surfaces)
            {
                fitted = surface.UV0;
                scale  = BuiltScale(surface);
                uncounted = UncountedOffset(surface);
                turned |= AddPoints(surface, fitted, scale, points);
            }
            // what its mapping has as u is seen as v
            if (turned)
            {
                scale = scale.yx;
                if (axes != TextureFitAxes.UV)
                    axes = axes == TextureFitAxes.U ? TextureFitAxes.V : TextureFitAxes.U;
            }
            fitted.U.w -= uncounted.x;
            fitted.V.w -= uncounted.y;
            if (!TryFit(ref fitted, points, scale, axes))
                return false;
            fitted.U.w += uncounted.x;
            fitted.V.w += uncounted.y;
            return true;
        }

        // The scale on the uvs its mapping gives: its material's (ChiselTextureScale), or none where its generator ignores it
        static float2 BuiltScale(SurfaceReference surface)
        {
            var brushMesh = surface.BrushMeshBlob;
            if (!brushMesh.IsCreated || surface.surfaceIndex < 0 || surface.surfaceIndex >= brushMesh.Value.polygons.Length)
                return 1;
            var scale = brushMesh.Value.polygons[surface.surfaceIndex].surface.textureScale;
            return math.select(scale, 1, scale <= 0);
        }

        // The part of a surface's offset that isn't used: a cylinder counts it from a new surface's (ChiselCylinder.OnLayout)
        static float2 UncountedOffset(SurfaceReference surface)
        {
            if (surface.node is not ChiselCylinderComponent || ChiselTextureLock.IsInWorldSpace(surface.SurfaceDetails))
                return 0;
            var untouched = SurfaceDetails.Default.UV0;
            return new float2(untouched.U.w, untouched.V.w);
        }

        // Where the surface's vertices are in what its mapping takes: its plane, in the object's space or the world's, or
        // the uvs its generator gives it; true when stairs turned it (TurnAfter)
        static bool AddPoints(SurfaceReference surface, UVMatrix mapping, float2 scale, List<float2> points)
        {
            if (!ChiselHotspotRepeats.TryGetBuilt(surface, out var buffer))
                return false;
            var brushMesh = surface.BrushMeshBlob;
            if (!brushMesh.IsCreated || surface.surfaceIndex >= brushMesh.Value.localPlanes.Length)
                return false;
            float4 u = mapping.U, v = mapping.V;
            var linear = new float2x2(u.x, u.y, v.x, v.y);
            if (math.abs(math.determinant(linear)) < 1e-12f)
                return false;
            var inverse = math.inverse(linear);
            var offset  = new float2(u.w, v.w) - UncountedOffset(surface);
            var turn    = TurnAfter(surface, mapping, brushMesh);
            var front   = math.mul(math.transpose(surface.brush.TreeToNodeSpaceMatrix), brushMesh.Value.localPlanes[surface.surfaceIndex]).xyz;

            ref var vertices = ref buffer.Value.surfaces[surface.surfaceIndex].renderVertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                var uv = vertices[i].uv0;
                // drawn turned round its u runs the other way (MeshAlgorithms.TurnUVs)
                if (math.dot(vertices[i].normal, front) < 0)
                    uv.x = -uv.x;
                uv /= scale;
                if (turn != 0)
                    uv = new float2(-uv.y, uv.x) * turn;
                points.Add(math.mul(inverse, uv - offset));
            }
            return turn != 0 && vertices.Length > 0;
        }

        // Which way (1 or -1) the stairs turned what the surface's mapping gives a quarter round (its u is their v, its v
        // their -u, or both the other way), as they do on faces to the side; 0 when they didn't
        static int TurnAfter(SurfaceReference surface, UVMatrix mapping, BlobAssetReference<BrushMeshBlob> brushMesh)
        {
            if (surface.node is not (ChiselLinearStairsComponent or ChiselPathedStairsComponent) ||
                math.abs(brushMesh.Value.localPlanes[surface.surfaceIndex].x) < 0.5f)
                return 0;
            float4 u = mapping.U, v = mapping.V;
            var    built  = brushMesh.Value.polygons[surface.surfaceIndex].surface.details.UV0;
            float4 builtU = built.U, builtV = built.V;
            var    way    = math.dot(builtV.xy, u.xy) < 0 ? 1 : -1;
            var    limit  = 1e-3f * (math.cmax(math.abs(u.xy)) + math.cmax(math.abs(v.xy)));
            return math.all(math.abs(builtU.xy - (v.xy *  way)) < limit) &&
                   math.all(math.abs(builtV.xy - (u.xy * -way)) < limit) ? way : 0;
        }

        /// <summary>
        /// Fits a mapping's texture to the points. One way, it's only moved and scaled along that way. Both ways, it's turned
        /// and scaled to the smallest rectangle around them: of the ways it lies over it, the one that turns it the least,
        /// and not mirrored if it wasn't. False when they have no area
        /// </summary>
        /// <param name="scale">The material's scale on the uvs the mapping gives (ChiselTextureScale)</param>
        public static bool TryFit(ref UVMatrix mapping, List<float2> points, float2 scale, TextureFitAxes axes = TextureFitAxes.UV)
        {
            var hull = Hull(points);
            if (hull.Count < 3)
                return false;

            float4 u = mapping.U, v = mapping.V;
            if (axes == TextureFitAxes.U)
            {
                if (!TryFitRow(ref u, hull, scale.x))
                    return false;
                mapping.U = u;
                return true;
            }
            if (axes == TextureFitAxes.V)
            {
                if (!TryFitRow(ref v, hull, scale.y))
                    return false;
                mapping.V = v;
                return true;
            }

            var current  = math.normalizesafe(u.xy, new float2(1, 0));
            var mirrored = (u.x * v.y - u.y * v.x) < 0;

            float bestArea = float.PositiveInfinity, bestDot = -1;
            float2 bestAcross = default, bestUp = default, bestMin = default, bestSize = default;
            for (int i = 0; i < hull.Count; i++)
            {
                // the smallest rectangle has a side along one of the hull's edges
                var across = math.normalizesafe(hull[(i + 1) % hull.Count] - hull[i]);
                if (math.all(across == 0))
                    continue;
                for (int turn = 0; turn < 4; turn++, across = new float2(-across.y, across.x))
                {
                    var dot = math.dot(across, current);
                    var up  = mirrored ? new float2(across.y, -across.x) : new float2(-across.y, across.x);
                    float2 min = float.PositiveInfinity, max = float.NegativeInfinity;
                    foreach (var point in hull)
                    {
                        var at = new float2(math.dot(point, across), math.dot(point, up));
                        min = math.min(min, at);
                        max = math.max(max, at);
                    }
                    var size    = max - min;
                    var area    = size.x * size.y;
                    var smaller = area < bestArea * 0.999f;
                    if (!smaller && (area > bestArea * 1.001f || dot <= bestDot))
                        continue;
                    bestArea = area; bestDot = dot; bestAcross = across; bestUp = up; bestMin = min; bestSize = size;
                }
            }
            if (!(bestSize.x > 1e-5f) || !(bestSize.y > 1e-5f))
                return false;

            var tile = bestSize * scale;
            mapping.U = new float4(bestAcross / tile.x, 0, -bestMin.x / tile.x);
            mapping.V = new float4(bestUp     / tile.y, 0, -bestMin.y / tile.y);
            return true;
        }

        // Moves and scales one way of a mapping to have the texture over the points once
        static bool TryFitRow(ref float4 row, List<float2> points, float scale)
        {
            var direction = math.normalizesafe(row.xy);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var point in points)
            {
                var at = math.dot(point, direction);
                min = math.min(min, at);
                max = math.max(max, at);
            }
            var tile = (max - min) * scale;
            if (!(tile > 1e-5f))
                return false;
            row = new float4(direction / tile, 0, -min / tile);
            return true;
        }

        // The convex hull of the points, counter-clockwise
        static List<float2> Hull(List<float2> points)
        {
            var sorted = new List<float2>(points);
            sorted.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var hull = new List<float2>();
            for (int side = 0; side < 2; side++)
            {
                var start = hull.Count;
                for (int i = 0; i < sorted.Count; i++)
                {
                    var point = sorted[side == 0 ? i : sorted.Count - 1 - i];
                    while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], point) <= 0)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(point);
                }
                // the first of the other side
                if (hull.Count > 0)
                    hull.RemoveAt(hull.Count - 1);
            }
            return hull;
        }

        static float Cross(float2 a, float2 b, float2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
    }
}
