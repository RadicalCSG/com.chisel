using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core
{
    // Version is kept on entering play mode, as the trees' decals it counts the changes of are
    // (ChiselTreeLookup), and what ChiselDecalManager last saw of it
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    [BurstCompile]
    internal static class ChiselDecalStore
    {
        // A decal and where it was in the list it was set from
        struct Sequenced
        {
            public ChiselDecalInstance decal;
            public int sequence;
        }

        struct ByEntityID : IComparer<Sequenced>
        {
            public int Compare(Sequenced x, Sequenced y) => x.decal.entityID.CompareTo(y.decal.entityID);
        }

        // Lowest decal first: the order GenerateSurfaceTrianglesJob stacks them in; of one order, as they were set (an
        // entity id is another every time a scene is loaded)
        struct ByStackingOrder : IComparer<DecalVolume>
        {
            public int Compare(DecalVolume x, DecalVolume y)
            {
                return x.sequence.CompareTo(y.sequence);
            }
        }

        struct ByFirst : IComparer<int4>
        {
            public int Compare(int4 x, int4 y) => x.x.CompareTo(y.x);
        }

        struct BySecond : IComparer<int4>
        {
            public int Compare(int4 x, int4 y) => x.y.CompareTo(y.y);
        }

        static bool IsEmpty(in MinMaxAABB bounds) => math.any(bounds.Min > bounds.Max);

        // Goes up whenever the decals of any tree may have changed: set (SetDecals), or gone with their tree
        // (ChiselTreeLookup.ReleaseTree and ReleaseAllTrees). A tree's decal count only changes when it does.
        internal static int Version { get; private set; }

        internal static void DecalsChanged() => Version++;

        public static unsafe void SetDecals(CSGTree tree, NativeArray<ChiselDecalInstance> decals, NativeArray<ChiselDecalTarget> targets,
                                     NativeArray<float2> outlines)
        {
            if (!tree.Valid)
                return;

            var data = ChiselTreeLookup.Value[tree];
            data.lastJobHandle.Complete();

            var changedBefore = data.changedDecalBounds.Length;
            var input = InputFor(data);
            input.decals   = decals;
            input.targets  = targets;
            input.outlines = outlines;
            Store(&input);
            data.transparentCutDecals = input.transparentCutDecals;
            DecalsChanged();

            if (data.changedDecalBounds.Length > changedBefore)
                tree.SetDirty();
        }

        /// <summary>
        /// Replaces some of a tree's decals, the others staying as they are: each with where it was in the list
        /// <see cref="SetDecals"/> was given (sequences). What it is limited to must be the same, and is not given again; its
        /// outline may be another, of as many points. False when that can't be done, after which the tree needs all of its
        /// decals again: one isn't there, has another number of targets or points, or draws nothing now but did before, or the
        /// other way round.
        /// </summary>
        public static unsafe bool UpdateDecals(CSGTree tree, NativeArray<int> sequences, NativeArray<ChiselDecalInstance> decals,
                                               NativeArray<float2> outlines)
        {
            if (!tree.Valid || !ChiselTreeLookup.Value.HasTree(tree))
                return false;

            var data = ChiselTreeLookup.Value[tree];
            data.lastJobHandle.Complete();

            var changedBefore = data.changedDecalBounds.Length;
            var input = InputFor(data);
            input.sequences = sequences;
            input.decals    = decals;
            input.outlines  = outlines;
            var updated = Update(&input) != 0;
            data.transparentCutDecals = input.transparentCutDecals;
            DecalsChanged();

            if (data.changedDecalBounds.Length > changedBefore)
                tree.SetDirty();
            return updated;
        }

        static DecalInput InputFor(ChiselTreeLookup.Data data)
        {
            return new DecalInput
            {
                decalInstances     = data.decalInstances,
                decalSequences     = data.decalSequences,
                decalBounds        = data.decalBounds,
                decalTargets       = data.decalTargets,
                decalOutlines      = data.decalOutlines,
                decalVolumes       = data.decalVolumes,
                decalVolumeBounds  = data.decalVolumeBounds,
                transparentCutDecals = data.transparentCutDecals,
                decalVolumeTargets = data.decalVolumeTargets,
                decalVolumeParts   = data.decalVolumeParts,
                changedDecalBounds = data.changedDecalBounds
            };
        }

        public static int GetDecalCount(CSGTree tree)
        {
            if (!tree.Valid || !ChiselTreeLookup.Value.HasTree(tree))
                return 0;
            return ChiselTreeLookup.Value[tree].decalInstances.Length;
        }

        // Run by Burst: every decal of the tree is set when one changes, and making a volume takes long in managed code.
        // Not a job, as those can't be given arrays in Temp memory
        [BurstCompile]
        internal static unsafe void Store(DecalInput* input) => input->Store();

        // 0 when the decals can't replace the ones the tree has
        [BurstCompile]
        internal static unsafe int Update(DecalInput* input) => input->Update() ? 1 : 0;

        // Decals set on a tree, and what the tree stores of them
        internal struct DecalInput
        {
            // Read, each may not be created
            public NativeArray<ChiselDecalInstance>  decals;
            public NativeArray<ChiselDecalTarget>    targets;
            public NativeArray<float2>               outlines;
            // where each of decals was in the list set before; only to Update
            public NativeArray<int>                  sequences;

            // Read / Write: the tree's decals, of the last time on entry
            public NativeList<ChiselDecalInstance>              decalInstances;
            public NativeList<int>                              decalSequences;
            public NativeList<MinMaxAABB>                       decalBounds;
            public NativeList<ChiselDecalTarget>                decalTargets;
            public NativeList<float2>                           decalOutlines;
            public NativeList<MinMaxAABB>                       changedDecalBounds;

            // Write
            public NativeList<DecalVolume>                      decalVolumes;
            public NativeList<MinMaxAABB>                       decalVolumeBounds;
            public int                                          transparentCutDecals;
            public NativeList<ChiselDecalTarget>                decalVolumeTargets;
            public NativeList<DecalPlanes>                      decalVolumeParts;

            public void Store()
            {
                var count       = decals.IsCreated ? decals.Length : 0;
                var targetCount = targets.IsCreated ? targets.Length : 0;
                NativeList<ChiselDecalInstance> sorted;
                using var _sorted = sorted = new NativeList<ChiselDecalInstance>(math.max(1, count), Allocator.Temp);
                NativeList<int> sequences;
                using var _sequences = sequences = new NativeList<int>(math.max(1, count), Allocator.Temp);
                if (count > 0)
                {
                    // One decal per id: the first one set wins; each stored with where it was in the list
                    using var seen = new NativeParallelHashSet<ulong>(count, Allocator.Temp);
                    using var firstPerID = new NativeList<Sequenced>(count, Allocator.Temp);
                    for (int i = 0; i < count; i++)
                    {
                        if (seen.Add(decals[i].entityID))
                            firstPerID.Add(new Sequenced { decal = decals[i], sequence = firstPerID.Length });
                    }
                    firstPerID.Sort(new ByEntityID());
                    for (int i = 0; i < firstPerID.Length; i++)
                    {
                        sorted.Add(firstPerID[i].decal);
                        sequences.Add(firstPerID[i].sequence);
                    }
                }

                // The targets packed in the order of the sorted decals. A decal whose targets reach outside the array
                // keeps the ones inside it.
                NativeList<ChiselDecalTarget> packedTargets;
                using var _packedTargets = packedTargets = new NativeList<ChiselDecalTarget>(math.max(1, targetCount), Allocator.Temp);
                for (int i = 0; i < sorted.Length; i++)
                {
                    var decal  = sorted[i];
                    var wanted = decal.targetCount;
                    var start  = math.max(0, decal.targetStart);
                    var end    = math.min(targetCount, decal.targetStart + math.max(0, wanted));
                    decal.targetStart = packedTargets.Length;
                    decal.targetCount = 0;
                    if (wanted > 0)
                    {
                        for (int t = start; t < end; t++)
                            packedTargets.Add(targets[t]);
                        decal.targetCount = math.max(0, end - start);
                        // Asked for targets but got none that exist: it draws nothing, rather than everywhere
                        if (decal.targetCount == 0)
                            decal.renderMaterial = 0;
                    }
                    sorted[i] = decal;
                }

                // The outlines packed the same way; one reaching outside the array is no outline
                var outlineCount = outlines.IsCreated ? outlines.Length : 0;
                NativeList<float2> packedOutlines;
                using var _packedOutlines = packedOutlines = new NativeList<float2>(math.max(1, outlineCount), Allocator.Temp);
                for (int i = 0; i < sorted.Length; i++)
                {
                    var decal = sorted[i];
                    var start = decal.outlineStart;
                    var wanted = decal.outlineCount;
                    decal.outlineStart = packedOutlines.Length;
                    decal.outlineCount = 0;
                    if (wanted > 0 && start >= 0 && start + wanted <= outlineCount)
                    {
                        packedOutlines.AddRange(outlines.GetSubArray(start, wanted));
                        decal.outlineCount = wanted;
                    }
                    sorted[i] = decal;
                }

                using var bounds  = new NativeList<MinMaxAABB>(sorted.Length, Allocator.Temp);
                NativeList<DecalVolume> volumes;
                using var _volumes = volumes = new NativeList<DecalVolume>(sorted.Length, Allocator.Temp);
                decalVolumeParts.Clear();
                for (int i = 0; i < sorted.Length; i++)
                {
                    var outline = packedOutlines.AsArray().GetSubArray(sorted[i].outlineStart, sorted[i].outlineCount);
                    if (DecalVolume.TryCreate(sorted[i], outline, decalVolumeParts, out var volume))
                    {
                        volume.sequence    = sequences[i];
                        volume.targetStart = sorted[i].targetStart;
                        volume.targetCount = sorted[i].targetCount;
                        volumes.Add(volume);
                        bounds.Add(new MinMaxAABB { Min = volume.boundsMin, Max = volume.boundsMax });
                    } else
                        bounds.Add(MinMaxAABB.Empty);
                }

                // Where anything changed, as the volumes before and after
                // the decals there before and now: their sequence before and now, their index before and now
                NativeList<int4> stayed;
                using var _stayed = stayed = new NativeList<int4>(math.min(decalInstances.Length, sorted.Length) + 1, Allocator.Temp);
                int o = 0, n = 0;
                while (o < decalInstances.Length || n < sorted.Length)
                {
                    if (n == sorted.Length ||
                        (o < decalInstances.Length && decalInstances[o].entityID < sorted[n].entityID))
                    {
                        AddChanged(decalBounds[o]);
                        o++;
                    } else
                    if (o == decalInstances.Length ||
                        sorted[n].entityID < decalInstances[o].entityID)
                    {
                        AddChanged(bounds[n]);
                        n++;
                    } else
                    {
                        if (!SameDecal(decalInstances[o], decalTargets, decalOutlines, sorted[n], packedTargets, packedOutlines))
                        {
                            AddChanged(decalBounds[o]);
                            AddChanged(bounds[n]);
                        }
                        stayed.Add(new int4(o < decalSequences.Length ? decalSequences[o] : o, sequences[n], o, n));
                        o++;
                        n++;
                    }
                }

                // A decal that stayed but now stacks elsewhere among the others that stayed (adding or removing one moves
                // nothing): what it covers is made again, before and after
                if (stayed.Length > 1)
                {
                    using var rankBefore = new NativeArray<int>(stayed.Length, Allocator.Temp);
                    stayed.Sort(new BySecond());
                    for (int i = 0; i < stayed.Length; i++)
                    {
                        var entry = stayed[i];
                        entry.y = i;
                        stayed[i] = entry;
                    }
                    stayed.Sort(new ByFirst());
                    for (int i = 0; i < stayed.Length; i++)
                    {
                        if (stayed[i].y == i)
                            continue;
                        AddChanged(decalBounds[stayed[i].z]);
                        AddChanged(bounds[stayed[i].w]);
                    }
                }

                decalInstances.Clear();
                decalInstances.AddRange(sorted.AsArray());
                decalSequences.Clear();
                decalSequences.AddRange(sequences.AsArray());
                decalBounds.Clear();
                decalBounds.AddRange(bounds.AsArray());
                decalTargets.Clear();
                decalTargets.AddRange(packedTargets.AsArray());
                decalOutlines.Clear();
                decalOutlines.AddRange(packedOutlines.AsArray());

                // The volumes stack lowest first; their targets are packed again in that order
                volumes.Sort(new ByStackingOrder());
                decalVolumeTargets.Clear();
                for (int i = 0; i < volumes.Length; i++)
                {
                    var volume = volumes[i];
                    var start  = volume.targetStart;
                    volume.targetStart = decalVolumeTargets.Length;
                    for (int t = 0; t < volume.targetCount; t++)
                        decalVolumeTargets.Add(packedTargets[start + t]);
                    volumes[i] = volume;
                }
                decalVolumes.Clear();
                decalVolumes.AddRange(volumes.AsArray());
                decalVolumeBounds.Clear();
                transparentCutDecals = 0;
                for (int i = 0; i < volumes.Length; i++)
                {
                    decalVolumeBounds.Add(new MinMaxAABB { Min = volumes[i].boundsMin, Max = volumes[i].boundsMax });
                    if (volumes[i].IsTransparentCut)
                        transparentCutDecals++;
                }
            }

            // A decal that can't be replaced leaves the ones before it replaced, with where they changed noted, so giving
            // all decals afterwards finds what is left to change
            public bool Update()
            {
                using var parts = new NativeList<DecalPlanes>(4, Allocator.Temp);
                for (int i = 0; i < decals.Length; i++)
                {
                    var decal = decals[i];
                    var index = IndexOf(decal.entityID);
                    if (index < 0 || decalSequences[index] != sequences[i])
                        return false;
                    var before = decalInstances[index];
                    if (decal.targetCount != before.targetCount || decal.outlineCount != before.outlineCount)
                        return false;
                    var outline = decal.outlineCount > 0 ? outlines.GetSubArray(decal.outlineStart, decal.outlineCount) : default;
                    decal.targetStart  = before.targetStart;
                    decal.outlineStart = before.outlineStart;
                    if (decal.Equals(before) && SameOutline(before, outline))
                        continue;

                    var volumeIndex = VolumeOf(sequences[i]);
                    parts.Clear();
                    if (DecalVolume.TryCreate(decal, outline, parts, out var volume) != (volumeIndex >= 0))
                        return false;
                    if (volumeIndex >= 0)
                    {
                        var volumeBefore = decalVolumes[volumeIndex];
                        if (volume.partCount != volumeBefore.partCount)
                            return false;
                        for (int p = 0; p < volume.partCount; p++)
                            decalVolumeParts[volumeBefore.partStart + p] = parts[volume.partStart + p];
                        volume.sequence    = volumeBefore.sequence;
                        volume.targetStart = volumeBefore.targetStart;
                        volume.targetCount = volumeBefore.targetCount;
                        volume.partStart   = volumeBefore.partStart;
                        var bounds = new MinMaxAABB { Min = volume.boundsMin, Max = volume.boundsMax };
                        AddChanged(decalBounds[index]);
                        AddChanged(bounds);
                        transparentCutDecals += (volume.IsTransparentCut ? 1 : 0) - (volumeBefore.IsTransparentCut ? 1 : 0);
                        decalBounds[index]             = bounds;
                        decalVolumes[volumeIndex]      = volume;
                        decalVolumeBounds[volumeIndex] = bounds;
                    }
                    for (int p = 0; p < decal.outlineCount; p++)
                        decalOutlines[decal.outlineStart + p] = outline[p];
                    decalInstances[index] = decal;
                }
                return true;
            }

            bool SameOutline(in ChiselDecalInstance before, NativeArray<float2> outline)
            {
                for (int p = 0; p < before.outlineCount; p++)
                {
                    if (math.any(decalOutlines[before.outlineStart + p] != outline[p]))
                        return false;
                }
                return true;
            }

            // Where a decal is in decalInstances, which are sorted by entity id; -1 when it isn't
            int IndexOf(ulong entityID)
            {
                int lo = 0, hi = decalInstances.Length;
                while (lo < hi)
                {
                    var mid = (lo + hi) / 2;
                    if (decalInstances.ElementAt(mid).entityID < entityID) lo = mid + 1; else hi = mid;
                }
                return lo < decalInstances.Length && decalInstances.ElementAt(lo).entityID == entityID ? lo : -1;
            }

            // Where a decal's volume is in decalVolumes, which are sorted by sequence; -1 when it has none
            int VolumeOf(int sequence)
            {
                int lo = 0, hi = decalVolumes.Length;
                while (lo < hi)
                {
                    var mid = (lo + hi) / 2;
                    if (decalVolumes.ElementAt(mid).sequence < sequence) lo = mid + 1; else hi = mid;
                }
                return lo < decalVolumes.Length && decalVolumes.ElementAt(lo).sequence == sequence ? lo : -1;
            }

            // The same decal, apart from where its targets and outline sit in their arrays
            static bool SameDecal(ChiselDecalInstance a, NativeList<ChiselDecalTarget> aTargets, NativeList<float2> aOutlines,
                                  ChiselDecalInstance b, NativeList<ChiselDecalTarget> bTargets, NativeList<float2> bOutlines)
            {
                if (a.targetCount != b.targetCount || a.outlineCount != b.outlineCount)
                    return false;
                for (int t = 0; t < a.targetCount; t++)
                {
                    if (!aTargets[a.targetStart + t].Equals(bTargets[b.targetStart + t]))
                        return false;
                }
                for (int p = 0; p < a.outlineCount; p++)
                {
                    if (math.any(aOutlines[a.outlineStart + p] != bOutlines[b.outlineStart + p]))
                        return false;
                }
                a.targetStart  = 0;
                b.targetStart  = 0;
                a.outlineStart = 0;
                b.outlineStart = 0;
                return a.Equals(b);
            }

            void AddChanged(MinMaxAABB bounds)
            {
                if (!IsEmpty(bounds))
                    changedDecalBounds.Add(bounds);
            }
        }
    }
}
