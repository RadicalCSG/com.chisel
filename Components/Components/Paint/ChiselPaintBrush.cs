using System.Collections.Generic;
using Chisel.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>What a dab of the paint brush does to the paint under it</summary>
    public enum ChiselPaintOperation : byte
    {
        /// <summary>Towards the brush's color or value</summary>
        Paint    = 0,
        /// <summary>Up by the brush's value (a value mode)</summary>
        Add      = 1,
        /// <summary>Down by the brush's value (a value mode)</summary>
        Subtract = 2,
        /// <summary>Towards the average of the neighbouring grid points</summary>
        Smooth   = 3,
        /// <summary>Back towards the mode's default</summary>
        Erase    = 4,
        /// <summary>The whole surface set to the brush's color or value</summary>
        Fill     = 5
    }

    /// <summary>
    /// The paint brush's work on a generator's surface paint: the grid a surface gets when it is first painted, and what
    /// a dab does to the grid points under it. A dab weighs each point by the brush's strength, fully within its hardness
    /// (a part of its radius) and falling off smoothly to its edge.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselPaintBrush
    {
        /// <summary>Most grid points a surface gets: the cells grow until it fits (PaintSubdivision takes as many)</summary>
        public const int kMaxGridPoints = 4096;

        static readonly List<Vector3> s_Corners = new();

        /// <summary>
        /// The corners of a generator's surface, in the generator's own space, and its normal: of every brush polygon the
        /// generator gives that surface. False when it has none.
        /// </summary>
        public static bool SurfaceOutline(ChiselGeneratorComponent generator, int surfaceIndex, List<Vector3> corners, out Vector3 normal)
        {
            corners.Clear();
            normal = Vector3.zero;
            var model = generator ? generator.hierarchyItem?.Model : null;
            if (!model)
                return false;
            var modelToGenerator = (model.transform.worldToLocalMatrix * generator.transform.localToWorldMatrix).inverse;
            // a displaced surface's columns are not the surface its paint grid is laid on
            AddOutline(generator.SupportsDisplacement ? generator.OwnBrush : generator.TopTreeNode, surfaceIndex, modelToGenerator, corners, ref normal);
            if (corners.Count < 3 || normal == Vector3.zero)
                return false;
            normal.Normalize();
            return true;
        }

        /// <summary>How far apart two surfaces' planes can be and still be one surface to the brush</summary>
        public const float kSamePlane = 1e-3f;

        /// <summary>
        /// The surfaces a displacement dab round a point (in the world) reaches: the one it is on, and each surface of another
        /// displaceable generator of the same model in the same plane, facing the same way, that comes within radius of the
        /// point. A dab that crosses from one onto the other raises both alike, so they meet where they touch.
        /// </summary>
        public static void DisplacedInReach(ChiselGeneratorComponent generator, int surfaceIndex, Vector3 point, float radius,
                                            List<(ChiselGeneratorComponent generator, int surfaceIndex)> reached)
        {
            reached.Clear();
            reached.Add((generator, surfaceIndex));
            var model   = generator ? generator.hierarchyItem?.Model : null;
            var outline = new List<Vector3>();
            if (!model || !ChiselSurfaceShapes.SurfaceOutline(generator, surfaceIndex, outline, out var plane))
                return;
            foreach (var other in model.GetComponentsInChildren<ChiselGeneratorComponent>())
            {
                if (other == generator || !other.SupportsDisplacement)
                    continue;
                var count = other.SurfaceDefinition?.surfaces?.Length ?? 0;
                for (int s = 0; s < count; s++)
                {
                    if (!ChiselSurfaceShapes.SurfaceOutline(other, s, outline, out var otherPlane) ||
                        Vector3.Dot(otherPlane.normal, plane.normal) < 0.999f ||
                        Mathf.Abs(plane.GetDistanceToPoint(outline[0])) > kSamePlane)
                        continue;
                    if (DistanceInPlane(plane.ClosestPointOnPlane(point), outline, plane.normal) <= radius)
                        reached.Add((other, s));
                }
            }
        }

        /// <summary>
        /// The triangles the last build drew of a generator's brushes facing the way its surface does (normal, in the
        /// generator's space), in the generator's space, three corners each: what of the surface is seen, raised or not.
        /// False when the model hasn't been built, so nothing is known to be hidden.
        /// </summary>
        public static bool DrawnTriangles(ChiselGeneratorComponent generator, Vector3 normal, List<Vector3> triangles)
        {
            triangles.Clear();
            var model = generator ? generator.hierarchyItem?.Model : null;
            if (!model || !model.Node.Valid || !generator.TopTreeNode.Valid)
                return false;
            var lookups = ChiselTreeLookup.Value;
            if (!lookups.HasTree(model.Node))
                return false;
            var data = lookups[model.Node];
            data.lastJobHandle.Complete();
            if (!data.brushRenderBufferLookup.IsCreated)
                return false;
            var modelToGenerator = generator.transform.worldToLocalMatrix * model.transform.localToWorldMatrix;
            var built = false;
            AddDrawn(generator.TopTreeNode, data.brushRenderBufferLookup, modelToGenerator, normal.normalized, triangles, ref built);
            return built;
        }

        static void AddDrawn(CSGTreeNode node, NativeParallelHashMap<CompactNodeID, BlobAssetReference<ChiselBrushRenderBuffer>> buffers,
                             Matrix4x4 modelToGenerator, Vector3 normal, List<Vector3> triangles, ref bool built)
        {
            if (!node.Valid)
                return;
            if (node.Type != CSGNodeType.Brush)
            {
                for (int i = 0; i < node.Count; i++)
                    AddDrawn(node[i], buffers, modelToGenerator, normal, triangles, ref built);
                return;
            }
            if (!buffers.TryGetValue(CompactHierarchyManager.GetCompactNodeID((CSGTreeBrush)node), out var buffer) || !buffer.IsCreated)
                return;
            built = true;
            ref var surfaces = ref buffer.Value.surfaces;
            for (int s = 0; s < surfaces.Length; s++)
            {
                ref var surface = ref surfaces[s];
                if ((surface.destinationFlags & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                ref var indices = ref surface.indices;
                ref var vertices = ref surface.colliderVertices;
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    var a = modelToGenerator.MultiplyPoint3x4(vertices[indices[i]]);
                    var b = modelToGenerator.MultiplyPoint3x4(vertices[indices[i + 1]]);
                    var c = modelToGenerator.MultiplyPoint3x4(vertices[indices[i + 2]]);
                    if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) <= 0)
                        continue;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                }
            }
        }

        // Whether a point is under or over one of the triangles, seen along the surface's normal (either way round)
        static bool Covered(Vector3 point, IReadOnlyList<Vector3> triangles, Vector3 surfaceNormal)
        {
            surfaceNormal = surfaceNormal.normalized;
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                Vector3 a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                // twice its area seen along the normal; a sliver covers nothing (its tests all come out about 0)
                var area = Vector3.Dot(Vector3.Cross(b - a, c - a), surfaceNormal);
                if (Mathf.Abs(area) < 1e-8f)
                    continue;
                // how much of the triangle's area each corner's opposite edge leaves the point, a fraction of the whole
                var wa = Vector3.Dot(Vector3.Cross(c - b, point - b), surfaceNormal) / area;
                var wb = Vector3.Dot(Vector3.Cross(a - c, point - c), surfaceNormal) / area;
                var wc = 1 - wa - wb;
                if (wa >= -1e-4f && wb >= -1e-4f && wc >= -1e-4f)
                    return true;
            }
            return false;
        }

        // How far a point in a polygon's plane is from it: 0 inside, otherwise from its nearest edge
        static float DistanceInPlane(Vector3 point, List<Vector3> polygon, Vector3 normal)
        {
            var inside = true; var nearest = float.PositiveInfinity;
            for (int i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count];
                var side = Vector3.Dot(Vector3.Cross(b - a, point - a), normal);
                inside &= side >= 0;
                var ab = b - a;
                var t  = Mathf.Clamp01(Vector3.Dot(point - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-12f));
                nearest = Mathf.Min(nearest, Vector3.Distance(point, a + ab * t));
            }
            // either way round
            if (!inside)
            {
                inside = true;
                for (int i = 0; i < polygon.Count && inside; i++)
                    inside &= Vector3.Dot(Vector3.Cross(polygon[(i + 1) % polygon.Count] - polygon[i], point - polygon[i]), normal) <= 0;
            }
            return inside ? 0 : nearest;
        }

        static void AddOutline(CSGTreeNode node, int surfaceIndex, Matrix4x4 treeToGenerator, List<Vector3> corners, ref Vector3 normal)
        {
            if (!node.Valid)
                return;
            if (node.Type != CSGNodeType.Brush)
            {
                for (int i = 0; i < node.Count; i++)
                    AddOutline(node[i], surfaceIndex, treeToGenerator, corners, ref normal);
                return;
            }
            var brush = (CSGTreeBrush)node;
            var blob  = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            if (!blob.IsCreated)
                return;
            ref var mesh = ref blob.Value;
            var toGenerator = treeToGenerator * (Matrix4x4)brush.NodeToTreeSpaceMatrix;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (mesh.polygons[p].descriptionIndex != surfaceIndex)
                    continue;
                if (normal == Vector3.zero && p < mesh.localPlanes.Length)
                    normal = toGenerator.inverse.transpose.MultiplyVector((Vector3)mesh.localPlanes[p].xyz);
                var polygon = mesh.polygons[p];
                for (int e = polygon.firstEdge; e < polygon.firstEdge + polygon.edgeCount; e++)
                    corners.Add(toGenerator.MultiplyPoint3x4(mesh.localVertices[mesh.halfEdges[e].vertexIndex]));
            }
        }

        /// <summary>
        /// A grid over a surface of a generator, in the surface's plane, its cells about spacing (larger when it would
        /// have more than <see cref="kMaxGridPoints"/>), every point at the default. Null when the surface has no outline.
        /// </summary>
        public static ChiselSurfacePaint CreateGrid(ChiselGeneratorComponent generator, int surfaceIndex, ChiselPaintAttribute attribute,
                                                    ChiselPaintComponents components, Vector4 defaultValue, float spacing)
        {
            var cellSize = spacing;
            if (!SurfaceOutline(generator, surfaceIndex, s_Corners, out var normal))
                return null;
            var axisU = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.99f ? Vector3.up : Vector3.forward).normalized;
            var axisV = Vector3.Cross(normal, axisU).normalized;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in s_Corners)
            {
                var flat = new Vector2(Vector3.Dot(corner, axisU), Vector3.Dot(corner, axisV));
                min = Vector2.Min(min, flat);
                max = Vector2.Max(max, flat);
            }
            var size = max - min;
            cellSize = Mathf.Max(cellSize, 1e-3f);
            // grow the cells until the grid fits
            var resolution = Vector2Int.one;
            for (int tries = 0; tries < 64; tries++)
            {
                resolution = new Vector2Int(Mathf.CeilToInt(size.x / cellSize) + 1, Mathf.CeilToInt(size.y / cellSize) + 1);
                if (resolution.x * resolution.y <= kMaxGridPoints)
                    break;
                cellSize *= 2;
            }
            var planePoint = s_Corners[0];
            var origin = planePoint + (min.x - Vector3.Dot(planePoint, axisU)) * axisU + (min.y - Vector3.Dot(planePoint, axisV)) * axisV;
            var paint = ChiselSurfacePaint.Create(surfaceIndex, attribute, components, defaultValue, origin, axisU * cellSize, axisV * cellSize, resolution);
            paint.spacing = spacing;
            return paint;
        }

        /// <summary>The paint spacing of a generator's surface (<see cref="ChiselSurface.paintSpacing"/>)</summary>
        public static float SpacingOf(ChiselGeneratorComponent generator, int surfaceIndex)
        {
            var surfaces = generator ? generator.SurfaceDefinition?.surfaces : null;
            return surfaces != null && surfaceIndex >= 0 && surfaceIndex < surfaces.Length && surfaces[surfaceIndex] != null
                ? surfaces[surfaceIndex].PaintSpacing : ChiselSurface.kDefaultPaintSpacing;
        }

        /// <summary>The spacing a generator's surface is displaced at (<see cref="ChiselSurface.DisplacementSpacing"/>)</summary>
        public static float DisplacementSpacingOf(ChiselGeneratorComponent generator, int surfaceIndex)
        {
            var surfaces = generator ? generator.SurfaceDefinition?.surfaces : null;
            return surfaces != null && surfaceIndex >= 0 && surfaceIndex < surfaces.Length && surfaces[surfaceIndex] != null
                ? surfaces[surfaceIndex].DisplacementSpacing : ChiselSurface.kDefaultDisplacementSpacing;
        }

        /// <summary>
        /// Puts the paint of every surface of a generator whose paint spacing changed on a new grid of that spacing,
        /// resampled from the old one. True when any changed.
        /// </summary>
        public static bool Respace(ChiselGeneratorComponent generator)
        {
            var changed = false;
            var all = generator.SurfacePaint;
            for (int p = 0; p < all.Count; p++)
            {
                var paint = all[p];
                if (paint == null)
                    continue;
                var spacing = SpacingOf(generator, paint.surfaceIndex);
                if (paint.spacing == spacing)
                    continue;
                if (!(paint.spacing > 0))
                {
                    paint.spacing = spacing;
                    changed = true;
                    continue;
                }
                var grid = CreateGrid(generator, paint.surfaceIndex, paint.attribute, paint.components, paint.defaultValue, spacing);
                if (grid == null)
                    continue;
                Resample(paint, grid);
                // the old grid leaves the list, the new one goes to its end: the next paint is at p now
                generator.SetSurfacePaint(grid);
                p--;
                changed = true;
            }
            return changed;
        }

        static void Resample(ChiselSurfacePaint from, ChiselSurfacePaint to)
        {
            for (int j = 0; j < to.resolution.y; j++)
            {
                for (int i = 0; i < to.resolution.x; i++)
                    to[i, j] = from.Sample(to.origin + i * to.cellU + j * to.cellV);
            }
        }

        /// <summary>
        /// Grows the grids of a generator's surfaces that no longer cover them (the generator was made bigger) by whole
        /// cells, so the points they had keep their paint and the new ones take the nearest edge's. A surface that turned
        /// gets a grid in its new plane, resampled from the old one. True when any changed.
        /// </summary>
        public static bool Refit(ChiselGeneratorComponent generator)
        {
            var changed = false;
            var all = generator.SurfacePaint;
            for (int p = 0; p < all.Count; p++)
            {
                var paint = all[p];
                if (paint == null || !paint.IsValid || !SurfaceOutline(generator, paint.surfaceIndex, s_Corners, out var normal))
                    continue;

                ChiselSurfacePaint grid;
                var gridNormal = Vector3.Cross(paint.cellU, paint.cellV).normalized;
                if (Mathf.Abs(Vector3.Dot(gridNormal, normal)) >= 0.999f)
                {
                    if (!Grown(paint, s_Corners, out grid))
                        continue;
                } else
                {
                    grid = CreateGrid(generator, paint.surfaceIndex, paint.attribute, paint.components, paint.defaultValue,
                                      paint.spacing > 0 ? paint.spacing : SpacingOf(generator, paint.surfaceIndex));
                    if (grid == null)
                        continue;
                    Resample(paint, grid);
                }
                // the old grid leaves the list, the new one goes to its end: the next paint is at p now
                generator.SetSurfacePaint(grid);
                p--;
                changed = true;
            }
            return changed;
        }

        // The grid with whole cells added on the sides where the corners are beyond it, its points kept; false when they
        // are all on it. Too many points for one grid: larger cells, resampled.
        internal static bool Grown(ChiselSurfacePaint paint, List<Vector3> corners, out ChiselSurfacePaint grown)
        {
            grown = null;
            const float kOnTheGrid = 1e-3f;    // in cells
            var uu = Vector3.Dot(paint.cellU, paint.cellU);
            var uv = Vector3.Dot(paint.cellU, paint.cellV);
            var vv = Vector3.Dot(paint.cellV, paint.cellV);
            var determinant = uu * vv - uv * uv;
            if (!(Mathf.Abs(determinant) > 1e-12f))
                return false;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in corners)
            {
                var offset = corner - paint.origin;
                var du = Vector3.Dot(offset, paint.cellU);
                var dv = Vector3.Dot(offset, paint.cellV);
                var cell = new Vector2((vv * du - uv * dv) / determinant, (uu * dv - uv * du) / determinant);
                min = Vector2.Min(min, cell);
                max = Vector2.Max(max, cell);
            }
            var before = new Vector2Int(Mathf.Max(0, -Mathf.FloorToInt(min.x + kOnTheGrid)), Mathf.Max(0, -Mathf.FloorToInt(min.y + kOnTheGrid)));
            var after  = new Vector2Int(Mathf.Max(0, Mathf.CeilToInt(max.x - kOnTheGrid) - (paint.resolution.x - 1)),
                                        Mathf.Max(0, Mathf.CeilToInt(max.y - kOnTheGrid) - (paint.resolution.y - 1)));
            if (before == Vector2Int.zero && after == Vector2Int.zero)
                return false;

            var resolution = paint.resolution + before + after;
            var origin     = paint.origin - before.x * paint.cellU - before.y * paint.cellV;
            var cellU      = paint.cellU;
            var cellV      = paint.cellV;
            var scale      = 1f;
            // grow the cells until the grid fits
            while (resolution.x * resolution.y > kMaxGridPoints && scale < 1e3f)
            {
                scale *= 2;
                var size = new Vector2((resolution.x - 1) * paint.cellU.magnitude, (resolution.y - 1) * paint.cellV.magnitude);
                cellU = paint.cellU * scale;
                cellV = paint.cellV * scale;
                resolution = new Vector2Int(Mathf.CeilToInt(size.x / cellU.magnitude) + 1, Mathf.CeilToInt(size.y / cellV.magnitude) + 1);
            }
            grown = ChiselSurfacePaint.Create(paint.surfaceIndex, paint.attribute, paint.components, paint.defaultValue, origin, cellU, cellV, resolution);
            grown.spacing = paint.spacing;
            if (scale > 1)
            {
                Resample(paint, grown);
                return true;
            }
            for (int j = 0; j < resolution.y; j++)
            {
                for (int i = 0; i < resolution.x; i++)
                {
                    var oldI = i - before.x;
                    var oldJ = j - before.y;
                    grown[i, j] = oldI >= 0 && oldJ >= 0 && oldI < paint.resolution.x && oldJ < paint.resolution.y
                        ? paint[oldI, oldJ]
                        : paint.Sample(origin + i * cellU + j * cellV);
                }
            }
            return true;
        }

        /// <summary>
        /// The paint a mode writes on a surface: the surface's paint in the mode's attribute, with the mode's components
        /// (at its default where they weren't painted yet), made with a grid of the surface's paint spacing when it has none
        /// </summary>
        public static ChiselSurfacePaint PaintFor(ChiselGeneratorComponent generator, int surfaceIndex, in ChiselPaintMode mode)
        {
            Respace(generator);
            var paint = generator.GetSurfacePaint(surfaceIndex, mode.attribute);
            // a grid that isn't whole (its values didn't load) starts again
            if (paint == null || !paint.IsValid)
            {
                paint = CreateGrid(generator, surfaceIndex, mode.attribute, mode.components, mode.defaultValue, SpacingOf(generator, surfaceIndex));
                if (paint != null)
                    generator.SetSurfacePaint(paint);
                return paint;
            }
            var added = mode.components & ~paint.components;
            if (added != ChiselPaintComponents.None)
            {
                // another mode of the attribute painted it already: its components stay, the mode's start at its default
                paint.AddComponents(added, mode.defaultValue);
                generator.PaintChanged();
            }
            return paint;
        }

        /// <summary>The mode that paints a surface's displacement, whatever its shader: heights along its normal</summary>
        public const string kDisplacementName = "Displacement";
        public const float  kMaxDisplacement  = 16;
        /// <summary>How much of the brush's strength a displacement dab has: heights are built up over a stroke, as a
        /// dab comes with every move of the mouse</summary>
        public const float  kDisplacementRate = 0.1f;
        public static readonly ChiselPaintMode kDisplacementMode =
            ChiselPaintMode.Value(kDisplacementName, ChiselPaintAttribute.Color, ChiselPaintComponents.X, 0, -kMaxDisplacement, kMaxDisplacement);

        /// <summary>
        /// The heights the displacement mode writes on a surface, made with a grid of the surface's displacement spacing
        /// when it has none. Null when the generator can't be displaced.
        /// </summary>
        public static ChiselSurfacePaint DisplacementFor(ChiselGeneratorComponent generator, int surfaceIndex)
        {
            if (!generator || !generator.SupportsDisplacement)
                return null;
            var heights = generator.GetSurfaceDisplacement(surfaceIndex);
            if (heights != null && heights.IsValid)
                return heights;
            heights = CreateGrid(generator, surfaceIndex, kDisplacementMode.attribute, kDisplacementMode.components,
                                 kDisplacementMode.defaultValue, DisplacementSpacingOf(generator, surfaceIndex));
            if (heights != null)
                generator.SetSurfaceDisplacement(heights);
            return heights;
        }

        /// <summary>How much a dab counts at a distance from its middle: strength within hardness of the radius, then
        /// falling off smoothly to nothing at the radius</summary>
        public static float Weight(float distance, float radius, float strength, float hardness)
        {
            if (!(radius > 0) || distance >= radius)
                return 0;
            var f = distance / radius;
            hardness = Mathf.Clamp01(hardness);
            if (f <= hardness)
                return strength;
            var t = (f - hardness) / Mathf.Max(1 - hardness, 1e-5f);
            return strength * (1 - t * t * (3 - 2 * t));
        }

        /// <summary>
        /// One dab on the paint, round a point in the generator's space (measured in the surface's plane), in the mode's
        /// components. target is the brush's color or value. drawn: what of the surface is seen (<see cref="DrawnTriangles"/>),
        /// the grid points not under it are left as they are; null for all of them. False when no grid point was in reach.
        /// </summary>
        public static bool Dab(ChiselSurfacePaint paint, in ChiselPaintMode mode, ChiselPaintOperation operation, Vector4 target,
                               Vector3 center, float radius, float strength, float hardness,
                               ChiselPaintComponents group = ChiselPaintComponents.None, IReadOnlyList<Vector3> drawn = null)
        {
            if (paint == null || !paint.IsValid)
                return false;
            if (operation == ChiselPaintOperation.Fill)
            {
                Fill(paint, mode, target, group);
                return true;
            }
            var normal  = Vector3.Cross(paint.cellU, paint.cellV).normalized;
            Vector4[] before = null;
            if (operation == ChiselPaintOperation.Smooth)
            {
                before = new Vector4[paint.PointCount];
                for (int p = 0; p < before.Length; p++)
                    before[p] = paint[p];
            }
            var changed = false;
            for (int j = 0; j < paint.resolution.y; j++)
            {
                for (int i = 0; i < paint.resolution.x; i++)
                {
                    var offset = paint.origin + i * paint.cellU + j * paint.cellV - center;
                    offset -= normal * Vector3.Dot(offset, normal);
                    var weight = Weight(offset.magnitude, radius, strength, hardness);
                    if (weight <= 0)
                        continue;
                    if (drawn != null && !Covered(paint.origin + i * paint.cellU + j * paint.cellV, drawn, normal))
                        continue;
                    var value = paint[i, j];
                    Vector4 result;
                    switch (operation)
                    {
                        case ChiselPaintOperation.Add:      result = value + target * weight; break;
                        case ChiselPaintOperation.Subtract: result = value - target * weight; break;
                        case ChiselPaintOperation.Erase:    result = Snap(Vector4.Lerp(value, mode.defaultValue, weight), mode.defaultValue, mode); break;
                        case ChiselPaintOperation.Smooth:   result = Vector4.Lerp(value, Average(before, paint.resolution, i, j), weight); break;
                        default:                            result = Snap(Vector4.Lerp(value, target, weight), target, mode); break;
                    }
                    if (mode.kind == ChiselPaintKind.Value)
                        result = Vector4.Max(Vector4.Min(result, Vector4.one * mode.range.y), Vector4.one * mode.range.x);
                    result = ChiselPaintLayer.Apply(result, value, mode.components);
                    if (group != ChiselPaintComponents.None)
                        result = Normalize(result, mode.components, group);
                    paint[i, j] = result;
                    changed = true;
                }
            }
            return changed;
        }

        // How close (a part of the mode's range) paint taken towards a value has to come to land on it: soft dabs only ever
        // come closer, so paint erased would never be back at the default, nor the surface uncut (ChiselSurfacePaint.IsUniform)
        const float kSnapTolerance = 1e-4f;

        static Vector4 Snap(Vector4 result, Vector4 towards, in ChiselPaintMode mode)
        {
            var tolerance = kSnapTolerance * (mode.kind == ChiselPaintKind.Value ? Mathf.Max(mode.range.y - mode.range.x, 0) : 1);
            for (int c = 0; c < 4; c++)
            {
                if (Mathf.Abs(result[c] - towards[c]) <= tolerance)
                    result[c] = towards[c];
            }
            return result;
        }

        /// <summary>The whole surface set to the brush's color or value, in the mode's components</summary>
        public static void Fill(ChiselSurfacePaint paint, in ChiselPaintMode mode, Vector4 target, ChiselPaintComponents group = ChiselPaintComponents.None)
        {
            if (paint == null || !paint.IsValid)
                return;
            for (int i = 0; i < paint.PointCount; i++)
            {
                Vector4 result = ChiselPaintLayer.Apply(target, paint[i], mode.components);
                if (group != ChiselPaintComponents.None)
                    result = Normalize(result, mode.components, group);
                paint[i] = result;
            }
        }

        // The weights of a group made to sum to one again after the painted components changed: the others share what is
        // left, in the proportion they had (equally when they were all 0)
        static Vector4 Normalize(Vector4 value, ChiselPaintComponents painted, ChiselPaintComponents others)
        {
            float paintedSum = 0, othersSum = 0;
            int otherCount = 0;
            for (int c = 0; c < 4; c++)
            {
                var bit = (ChiselPaintComponents)(1 << c);
                if ((painted & bit) != 0) paintedSum += value[c];
                else if ((others & bit) != 0) { othersSum += value[c]; otherCount++; }
            }
            if (otherCount == 0)
                return value;
            var left = Mathf.Max(0, 1 - paintedSum);
            for (int c = 0; c < 4; c++)
            {
                var bit = (ChiselPaintComponents)(1 << c);
                if ((painted & bit) != 0 || (others & bit) == 0)
                    continue;
                value[c] = othersSum > 1e-6f ? value[c] * left / othersSum : left / otherCount;
            }
            return value;
        }

        // The average of a grid point and its neighbours
        static Vector4 Average(Vector4[] values, Vector2Int resolution, int i, int j)
        {
            var sum = Vector4.zero;
            var count = 0;
            for (int dj = -1; dj <= 1; dj++)
            {
                for (int di = -1; di <= 1; di++)
                {
                    int x = i + di, y = j + dj;
                    if (x < 0 || y < 0 || x >= resolution.x || y >= resolution.y)
                        continue;
                    sum += values[y * resolution.x + x];
                    count++;
                }
            }
            return sum / count;
        }
    }
}
