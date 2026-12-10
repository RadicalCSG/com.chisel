using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    // A triangle the cleanup took out of a surface, at its corners as they were before the snap, or put into it; what
    // ExactJudge checks the cleanup by (recorded only when asked, OutputMeshCleanup.Plan)
    internal struct MeshCleanupChange
    {
        public float3 a, b, c;
        public int    surface;
        public byte   added;
    }

    // A brush's buffer as the cleanup left it, with what it was made from (OutputMeshCleanup)
    internal struct MeshCleanupEntry
    {
        public ulong key;
        // Null when there was nothing to take out
        public BlobAssetReference<ChiselBrushRenderBuffer> result;
        // Where the snap put the corners it moved (from, to); not created when it moved none
        public UnsafeList<float3x2> snapMoves;
        // The triangles it took out and put in, when recorded; not created when it changed none
        public UnsafeList<MeshCleanupChange> changes;
        public bool used;
        // What the cleanup read to make it (OutputMeshCleanup.InputKey): the same again gives the same result
        public ulong inputKey;
        // Per surface, the input the cleanup found nothing to take out of (OutputMeshCleanup.Clean's unchanged); not
        // created when it didn't look
        public UnsafeList<ulong> unchanged;

        public void Dispose()
        {
            if (result.IsCreated) result.Dispose();
            if (snapMoves.IsCreated) snapMoves.Dispose();
            if (changes.IsCreated) changes.Dispose();
            if (unchanged.IsCreated) unchanged.Dispose();
            result = default;
            snapMoves = default;
            changes = default;
            unchanged = default;
        }
    }

    // A brush to clean up, the brushes whose output touches its own (their outlines' slots, in neighbours from
    // neighbourStart), and what the cleanup made of it
    internal struct MeshCleanupWork
    {
        public int brush;
        public ulong key;
        // the brush's own buffer (OutputMeshCleanup.KeyOf), and what the cleanup reads (OutputMeshCleanup.InputKey)
        public ulong sourceKey, inputKey;
        // the result is what the cache kept for the same input: the cache's entry stays as it is
        public bool kept;
        public int neighbourStart, neighbourCount;
        public bool record;
        public BlobAssetReference<ChiselBrushRenderBuffer> result;
        public UnsafeList<float3x2> snapMoves;
        public UnsafeList<MeshCleanupChange> changes;
        public UnsafeList<ulong> unchanged;
    }

    // At the end of the output, after decals, the model's weld and the hotspot cut, each brush's surfaces are finished:
    // - a corner of another surface (of any brush) that lies on a surface's outline edge, between its ends, is put into
    //   that edge, at the other surface's position: an edge running past a corner draws a crack there (a T-junction)
    // - what the cuts added to what is drawn without changing how it looks is taken out again: a vertex inside a surface
    //   (not on its outline, which its neighbours share) is removed where the triangles around it are flat and all its
    //   attributes interpolate exactly across them, and the hole is filled again; then an edge is flipped where that
    //   makes its two triangles less thin, again only where everything interpolates exactly
    // The collider and the lightmap layout keep the triangles as they were before the second. A painted surface is left
    // as it is: its paint is added per vertex when its mesh is made.
    internal static class OutputMeshCleanup
    {
        // How far a corner may be from the plane of the triangles around it, and how far an attribute may be from what
        // interpolating it gives
        const float kPlaneDistance   = 1e-4f;
        const float kAttributeError  = 1e-4f;
        // A flip has to make the thinner triangle's smallest angle this much larger
        const float kFlipGain        = 1.05f;
        // A vertex with more triangles around it than this is left
        const int   kMaxFan          = 64;
        // The smallest angle a triangle the cleanup makes may have (radians): three corners on a line make none
        const float kMinAngle        = 1e-3f;
        // How far a corner of another surface may be from an outline edge and still be put into it
        public const float kJunctionDistance = 1e-3f;
        // How far a corner inside a surface may be from an outline corner and still be taken for it
        const float kSliverDistance = 1e-4f;

        // What the brush's buffer holds, to tell whether the cleanup's last result is still what it would make
        public static unsafe ulong KeyOf(BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            if (!ChiselBrushRenderBuffer.ContentBytes(buffer, out var data, out var length))
                return 0;
            var hash = xxHash3.Hash64(data, length);
            return ((ulong)hash.y << 32) | hash.x;
        }

        // What a brush's surfaces span, with room for a corner of another brush on its outline
        static MinMaxAABB BoundsOf(BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            var box = new MinMaxAABB { Min = new float3(float.PositiveInfinity), Max = new float3(float.NegativeInfinity) };
            if (!buffer.IsCreated)
                return box;
            ref var surfaces = ref buffer.Value.surfaces;
            for (int s = 0; s < surfaces.Length; s++)
            {
                if (surfaces[s].indexCount == 0)
                    continue;
                box.Min = math.min(box.Min, surfaces[s].aabb.Min);
                box.Max = math.max(box.Max, surfaces[s].aabb.Max);
            }
            box.Min -= kJunctionDistance;
            box.Max += kJunctionDistance;
            return box;
        }

        static bool Overlap(MinMaxAABB a, MinMaxAABB b) => math.all(a.Min <= b.Max) && math.all(b.Min <= a.Max);

        // Whether a surface of one brush comes within kJunctionDistance of a surface of the other: a brush's bounds can
        // meet many brushes none of its surfaces comes near (a box's sides and the columns over its top)
        static bool SurfacesTouch(BlobAssetReference<ChiselBrushRenderBuffer> a, BlobAssetReference<ChiselBrushRenderBuffer> b)
        {
            ref var aSurfaces = ref a.Value.surfaces;
            ref var bSurfaces = ref b.Value.surfaces;
            for (int i = 0; i < aSurfaces.Length; i++)
            {
                if (aSurfaces[i].indexCount == 0)
                    continue;
                var box = aSurfaces[i].aabb;
                box.Min -= kJunctionDistance;
                box.Max += kJunctionDistance;
                for (int j = 0; j < bSurfaces.Length; j++)
                {
                    if (bSurfaces[j].indexCount != 0 && Overlap(box, bSurfaces[j].aabb))
                        return true;
                }
            }
            return false;
        }

        struct ByMinX : System.Collections.Generic.IComparer<int>
        {
            public NativeArray<MinMaxAABB> boxes;
            public readonly int Compare(int x, int y) => boxes[x].Min.x.CompareTo(boxes[y].Min.x);
        }

        // Mixed into a brush's key when its changes are recorded, so what was cleaned up without recording them is not
        // taken for what was
        const ulong kRecordedKey = 0x9E3779B97F4A7C15ul;

        // The brushes to clean up (work, with the brushes whose output touches theirs in neighbours, by their slot in
        // outlineBrushes, in brush order); the others get what the cache kept for them. A brush is cleaned up again when
        // it or a brush touching it changed. Each brush in outlineBrushes has its outlines made once (Outlines), for all
        // it touches. record: each brush's changes are recorded (MeshCleanupChange). One brush after the other: the jobs
        // (MeshCleanupPlanJobs) do each brush's Measure and TouchingAfter in parallel.
        public static void Plan(NativeList<BrushData> brushes, NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> cache, NativeList<MeshCleanupWork> work,
                                NativeList<int> neighbours, NativeList<int> outlineBrushes, bool record = false)
        {
            var count = brushes.Length;
            NativeArray<ulong> keys; NativeArray<MinMaxAABB> boxes;
            using var _keys  = keys  = new NativeArray<ulong>(count, Allocator.Temp);
            using var _boxes = boxes = new NativeArray<MinMaxAABB>(count, Allocator.Temp);
            for (int b = 0; b < count; b++)
                Measure(brushes.AsArray(), b, keys, boxes);
            using var order = new NativeList<int>(count, Allocator.Temp);
            SortByMinX(boxes, order);
            using var touching = new NativeStream(math.max(1, order.Length), Allocator.Temp);
            var writer = touching.AsWriter();
            for (int i = 0; i < order.Length; i++)
                TouchingAfter(brushes.AsArray(), boxes, order.AsArray(), i, ref writer);
            using var pairs = new NativeList<int2>(count * 2, Allocator.Temp);
            PairsFrom(order.AsArray(), touching.AsReader(), pairs);
            PlanFromPairs(brushes, cache, keys, pairs, work, neighbours, outlineBrushes, record);
        }

        // A brush's key (KeyOf) and bounds (BoundsOf); each brush is independent of the others
        public static void Measure(NativeArray<BrushData> brushes, int brush, NativeArray<ulong> keys, NativeArray<MinMaxAABB> boxes)
        {
            keys[brush]  = KeyOf(brushes[brush].brushRenderBuffer);
            boxes[brush] = BoundsOf(brushes[brush].brushRenderBuffer);
        }

        // The brushes with output, by the least x of their bounds
        public static void SortByMinX(NativeArray<MinMaxAABB> boxes, NativeList<int> order)
        {
            order.Clear();
            for (int b = 0; b < boxes.Length; b++)
            {
                if (math.all(boxes[b].Min <= boxes[b].Max))
                    order.Add(b);
            }
            order.Sort(new ByMinX { boxes = boxes });
        }

        // The brushes after order[i] in order whose output touches its own, written at i; each i is independent of the
        // others
        public static void TouchingAfter(NativeArray<BrushData> brushes, NativeArray<MinMaxAABB> boxes, NativeArray<int> order, int i, ref NativeStream.Writer touching)
        {
            touching.BeginForEachIndex(i);
            var a = order[i];
            for (int j = i + 1; j < order.Length && boxes[order[j]].Min.x <= boxes[a].Max.x; j++)
            {
                var b = order[j];
                if (Overlap(boxes[a], boxes[b]) && SurfacesTouch(brushes[a].brushRenderBuffer, brushes[b].brushRenderBuffer))
                    touching.Write(b);
            }
            touching.EndForEachIndex();
        }

        // The pairs of brushes that touch, from the brushes in order and the brushes each touches after it (TouchingAfter)
        public static void PairsFrom(NativeArray<int> order, NativeStream.Reader touching, NativeList<int2> pairs)
        {
            for (int i = 0; i < order.Length; i++)
            {
                var found = touching.BeginForEachIndex(i);
                for (int n = 0; n < found; n++)
                    pairs.Add(new int2(order[i], touching.Read<int>()));
                touching.EndForEachIndex();
            }
        }

        // Plan, from each brush's key and the pairs of brushes that touch, each pair once
        public static void PlanFromPairs(NativeList<BrushData> brushes, NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> cache, NativeArray<ulong> keys,
                                         NativeList<int2> pairs, NativeList<MeshCleanupWork> work,
                                         NativeList<int> neighbours, NativeList<int> outlineBrushes, bool record)
        {
            work.Clear();
            neighbours.Clear();
            outlineBrushes.Clear();
            var count = brushes.Length;
            NativeArray<int> slotOf;
            using var _slotOf = slotOf = new NativeArray<int>(count, Allocator.Temp);
            for (int b = 0; b < count; b++)
                slotOf[b] = -1;

            // each brush's touching brushes, both ways: brush b's from first[b] to first[b + 1] in around, in brush order
            NativeArray<int> first, filled, around;
            using var _first  = first  = new NativeArray<int>(count + 1, Allocator.Temp);
            using var _filled = filled = new NativeArray<int>(count, Allocator.Temp);
            using var _around = around = new NativeArray<int>(math.max(1, pairs.Length * 2), Allocator.Temp);
            for (int p = 0; p < pairs.Length; p++)
            {
                first[pairs[p].x + 1]++;
                first[pairs[p].y + 1]++;
            }
            for (int b = 0; b < count; b++)
                first[b + 1] += first[b];
            for (int p = 0; p < pairs.Length; p++)
            {
                var pair = pairs[p];
                around[first[pair.x] + filled[pair.x]++] = pair.y;
                around[first[pair.y] + filled[pair.y]++] = pair.x;
            }

            for (int b = 0; b < count; b++)
            {
                if (!brushes[b].brushRenderBuffer.IsCreated)
                    continue;
                var touches = around.GetSubArray(first[b], first[b + 1] - first[b]);
                touches.Sort();
                PlanBrush(b, brushes, cache, keys, touches, slotOf, work, neighbours, outlineBrushes, record, out _);
            }
        }

        // One brush of the plan, with the brushes touching it (in brush order): given what the cache kept for it (true, and
        // given), or added to work with them (by their slots in outlineBrushes, outlineSlotOf: -1 for none yet)
        static bool PlanBrush(int b, NativeList<BrushData> brushes, NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> cache, NativeArray<ulong> keys,
                              NativeArray<int> touches, NativeArray<int> outlineSlotOf, NativeList<MeshCleanupWork> work, NativeList<int> neighbours,
                              NativeList<int> outlineBrushes, bool record, out BlobAssetReference<ChiselBrushRenderBuffer> given)
        {
            given = default;
            var data = brushes[b];
            // the same whatever order they were found in
            var key = keys[b];
            for (int n = 0; n < touches.Length; n++)
                key += math.hash(new uint2((uint)keys[touches[n]], (uint)(keys[touches[n]] >> 32))) * 0x9E3779B97F4A7C15ul;
            if (record)
                key ^= kRecordedKey;
            var nodeID = data.brushIndexOrder.compactNodeID;
            if (cache.IsCreated && cache.TryGetValue(nodeID, out var entry) && entry.key == key)
            {
                entry.used = true;
                cache[nodeID] = entry;
                given = entry.result;
                if (entry.result.IsCreated)
                {
                    data.brushRenderBuffer = entry.result;
                    brushes[b] = data;
                }
                return true;
            }
            work.Add(new MeshCleanupWork { brush = b, key = key, sourceKey = keys[b], neighbourStart = neighbours.Length, neighbourCount = touches.Length, record = record });
            foreach (var neighbour in touches)
            {
                if (outlineSlotOf[neighbour] < 0)
                {
                    outlineSlotOf[neighbour] = outlineBrushes.Length;
                    outlineBrushes.Add(neighbour);
                }
                neighbours.Add(outlineSlotOf[neighbour]);
            }
            return false;
        }

        static bool HasOutput(MinMaxAABB box) => math.all(box.Min <= box.Max);

        // The plan's first step with a memory (MeshCleanupPlanMemory): each brush's slot in it, the brushes whose buffers
        // changed since it measured them (measure, flagged in measured), and the keys and bounds of the others as it kept
        // them. Every brush is measured again when there is no memory yet, or when so many changed that comparing each with
        // all the others costs more than sweeping them all; then lastFull is set.
        public static void PrepareFromMemory(NativeList<BrushData> brushes, ref MeshCleanupPlanMemory memory, NativeList<ulong> keys, NativeList<MinMaxAABB> boxes,
                                             NativeList<int> slotOfBrush, NativeList<bool> measured, NativeList<int> measure)
        {
            var count = brushes.Length;
            keys.Resize(count, NativeArrayOptions.UninitializedMemory);
            boxes.Resize(count, NativeArrayOptions.UninitializedMemory);
            slotOfBrush.Resize(count, NativeArrayOptions.UninitializedMemory);
            measured.Resize(count, NativeArrayOptions.ClearMemory);
            measure.Clear();
            var stamp = ++memory.stamp.Value;
            var full  = !memory.valid.Value;
            memory.forget.Clear();
            if (full)
                memory.Clear();
            // made valid again by PlanFromMemory: a plan that stops in between leaves a memory the next one starts over from
            memory.valid.Value = false;

            // the brushes the cache forgets that this loop finds (replaced in their slot, left without a buffer): few
            using var lost = new NativeList<CompactNodeID>(4, Allocator.Temp);
            for (int b = 0; b < count; b++)
            {
                var data   = brushes[b];
                var id     = data.brushIndexOrder.compactNodeID;
                var serial = data.brushRenderBuffer.IsCreated ? data.brushRenderBuffer.Value.serial : 0ul;
                var s      = BrushSlots.Of(id);
                if (s >= memory.slots.Length)
                    memory.slots.Resize(s + 1, NativeArrayOptions.ClearMemory);
                // a slot another brush had: that one is gone, and this one is measured, which takes the pairs of the slot out
                var slot   = memory.slots[s];
                var isNew  = !slot.alive || slot.id != id;
                if (isNew)
                {
                    if (slot.alive)
                        lost.Add(slot.id);
                    slot = new MeshCleanupPlanMemory.Slot { id = id, alive = true };
                }
                if (!data.brushRenderBuffer.IsCreated && slot.hasBuffer)
                    lost.Add(id);
                // a buffer built without a serial is not known to be the same; no buffer stays no buffer
                var unknown = data.brushRenderBuffer.IsCreated && serial == 0;
                var changed = isNew || unknown || serial != slot.serial;
                slot.serial = serial;
                slot.brush  = b;
                slot.stamp  = stamp;
                slot.hasBuffer = data.brushRenderBuffer.IsCreated;
                memory.slots[s] = slot;
                slotOfBrush[b]  = s;
                if (changed)
                {
                    measured[b] = true;
                    measure.Add(b);
                } else
                {
                    keys[b]  = slot.key;
                    boxes[b] = slot.box;
                }
            }
            memory.forget.AddRange(lost.AsArray());

            // the brushes measured again, and those touching them or a brush no longer there, are planned again
            memory.affected.Clear();
            memory.affected.Resize(memory.slots.Length, NativeArrayOptions.ClearMemory);
            for (int m = 0; m < measure.Length; m++)
                memory.affected[slotOfBrush[measure[m]]] = true;

            // the brushes no longer there
            if (!full)
            {
                for (int s = 0; s < memory.slots.Length; s++)
                {
                    var slot = memory.slots[s];
                    if (!slot.alive || slot.stamp == stamp)
                        continue;
                    AffectTouching(ref memory, s);
                    RemoveTouching(ref memory, s);
                    memory.forget.Add(slot.id);
                    slot.alive = false;
                    memory.slots[s] = slot;
                }
            }

            if (!full && measure.Length * 8 > count + 64)
                full = true;
            if (full)
            {
                memory.touching.Clear();
                measure.Clear();
                for (int b = 0; b < count; b++)
                {
                    measured[b] = true;
                    measure.Add(b);
                }
            } else
            {
                for (int m = 0; m < measure.Length; m++)
                {
                    AffectTouching(ref memory, slotOfBrush[measure[m]]);
                    RemoveTouching(ref memory, slotOfBrush[measure[m]]);
                }
            }
            memory.lastFull.Value     = full;
            memory.lastMeasured.Value = measure.Length;
        }

        // The brushes a slot's brush touched are planned again
        static void AffectTouching(ref MeshCleanupPlanMemory memory, int slot)
        {
            if (!memory.touching.TryGetFirstValue(slot, out var other, out var iterator))
                return;
            do memory.affected[other] = true;
            while (memory.touching.TryGetNextValue(out other, ref iterator));
        }

        // Takes a slot's pairs out of the memory, both ways
        static void RemoveTouching(ref MeshCleanupPlanMemory memory, int slot)
        {
            using var others = new NativeList<int>(16, Allocator.Temp);
            if (memory.touching.TryGetFirstValue(slot, out var other, out var iterator))
            {
                do others.Add(other); while (memory.touching.TryGetNextValue(out other, ref iterator));
            }
            memory.touching.Remove(slot);
            for (int o = 0; o < others.Length; o++)
            {
                if (!memory.touching.TryGetFirstValue(others[o], out var back, out var at))
                    continue;
                do
                {
                    if (back == slot)
                    {
                        memory.touching.Remove(at);
                        break;
                    }
                } while (memory.touching.TryGetNextValue(out back, ref at));
            }
        }

        // The brushes whose output touches that of brush probe[i], which was measured again, written at i; a pair of
        // brushes both measured again is written once, at the lower of the two. Each i is independent of the others.
        public static void TouchingOf(NativeArray<BrushData> brushes, NativeArray<MinMaxAABB> boxes, NativeArray<bool> measured, NativeArray<int> probe, int i,
                                      ref NativeStream.Writer touching)
        {
            touching.BeginForEachIndex(i);
            var a   = probe[i];
            var box = boxes[a];
            if (HasOutput(box))
            {
                for (int b = 0; b < boxes.Length; b++)
                {
                    if (b == a || (measured[b] && b < a) || !Overlap(box, boxes[b]) || !HasOutput(boxes[b]))
                        continue;
                    if (SurfacesTouch(brushes[a].brushRenderBuffer, brushes[b].brushRenderBuffer))
                        touching.Write(b);
                }
            }
            touching.EndForEachIndex();
        }

        // The plan with a memory: the measured brushes' keys and bounds kept, the pairs found taken in (swept, over order,
        // when every brush was measured again; probed, over probe, otherwise), and the brushes whose result an edit can
        // have changed (memory.affected, and those still pending) planned from the pairs it holds, as Plan would plan them;
        // the others are given the result they kept
        public static void PlanFromMemory(NativeList<BrushData> brushes, NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> cache, ref MeshCleanupPlanMemory memory,
                                          NativeArray<ulong> keys, NativeArray<MinMaxAABB> boxes, NativeArray<int> slotOfBrush, NativeArray<int> measure,
                                          NativeArray<int> order, NativeStream.Reader swept, NativeArray<int> probe, NativeStream.Reader probed,
                                          NativeList<MeshCleanupWork> work, NativeList<int> neighbours, NativeList<int> outlineBrushes, bool record)
        {
            for (int m = 0; m < measure.Length; m++)
            {
                var b    = measure[m];
                var slot = memory.slots[slotOfBrush[b]];
                slot.key = keys[b];
                slot.box = boxes[b];
                memory.slots[slotOfBrush[b]] = slot;
            }

            using var pairs = new NativeList<int2>(math.max(16, probe.Length * 4), Allocator.Temp);
            PairsFrom(order, swept, pairs);
            PairsFrom(probe, probed, pairs);
            for (int p = 0; p < pairs.Length; p++)
            {
                var a = slotOfBrush[pairs[p].x];
                var b = slotOfBrush[pairs[p].y];
                memory.touching.Add(a, b);
                memory.touching.Add(b, a);
                memory.affected[a] = true;
                memory.affected[b] = true;
            }

            // a brush that wasn't affected keeps what it was given; every brush is planned again when all were measured,
            // there is no cache to keep results in, or the keys are made otherwise
            var all   = memory.lastFull.Value || !cache.IsCreated || memory.lastRecord.Value != record;
            var count = brushes.Length;
            work.Clear();
            neighbours.Clear();
            outlineBrushes.Clear();
            NativeArray<int> outlineSlotOf;
            using var _outlineSlotOf = outlineSlotOf = new NativeArray<int>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int b = 0; b < count; b++)
                outlineSlotOf[b] = -1;
            using var touches = new NativeList<int>(16, Allocator.Temp);
            for (int b = 0; b < count; b++)
            {
                var s = slotOfBrush[b];
                ref var slot = ref memory.slots.ElementAt(s);
                if (!all && !memory.affected[s] && !slot.pending)
                {
                    if (slot.result.IsCreated)
                    {
                        var data = brushes[b];
                        data.brushRenderBuffer = slot.result;
                        brushes[b] = data;
                    }
                    continue;
                }
                slot.result  = default;
                slot.pending = false;
                if (!brushes[b].brushRenderBuffer.IsCreated)
                    continue;
                touches.Clear();
                if (memory.touching.TryGetFirstValue(s, out var other, out var iterator))
                {
                    do touches.Add(memory.slots[other].brush);
                    while (memory.touching.TryGetNextValue(out other, ref iterator));
                }
                touches.Sort();
                if (PlanBrush(b, brushes, cache, keys, touches.AsArray(), outlineSlotOf, work, neighbours, outlineBrushes, record, out var given))
                    slot.result = given;
                else
                    // given what is made of it by Finish
                    slot.pending = true;
            }
            memory.lastRecord.Value = record;
            memory.valid.Value = true;
        }

        // The outline edges of a brush's drawn surfaces, and of what of them collides
        internal struct BrushOutlines : IDisposable
        {
            public UnsafeList<Outline> drawn, colliders;

            public void Dispose()
            {
                if (drawn.IsCreated) drawn.Dispose();
                if (colliders.IsCreated) colliders.Dispose();
                drawn = default;
                colliders = default;
            }
        }

        static readonly MinMaxAABB kEverywhere = new() { Min = new float3(float.NegativeInfinity), Max = new float3(float.PositiveInfinity) };

        // The outlines of one brush that brushes cleaned up next to it look at (Plan's outlineBrushes); each is
        // independent of the others
        public static unsafe BrushOutlines Outlines(BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            using var drawn     = new NativeList<Outline>(256, Allocator.Temp);
            using var colliders = new NativeList<Outline>(256, Allocator.Temp);
            OutlinesOf(buffer, false, kEverywhere, drawn);
            OutlinesOf(buffer, false, kEverywhere, colliders, true);
            var outlines = new BrushOutlines
            {
                drawn     = new UnsafeList<Outline>(math.max(1, drawn.Length), Allocator.Persistent),
                colliders = new UnsafeList<Outline>(math.max(1, colliders.Length), Allocator.Persistent)
            };
            outlines.drawn.AddRange(drawn.GetUnsafeReadOnlyPtr(), drawn.Length);
            outlines.colliders.AddRange(colliders.GetUnsafeReadOnlyPtr(), colliders.Length);
            return outlines;
        }

        // Plan's outlineBrushes' outlines, one after the other (the jobs make them in parallel)
        public static void Outlines(NativeList<BrushData> brushes, NativeList<int> outlineBrushes, NativeList<BrushOutlines> outlines)
        {
            for (int i = 0; i < outlines.Length; i++)
                outlines[i].Dispose();
            outlines.Clear();
            foreach (var brush in outlineBrushes)
                outlines.Add(Outlines(brushes[brush].brushRenderBuffer));
        }

        static void AddWithin(in UnsafeList<Outline> from, MinMaxAABB box, NativeList<Outline> to)
        {
            for (int i = 0; i < from.Length; i++)
            {
                var outline = from[i];
                if (Overlap(new MinMaxAABB { Min = math.min(outline.from, outline.to), Max = math.max(outline.from, outline.to) }, box))
                    to.Add(outline);
            }
        }

        // What a brush's cleanup reads: its own buffer (KeyOf), the outlines of the brushes touching it within its bounds,
        // drawn and of their colliders, and whether its changes are recorded
        public static unsafe ulong InputKey(ulong sourceKey, NativeList<Outline> drawn, NativeList<Outline> colliders, bool record)
        {
            var seed = sourceKey ^ (record ? kRecordedKey : 0ul) ^ ((ulong)(uint)drawn.Length << 32 | (uint)colliders.Length);
            var hash = xxHash3.Hash64(drawn.GetUnsafeReadOnlyPtr(), drawn.Length * UnsafeUtility.SizeOf<Outline>(), seed);
            hash = xxHash3.Hash64(colliders.GetUnsafeReadOnlyPtr(), colliders.Length * UnsafeUtility.SizeOf<Outline>(), ((ulong)hash.y << 32) | hash.x);
            return ((ulong)hash.y << 32) | hash.x;
        }

        // Everything CleanSurface reads of a surface: its triangles, its vertices' positions, selections and attributes, and
        // whether it was cut; never 0
        public static unsafe ulong CleanInputKey(NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render,
                                                 bool cut)
        {
            var seed = (cut ? 1ul : 2ul) ^ ((ulong)(uint)indices.Length << 32 | (uint)render.Length);
            var hash = xxHash3.Hash64(indices.GetUnsafeReadOnlyPtr(), indices.Length * sizeof(int), seed);
            hash = xxHash3.Hash64(collider.GetUnsafeReadOnlyPtr(), collider.Length * UnsafeUtility.SizeOf<float3>(), ((ulong)hash.y << 32) | hash.x);
            hash = xxHash3.Hash64(select.GetUnsafeReadOnlyPtr(), select.Length * UnsafeUtility.SizeOf<SelectVertex>(), ((ulong)hash.y << 32) | hash.x);
            hash = xxHash3.Hash64(render.GetUnsafeReadOnlyPtr(), render.Length * UnsafeUtility.SizeOf<RenderVertex>(), ((ulong)hash.y << 32) | hash.x);
            var key = ((ulong)hash.y << 32) | hash.x;
            return key == 0 ? 1 : key;
        }

        // One planned brush, with its neighbours' outlines (Outlines, by slot); each is independent of the others. Given
        // what the cache kept for it when that was made from the same input (InputKey).
        public static unsafe MeshCleanupWork CleanPlanned(MeshCleanupWork work, NativeArray<BrushData> brushes, NativeArray<int> neighbours,
                                                          NativeArray<BrushOutlines> brushOutlines,
                                                          NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> cache = default)
        {
            var source = brushes[work.brush].brushRenderBuffer;
            using var outlines = new NativeList<Outline>(256, Allocator.Temp);
            var box = BoundsOf(source);
            using var colliderOutlines = new NativeList<Outline>(256, Allocator.Temp);
            for (int n = 0; n < work.neighbourCount; n++)
            {
                var neighbour = brushOutlines[neighbours[work.neighbourStart + n]];
                AddWithin(neighbour.drawn, box, outlines);
                AddWithin(neighbour.colliders, box, colliderOutlines);
            }
            work.inputKey = InputKey(work.sourceKey, outlines, colliderOutlines, work.record);
            MeshCleanupEntry entry = default;
            if (cache.IsCreated && cache.TryGetValue(brushes[work.brush].brushIndexOrder.compactNodeID, out entry) && entry.inputKey == work.inputKey)
            {
                work.result = entry.result;
                work.kept   = true;
                return work;
            }
            using var moves = new NativeList<float3x2>(Allocator.Temp);
            var changes = work.record ? new NativeList<MeshCleanupChange>(Allocator.Temp) : default;
            // kept with the cache's entry: its surfaces the cleanup found nothing in are not gone through again next time
            var unchanged = cache.IsCreated ? new NativeList<ulong>(Allocator.Temp) : default;
            work.result = Clean(source, outlines, moves, colliderOutlines, changes, entry.unchanged, unchanged);
            if (unchanged.IsCreated)
            {
                work.unchanged = new UnsafeList<ulong>(math.max(1, unchanged.Length), Allocator.Persistent);
                work.unchanged.AddRange(unchanged.GetUnsafeReadOnlyPtr(), unchanged.Length);
                unchanged.Dispose();
            }
            if (moves.Length > 0)
            {
                work.snapMoves = new UnsafeList<float3x2>(moves.Length, Allocator.Persistent);
                work.snapMoves.AddRange(moves.GetUnsafeReadOnlyPtr(), moves.Length);
            }
            if (changes.IsCreated)
            {
                if (changes.Length > 0)
                {
                    work.changes = new UnsafeList<MeshCleanupChange>(changes.Length, Allocator.Persistent);
                    work.changes.AddRange(changes.GetUnsafeReadOnlyPtr(), changes.Length);
                }
                changes.Dispose();
            }
            return work;
        }

        // An edge of a surface's outline (no triangle of the surface runs the other way), and the surface (-1 for another
        // brush's)
        internal struct Outline
        {
            public float3 from, to;
            public int surface;
        }

        static int3 CellOf(float3 p) => (int3)math.floor(p / kJunctionDistance);

        static bool Less(float3 a, float3 b) => a.x != b.x ? a.x < b.x : (a.y != b.y ? a.y < b.y : a.z < b.z);

        // The least corner (by x, y and z) within kJunctionDistance of a point, or the point
        static float3 Snap(float3 p, NativeParallelMultiHashMap<int3, float3> cornersAt)
        {
            var best = p;
            var cell = CellOf(p);
            for (int z = -1; z <= 1; z++)
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (!cornersAt.TryGetFirstValue(cell + new int3(x, y, z), out var corner, out var iterator))
                    continue;
                do
                {
                    if (math.distancesq(corner, p) <= kJunctionDistance * kJunctionDistance && Less(corner, best))
                        best = corner;
                } while (cornersAt.TryGetNextValue(out corner, ref iterator));
            }
            return best;
        }

        // Which vertices end an open outline edge of the surface: one no other drawn surface has, where a crack shows
        static void OpenEdgeCorners(NativeList<int> indices, NativeList<float3> positions, NativeParallelHashMap<int3x2, int> shared, NativeList<bool> onOpenEdge)
        {
            onOpenEdge.Clear();
            onOpenEdge.Resize(positions.Length, NativeArrayOptions.ClearMemory);
            using var edges = new NativeParallelHashMap<MixedKey<float3x2>, int>(indices.Length, Allocator.Temp);
            CountEdges(indices, positions, edges);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                for (int c = 0; c < 3; c++)
                {
                    var from = indices[i + c]; var to = indices[i + (c + 1) % 3];
                    if (!TakeOutline(edges, positions[from], positions[to]))
                        continue;
                    if (shared.TryGetValue(EdgeKey(positions[from], positions[to]), out var count) && count > 1)
                        continue;
                    onOpenEdge[from] = true;
                    onOpenEdge[to] = true;
                }
            }
        }

        // A surface's edges by the positions of their ends, counted the way round each triangle runs them (TakeOutline),
        // whether or not the triangles on either side share their vertices (the hotspot cut gives each piece its own)
        static void CountEdges(NativeList<int> indices, NativeList<float3> positions, NativeParallelHashMap<MixedKey<float3x2>, int> edges)
        {
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                CountEdge(edges, positions[indices[i]],     positions[indices[i + 1]]);
                CountEdge(edges, positions[indices[i + 1]], positions[indices[i + 2]]);
                CountEdge(edges, positions[indices[i + 2]], positions[indices[i]]);
            }
        }

        static void CountEdge(NativeParallelHashMap<MixedKey<float3x2>, int> edges, float3 from, float3 to)
        {
            var key = new float3x2(from, to);
            edges[key] = edges.TryGetValue(key, out var count) ? count + 1 : 1;
        }

        // Whether this time a triangle runs an edge from -> to is on the outline, asked once for each time (CountEdges): an
        // edge is on the outline as many times as it is run one way more often than the other, so two triangles at the
        // same three corners wound the other way round, which cover nothing, close nothing either
        static bool TakeOutline(NativeParallelHashMap<MixedKey<float3x2>, int> edges, float3 from, float3 to)
        {
            var key = new float3x2(from, to);
            edges.TryGetValue(key, out var along);
            edges.TryGetValue(new float3x2(to, from), out var against);
            if (along <= against)
                return false;
            edges[key] = along - 1;
            return true;
        }

        // Where an edge's ends are, either way round, to the millimetre: the edges of two surfaces that meet match
        internal static int3x2 EdgeKey(float3 a, float3 b)
        {
            var ka = (int3)math.round(a * 1000); var kb = (int3)math.round(b * 1000);
            var less = ka.x != kb.x ? ka.x < kb.x : (ka.y != kb.y ? ka.y < kb.y : ka.z < kb.z);
            return less ? new int3x2(ka, kb) : new int3x2(kb, ka);
        }

        // Where a crack would show: a surface that is drawn
        static bool Drawn(ref ChiselSurfaceRenderBuffer surface) => (surface.destinationFlags & SurfaceDestinationFlags.Renderable) != 0;

        // A transparent decal's piece, lifted off the surface below it (by about kJunctionDistance): it has no cracks to
        // close, and its corners must not be snapped onto that surface's, or the surface hides it
        static bool Lifted(ref ChiselSurfaceRenderBuffer surface) => surface.decalStack > 0;

        // The outline edges of a brush's drawn surfaces within a box
        // collider: the triangles of the surface's collider, where the cuts kept it apart from what is drawn
        static void OutlinesOf(BlobAssetReference<ChiselBrushRenderBuffer> buffer, bool own, MinMaxAABB box, NativeList<Outline> outlines, bool collider = false)
        {
            if (!buffer.IsCreated)
                return;
            ref var surfaces = ref buffer.Value.surfaces;
            // by the positions of their ends (CountEdges)
            using var edges = new NativeParallelHashMap<MixedKey<float3x2>, int>(64, Allocator.Temp);
            for (int s = 0; s < surfaces.Length; s++)
            {
                ref var surface = ref surfaces[s];
                if (surface.indexCount == 0 || !Drawn(ref surface) || Lifted(ref surface) || !Overlap(surface.aabb, box))
                    continue;
                var kept = collider && surface.physicsIndices.Length > 0;
                ref var indices = ref (kept ? ref surface.physicsIndices : ref surface.indices);
                ref var vertices = ref (kept ? ref surface.physicsVertices : ref surface.colliderVertices);
                edges.Clear();
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    CountEdge(edges, vertices[indices[i]],     vertices[indices[i + 1]]);
                    CountEdge(edges, vertices[indices[i + 1]], vertices[indices[i + 2]]);
                    CountEdge(edges, vertices[indices[i + 2]], vertices[indices[i]]);
                }
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        var from = indices[i + c]; var to = indices[i + (c + 1) % 3];
                        var a = vertices[from]; var b = vertices[to];
                        if (!TakeOutline(edges, a, b))
                            continue;
                        if (!Overlap(new MinMaxAABB { Min = math.min(a, b), Max = math.max(a, b) }, box))
                            continue;
                        outlines.Add(new Outline { from = a, to = b, surface = own ? s : -1 });
                    }
                }
            }
        }

        // The results handed to the brushes and the cache, which forgets the brushes it wasn't asked for. With the plan's
        // memory (PlanFromMemory, which asks only for the brushes it planned again) each result is kept with its brush's
        // slot too, and the cache forgets the brushes the plan found gone, replaced in their slot or without a buffer
        // (memory.forget); after a plan that measured every brush again it goes through all it holds for those.
        public static void Finish(NativeList<BrushData> brushes, NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> patched,
                                  NativeList<MeshCleanupWork> work, NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> cache,
                                  MeshCleanupPlanMemory memory = default)
        {
            var cached = cache.IsCreated;
            for (int i = 0; i < work.Length; i++)
            {
                var item = work[i];
                var data = brushes[item.brush];
                if (cached)
                {
                    var nodeID = data.brushIndexOrder.compactNodeID;
                    if (item.kept)
                    {
                        // the entry made from the same input stays, under the plan's key of now
                        var entry = cache[nodeID];
                        entry.key  = item.key;
                        entry.used = true;
                        cache[nodeID] = entry;
                    } else
                    {
                        if (cache.TryGetValue(nodeID, out var old))
                            old.Dispose();
                        cache[nodeID] = new MeshCleanupEntry { key = item.key, result = item.result, snapMoves = item.snapMoves, changes = item.changes, used = true,
                                                               inputKey = item.inputKey, unchanged = item.unchanged };
                    }
                    var s = BrushSlots.Of(nodeID);
                    if (memory.IsCreated && s < memory.slots.Length && memory.slots[s].id == nodeID)
                    {
                        ref var slot = ref memory.slots.ElementAt(s);
                        slot.result  = item.result;
                        slot.pending = false;
                    }
                } else
                {
                    if (item.result.IsCreated)
                        patched.Add(item.result);
                    if (item.snapMoves.IsCreated)
                        item.snapMoves.Dispose();
                    if (item.changes.IsCreated)
                        item.changes.Dispose();
                    if (item.unchanged.IsCreated)
                        item.unchanged.Dispose();
                }
                if (!item.result.IsCreated)
                    continue;
                data.brushRenderBuffer = item.result;
                brushes[item.brush] = data;
            }
            if (!cached)
                return;
            // the plan listed what is gone since the last update, unless it measured every brush again
            if (memory.IsCreated && !memory.lastFull.Value)
            {
                foreach (var id in memory.forget)
                {
                    if (cache.TryGetValue(id, out var dead))
                    {
                        dead.Dispose();
                        cache.Remove(id);
                    }
                }
                memory.forget.Clear();
                return;
            }
            using var gone = new NativeList<CompactNodeID>(Allocator.Temp);
            var stamp = memory.IsCreated ? memory.stamp.Value : 0;
            foreach (var pair in cache)
            {
                bool keep;
                if (memory.IsCreated)
                {
                    var s = BrushSlots.Of(pair.Key);
                    keep = s < memory.slots.Length && memory.slots[s].alive && memory.slots[s].id == pair.Key && memory.slots[s].stamp == stamp &&
                           memory.slots[s].hasBuffer;
                } else
                    keep = pair.Value.used;
                if (!keep)
                    gone.Add(pair.Key);
            }
            foreach (var id in gone)
            {
                if (cache.TryGetValue(id, out var dead))
                    dead.Dispose();
                cache.Remove(id);
            }
            if (memory.IsCreated)
                return;
            using var left = cache.GetKeyArray(Allocator.Temp);
            foreach (var id in left)
            {
                var entry = cache[id];
                entry.used = false;
                cache[id] = entry;
            }
        }

        // The brush's buffer with its surfaces finished; Null when none of them changed. others: the outline edges of the
        // brushes touching it (OutlinesOf). An outline edge no other drawn surface has is open: a corner of another
        // surface's outline on it is where they meet with a crack. One two surfaces share is left, or one of them would be
        // split without the other. unchanged: per surface, the input it found nothing to take out of (CleanInputKey; 0 when
        // it took something out, or didn't look); a surface whose input unchangedBefore holds for it is not gone through
        // again.
        public static BlobAssetReference<ChiselBrushRenderBuffer> Clean(BlobAssetReference<ChiselBrushRenderBuffer> source, NativeList<Outline> others = default,
                                                                        NativeList<float3x2> snapMoves = default, NativeList<Outline> othersColliders = default,
                                                                        NativeList<MeshCleanupChange> changes = default,
                                                                        UnsafeList<ulong> unchangedBefore = default, NativeList<ulong> unchanged = default)
        {
            if (unchanged.IsCreated)
                unchanged.Clear();
            if (!source.IsCreated)
                return default;
            ref var original = ref source.Value;
            if (unchanged.IsCreated)
                unchanged.Resize(original.surfaces.Length, NativeArrayOptions.ClearMemory);
            var anyChanged = false;
            using var indices  = new NativeList<int>(Allocator.Temp);
            NativeList<float3> collider; NativeList<SelectVertex> select; NativeList<RenderVertex> render;
            using var _collider = collider = new NativeList<float3>(Allocator.Temp);
            using var _select   = select   = new NativeList<SelectVertex>(Allocator.Temp);
            using var _render   = render   = new NativeList<RenderVertex>(Allocator.Temp);
            using var physicsIndices  = new NativeList<int>(Allocator.Temp);
            NativeList<float3> physicsVertices;
            using var _physicsVertices = physicsVertices = new NativeList<float3>(Allocator.Temp);
            using var outlines  = new NativeList<Outline>(256, Allocator.Temp);
            using var onSurface = new NativeList<float3>(64, Allocator.Temp);
            if (others.IsCreated)
                outlines.AddRange(others.AsArray());
            OutlinesOf(source, true, BoundsOf(source), outlines);
            NativeParallelHashMap<int3x2, int> shared;
            using var _shared = shared = new NativeParallelHashMap<int3x2, int>(outlines.Length + 16, Allocator.Temp);
            for (int o = 0; o < outlines.Length; o++)
            {
                var key = EdgeKey(outlines[o].from, outlines[o].to);
                shared[key] = shared.TryGetValue(key, out var count) ? count + 1 : 1;
            }
            // the same of the colliders, which aren't cut where only what is drawn is (the hotspot cut)
            using var colliderOutlines = new NativeList<Outline>(256, Allocator.Temp);
            if (othersColliders.IsCreated)
            {
                colliderOutlines.AddRange(othersColliders.AsArray());
                OutlinesOf(source, true, BoundsOf(source), colliderOutlines, true);
            } else
                colliderOutlines.AddRange(outlines.AsArray());
            NativeParallelHashMap<int3x2, int> colliderShared;
            using var _colliderShared = colliderShared = new NativeParallelHashMap<int3x2, int>(colliderOutlines.Length + 16, Allocator.Temp);
            for (int o = 0; o < colliderOutlines.Length; o++)
            {
                var key = EdgeKey(colliderOutlines[o].from, colliderOutlines[o].to);
                colliderShared[key] = colliderShared.TryGetValue(key, out var count) ? count + 1 : 1;
            }
            using var onCollider = new NativeList<float3>(64, Allocator.Temp);
            NativeList<SelectVertex> colliderSelect;
            using var _colliderSelect = colliderSelect = new NativeList<SelectVertex>(Allocator.Temp);
            NativeList<RenderVertex> colliderRender;
            using var _colliderRender = colliderRender = new NativeList<RenderVertex>(Allocator.Temp);
            // the outlines' corners, to find the corners of other surfaces a hair away from one
            NativeParallelMultiHashMap<int3, float3> cornersAt;
            using var _cornersAt = cornersAt = new NativeParallelMultiHashMap<int3, float3>(outlines.Length * 2 + 16, Allocator.Temp);
            for (int o = 0; o < outlines.Length; o++)
            {
                cornersAt.Add(CellOf(outlines[o].from), outlines[o].from);
                cornersAt.Add(CellOf(outlines[o].to),   outlines[o].to);
            }
            using var outlineCorner = new NativeList<bool>(Allocator.Temp);
            // the corners of every open outline edge, this brush's or another's: a corner another brush moves moves here too
            NativeParallelHashSet<MixedKey<float3>> openCorners;
            using var _openCorners = openCorners = new NativeParallelHashSet<MixedKey<float3>>(64, Allocator.Temp);
            for (int o = 0; o < outlines.Length; o++)
            {
                if (shared[EdgeKey(outlines[o].from, outlines[o].to)] != 1)
                    continue;
                openCorners.Add(outlines[o].from);
                openCorners.Add(outlines[o].to);
            }
            // where each corner of the brush's drawn outlines moves: one position moves alike in every surface of the
            // brush, outline or not, so no surface keeps a corner another one moved
            NativeParallelHashMap<MixedKey<float3>, float3> snapOf;
            using var _snapOf = snapOf = new NativeParallelHashMap<MixedKey<float3>, float3>(64, Allocator.Temp);
            for (int s = 0; s < original.surfaces.Length; s++)
            {
                ref var from = ref original.surfaces[s];
                if (from.paintSurface >= 0 || from.indices.Length < 3 || !Drawn(ref from) || Lifted(ref from))
                    continue;
                Load(ref from, indices, collider, select, render);
                OpenEdgeCorners(indices, collider, shared, outlineCorner);
                for (int v = 0; v < render.Length; v++)
                {
                    if (snapOf.ContainsKey(collider[v]))
                        continue;
                    var snapped = Snap(collider[v], cornersAt);
                    if (math.all(snapped == collider[v]))
                        continue;
                    // a corner the hotspot cut made inside the surface moves too where it is all but on an outline corner:
                    // another brush may have it on its outline, and move it there (further, its triangles could turn over;
                    // the CSG's own needles are the weld's)
                    var sliver = from.physicsIndices.Length > 0 && math.distancesq(snapped, collider[v]) <= kSliverDistance * kSliverDistance;
                    if (outlineCorner[v] || openCorners.Contains(collider[v]) || sliver)
                        snapOf.TryAdd(collider[v], snapped);
                }
            }
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var root  = ref builder.ConstructRoot<ChiselBrushRenderBuffer>();
                root.serial   = RenderBufferSerial.Next();
                root.entityID = original.entityID;
                root.noSmoothingGroups = original.noSmoothingGroups;
                var surfaces  = builder.Allocate(ref root.surfaces, original.surfaces.Length);
                for (int s = 0; s < original.surfaces.Length; s++)
                {
                    ref var from = ref original.surfaces[s];
                    ref var to   = ref surfaces[s];
                    to.surfaceIndex          = from.surfaceIndex;
                    to.baseSurfaceIndex      = from.baseSurfaceIndex;
                    to.decalEntityID         = from.decalEntityID;
                    to.decalStack            = from.decalStack;
                    to.decalFades            = from.decalFades;
                    to.decalHidesBorder      = from.decalHidesBorder;
                    to.paintSurface          = from.paintSurface;
                    to.smoothingGroup        = from.smoothingGroup;
                    to.smoothingKey        = from.smoothingKey;
                    to.destinationFlags      = from.destinationFlags;
                    to.destinationParameters = from.destinationParameters;
                    to.outputFlags           = from.outputFlags;
                    var split = false; var cleaned = false; var colliderChanged = false;
                    if (from.paintSurface < 0 && from.indices.Length >= 3)
                    {
                        Load(ref from, indices, collider, select, render);
                        onSurface.Clear();
                        var box = from.aabb;
                        box.Min -= kJunctionDistance; box.Max += kJunctionDistance;
                        for (int o = 0; o < outlines.Length; o++)
                        {
                            var outline = outlines[o];
                            if (outline.surface == s)
                                continue;
                            if (math.all(outline.from >= box.Min) && math.all(outline.from <= box.Max)) onSurface.Add(Snap(outline.from, cornersAt));
                            if (math.all(outline.to   >= box.Min) && math.all(outline.to   <= box.Max)) onSurface.Add(Snap(outline.to, cornersAt));
                        }
                        onCollider.Clear();
                        for (int o = 0; o < colliderOutlines.Length; o++)
                        {
                            var outline = colliderOutlines[o];
                            if (outline.surface == s)
                                continue;
                            if (math.all(outline.from >= box.Min) && math.all(outline.from <= box.Max)) onCollider.Add(Snap(outline.from, cornersAt));
                            if (math.all(outline.to   >= box.Min) && math.all(outline.to   <= box.Max)) onCollider.Add(Snap(outline.to, cornersAt));
                        }
                        var snappedAny = false;
                        if (Drawn(ref from) && !Lifted(ref from))
                        {
                            // corners a hair apart are one: the least of them by x, y and z, which every surface picks alike
                            for (int v = 0; v < render.Length; v++)
                            {
                                if (!snapOf.TryGetValue(collider[v], out var snapped))
                                    continue;
                                if (snapMoves.IsCreated)
                                    snapMoves.Add(new float3x2(collider[v], snapped));
                                collider[v] = snapped;
                                var vertex = render[v]; vertex.position = snapped; render[v] = vertex;
                                var selected = select[v]; selected.position = snapped; select[v] = selected;
                                split = true;
                                snappedAny = true;
                            }
                            // a triangle two of whose corners snapped onto one is left without area
                            if (split)
                                DropCollapsed(indices, collider);
                            // the collider: the same corners, split only where another collider has a corner
                            if (from.physicsIndices.Length == 0)
                            {
                                Load(ref from, physicsIndices, physicsVertices, colliderSelect, colliderRender);
                                for (int v = 0; v < physicsVertices.Length; v++)
                                {
                                    physicsVertices[v] = collider[v];
                                    var vertex = colliderRender[v]; vertex.position = collider[v]; colliderRender[v] = vertex;
                                    var selected = colliderSelect[v]; selected.position = collider[v]; colliderSelect[v] = selected;
                                }
                                if (snappedAny)
                                    DropCollapsed(physicsIndices, physicsVertices);
                                colliderChanged = snappedAny | SplitOutline(physicsIndices, physicsVertices, colliderSelect, colliderRender, onCollider.AsArray(), colliderShared);
                            }
                            split |= SplitOutline(indices, collider, select, render, onSurface.AsArray(), shared);
                        }
                        var cut = split || from.physicsIndices.Length > 0;
                        var inputKey = unchanged.IsCreated || unchangedBefore.IsCreated ? CleanInputKey(indices, collider, select, render, cut) : 0ul;
                        var foundBefore = unchangedBefore.IsCreated && s < unchangedBefore.Length && unchangedBefore[s] == inputKey;
                        cleaned = !foundBefore && CleanSurface(indices, collider, select, render, cut);
                        if (unchanged.IsCreated && !cleaned)
                            unchanged[s] = inputKey;
                    }
                    if (!split && !cleaned)
                    {
                        to.CopyGeometry(builder, ref from);
                        to.CopyHotspot(builder, ref from);
                        continue;
                    }
                    anyChanged = true;
                    if (changes.IsCreated)
                        RecordChanges(ref from, indices, collider, s, changes);
                    to.Store(builder, indices, collider, select, render);
                    to.CopySections(builder, ref from);
                    // the collider and the lightmap keep the triangles as they were before the cleanup: the cut's own
                    // collider, or the outline as it was split
                    if (from.physicsIndices.Length > 0)
                    {
                        to.shapeHashValue = from.shapeHashValue;
                        to.lightmapChart  = from.lightmapChart;
                        builder.Construct(ref to.physicsIndices,  ref from.physicsIndices);
                        builder.Construct(ref to.physicsVertices, ref from.physicsVertices);
                    } else if (colliderChanged)
                    {
                        to.shapeHashValue = math.hash(new uint2(physicsVertices.Hash(), physicsIndices.Hash()));
                        builder.Construct(ref to.physicsIndices,  physicsIndices);
                        builder.Construct(ref to.physicsVertices, physicsVertices);
                    } else
                    {
                        to.shapeHashValue = from.shapeHashValue;
                        to.lightmapChart  = from.lightmapChart;
                        builder.Construct(ref to.physicsIndices,  ref from.indices);
                        builder.Construct(ref to.physicsVertices, ref from.colliderVertices);
                    }
                }
                if (!anyChanged)
                    return default;

                // The mesh queries' lists, with the cleaned surfaces' counts and hashes
                var queries = builder.Allocate(ref root.querySurfaces, original.querySurfaces.Length);
                using var list = new NativeList<ChiselQuerySurface>(Allocator.Temp);
                for (int q = 0; q < original.querySurfaces.Length; q++)
                {
                    ref var from = ref original.querySurfaces[q];
                    list.Clear();
                    for (int e = 0; e < from.surfaces.Length; e++)
                    {
                        var entry = from.surfaces[e];
                        ref var stored = ref surfaces[entry.surfaceIndex];
                        // a surface left with no triangle is left out, as when the brush's buffer was made: its vertices
                        // would be counted into the mesh but never written
                        if (stored.vertexCount == 0 || stored.indexCount == 0)
                            continue;
                        entry.vertexCount       = stored.vertexCount;
                        entry.indexCount        = stored.indexCount;
                        entry.geometryHashValue = stored.geometryHashValue;
                        entry.surfaceHashValue  = stored.surfaceHashValue;
                        list.Add(entry);
                    }
                    queries[q].brushNodeID = from.brushNodeID;
                    builder.Construct(ref queries[q].surfaces, list);
                }
                root.surfaceOffset = original.surfaceOffset;
                root.surfaceCount  = original.surfaceCount;
                return builder.CreateBlobAssetReference<ChiselBrushRenderBuffer>(Allocator.Persistent);
            }
            finally
            {
                builder.Dispose();
            }
        }

        // The triangles of a surface the cleanup took out (as they were) and put in (as they are now): those of the one and
        // not the other, by the positions of their corners, wound as they are
        static void RecordChanges(ref ChiselSurfaceRenderBuffer from, NativeList<int> indices, NativeList<float3> positions, int surface,
                                  NativeList<MeshCleanupChange> changes)
        {
            NativeParallelHashMap<MixedKey<float3x3>, int> count;
            using var _count = count = new NativeParallelHashMap<MixedKey<float3x3>, int>(from.indices.Length / 3 + indices.Length / 3 + 1, Allocator.Temp);
            for (int i = 0; i + 2 < from.indices.Length; i += 3)
            {
                var key = Rotated(from.colliderVertices[from.indices[i]], from.colliderVertices[from.indices[i + 1]], from.colliderVertices[from.indices[i + 2]]);
                count[key] = count.TryGetValue(key, out var n) ? n + 1 : 1;
            }
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                var key = Rotated(positions[indices[i]], positions[indices[i + 1]], positions[indices[i + 2]]);
                count[key] = count.TryGetValue(key, out var n) ? n - 1 : -1;
            }
            for (int i = 0; i + 2 < from.indices.Length; i += 3)
            {
                var key = Rotated(from.colliderVertices[from.indices[i]], from.colliderVertices[from.indices[i + 1]], from.colliderVertices[from.indices[i + 2]]);
                if (count[key] <= 0)
                    continue;
                count[key] -= 1;
                changes.Add(new MeshCleanupChange { a = key.c0, b = key.c1, c = key.c2, surface = surface });
            }
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                var key = Rotated(positions[indices[i]], positions[indices[i + 1]], positions[indices[i + 2]]);
                if (count[key] >= 0)
                    continue;
                count[key] += 1;
                changes.Add(new MeshCleanupChange { a = key.c0, b = key.c1, c = key.c2, surface = surface, added = 1 });
            }
        }

        // A triangle's corners turned to start at the least (by x, y and z), wound the same way
        static float3x3 Rotated(float3 a, float3 b, float3 c)
        {
            if (Less(b, a) && !Less(c, b)) return new float3x3(b, c, a);
            if (Less(c, a) && Less(c, b))  return new float3x3(c, a, b);
            return new float3x3(a, b, c);
        }

        // Takes out the triangles two of whose corners are at one position, and the pairs of triangles at the same three
        // positions wound the other way round, which cover nothing
        static void DropCollapsed(NativeList<int> indices, NativeList<float3> positions)
        {
            var count = indices.Length / 3;
            NativeArray<bool> drop;
            using var _drop = drop = new NativeArray<bool>(count, Allocator.Temp);
            using var byCorners = new NativeParallelMultiHashMap<MixedKey<float3x3>, int>(count + 1, Allocator.Temp);
            for (int t = 0; t < count; t++)
            {
                var a = positions[indices[t * 3]]; var b = positions[indices[t * 3 + 1]]; var c = positions[indices[t * 3 + 2]];
                if (math.all(a == b) || math.all(b == c) || math.all(c == a))
                {
                    drop[t] = true;
                    continue;
                }
                var twin = -1;
                for (int r = 0; r < 3 && twin < 0; r++)
                {
                    // the other way round, starting at each corner
                    var key = r == 0 ? new float3x3(a, c, b) : (r == 1 ? new float3x3(c, b, a) : new float3x3(b, a, c));
                    if (byCorners.TryGetFirstValue(key, out var other, out var iterator))
                    {
                        do { if (!drop[other]) twin = other; } while (twin < 0 && byCorners.TryGetNextValue(out other, ref iterator));
                    }
                }
                if (twin >= 0)
                {
                    drop[t] = true;
                    drop[twin] = true;
                    continue;
                }
                byCorners.Add(new float3x3(a, b, c), t);
            }
            var kept = 0;
            for (int t = 0; t < count; t++)
            {
                if (drop[t])
                    continue;
                indices[kept++] = indices[t * 3]; indices[kept++] = indices[t * 3 + 1]; indices[kept++] = indices[t * 3 + 2];
            }
            indices.Resize(kept, NativeArrayOptions.UninitializedMemory);
        }

        internal static void Load(ref ChiselSurfaceRenderBuffer from, NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render)
        {
            indices.Clear(); collider.Clear(); select.Clear(); render.Clear();
            for (int i = 0; i < from.indices.Length; i++)          indices.Add(from.indices[i]);
            for (int i = 0; i < from.colliderVertices.Length; i++) collider.Add(from.colliderVertices[i]);
            for (int i = 0; i < from.selectVertices.Length; i++)   select.Add(from.selectVertices[i]);
            for (int i = 0; i < from.renderVertices.Length; i++)   render.Add(from.renderVertices[i]);
        }

        // Puts the points into the surface's open outline edges they lie on (within kJunctionDistance, away from the edge's
        // ends; shared: how many surfaces have each outline edge, where one with more than one is closed already): the
        // triangle on such an edge is filled again with them as corners, at their positions, with what the edge's ends
        // carry interpolated; true when it put one in
        public static bool SplitOutline(NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render,
                                        NativeArray<float3> points, NativeParallelHashMap<int3x2, int> shared = default)
        {
            var vertexCount = render.Length;
            if (points.Length == 0 || indices.Length < 3 || indices.Length % 3 != 0 || collider.Length != vertexCount || select.Length != vertexCount)
                return false;
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] < 0 || indices[i] >= vertexCount)
                    return false;
            }
            // the outline (CountEdges, TakeOutline)
            using var edges = new NativeParallelHashMap<MixedKey<float3x2>, int>(indices.Length, Allocator.Temp);
            CountEdges(indices, collider, edges);
            var changed = false;
            using var output = new NativeList<int>(indices.Length, Allocator.Temp);
            using var ring   = new NativeList<int>(8, Allocator.Temp);
            using var flat   = new NativeList<float2>(8, Allocator.Temp);
            using var filled = new NativeList<int3>(8, Allocator.Temp);
            using var onEdge = new NativeList<float2>(8, Allocator.Temp);
            for (int i = 0; i < indices.Length; i += 3)
            {
                var triangle = new int3(indices[i], indices[i + 1], indices[i + 2]);
                var added = render.Length;
                ring.Clear();
                for (int c = 0; c < 3; c++)
                {
                    var from = triangle[c];
                    var to   = triangle[(c + 1) % 3];
                    ring.Add(from);
                    if (!TakeOutline(edges, collider[from], collider[to]))
                        continue;
                    if (shared.IsCreated && shared.TryGetValue(EdgeKey(collider[from], collider[to]), out var sharing) && sharing > 1)
                        continue;
                    var p0 = collider[from];
                    var direction = collider[to] - p0;
                    var length = math.length(direction);
                    if (!(length > kJunctionDistance * 2))
                        continue;
                    onEdge.Clear();
                    for (int p = 0; p < points.Length; p++)
                    {
                        var along = math.dot(points[p] - p0, direction) / length;
                        if (along <= kJunctionDistance || along >= length - kJunctionDistance)
                            continue;
                        var off = math.distance(points[p], p0 + direction * (along / length));
                        if (off > kJunctionDistance)
                            continue;
                        // into the edge it is nearest to only: one near a sliver's tip is near two of them
                        var nearer = false;
                        for (int k = 1; k < 3 && !nearer; k++)
                        {
                            var other = (c + k) % 3;
                            var d = DistanceToSegment(points[p], collider[triangle[other]], collider[triangle[(other + 1) % 3]]);
                            nearer = d < off || (d == off && other < c);
                        }
                        if (nearer)
                            continue;
                        onEdge.Add(new float2(along, p));
                    }
                    if (onEdge.Length == 0)
                        continue;
                    onEdge.Sort(new ByX());
                    var last = float3.zero; var any = false;
                    for (int e = 0; e < onEdge.Length; e++)
                    {
                        var point = points[(int)onEdge[e].y];
                        if (any && math.distancesq(point, last) < 1e-12f)
                            continue;
                        any = true;
                        last = point;
                        var t = onEdge[e].x / length;
                        var a = render[from]; var b = render[to];
                        ring.Add(render.Length);
                        render.Add(new RenderVertex
                        {
                            position = point,
                            normal   = math.normalizesafe(math.lerp(a.normal, b.normal, t), a.normal),
                            tangent  = new float4(math.normalizesafe(math.lerp(a.tangent.xyz, b.tangent.xyz, t), a.tangent.xyz), a.tangent.w),
                            uv0      = math.lerp(a.uv0, b.uv0, t),
                            uv1      = math.lerp(a.uv1, b.uv1, t)
                        });
                        collider.Add(point);
                        select.Add(new SelectVertex { position = point, entityID = select[from].entityID });
                    }
                }
                if (ring.Length == 3)
                {
                    output.Add(triangle.x); output.Add(triangle.y); output.Add(triangle.z);
                    continue;
                }
                // too thin to fill again in its plane: cut corner by corner by the positions themselves; a needle (three
                // corners on a line, OutputWeld.FindNeedles) draws nothing whichever way it is cut: a fan
                var pa = collider[triangle.x];
                if (!(SurfaceMesh.SmallestAngle(pa, collider[triangle.y], collider[triangle.z]) > kMinAngle))
                {
                    if (!CutThin(ring, collider, output))
                    {
                        for (int r = 1; r + 1 < ring.Length; r++)
                        {
                            output.Add(ring[0]); output.Add(ring[r]); output.Add(ring[r + 1]);
                        }
                    }
                    changed = true;
                    continue;
                }
                // the triangle with its new corners filled again, in its own plane: with slivers where it is one itself,
                // as a crack where it was left whole would be worse
                var normal = math.cross(collider[triangle.y] - pa, collider[triangle.z] - pa);
                var u = math.normalizesafe(collider[triangle.y] - pa);
                var v = math.cross(math.normalizesafe(normal), u);
                flat.Clear();
                for (int r = 0; r < ring.Length; r++)
                    flat.Add(new float2(math.dot(collider[ring[r]] - pa, u), math.dot(collider[ring[r]] - pa, v)));
                if (!(math.lengthsq(normal) > 0) || !SurfaceMesh.Fill(ring, flat, filled, collider, 0))
                {
                    // left as it was
                    render.Resize(added, NativeArrayOptions.UninitializedMemory);
                    collider.Resize(added, NativeArrayOptions.UninitializedMemory);
                    select.Resize(added, NativeArrayOptions.UninitializedMemory);
                    output.Add(triangle.x); output.Add(triangle.y); output.Add(triangle.z);
                    continue;
                }
                for (int f = 0; f < filled.Length; f++)
                {
                    output.Add(filled[f].x); output.Add(filled[f].y); output.Add(filled[f].z);
                }
                changed = true;
            }
            if (changed)
            {
                indices.Clear();
                indices.AddRange(output.AsArray());
            }
            return changed;
        }

        // A thin triangle with corners put into its edges (ring: its outline in order) as triangles none of which has its
        // corners on one line: a corner is cut off when its neighbours are not on one line with it, it turns the way the
        // triangle does, nothing else of the ring lies in what it cuts off, and what is left is not all on one line. False,
        // with nothing added, when no such cut is left (a needle).
        static bool CutThin(NativeList<int> ring, NativeList<float3> positions, NativeList<int> output)
        {
            var p0 = (double3)positions[ring[0]];
            var normal = math.cross((double3)positions[ring[1]] - p0, (double3)positions[ring[2]] - p0);
            for (int r = 3; r < ring.Length; r++)
                normal += math.cross((double3)positions[ring[r - 1]] - p0, (double3)positions[ring[r]] - p0);
            using var left = new NativeList<int>(ring.Length, Allocator.Temp);
            using var cut  = new NativeList<int>(ring.Length * 3, Allocator.Temp);
            left.AddRange(ring.AsArray());
            while (left.Length > 3)
            {
                var found = -1;
                for (int i = 0; i < left.Length && found < 0; i++)
                {
                    var prev = positions[left[(i + left.Length - 1) % left.Length]];
                    var self = positions[left[i]];
                    var next = positions[left[(i + 1) % left.Length]];
                    if (OutputWeld.OnOneLine(prev, self, next) || !(Turn(prev, self, next, normal) > 0))
                        continue;
                    var inside = false;
                    for (int j = 0; j < left.Length && !inside; j++)
                    {
                        if (j == i || j == (i + 1) % left.Length || j == (i + left.Length - 1) % left.Length)
                            continue;
                        var p = positions[left[j]];
                        inside = Turn(prev, self, p, normal) >= 0 && Turn(self, next, p, normal) >= 0 && Turn(next, prev, p, normal) >= 0;
                    }
                    if (inside || AllOnOneLine(left, positions, i))
                        continue;
                    found = i;
                }
                if (found < 0)
                    return false;
                cut.Add(left[(found + left.Length - 1) % left.Length]); cut.Add(left[found]); cut.Add(left[(found + 1) % left.Length]);
                left.RemoveAt(found);
            }
            if (OutputWeld.OnOneLine(positions[left[0]], positions[left[1]], positions[left[2]]) ||
                !(Turn(positions[left[0]], positions[left[1]], positions[left[2]], normal) > 0))
                return false;
            cut.Add(left[0]); cut.Add(left[1]); cut.Add(left[2]);
            output.AddRange(cut.AsArray());
            return true;
        }

        // Which way a -> b -> c turns, seen from the normal
        static double Turn(float3 a, float3 b, float3 c, double3 normal)
        {
            return math.dot(math.cross((double3)b - a, (double3)c - b), normal);
        }

        // Whether the ring without its entry `skip` lies on one line
        static bool AllOnOneLine(NativeList<int> ring, NativeList<float3> positions, int skip)
        {
            int first = -1, second = -1;
            for (int i = 0; i < ring.Length; i++)
            {
                if (i == skip)
                    continue;
                if (first < 0) { first = i; continue; }
                if (!positions[ring[i]].Equals(positions[ring[first]])) { second = i; break; }
            }
            if (second < 0)
                return true;
            for (int i = 0; i < ring.Length; i++)
            {
                if (i == skip || i == first || i == second)
                    continue;
                var p = positions[ring[i]];
                if (!p.Equals(positions[ring[first]]) && !p.Equals(positions[ring[second]]) &&
                    !OutputWeld.OnOneLine(positions[ring[first]], positions[ring[second]], p))
                    return false;
            }
            return true;
        }

        static float DistanceToSegment(float3 p, float3 a, float3 b)
        {
            var ab = b - a;
            var t = math.saturate(math.dot(p - a, ab) / math.max(math.lengthsq(ab), 1e-30f));
            return math.distance(p, a + ab * t);
        }

        struct ByX : System.Collections.Generic.IComparer<float2>
        {
            public readonly int Compare(float2 a, float2 b) => a.x.CompareTo(b.x);
        }

        // Takes out of one surface what doesn't change how it looks; false when there was nothing. Its edges are only
        // flipped where it was cut (cut: by the hotspot sections) or something was taken out: the CSG's own triangles stay.
        public static bool CleanSurface(NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render,
                                        bool cut = false)
        {
            var vertexCount = render.Length;
            if (indices.Length < 6 || indices.Length % 3 != 0 || collider.Length != vertexCount || select.Length != vertexCount)
                return false;
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] < 0 || indices[i] >= vertexCount)
                    return false;
            }
            var mesh = new SurfaceMesh(indices, collider, select, render);
            try
            {
                var changed = mesh.MergeEqualVertices();
                mesh.Connect();
                changed |= mesh.RemoveInteriorVertices();
                if (mesh.RemoveSeamVertices())
                {
                    changed = true;
                    mesh.RemoveInteriorVertices();
                }
                if (cut || changed)
                    changed |= mesh.FlipThinTriangles();
                if (changed)
                    mesh.Write(indices, collider, select, render);
                return changed;
            }
            finally
            {
                mesh.Dispose();
            }
        }

        // Two surfaces made from one, side by side (a decal and what is left of the surface round it): a corner on the line
        // between them is taken out of both where it lies on a straight line on both sides and everything interpolates on
        // each. Only where the two go all the way round it between them: a corner on the surface's own outline is shared
        // with its neighbours, and stays. False when there was nothing.
        public static bool CleanSharedOutline(NativeList<int> aIndices, NativeList<float3> aCollider, NativeList<SelectVertex> aSelect, NativeList<RenderVertex> aRender,
                                              NativeList<int> bIndices, NativeList<float3> bCollider, NativeList<SelectVertex> bSelect, NativeList<RenderVertex> bRender)
        {
            if (!Valid(aIndices, aCollider, aSelect, aRender) || !Valid(bIndices, bCollider, bSelect, bRender))
                return false;
            var a = new SurfaceMesh(aIndices, aCollider, aSelect, aRender);
            var b = new SurfaceMesh(bIndices, bCollider, bSelect, bRender);
            try
            {
                a.MergeEqualVertices();
                b.MergeEqualVertices();
                a.Connect();
                b.Connect();
                if (!SurfaceMesh.RemoveSharedSeamVertices(ref a, ref b))
                    return false;
                a.Write(aIndices, aCollider, aSelect, aRender);
                b.Write(bIndices, bCollider, bSelect, bRender);
                return true;
            }
            finally
            {
                a.Dispose();
                b.Dispose();
            }
        }

        static bool Valid(NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render)
        {
            var vertexCount = render.Length;
            if (indices.Length < 3 || indices.Length % 3 != 0 || collider.Length != vertexCount || select.Length != vertexCount)
                return false;
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] < 0 || indices[i] >= vertexCount)
                    return false;
            }
            return true;
        }

        // A surface's triangles, with which triangle each directed edge belongs to
        struct SurfaceMesh : IDisposable
        {
            NativeList<int3>   triangles;
            NativeList<bool>   alive;
            NativeHashMap<int2, int> edgeOf;
            // a triangle each vertex is a corner of; a vertex on an edge more than two triangles share is never moved
            NativeArray<int>   cornerOf;
            NativeArray<bool>  locked;
            NativeArray<int>   sameAs;

            readonly NativeList<float3>       collider;
            readonly NativeList<SelectVertex> select;
            readonly NativeList<RenderVertex> render;

            public SurfaceMesh(NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render)
            {
                this.collider = collider;
                this.select   = select;
                this.render   = render;
                var triangleCount = indices.Length / 3;
                triangles = new NativeList<int3>(triangleCount, Allocator.Temp);
                alive     = new NativeList<bool>(triangleCount, Allocator.Temp);
                for (int t = 0; t < triangleCount; t++)
                {
                    triangles.Add(new int3(indices[t * 3], indices[t * 3 + 1], indices[t * 3 + 2]));
                    alive.Add(true);
                }
                edgeOf   = new NativeHashMap<int2, int>(indices.Length, Allocator.Temp);
                cornerOf = new NativeArray<int>(render.Length, Allocator.Temp);
                locked   = new NativeArray<bool>(render.Length, Allocator.Temp);
                sameAs   = new NativeArray<int>(render.Length, Allocator.Temp);
            }

            public void Dispose()
            {
                triangles.Dispose();
                alive.Dispose();
                edgeOf.Dispose();
                cornerOf.Dispose();
                locked.Dispose();
                sameAs.Dispose();
            }

            // Vertices that are the same in every way are one; a triangle that loses its area that way is dropped
            public bool MergeEqualVertices()
            {
                var changed = false;
                using var byHash = new NativeParallelMultiHashMap<uint, int>(render.Length, Allocator.Temp);
                for (int v = 0; v < render.Length; v++)
                {
                    sameAs[v] = v;
                    var hash = HashOf(v);
                    if (byHash.TryGetFirstValue(hash, out var other, out var iterator))
                    {
                        do
                        {
                            if (Same(v, other))
                            {
                                sameAs[v] = other;
                                changed = true;
                                break;
                            }
                        } while (byHash.TryGetNextValue(out other, ref iterator));
                    }
                    if (sameAs[v] == v)
                        byHash.Add(hash, v);
                }
                if (!changed)
                    return false;
                for (int t = 0; t < triangles.Length; t++)
                {
                    var triangle = triangles[t];
                    triangle = new int3(sameAs[triangle.x], sameAs[triangle.y], sameAs[triangle.z]);
                    triangles[t] = triangle;
                    if (triangle.x == triangle.y || triangle.y == triangle.z || triangle.z == triangle.x)
                        alive[t] = false;
                }
                return true;
            }

            readonly unsafe uint HashOf(int v)
            {
                var r = render[v];
                var s = select[v];
                var c = collider[v];
                return math.hash(new uint3(math.hash(&r, sizeof(RenderVertex)), math.hash(&s, sizeof(SelectVertex)), math.hash(c)));
            }

            readonly unsafe bool Same(int a, int b)
            {
                var ra = render[a];   var rb = render[b];
                var sa = select[a];   var sb = select[b];
                return UnsafeUtility.MemCmp(&ra, &rb, sizeof(RenderVertex)) == 0 &&
                       UnsafeUtility.MemCmp(&sa, &sb, sizeof(SelectVertex)) == 0 &&
                       math.all(collider[a] == collider[b]);
            }

            public void Connect()
            {
                for (int v = 0; v < cornerOf.Length; v++)
                    cornerOf[v] = -1;
                for (int t = 0; t < triangles.Length; t++)
                {
                    if (alive[t])
                        AddEdges(t);
                }
            }

            void AddEdges(int t)
            {
                var triangle = triangles[t];
                for (int c = 0; c < 3; c++)
                {
                    var from = triangle[c];
                    var to   = triangle[(c + 1) % 3];
                    cornerOf[from] = t;
                    if (!edgeOf.TryAdd(new int2(from, to), t))
                    {
                        locked[from] = true;
                        locked[to]   = true;
                    }
                }
            }

            void RemoveTriangle(int t)
            {
                var triangle = triangles[t];
                for (int c = 0; c < 3; c++)
                {
                    var edge = new int2(triangle[c], triangle[(c + 1) % 3]);
                    if (edgeOf.TryGetValue(edge, out var owner) && owner == t)
                        edgeOf.Remove(edge);
                }
                alive[t] = false;
            }

            int AddTriangle(int3 triangle)
            {
                var t = triangles.Length;
                triangles.Add(triangle);
                alive.Add(true);
                AddEdges(t);
                return t;
            }

            static int3 Starting(int3 triangle, int vertex)
            {
                if (triangle.y == vertex) return triangle.yzx;
                if (triangle.z == vertex) return triangle.zxy;
                return triangle;
            }

            // The triangles around a vertex and the vertices around it in order, when it is inside the surface
            readonly bool FanOf(int v, NativeList<int> fan, NativeList<int> ring)
            {
                fan.Clear();
                ring.Clear();
                var t = cornerOf[v];
                if (t < 0 || !alive[t] || !math.any(triangles[t] == v))
                    return false;
                var start = Starting(triangles[t], v);
                var first = start.y;
                var next  = start.z;
                fan.Add(t);
                ring.Add(first);
                while (true)
                {
                    if (ring.Length > kMaxFan)
                        return false;
                    if (!edgeOf.TryGetValue(new int2(v, next), out var across))
                        return false;
                    if (next == first)
                        return across == t;
                    ring.Add(next);
                    fan.Add(across);
                    next = Starting(triangles[across], v).z;
                }
            }

            public bool RemoveInteriorVertices()
            {
                var changed = false;
                using var fan     = new NativeList<int>(16, Allocator.Temp);
                using var ring    = new NativeList<int>(16, Allocator.Temp);
                using var points  = new NativeList<int>(16, Allocator.Temp);
                using var filled  = new NativeList<int3>(16, Allocator.Temp);
                using var flat    = new NativeList<float2>(16, Allocator.Temp);
                NativeArray<bool> removed;
                using var _removed = removed = new NativeArray<bool>(render.Length, Allocator.Temp);
                for (int pass = 0; pass < 4; pass++)
                {
                    var passChanged = false;
                    for (int v = 0; v < render.Length; v++)
                    {
                        if (removed[v] || locked[v] || sameAs[v] != v)
                            continue;
                        if (!FanOf(v, fan, ring) || ring.Length < 3 || HasRepeats(ring))
                            continue;
                        points.Clear();
                        points.AddRange(ring.AsArray());
                        points.Add(v);
                        if (!Interpolates(fan, points, out var frame))
                            continue;
                        flat.Clear();
                        for (int i = 0; i < ring.Length; i++)
                            flat.Add(frame.ToPlane(collider[ring[i]]));
                        if (!Fill(ring, flat, filled, collider))
                            continue;
                        for (int i = 0; i < fan.Length; i++)
                            RemoveTriangle(fan[i]);
                        for (int i = 0; i < filled.Length; i++)
                            AddTriangle(filled[i]);
                        removed[v] = true;
                        passChanged = true;
                    }
                    changed |= passChanged;
                    if (!passChanged)
                        break;
                }
                return changed;
            }

            // The triangles around a vertex on an edge of the mesh, and the vertices around it in order from the one its
            // open edge goes out to (first) to the one its other open edge comes in from (last)
            readonly bool OpenFanOf(int v, NativeList<int> fan, NativeList<int> ring)
            {
                fan.Clear();
                ring.Clear();
                var t = cornerOf[v];
                if (t < 0 || !alive[t] || !math.any(triangles[t] == v))
                    return false;
                // back to the triangle whose edge out of v has nothing across it
                for (int steps = 0; ; steps++)
                {
                    if (steps > kMaxFan)
                        return false;
                    var corner = Starting(triangles[t], v);
                    if (!edgeOf.TryGetValue(new int2(corner.y, v), out var before))
                        break;
                    t = before;
                }
                var start = Starting(triangles[t], v);
                fan.Add(t);
                ring.Add(start.y);
                var next = start.z;
                while (true)
                {
                    if (ring.Length > kMaxFan)
                        return false;
                    ring.Add(next);
                    if (!edgeOf.TryGetValue(new int2(v, next), out var across))
                        return true;
                    if (across == fan[0])
                        return false;
                    fan.Add(across);
                    next = Starting(triangles[across], v).z;
                }
            }

            // Whether v lies on the straight line from a to b, between them
            readonly bool Between(int a, int v, int b)
            {
                var from = collider[a]; var to = collider[b]; var at = collider[v];
                var line = to - from;
                var lengthSq = math.lengthsq(line);
                if (!(lengthSq > 1e-12f))
                    return false;
                var t = math.dot(at - from, line) / lengthSq;
                if (!(t > 0 && t < 1))
                    return false;
                return math.length(from + line * t - at) <= kPlaneDistance;
            }

            // A vertex on a seam inside the surface (where its attributes jump, as on a hotspot section line) is taken out
            // where, on every side of the seam, it lies on a straight line and everything interpolates: all of its copies at
            // once, so the seam stays closed. The copies' open edges must meet each other, or it is on the surface's outline.
            public bool RemoveSeamVertices()
            {
                var changed = false;
                using var byPosition = new NativeParallelMultiHashMap<MixedKey<float3>, int>(render.Length, Allocator.Temp);
                for (int v = 0; v < render.Length; v++)
                {
                    if (sameAs[v] == v)
                        byPosition.Add(collider[v], v);
                }
                using var copies = new NativeList<int>(4, Allocator.Temp);
                using var fan    = new NativeList<int>(16, Allocator.Temp);
                using var ring   = new NativeList<int>(16, Allocator.Temp);
                using var points = new NativeList<int>(16, Allocator.Temp);
                using var flat   = new NativeList<float2>(16, Allocator.Temp);
                using var filled = new NativeList<int3>(16, Allocator.Temp);
                using var fans   = new NativeList<int>(32, Allocator.Temp);
                using var fills  = new NativeList<int3>(32, Allocator.Temp);
                using var ends   = new NativeList<int2>(4, Allocator.Temp);
                NativeArray<bool> done;
                using var _done = done = new NativeArray<bool>(render.Length, Allocator.Temp);
                for (int pass = 0; pass < 4; pass++)
                {
                    var passChanged = false;
                    for (int v = 0; v < render.Length; v++)
                    {
                        if (done[v] || locked[v] || sameAs[v] != v)
                            continue;
                        copies.Clear();
                        if (byPosition.TryGetFirstValue(collider[v], out var copy, out var iterator))
                        {
                            do { copies.Add(copy); } while (byPosition.TryGetNextValue(out copy, ref iterator));
                        }
                        if (copies.Length < 2)
                            continue;

                        fans.Clear();
                        fills.Clear();
                        ends.Clear();
                        var removable = true;
                        for (int c = 0; c < copies.Length && removable; c++)
                        {
                            var at = copies[c];
                            removable = !done[at] && !locked[at] && OpenFanOf(at, fan, ring) && ring.Length >= 3 && !HasRepeats(ring) &&
                                        Between(ring[0], at, ring[ring.Length - 1]);
                            if (!removable)
                                break;
                            points.Clear();
                            points.AddRange(ring.AsArray());
                            points.Add(at);
                            removable = Interpolates(fan, points, out var frame);
                            if (!removable)
                                break;
                            flat.Clear();
                            for (int i = 0; i < ring.Length; i++)
                                flat.Add(frame.ToPlane(collider[ring[i]]));
                            removable = Fill(ring, flat, filled, collider);
                            if (!removable)
                                break;
                            fans.AddRange(fan.AsArray());
                            fills.AddRange(filled.AsArray());
                            ends.Add(new int2(ring[0], ring[ring.Length - 1]));
                        }
                        if (!removable)
                            continue;

                        // each copy's open edge out ends where another's open edge in starts
                        for (int c = 0; c < ends.Length && removable; c++)
                        {
                            var meets = false;
                            for (int o = 0; o < ends.Length && !meets; o++)
                                meets = o != c && math.all(collider[ends[c].x] == collider[ends[o].y]);
                            removable = meets;
                        }
                        if (!removable)
                            continue;

                        for (int i = 0; i < fans.Length; i++)
                            RemoveTriangle(fans[i]);
                        for (int i = 0; i < fills.Length; i++)
                            AddTriangle(fills[i]);
                        for (int c = 0; c < copies.Length; c++)
                            done[copies[c]] = true;
                        passChanged = true;
                    }
                    changed |= passChanged;
                    if (!passChanged)
                        break;
                }
                return changed;
            }

            // A corner of a with one copy in b, each with its open fan: taken out of both where their open edges meet each
            // other's and both lie straight and interpolate (CleanSharedOutline)
            public static bool RemoveSharedSeamVertices(ref SurfaceMesh a, ref SurfaceMesh b)
            {
                var changed = false;
                using var inB = new NativeParallelHashMap<MixedKey<float3>, int>(b.render.Length, Allocator.Temp);
                for (int v = 0; v < b.render.Length; v++)
                {
                    if (b.sameAs[v] == v)
                        inB.TryAdd(b.collider[v], v);
                }
                using var fanA   = new NativeList<int>(16, Allocator.Temp);
                using var ringA  = new NativeList<int>(16, Allocator.Temp);
                using var fanB   = new NativeList<int>(16, Allocator.Temp);
                using var ringB  = new NativeList<int>(16, Allocator.Temp);
                using var points = new NativeList<int>(16, Allocator.Temp);
                using var flat   = new NativeList<float2>(16, Allocator.Temp);
                using var fillA  = new NativeList<int3>(16, Allocator.Temp);
                using var fillB  = new NativeList<int3>(16, Allocator.Temp);
                NativeArray<bool> done;
                using var _done = done = new NativeArray<bool>(a.render.Length, Allocator.Temp);
                for (int pass = 0; pass < 4; pass++)
                {
                    var passChanged = false;
                    for (int v = 0; v < a.render.Length; v++)
                    {
                        if (done[v] || a.locked[v] || a.sameAs[v] != v || !inB.TryGetValue(a.collider[v], out var w) || b.locked[w])
                            continue;
                        if (!a.OpenSide(v, fanA, ringA, points, flat, fillA) || !b.OpenSide(w, fanB, ringB, points, flat, fillB))
                            continue;
                        // between them they go all the way round it
                        if (!math.all(a.collider[ringA[0]] == b.collider[ringB[ringB.Length - 1]]) ||
                            !math.all(a.collider[ringA[ringA.Length - 1]] == b.collider[ringB[0]]))
                            continue;
                        for (int i = 0; i < fanA.Length; i++) a.RemoveTriangle(fanA[i]);
                        for (int i = 0; i < fillA.Length; i++) a.AddTriangle(fillA[i]);
                        for (int i = 0; i < fanB.Length; i++) b.RemoveTriangle(fanB[i]);
                        for (int i = 0; i < fillB.Length; i++) b.AddTriangle(fillB[i]);
                        done[v] = true;
                        passChanged = true;
                    }
                    changed |= passChanged;
                    if (!passChanged)
                        break;
                }
                return changed;
            }

            // A corner on the mesh's open edge that lies straight between its neighbours there, with everything around it
            // interpolating: its triangles, its neighbours in order and what fills the hole without it
            bool OpenSide(int v, NativeList<int> fan, NativeList<int> ring, NativeList<int> points, NativeList<float2> flat, NativeList<int3> filled)
            {
                if (!OpenFanOf(v, fan, ring) || ring.Length < 3 || HasRepeats(ring) || !Between(ring[0], v, ring[ring.Length - 1]))
                    return false;
                points.Clear();
                points.AddRange(ring.AsArray());
                points.Add(v);
                if (!Interpolates(fan, points, out var frame))
                    return false;
                flat.Clear();
                for (int i = 0; i < ring.Length; i++)
                    flat.Add(frame.ToPlane(collider[ring[i]]));
                return Fill(ring, flat, filled, collider);
            }

            static bool HasRepeats(NativeList<int> ring)
            {
                for (int i = 0; i < ring.Length; i++)
                {
                    for (int j = i + 1; j < ring.Length; j++)
                    {
                        if (ring[i] == ring[j])
                            return true;
                    }
                }
                return false;
            }

            // A plane through the largest of the triangles, with 2D axes in it
            struct Frame
            {
                public float3 origin, normal, u, v;
                public readonly float2 ToPlane(float3 point) => new float2(math.dot(point - origin, u), math.dot(point - origin, v));
            }

            // Whether the triangles are flat and face the same way, and every attribute at the points is what interpolating
            // it over the largest of them gives
            readonly bool Interpolates(NativeList<int> fan, NativeList<int> points, out Frame frame)
            {
                frame = default;
                var largest = -1; var largestArea = 0.0f;
                for (int i = 0; i < fan.Length; i++)
                {
                    var triangle = triangles[fan[i]];
                    var area = math.length(math.cross(collider[triangle.y] - collider[triangle.x], collider[triangle.z] - collider[triangle.x]));
                    if (area > largestArea) { largestArea = area; largest = fan[i]; }
                }
                if (largest < 0 || !(largestArea > 1e-12f))
                    return false;
                var reference = triangles[largest];
                var p0 = collider[reference.x]; var p1 = collider[reference.y]; var p2 = collider[reference.z];
                frame.origin = p0;
                frame.normal = math.normalize(math.cross(p1 - p0, p2 - p0));
                frame.u      = math.normalize(p1 - p0);
                frame.v      = math.cross(frame.normal, frame.u);
                for (int i = 0; i < fan.Length; i++)
                {
                    var triangle = triangles[fan[i]];
                    var cross = math.cross(collider[triangle.y] - collider[triangle.x], collider[triangle.z] - collider[triangle.x]);
                    if (!(math.dot(cross, frame.normal) > 0))
                        return false;
                }
                var a = frame.ToPlane(p0); var b = frame.ToPlane(p1); var c = frame.ToPlane(p2);
                var denominator = Cross(b - a, c - a);
                var selected = select[reference.x];
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    if (math.abs(math.dot(collider[p] - p0, frame.normal)) > kPlaneDistance)
                        return false;
                    if (!math.all((float4)select[p].entityID == (float4)selected.entityID))
                        return false;
                    var q  = frame.ToPlane(collider[p]);
                    var w1 = Cross(q - a, c - a) / denominator;
                    var w2 = Cross(b - a, q - a) / denominator;
                    var w0 = 1 - w1 - w2;
                    if (!Near(render[p], Interpolate(render[reference.x], render[reference.y], render[reference.z], w0, w1, w2)))
                        return false;
                }
                return true;
            }

            static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;

            static RenderVertex Interpolate(RenderVertex a, RenderVertex b, RenderVertex c, float wa, float wb, float wc)
            {
                return new RenderVertex
                {
                    position = a.position * wa + b.position * wb + c.position * wc,
                    normal   = a.normal   * wa + b.normal   * wb + c.normal   * wc,
                    tangent  = a.tangent  * wa + b.tangent  * wb + c.tangent  * wc,
                    uv0      = a.uv0      * wa + b.uv0      * wb + c.uv0      * wc,
                    uv1      = a.uv1      * wa + b.uv1      * wb + c.uv1      * wc
                };
            }

            static bool Near(float4 a, float4 b) => math.all(math.abs(a - b) <= kAttributeError * (1 + math.abs(a)));

            static bool Near(RenderVertex actual, RenderVertex interpolated)
            {
                return Near(new float4(actual.position, 0), new float4(interpolated.position, 0)) &&
                       Near(new float4(actual.normal, 0),   new float4(interpolated.normal, 0)) &&
                       Near(actual.tangent, interpolated.tangent) &&
                       Near(new float4(actual.uv0, actual.uv1), new float4(interpolated.uv0, interpolated.uv1));
            }

            // The polygon around a removed vertex filled with triangles: its fattest corner cut off first each time (ear
            // clipping), or else, where that leaves three corners in a line last, the fattest fan from one of its corners.
            // Corners about as fat as each other go in the order from its least corner (by x, y, z of positions), so the
            // same polygon is filled the same way whichever corner it came in from. No triangle has a corner of minAngle or
            // less.
            public static bool Fill(NativeList<int> ring, NativeList<float2> points, NativeList<int3> filled, NativeList<float3> positions,
                                    float minAngle = kMinAngle)
            {
                var least = 0;
                for (int i = 1; i < ring.Length; i++)
                {
                    if (Less(positions[ring[i]], positions[ring[least]]))
                        least = i;
                }
                using var startRing   = new NativeList<int>(ring.Length, Allocator.Temp);
                using var startPoints = new NativeList<float2>(ring.Length, Allocator.Temp);
                for (int i = 0; i < ring.Length; i++)
                {
                    startRing.Add(ring[(least + i) % ring.Length]);
                    startPoints.Add(points[(least + i) % ring.Length]);
                }
                return FillFrom(startRing, startPoints, filled, positions, minAngle);
            }

            static bool Less(float3 a, float3 b)
            {
                if (a.x != b.x) return a.x < b.x;
                if (a.y != b.y) return a.y < b.y;
                return a.z < b.z;
            }

            // How much fatter a corner has to be to be taken before one that comes first
            const float kTieAngle = 1e-4f;

            static bool FillFrom(NativeList<int> ring, NativeList<float2> points, NativeList<int3> filled, NativeList<float3> positions, float minAngle)
            {
                if (Clip(ring, points, filled, positions, minAngle))
                    return true;
                using var fan = new NativeList<int3>(ring.Length, Allocator.Temp);
                var bestAngle = 0.0f; var found = false;
                for (int apex = 0; apex < ring.Length; apex++)
                {
                    var angle = Fan(apex, ring, points, fan, positions, minAngle);
                    if (angle > 0 && (!found || angle > bestAngle + kTieAngle))
                    {
                        found = true;
                        bestAngle = angle;
                        filled.Clear();
                        filled.AddRange(fan.AsArray());
                    }
                }
                return found;
            }

            // The triangles from one corner to every edge it isn't on, and their smallest angle; 0 when one is no good
            static float Fan(int apex, NativeList<int> ring, NativeList<float2> points, NativeList<int3> fan, NativeList<float3> positions, float minAngle)
            {
                fan.Clear();
                var smallest = float.MaxValue;
                for (int step = 1; step < ring.Length - 1; step++)
                {
                    var from = (apex + step) % ring.Length;
                    var to   = (apex + step + 1) % ring.Length;
                    if (!(Cross(points[from] - points[apex], points[to] - points[from]) > 0) || OnOneLine(ring, positions, apex, from, to))
                        return 0;
                    var angle = SmallestAngle(points[apex], points[from], points[to]);
                    if (!(angle > minAngle))
                        return 0;
                    for (int other = 0; other < ring.Length; other++)
                    {
                        if (other != apex && other != from && other != to && InTriangle(points[other], points[apex], points[from], points[to]))
                            return 0;
                    }
                    smallest = math.min(smallest, angle);
                    fan.Add(new int3(ring[apex], ring[from], ring[to]));
                }
                return smallest;
            }

            // The flat points are the positions projected in float, which can take three positions on one line for a
            // triangle with area: those are judged by their positions
            static bool OnOneLine(NativeList<int> ring, NativeList<float3> positions, int a, int b, int c)
            {
                return OutputWeld.OnOneLine(positions[ring[a]], positions[ring[b]], positions[ring[c]]);
            }

            static bool Clip(NativeList<int> ring, NativeList<float2> points, NativeList<int3> filled, NativeList<float3> positions, float minAngle)
            {
                filled.Clear();
                using var left = new NativeList<int>(ring.Length, Allocator.Temp);
                for (int i = 0; i < ring.Length; i++)
                    left.Add(i);
                while (left.Length > 3)
                {
                    var best = -1; var bestAngle = 0.0f;
                    for (int i = 0; i < left.Length; i++)
                    {
                        var prev = left[(i + left.Length - 1) % left.Length];
                        var self = left[i];
                        var next = left[(i + 1) % left.Length];
                        if (!(Cross(points[self] - points[prev], points[next] - points[self]) > 0) || OnOneLine(ring, positions, prev, self, next))
                            continue;
                        var blocked = false;
                        for (int j = 0; j < left.Length && !blocked; j++)
                        {
                            var other = left[j];
                            if (other == prev || other == self || other == next)
                                continue;
                            blocked = InTriangle(points[other], points[prev], points[self], points[next]);
                        }
                        if (blocked)
                            continue;
                        var angle = SmallestAngle(points[prev], points[self], points[next]);
                        if (angle > minAngle && (best < 0 || angle > bestAngle + kTieAngle)) { bestAngle = angle; best = i; }
                    }
                    if (best < 0)
                        return false;
                    filled.Add(new int3(ring[left[(best + left.Length - 1) % left.Length]], ring[left[best]], ring[left[(best + 1) % left.Length]]));
                    left.RemoveAt(best);
                }
                if (!(Cross(points[left[1]] - points[left[0]], points[left[2]] - points[left[1]]) > 0) ||
                    !(SmallestAngle(points[left[0]], points[left[1]], points[left[2]]) > minAngle) ||
                    OnOneLine(ring, positions, left[0], left[1], left[2]))
                    return false;
                filled.Add(new int3(ring[left[0]], ring[left[1]], ring[left[2]]));
                return true;
            }

            // On the triangle or inside it
            static bool InTriangle(float2 p, float2 a, float2 b, float2 c)
            {
                return Cross(b - a, p - a) >= 0 && Cross(c - b, p - b) >= 0 && Cross(a - c, p - c) >= 0;
            }

            static float SmallestAngle(float2 a, float2 b, float2 c)
            {
                return math.min(Angle(b - a, c - a), math.min(Angle(a - b, c - b), Angle(a - c, b - c)));
            }

            public static float SmallestAngle(float3 a, float3 b, float3 c)
            {
                return math.min(Angle(b - a, c - a), math.min(Angle(a - b, c - b), Angle(a - c, b - c)));
            }

            static float Angle(float2 a, float2 b) => Angle(new float3(a, 0), new float3(b, 0));

            // atan2 rather than acos: the cosine of a tiny angle rounds to 1
            static float Angle(float3 a, float3 b)
            {
                if (!(math.lengthsq(a) > 0 && math.lengthsq(b) > 0))
                    return 0;
                return math.atan2(math.length(math.cross(a, b)), math.dot(a, b));
            }

            // Lawson's flips, for the smallest angle of each pair of triangles
            public bool FlipThinTriangles()
            {
                var changed = false;
                using var fan    = new NativeList<int>(2, Allocator.Temp);
                using var points = new NativeList<int>(4, Allocator.Temp);
                var budget = triangles.Length * 4;
                var flipped = true;
                while (flipped && budget > 0)
                {
                    flipped = false;
                    for (int t = 0; t < triangles.Length && budget > 0; t++)
                    {
                        if (!alive[t])
                            continue;
                        for (int c = 0; c < 3; c++)
                        {
                            var triangle = triangles[t];
                            var a = triangle[c];
                            var b = triangle[(c + 1) % 3];
                            var apex = triangle[(c + 2) % 3];
                            if (locked[a] || locked[b])
                                continue;
                            if (!edgeOf.TryGetValue(new int2(b, a), out var other) || other == t || !alive[other])
                                continue;
                            var opposite = Starting(triangles[other], b).z;
                            if (opposite == apex || edgeOf.ContainsKey(new int2(apex, opposite)) || edgeOf.ContainsKey(new int2(opposite, apex)))
                                continue;
                            var pa = collider[a]; var pb = collider[b]; var pc = collider[apex]; var pd = collider[opposite];
                            var before = math.min(SmallestAngle(pa, pb, pc), SmallestAngle(pb, pa, pd));
                            var after  = math.min(SmallestAngle(pa, pd, pc), SmallestAngle(pd, pb, pc));
                            if (!(after > before * kFlipGain) || !(after > kMinAngle))
                                continue;
                            fan.Clear(); fan.Add(t); fan.Add(other);
                            points.Clear(); points.Add(a); points.Add(b); points.Add(apex); points.Add(opposite);
                            if (!Interpolates(fan, points, out var frame))
                                continue;
                            // both new triangles have to face the way the old ones did (the four corners make a convex shape)
                            var normal = frame.normal;
                            if (!(math.dot(math.cross(pd - pa, pc - pa), normal) > 0) || !(math.dot(math.cross(pb - pd, pc - pd), normal) > 0))
                                continue;
                            RemoveTriangle(t);
                            RemoveTriangle(other);
                            AddTriangle(new int3(a, opposite, apex));
                            AddTriangle(new int3(opposite, b, apex));
                            budget--;
                            flipped = true;
                            changed = true;
                            break;
                        }
                    }
                }
                return changed;
            }

            // The triangles left, and only the vertices they use, in their old order
            public readonly void Write(NativeList<int> indices, NativeList<float3> collider, NativeList<SelectVertex> select, NativeList<RenderVertex> render)
            {
                NativeArray<int> newIndex;
                using var _newIndex = newIndex = new NativeArray<int>(render.Length, Allocator.Temp);
                for (int v = 0; v < newIndex.Length; v++)
                    newIndex[v] = -1;
                for (int t = 0; t < triangles.Length; t++)
                {
                    if (!alive[t])
                        continue;
                    var triangle = triangles[t];
                    newIndex[triangle.x] = 0; newIndex[triangle.y] = 0; newIndex[triangle.z] = 0;
                }
                var count = 0;
                for (int v = 0; v < newIndex.Length; v++)
                {
                    if (newIndex[v] < 0)
                        continue;
                    newIndex[v] = count;
                    collider[count] = collider[v];
                    select[count]   = select[v];
                    render[count]   = render[v];
                    count++;
                }
                collider.Resize(count, NativeArrayOptions.UninitializedMemory);
                select.Resize(count, NativeArrayOptions.UninitializedMemory);
                render.Resize(count, NativeArrayOptions.UninitializedMemory);
                indices.Clear();
                for (int t = 0; t < triangles.Length; t++)
                {
                    if (!alive[t])
                        continue;
                    var triangle = triangles[t];
                    indices.Add(newIndex[triangle.x]);
                    indices.Add(newIndex[triangle.y]);
                    indices.Add(newIndex[triangle.z]);
                }
            }
        }
    }
}
