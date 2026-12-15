using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    // A brush's buffer with its kept cuts drawn, kept while the buffer it was made from stays the same
    internal struct KeptCutEntry
    {
        public BlobAssetReference<ChiselBrushRenderBuffer> result;
        public bool used;
    }

    // A brush whose kept cuts are drawn in this update
    internal struct KeptCutWork
    {
        public int   brush;
        public ulong serial;
        public BlobAssetReference<ChiselBrushRenderBuffer> result;
    }

    // After everything else that changes a surface's triangles: the parts of it that decals cut out and kept (KeptCutRegion)
    // are joined with the rest of it again, so it is one surface with one lightmap chart, and each of those decals gets a
    // copy of the triangles of the parts it covers, with its own image on them. The weld, the hotspot cut, the cleanup and
    // the smoothing only ever saw the part itself, so a decal's triangles are the surface's, with the same depth.
    internal static class OutputKeptCuts
    {
        struct Geometry : System.IDisposable
        {
            public NativeList<int>          indices;
            public NativeList<float3>       collider;
            public NativeList<SelectVertex> select;
            public NativeList<RenderVertex> render;

            public static Geometry Create(Allocator allocator)
            {
                return new Geometry
                {
                    indices  = new NativeList<int>(allocator),
                    collider = new NativeList<float3>(allocator),
                    select   = new NativeList<SelectVertex>(allocator),
                    render   = new NativeList<RenderVertex>(allocator)
                };
            }

            public void Clear() { indices.Clear(); collider.Clear(); select.Clear(); render.Clear(); }

            public unsafe void Add(ref ChiselSurfaceRenderBuffer surface)
            {
                var first = collider.Length;
                for (int i = 0; i < surface.indices.Length; i++)
                    indices.Add(first + surface.indices[i]);
                collider.AddRange(surface.colliderVertices.GetUnsafePtr(), surface.colliderVertices.Length);
                select  .AddRange(surface.selectVertices.GetUnsafePtr(),   surface.selectVertices.Length);
                render  .AddRange(surface.renderVertices.GetUnsafePtr(),   surface.renderVertices.Length);
            }

            public void Dispose() { indices.Dispose(); collider.Dispose(); select.Dispose(); render.Dispose(); }
        }

        public static bool AnyIn(NativeArray<DecalVolume> volumes)
        {
            for (int i = 0; i < volumes.Length; i++)
            {
                if (volumes[i].KeepsCut)
                    return true;
            }
            return false;
        }

        // The brushes with such decals get the buffer made for them before, by the serial of the one they have now; those
        // without one go in work
        public static void Prepare(NativeList<BrushData> brushes, NativeParallelHashMap<ulong, KeptCutEntry> cache, NativeList<KeptCutWork> work)
        {
            work.Clear();
            for (int b = 0; b < brushes.Length; b++)
            {
                var data = brushes[b];
                if (!data.brushRenderBuffer.IsCreated || data.brushRenderBuffer.Value.keptCutRegions.Length == 0)
                    continue;
                var serial = data.brushRenderBuffer.Value.serial;
                if (!cache.TryGetValue(serial, out var entry))
                {
                    work.Add(new KeptCutWork { brush = b, serial = serial });
                    continue;
                }
                entry.used = true;
                cache[serial] = entry;
                data.brushRenderBuffer = entry.result;
                brushes[b] = data;
            }
        }

        public static void Finish(NativeList<BrushData> brushes, NativeParallelHashMap<ulong, KeptCutEntry> cache, NativeList<KeptCutWork> work)
        {
            for (int i = 0; i < work.Length; i++)
            {
                var data = brushes[work[i].brush];
                data.brushRenderBuffer = work[i].result;
                brushes[work[i].brush] = data;
                cache.Add(work[i].serial, new KeptCutEntry { result = work[i].result, used = true });
            }
            work.Clear();

            using var serials = cache.GetKeyArray(Allocator.Temp);
            for (int i = 0; i < serials.Length; i++)
            {
                var entry = cache[serials[i]];
                if (entry.used)
                {
                    entry.used = false;
                    cache[serials[i]] = entry;
                    continue;
                }
                entry.result.Dispose();
                cache.Remove(serials[i]);
            }
        }

        // Whether a part is still drawn as what it was cut from (hotspot mapping can give it another sheet's material)
        static bool JoinsBelow(ref ChiselBrushRenderBuffer buffer, in KeptCutRegion region)
        {
            ref var part  = ref buffer.surfaces[region.slot];
            ref var below = ref buffer.surfaces[region.below];
            return part.indexCount > 0 &&
                   below.destinationParameters.parameter1    == part.destinationParameters.parameter1 &&
                   below.destinationParameters.parameter2    == part.destinationParameters.parameter2 &&
                   below.destinationParameters.colliderLayer == part.destinationParameters.colliderLayer &&
                   below.destinationFlags == part.destinationFlags && below.decalEntityID == part.decalEntityID && below.paintSurface == part.paintSurface;
        }

        static bool IsUnder(ref ChiselBrushRenderBuffer buffer, int region, int decal)
        {
            for (int r = region; r >= 0; r = buffer.keptCutRegions[r].parent)
            {
                if (buffer.keptCutRegions[r].decal == decal)
                    return true;
            }
            return false;
        }

        public static BlobAssetReference<ChiselBrushRenderBuffer> Drawn(BlobAssetReference<ChiselBrushRenderBuffer> source, NativeArray<MeshQuery> meshQueries)
        {
            ref var original = ref source.Value;
            var builder  = new BlobBuilder(Allocator.Temp);
            var geometry = Geometry.Create(Allocator.Temp);
            var changed  = new NativeArray<bool>(original.surfaces.Length, Allocator.Temp);
            try
            {
                ref var root = ref builder.ConstructRoot<ChiselBrushRenderBuffer>();
                root.serial  = RenderBufferSerial.Next();
                root.CopyBrush(builder, ref original);
                var surfaces = builder.Allocate(ref root.surfaces, original.surfaces.Length);
                for (int s = 0; s < original.surfaces.Length; s++)
                    surfaces[s].CopyDescription(ref original.surfaces[s]);

                for (int r = 0; r < original.keptCutRegions.Length; r++)
                {
                    var region = original.keptCutRegions[r];
                    if (!JoinsBelow(ref original, region))
                        continue;
                    // its own slot stays empty
                    changed[region.slot] = true;
                    if (changed[region.below])
                        continue;
                    changed[region.below] = true;
                    Join(builder, ref original, region.below, ref surfaces[region.below], geometry);
                }
                for (int d = 0; d < original.keptCutDecals.Length; d++)
                {
                    var slot = original.keptCutDecals[d].slot;
                    changed[slot] = true;
                    DrawDecal(builder, ref original, d, ref surfaces[slot], geometry);
                }
                for (int s = 0; s < original.surfaces.Length; s++)
                {
                    if (changed[s])
                        continue;
                    surfaces[s].CopyGeometry(builder, ref original.surfaces[s]);
                    surfaces[s].CopyHotspot(builder, ref original.surfaces[s]);
                }

                var queries = builder.Allocate(ref root.querySurfaces, original.querySurfaces.Length);
                using var list = new NativeList<ChiselQuerySurface>(Allocator.Temp);
                for (int q = 0; q < original.querySurfaces.Length; q++)
                {
                    ref var from = ref original.querySurfaces[q];
                    list.Clear();
                    for (int e = 0; e < from.surfaces.Length; e++)
                    {
                        if (!changed[from.surfaces[e].surfaceIndex])
                            list.Add(from.surfaces[e]);
                    }
                    for (int s = 0; s < original.surfaces.Length; s++)
                    {
                        if (changed[s] && surfaces[s].vertexCount > 0 && surfaces[s].indexCount > 0 &&
                            (surfaces[s].destinationFlags & meshQueries[q].LayerQueryMask) == meshQueries[q].LayerQuery)
                            list.Add(GenerateSurfaceTrianglesJob.QuerySurfaceOf(ref surfaces[s], s, meshQueries[q]));
                    }
                    list.Sort(GenerateSurfaceTrianglesJob.kCompareSortByBasePlaneIndex);
                    queries[q].brushNodeID = from.brushNodeID;
                    builder.Construct(ref queries[q].surfaces, list);
                }
                root.surfaceOffset = original.surfaceOffset;
                root.surfaceCount  = original.surfaceCount;
                return builder.CreateBlobAssetReference<ChiselBrushRenderBuffer>(Allocator.Persistent);
            }
            finally
            {
                geometry.Dispose();
                changed.Dispose();
                builder.Dispose();
            }
        }

        // What is left of a surface, or of an opaque decal's piece of it, with the parts that were cut from it
        static void Join(BlobBuilder builder, ref ChiselBrushRenderBuffer original, int below, ref ChiselSurfaceRenderBuffer to, in Geometry geometry)
        {
            ref var from = ref original.surfaces[below];
            geometry.Clear();
            geometry.Add(ref from);
            var chart       = from.vertexCount > 0 ? from.lightmapChart : new float4(new float2(float.PositiveInfinity), new float2(float.NegativeInfinity));
            var shapeHash   = from.shapeHashValue;
            var surfaceHash = from.surfaceHashValue;
            for (int r = 0; r < original.keptCutRegions.Length; r++)
            {
                var region = original.keptCutRegions[r];
                if (region.below != below || !JoinsBelow(ref original, region))
                    continue;
                ref var part = ref original.surfaces[region.slot];
                geometry.Add(ref part);
                chart       = new float4(math.min(chart.xy, part.lightmapChart.xy), math.max(chart.zw, part.lightmapChart.zw));
                shapeHash   = math.hash(new uint2(shapeHash, part.shapeHashValue));
                surfaceHash = math.hash(new uint2(surfaceHash, part.surfaceHashValue));
            }
            Store(builder, ref to, geometry);
            to.CopyHotspot(builder, ref from);
            to.lightmapChart    = chart;
            to.shapeHashValue   = shapeHash;
            // with the paint of each in it
            to.surfaceHashValue = surfaceHash;
        }

        // A decal over every part it covers, and over what could not be cut, where it has triangles of its own already
        static void DrawDecal(BlobBuilder builder, ref ChiselBrushRenderBuffer original, int index, ref ChiselSurfaceRenderBuffer to, in Geometry geometry)
        {
            var decal = original.keptCutDecals[index];
            ref var from = ref original.surfaces[decal.slot];
            geometry.Clear();
            geometry.Add(ref from);
            var first = geometry.render.Length;
            for (int r = 0; r < original.keptCutRegions.Length; r++)
            {
                ref var part = ref original.surfaces[original.keptCutRegions[r].slot];
                if (part.indexCount == 0 || !IsUnder(ref original, r, index))
                    continue;
                var start = geometry.render.Length;
                geometry.Add(ref part);
                // over an opaque decal the surface's own texture coordinates, not that decal's
                if (decal.surfaceUVs != 0 && part.decalEntityID != 0)
                    ApplyTexturing(from.texturing, geometry.render, start);
            }
            if (decal.surfaceUVs == 0)
            {
                for (int v = first; v < geometry.render.Length; v++)
                {
                    var vertex = geometry.render[v];
                    vertex.uv0 = decal.image.UV(vertex.position);
                    geometry.render.ElementAt(v) = vertex;
                }
                MeshAlgorithms.ComputeTangents(geometry.indices, geometry.render);
            }
            Store(builder, ref to, geometry);
        }

        static void ApplyTexturing(in SurfaceTexturing texturing, NativeList<RenderVertex> render, int start)
        {
            using var vertices = new NativeList<RenderVertex>(render.Length - start, Allocator.Temp);
            for (int v = start; v < render.Length; v++)
                vertices.Add(render[v]);
            texturing.Apply(vertices);
            for (int v = 0; v < vertices.Length; v++)
                render[start + v] = vertices[v];
        }

        // The vertices are finished: nothing about them is worked out again
        static void Store(BlobBuilder builder, ref ChiselSurfaceRenderBuffer to, in Geometry geometry)
        {
            to.texturing = default;
            to.Store(builder, geometry.indices, geometry.collider, geometry.select, geometry.render);
        }
    }
}
