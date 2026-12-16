using System;
using System.Collections.Generic;
using Chisel.Core;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.Profiling;

namespace Chisel.Components
{
    /// <summary>
    /// Synchronizes active decals with each model's CSG tree.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static partial class ChiselDecalManager
    {
        static readonly HashSet<ChiselDecalBaseComponent> s_Decals = new();
        // the decals in hierarchy order: how decals stack (SetDecals), the same every time a scene is loaded
        static readonly List<ChiselDecalBaseComponent> s_Ordered = new();
        static bool s_OrderDirty = true;
        // Last synchronized state for each model.
        static readonly Dictionary<ChiselModelComponent, ModelState> s_Models = new();
        static readonly List<ChiselModelComponent> s_ModelList = new();
        static readonly HashSet<ChiselModelComponent> s_ModelSet = new();
        static readonly List<ChiselModelComponent> s_Stale = new();
        static readonly Dictionary<ulong, SurfaceDestinationFlags> s_MaterialFlags = new();
        // Cached until registration or material metadata changes.
        static readonly Dictionary<ChiselDecalBaseComponent, DecalState> s_DecalStates = new();
        static bool s_Dirty = true;
        // the decals that draw nothing as they're set (ChiselDecalBaseComponent.DrawsNothing), found again whenever a
        // decal changes
        static readonly List<ChiselDecalBaseComponent> s_DrawingNothing = new();
        // ChiselDecalStore.Version when the trees' decal counts were last compared with what was given them
        static int s_SeenDecalsVersion = -1;

        // The decal states split by how a move is found, made again whenever s_DecalStates changes (SplitStates):
        // the decals that follow their surfaces (trims, polygons, a box on every brush of a part), looked at one by one,
        static readonly List<DecalState> s_FollowingStates = new();
        // and the other box decals, whose transforms are read together (ReadBoxTransformsJob), in this order
        static readonly List<DecalState> s_BoxStates = new();
        static TransformAccessArray s_BoxTransforms;
        // each box decal's localToWorld at the last update, whether this update found it moved, and how many moved
        static NativeList<float4x4> s_BoxMatrices;
        static NativeList<byte> s_BoxMoved;
        static NativeArray<int> s_BoxMovedCount;
        static bool s_SplitDirty = true;

        sealed class DecalState
        {
            public ChiselModelComponent    parentModel;
            public Transform               transform;
            // transform.localToWorldMatrix at the last update
            public Matrix4x4               localToWorld;
            public ulong                   entityID;
            public ulong                   renderMaterial;
            public SurfaceDestinationFlags destinationFlags;
            public bool                    drawnWithOpaque;
            // Null targets apply to every surface.
            public ChiselDecalTarget[]     targets;
            // a trim decal (ChiselTrimDecals): its halves, worked out from its surfaces in every update
            public ChiselDecalComponent    trimDecal;
            public bool                    trimValid;
            public ChiselModelComponent    trimModel;
            public readonly List<ChiselDecalInstance> trimPieces = new();
            public readonly List<ChiselDecalTarget[]> trimTargets = new();
            // a polygon decal: where its surface has its corners now (ChiselSurfaceShapes.Resolve), in localToWorld's XY
            public ChiselPolygonDecalComponent polygonDecal;
            public readonly List<Vector2> corners = new();
            // a box decal on every brush of a part: its first target, and where its copies were at the last update
            public ChiselDecalSurfaceTarget everyPart;
            public readonly List<float4x4> copies = new();
        }

        sealed class ModelState
        {
            public CSGTree tree;
            // this update's model.transform.worldToLocalMatrix
            public Matrix4x4 worldToLocal;
            public readonly List<ChiselDecalInstance> decals = new();
            public readonly List<ChiselDecalTarget>   targets = new();
            public readonly List<ChiselDecalInstance> previous = new();
            public readonly List<ChiselDecalTarget>   previousTargets = new();
            public readonly List<float2>              outlines = new();
            public readonly List<float2>              previousOutlines = new();
        }

        static ChiselDecalManager()
        {
            // a decal's image can be a tile of its material's hotspot layout
            ChiselHotspotLayout.AnyChanged += _ => SetDirty();
            // the box decals' native containers are made again when needed
            Application.quitting += DisposeBoxes;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += DisposeBoxes;
            // the editor can close without raising Application.quitting
            UnityEditor.EditorApplication.quitting += DisposeBoxes;
#endif
        }

        static void DisposeBoxes()
        {
            if (s_BoxTransforms.isCreated) s_BoxTransforms.Dispose();
            if (s_BoxMatrices.IsCreated) s_BoxMatrices.Dispose();
            if (s_BoxMoved.IsCreated) s_BoxMoved.Dispose();
            if (s_BoxMovedCount.IsCreated) s_BoxMovedCount.Dispose();
            s_BoxTransforms = default;
            s_BoxMatrices = default;
            s_BoxMoved = default;
            s_BoxMovedCount = default;
            ForgetSplit();
        }

        // The split is made again at the next update; until then it refers to nothing, so a removed decal (and its model)
        // isn't kept loaded
        static void ForgetSplit()
        {
            s_BoxStates.Clear();
            s_FollowingStates.Clear();
            s_SplitDirty = true;
        }

        // Entering play mode without a domain reload keeps all of this: what was destroyed goes, the decals that are still
        // there stay registered (without a scene reload nothing registers them again), and everything is worked out again
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState()
        {
            s_Decals.RemoveWhere(decal => decal == null);
            s_Ordered.Clear();
            s_DrawingNothing.Clear();
            s_DecalStates.Clear();
            ForgetSplit();
            s_MaterialFlags.Clear();
            s_Stale.Clear();
            foreach (var model in s_Models.Keys)
            {
                if (model == null)
                    s_Stale.Add(model);
            }
            foreach (var model in s_Stale)
                s_Models.Remove(model);
            s_Stale.Clear();
            s_Dirty = s_OrderDirty = true;
        }

        public static void Register(ChiselDecalBaseComponent decal)
        {
            if (decal != null && s_Decals.Add(decal))
                s_Dirty = s_OrderDirty = true;
        }

        public static void Unregister(ChiselDecalBaseComponent decal)
        {
            if (s_Decals.Remove(decal))
                s_Dirty = s_OrderDirty = true;
            // nothing keeps a removed decal (or its material) loaded
            s_Ordered.Remove(decal);
            s_DrawingNothing.Remove(decal);
            if (s_DecalStates.Remove(decal))
                ForgetSplit();
        }

        /// <summary>The hierarchy changed: the decals may be in another order.</summary>
        public static void HierarchyChanged()
        {
            s_OrderDirty = true;
        }

        // Scene by scene, then by the sibling indices from the scene's root down
        static void Order()
        {
            s_Ordered.Clear();
            var keys = new List<(string scene, int[] path, ChiselDecalBaseComponent decal)>(s_Decals.Count);
            var path = new List<int>(16);
            foreach (var decal in s_Decals)
            {
                if (decal == null)
                    continue;
                path.Clear();
                for (var transform = decal.transform; transform != null; transform = transform.parent)
                    path.Add(transform.GetSiblingIndex());
                path.Reverse();
                keys.Add((decal.gameObject.scene.path, path.ToArray(), decal));
            }
            keys.Sort((a, b) =>
            {
                var scene = string.CompareOrdinal(a.scene, b.scene);
                if (scene != 0)
                    return scene;
                for (int i = 0; i < a.path.Length && i < b.path.Length; i++)
                {
                    if (a.path[i] != b.path[i])
                        return a.path[i].CompareTo(b.path[i]);
                }
                return a.path.Length.CompareTo(b.path.Length);
            });
            foreach (var key in keys)
                s_Ordered.Add(key.decal);
        }

        /// <summary>Makes the next update look at every decal again.</summary>
        public static void SetDirty()
        {
            s_Dirty = true;
            s_MaterialFlags.Clear();
        }

        public static int DecalCount => s_Decals.Count;

        /// <summary>The decals that draw nothing as they're set, as of the last update</summary>
        public static IReadOnlyList<ChiselDecalBaseComponent> DecalsDrawingNothing => s_DrawingNothing;

        /// <summary>
        /// Synchronizes changed decal state. Transform changes are detected on every call.
        /// </summary>
        public static void Update()
        {
            Profiler.BeginSample("ChiselDecalManager.Update");
            try
            {
                // only a moved decal or model goes unannounced: anything else sets s_Dirty
                var changed = false;
                s_ModelList.Clear();
                s_ModelSet.Clear();
                foreach (var model in ChiselModelManager.Instance.Models)
                {
                    if (model != null && model.isActiveAndEnabled && model.Node.Valid && s_ModelSet.Add(model))
                        s_ModelList.Add(model);
                }

                // Forget models that are gone
                s_Stale.Clear();
                foreach (var pair in s_Models)
                {
                    if (pair.Key == null || !s_ModelSet.Contains(pair.Key))
                        s_Stale.Add(pair.Key);
                }
                foreach (var model in s_Stale)
                    s_Models.Remove(model);

                if (s_Decals.Count == 0 && s_Models.Count == 0)
                {
                    s_DrawingNothing.Clear();
                    s_Dirty = false;
                    return;
                }

                // a tree's decal count changes only when the decal store's version does
                var countsMayDiffer = ChiselDecalStore.Version != s_SeenDecalsVersion;
                s_SeenDecalsVersion = ChiselDecalStore.Version;
                foreach (var model in s_ModelList)
                {
                    if (!s_Models.TryGetValue(model, out var state))
                    {
                        state = new ModelState();
                        s_Models.Add(model, state);
                    }
                    // A rebuilt tree may reuse a handle, so also compare its decal count.
                    if (state.tree != model.Node || (countsMayDiffer && state.tree.GetDecalCount() != state.previous.Count))
                    {
                        state.tree = model.Node;
                        state.previous.Clear();
                        s_Dirty = true;
                    }
                    var worldToLocal = model.transform.worldToLocalMatrix;
                    if (!worldToLocal.Equals(state.worldToLocal))
                    {
                        state.worldToLocal = worldToLocal;
                        changed = true;
                    }
                }

                if (s_Dirty || s_OrderDirty)
                {
                    Order();
                    s_OrderDirty = false;
                    changed = true;

                    // also when the hierarchy changed: a polygon decal's brush may be gone
                    s_DrawingNothing.Clear();
                    foreach (var decal in s_Ordered)
                    {
                        if (decal != null && decal.isActiveAndEnabled && decal.DrawsNothing)
                            s_DrawingNothing.Add(decal);
                    }
                }

                if (s_Dirty)
                {
                    s_DecalStates.Clear();
                    ForgetSplit();
                    foreach (var decal in s_Ordered)
                    {
                        // a trim's edge is looked for again below, only when it has a material
                        if (decal is ChiselDecalComponent trim)
                            SetTrimEdgeMissing(trim, false);
                        if (decal == null || decal.Material == null)
                            continue;
                        var boxDecal = decal as ChiselDecalComponent;
                        if (boxDecal != null && boxDecal.Shape == ChiselDecalShape.Trim)
                        {
                            s_DecalStates[decal] = new DecalState
                            {
                                transform        = decal.transform,
                                entityID         = EntityId.ToULong(decal.GetEntityId()),
                                renderMaterial   = EntityId.ToULong(decal.Material.GetEntityId()),
                                destinationFlags = GetDestinationFlags(decal.Material),
                                drawnWithOpaque  = DrawnWithOpaque(decal.Material),
                                trimDecal        = boxDecal
                            };
                            continue;
                        }
                        // A box decal's target is its first; the rest are a trim's, kept for switching back
                        ChiselDecalTarget[] targets = null;
                        if (decal.Targets.Count > 0)
                        {
                            var target = decal.Targets[0];
                            // Limited to a surface that is gone: it draws nothing
                            if (target.brush == null)
                                continue;
                            targets = new[]
                            {
                                new ChiselDecalTarget
                                {
                                    brushEntityID = EntityId.ToULong(target.brush.GetEntityId()),
                                    surfaceIndex  = target.surfaceIndex
                                }
                            };
                        }
                        s_DecalStates[decal] = new DecalState
                        {
                            parentModel      = decal.GetComponentInParent<ChiselModelComponent>(),
                            transform        = decal.transform,
                            entityID         = EntityId.ToULong(decal.GetEntityId()),
                            renderMaterial   = EntityId.ToULong(decal.Material.GetEntityId()),
                            destinationFlags = GetDestinationFlags(decal.Material),
                            drawnWithOpaque  = DrawnWithOpaque(decal.Material),
                            targets          = targets,
                            polygonDecal     = decal as ChiselPolygonDecalComponent,
                            everyPart        = boxDecal != null && boxDecal.OnEveryPart ? boxDecal.Targets[0] : default
                        };
                    }
                }

                if (s_SplitDirty)
                    SplitStates();
                if (ReadBoxMoves())
                    changed = true;
                foreach (var decalState in s_FollowingStates)
                {
                    // a trim decal follows its surfaces, which nothing announces either
                    if (decalState.trimDecal != null && UpdateTrim(decalState))
                        changed = true;
                    // so does a box decal on every brush of a part: the brushes move, come and go with the generator
                    if (decalState.everyPart.part.all)
                    {
                        ChiselTrimDecals.CopiesOnEveryPart(decalState.everyPart, s_Copies);
                        if (!Same(s_Copies, decalState.copies))
                        {
                            decalState.copies.Clear();
                            decalState.copies.AddRange(s_Copies);
                            changed = true;
                        }
                    }
                    if (decalState.transform == null)
                        continue;
                    var localToWorld = decalState.transform.localToWorldMatrix;
                    // a polygon decal follows its surface: its plane, and the edges its corners are on
                    if (decalState.polygonDecal != null)
                    {
                        ChiselSurfaceShapes.Resolve(decalState.polygonDecal, out localToWorld, s_Corners);
                        if (!SameCorners(s_Corners, decalState.corners))
                        {
                            decalState.corners.Clear();
                            decalState.corners.AddRange(s_Corners);
                            changed = true;
                        }
                    }
                    if (!localToWorld.Equals(decalState.localToWorld))
                    {
                        decalState.localToWorld = localToWorld;
                        changed = true;
                    }
                }

                if (!changed && !s_Dirty)
                    return;

                foreach (var model in s_ModelList)
                {
                    var state = s_Models[model];
                    state.decals.Clear();
                    state.targets.Clear();
                    state.outlines.Clear();
                }

                foreach (var decal in s_Ordered)
                {
                    if (decal == null || !decal.isActiveAndEnabled ||
                        !s_DecalStates.TryGetValue(decal, out var decalState))
                        continue;
                    if (decalState.trimDecal != null)
                    {
                        if (decalState.trimValid && s_Models.TryGetValue(decalState.trimModel, out var trimModelState))
                        {
                            for (int p = 0; p < decalState.trimPieces.Count; p++)
                                Add(trimModelState, decalState, decalState.trimPieces[p], decalState.trimTargets[p]);
                        }
                        continue;
                    }
                    if (decalState.parentModel != null)
                    {
                        if (s_Models.TryGetValue(decalState.parentModel, out var state))
                            AddBox(state, decal, decalState);
                        continue;
                    }
                    var scene = decal.gameObject.scene;
                    foreach (var model in s_ModelList)
                    {
                        if (model.gameObject.scene == scene)
                        {
                            var state = s_Models[model];
                            AddBox(state, decal, decalState);
                        }
                    }
                }

                foreach (var model in s_ModelList)
                {
                    var state = s_Models[model];
                    if (!s_Dirty && Same(state.decals, state.previous) && Same(state.targets, state.previousTargets) &&
                        Same(state.outlines, state.previousOutlines))
                        continue;
                    var decals   = new NativeArray<ChiselDecalInstance>(state.decals.Count, Allocator.Temp);
                    var targets  = new NativeArray<ChiselDecalTarget>(state.targets.Count, Allocator.Temp);
                    var outlines = new NativeArray<float2>(state.outlines.Count, Allocator.Temp);
                    try
                    {
                        for (int i = 0; i < state.decals.Count; i++)
                        {
                            decals[i] = state.decals[i];
                            ChiselDecalFades.Register(state.decals[i]);
                        }
                        for (int i = 0; i < state.targets.Count; i++)
                            targets[i] = state.targets[i];
                        for (int i = 0; i < state.outlines.Count; i++)
                            outlines[i] = state.outlines[i];
                        state.tree.SetDecals(decals, targets, outlines);
                    }
                    finally
                    {
                        decals.Dispose();
                        targets.Dispose();
                        outlines.Dispose();
                    }
                    state.previous.Clear();
                    state.previous.AddRange(state.decals);
                    state.previousTargets.Clear();
                    state.previousTargets.AddRange(state.targets);
                    state.previousOutlines.Clear();
                    state.previousOutlines.AddRange(state.outlines);
                }
                // what this update gave the trees moved the version, and is what they have now
                s_SeenDecalsVersion = ChiselDecalStore.Version;
                s_Dirty = false;
            }
            finally
            {
                // Do not retain temporary model references between updates.
                s_ModelList.Clear();
                s_ModelSet.Clear();
                s_Stale.Clear();
                Profiler.EndSample();
            }
        }

        static void SplitStates()
        {
            s_FollowingStates.Clear();
            s_BoxStates.Clear();
            foreach (var state in s_DecalStates.Values)
            {
                if (state.trimDecal != null || state.polygonDecal != null || state.everyPart.part.all)
                    s_FollowingStates.Add(state);
                else if (state.transform != null)
                    s_BoxStates.Add(state);
            }

            if (!s_BoxMatrices.IsCreated)
            {
                s_BoxMatrices   = new NativeList<float4x4>(Allocator.Persistent);
                s_BoxMoved      = new NativeList<byte>(Allocator.Persistent);
                s_BoxMovedCount = new NativeArray<int>(1, Allocator.Persistent);
            }
            var transforms = new Transform[s_BoxStates.Count];
            s_BoxMatrices.Clear();
            for (int i = 0; i < s_BoxStates.Count; i++)
            {
                transforms[i] = s_BoxStates[i].transform;
                s_BoxMatrices.Add(s_BoxStates[i].localToWorld);
            }
            s_BoxMoved.Resize(s_BoxStates.Count, NativeArrayOptions.ClearMemory);
            if (s_BoxTransforms.isCreated)
                s_BoxTransforms.SetTransforms(transforms);
            else
                s_BoxTransforms = new TransformAccessArray(transforms);
            s_SplitDirty = false;
        }

        // The box decals that moved since the last update get their new localToWorld; true when any did
        static bool ReadBoxMoves()
        {
            if (s_BoxStates.Count == 0)
                return false;
            s_BoxMovedCount[0] = 0;
            new ReadBoxTransformsJob
            {
                matrices   = s_BoxMatrices.AsArray(),
                moved      = s_BoxMoved.AsArray(),
                movedCount = s_BoxMovedCount
            }.RunReadOnly(s_BoxTransforms);
            if (s_BoxMovedCount[0] == 0)
                return false;
            var matrices = s_BoxMatrices.AsArray();
            var moved    = s_BoxMoved.AsArray();
            for (int i = 0; i < s_BoxStates.Count; i++)
            {
                if (moved[i] != 0)
                    s_BoxStates[i].localToWorld = matrices[i];
            }
            return true;
        }

        // Each transform's localToWorldMatrix (the same as Transform.localToWorldMatrix), compared with the one before as
        // Matrix4x4.Equals does; run on the calling thread, one transform after another
        [BurstCompile]
        struct ReadBoxTransformsJob : IJobParallelForTransform
        {
            public NativeArray<float4x4> matrices;
            public NativeArray<byte>     moved;
            [NativeDisableParallelForRestriction] public NativeArray<int> movedCount;

            public void Execute(int index, TransformAccess transform)
            {
                moved[index] = 0;
                if (!transform.isValid)
                    return;
                float4x4 localToWorld = transform.localToWorldMatrix;
                if (Same(localToWorld.c0, matrices[index].c0) && Same(localToWorld.c1, matrices[index].c1) &&
                    Same(localToWorld.c2, matrices[index].c2) && Same(localToWorld.c3, matrices[index].c3))
                    return;
                matrices[index] = localToWorld;
                moved[index] = 1;
                movedCount[0]++;
            }

            // as float.Equals: equal values, or both NaN
            static bool Same(float4 a, float4 b) { return math.all((a == b) | (math.isnan(a) & math.isnan(b))); }
        }

        /// <summary>Whether a trim decal's halves are no longer what the last update gave its tree (its surfaces changed since)</summary>
        public static bool TrimsChanged()
        {
            foreach (var state in s_DecalStates.Values)
            {
                if (state.trimDecal == null)
                    continue;
                var valid = ChiselTrimDecals.TryDescribe(state.trimDecal, state.entityID, state.renderMaterial, state.destinationFlags,
                                                         out var model, s_TrimHalves, out _, out _);
                if (valid != state.trimValid || (valid && !SameTrim(state, model)))
                    return true;
            }
            return false;
        }

        static readonly List<ChiselTrimDecals.Half> s_TrimHalves = new();

        static bool SameTrim(DecalState state, ChiselModelComponent model)
        {
            if (model != state.trimModel || s_TrimHalves.Count != state.trimPieces.Count)
                return false;
            for (int p = 0; p < s_TrimHalves.Count; p++)
            {
                if (!s_TrimHalves[p].decal.Equals(state.trimPieces[p]) || !SameTargets(s_TrimHalves[p].targets, state.trimTargets[p]))
                    return false;
            }
            return true;
        }

        static bool SameTargets(ChiselDecalTarget[] a, ChiselDecalTarget[] b)
        {
            if (a == null || b == null)
                return a == b;
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (!a[i].Equals(b[i]))
                    return false;
            }
            return true;
        }

        // The trim decal's pieces now; true when they are not what they were
        static bool UpdateTrim(DecalState state)
        {
            var valid = ChiselTrimDecals.TryDescribe(state.trimDecal, state.entityID, state.renderMaterial, state.destinationFlags,
                                                     out var model, s_TrimHalves, out var edgeFrom, out var edgeTo);
            if (valid)
                KeepOnEdge(state.trimDecal.transform, model, edgeFrom, edgeTo);
            SetTrimEdgeMissing(state.trimDecal, !valid);
            if (valid == state.trimValid && (!valid || SameTrim(state, model)))
                return false;
            state.trimValid = valid;
            state.trimModel = model;
            state.trimPieces.Clear();
            state.trimTargets.Clear();
            foreach (var half in s_TrimHalves)
            {
                state.trimPieces.Add(half.decal);
                state.trimTargets.Add(half.targets);
            }
            return true;
        }

        // Its surfaces moving, which nothing announces, can make a trim draw nothing, or draw again
        static void SetTrimEdgeMissing(ChiselDecalComponent decal, bool missing)
        {
            if (decal == null || decal.trimEdgeMissing == missing)
                return;
            decal.trimEdgeMissing = missing;
            var drawsNothing = decal.isActiveAndEnabled && decal.DrawsNothing;
            var listed = s_DrawingNothing.Contains(decal);
            if (drawsNothing && !listed)
                s_DrawingNothing.Add(decal);
            else if (!drawsNothing && listed)
                s_DrawingNothing.Remove(decal);
        }

        // A trim decal's transform stays on its edge, at the point nearest to where it is (it can slide along it)
        static void KeepOnEdge(Transform transform, ChiselModelComponent model, Unity.Mathematics.float3 edgeFrom, Unity.Mathematics.float3 edgeTo)
        {
            var toWorld = model.transform.localToWorldMatrix;
            var start = toWorld.MultiplyPoint3x4(edgeFrom);
            var end   = toWorld.MultiplyPoint3x4(edgeTo);
            var edge  = end - start;
            var position = transform.position;
            var t = Mathf.Clamp01(Vector3.Dot(position - start, edge) / Mathf.Max(edge.sqrMagnitude, 1e-12f));
            var onEdge = start + edge * t;
            if ((onEdge - position).sqrMagnitude > 1e-10f)
                transform.position = onEdge;
        }

        static void Add(ModelState state, DecalState decalState, ChiselDecalInstance decal, ChiselDecalTarget[] targets)
        {
            // Nothing says whether it would be drawn before or after a surface at the same depth. It hides all it covers,
            // so it can be drawn in its place
            if (decal.settings.KeepsCut && decalState.drawnWithOpaque)
                decal.settings.transparent = false;
            if (targets != null)
            {
                decal.targetStart = state.targets.Count;
                decal.targetCount = targets.Length;
                state.targets.AddRange(targets);
            }
            state.decals.Add(decal);
        }

        static bool Same<T>(List<T> a, List<T> b) where T : struct, IEquatable<T>
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!a[i].Equals(b[i]))
                    return false;
            }
            return true;
        }

        static readonly List<ChiselDecalInstance> s_Tiles = new();
        static readonly List<Unity.Mathematics.float4x4> s_Copies = new();

        static readonly List<Vector2> s_Corners = new();

        static bool SameCorners(List<Vector2> a, List<Vector2> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        static void AddBox(ModelState state, ChiselDecalBaseComponent decal, DecalState decalState)
        {
            Describe(decal, decalState, state.worldToLocal, s_Tiles);
            // on every brush of a part: the same again on each of the others
            var copies = decalState.copies;
            var own = s_Tiles.Count;
            for (int c = 0; c < copies.Count; c++)
            {
                for (int t = 0; t < own; t++)
                {
                    var piece = (c + 1) * own + t;
                    if (piece >= ChiselTrimDecals.MaxPieces)
                        break;
                    var copy = s_Tiles[t];
                    copy.decalToTree = math.mul(copies[c], copy.decalToTree);
                    copy.entityID    = ChiselTrimDecals.PieceEntityID(decalState.entityID, piece);
                    s_Tiles.Add(copy);
                }
            }
            foreach (var tile in s_Tiles)
            {
                var described = tile;
                if (described.outlineCount > 0)
                {
                    described.outlineStart = state.outlines.Count;
                    foreach (var point in decalState.corners)
                        state.outlines.Add(point);
                }
                Add(state, decalState, described, decalState.targets);
            }
        }

        /// <summary>
        /// A box decal's instances in a model's space: one, its image repeated by wrapping the texture; or for a hotspot
        /// tile, which can't wrap, a piece of the box for every image, cut short at the box's sides (orthographic only: a
        /// perspective or omni-directional decal draws a tile once). A polygon decal is one instance, its whole material.
        /// </summary>
        static void Describe(ChiselDecalBaseComponent decal, DecalState decalState, Matrix4x4 modelWorldToLocal, List<ChiselDecalInstance> tiles)
        {
            tiles.Clear();
            // The tree's space is the model's own space
            var decalToTree = (float4x4)(modelWorldToLocal * decalState.localToWorld);
            var settings = decal.Settings;
            var boxDecal = decal as ChiselDecalComponent;
            var rect     = boxDecal != null ? boxDecal.ImageRect : ChiselDecalComponent.kWholeTexture;
            var instance = new ChiselDecalInstance
            {
                entityID         = decalState.entityID,
                decalToTree      = decalToTree,
                renderMaterial   = decalState.renderMaterial,
                destinationFlags = decalState.destinationFlags
            };
            // a polygon decal is one decal, its outline added with it (AddBox)
            if (decalState.polygonDecal != null)
            {
                settings.projection = ChiselDecalProjection.Polygon;
                instance.outlineCount = decalState.corners.Count;
            }

            if (rect == ChiselDecalComponent.kWholeTexture)
            {
                instance.settings = settings;
                tiles.Add(instance);
                return;
            }
            if (settings.projection != ChiselDecalProjection.Orthographic)
            {
                settings.uvScale  = rect.size;
                settings.uvOffset = rect.position;
                instance.settings = settings;
                tiles.Add(instance);
                return;
            }
            DescribeTile(instance, settings, rect, tiles);
        }

        // A hotspot tile on an orthographic box. As with a whole texture an image coordinate is uvOffset + uvScale * p, p
        // turned; where that passes a whole number the tile starts again, so the box is cut there.
        static void DescribeTile(ChiselDecalInstance instance, in ChiselDecalSettings settings, Rect rect, List<ChiselDecalInstance> tiles)
        {
            const float kMinScale = 1e-3f;
            // in images: a smaller part of one at the box's side isn't worth a piece
            const float kSliver   = 1e-4f;
            var scale = (float2)settings.uvScale;
            if (math.all(scale == float2.zero))
                scale = new float2(1);
            var mirrored = scale < 0;
            scale = math.select(new float2(1), new float2(-1), mirrored) * math.max(math.abs(scale), kMinScale);
            // whole images further is the same image
            var offset = math.frac(settings.uvOffset);
            var first  = math.floor(math.min(offset, offset + scale) + kSliver);
            var count  = math.max(math.ceil(math.max(offset, offset + scale) - kSliver) - first, 1);
            // as floats: an int could overflow
            if (count.x * count.y > ChiselTrimDecals.MaxPieces)
                return;

            var decalID = instance.entityID;
            var turns   = settings.imageTurns;
            var size    = math.abs(settings.size.xy);
            for (int y = 0, piece = 0; y < (int)count.y; y++)
            {
                for (int x = 0; x < (int)count.x; x++, piece++)
                {
                    // the piece's image, and where it starts and ends on the turned box
                    var step  = new float2(x, y);
                    var image = math.select(first + step, first + count - 1 - step, mirrored);
                    var start = math.select((math.select(image, image + 1, mirrored) - offset) / scale, 0, step == 0);
                    var end   = math.select((math.select(image + 1, image, mirrored) - offset) / scale, 1, step + 1 == count);
                    // the same on the box itself
                    var cornerA = ChiselDecalSettings.TurnImage(start, -turns);
                    var cornerB = ChiselDecalSettings.TurnImage(end,   -turns);
                    var low   = math.min(cornerA, cornerB);
                    var shown = math.max(cornerA, cornerB) - low;
                    ChiselDecalSettings.TurnMapping(shown, low, turns, out var pieceScale, out var pieceOffset);

                    var tile = settings;
                    tile.center.xy = settings.center.xy + size * (low + shown * 0.5f - 0.5f);
                    tile.size.xy   = size * shown;
                    tile.uvScale   = (float2)rect.size * scale * pieceScale;
                    tile.uvOffset  = (float2)rect.position + (float2)rect.size * (offset - image + scale * pieceOffset);
                    instance.entityID = ChiselTrimDecals.PieceEntityID(decalID, piece);
                    instance.settings = tile;
                    tiles.Add(instance);
                }
            }
        }

        // Whether a material is drawn among the opaque surfaces, in no fixed order with them
        static bool DrawnWithOpaque(Material material) => material.renderQueue < (int)UnityEngine.Rendering.RenderQueue.AlphaTest;

        /// <summary>Looks at the decals again when one's material changed in a way they depend on</summary>
        public static void RefreshMaterials()
        {
            foreach (var (decal, state) in s_DecalStates)
            {
                if (decal != null && decal.Material != null && DrawnWithOpaque(decal.Material) != state.drawnWithOpaque)
                {
                    SetDirty();
                    return;
                }
            }
        }

        // Resolve the same destination flags used by a brush surface.
        static SurfaceDestinationFlags GetDestinationFlags(Material material)
        {
            var id = EntityId.ToULong(material.GetEntityId());
            if (!s_MaterialFlags.TryGetValue(id, out var flags))
            {
                flags = ChiselSurface.Create(material).DestinationFlags;
                s_MaterialFlags.Add(id, flags);
            }
            return flags;
        }
    }
}
