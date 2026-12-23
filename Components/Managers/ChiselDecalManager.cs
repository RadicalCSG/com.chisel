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
        // the decals that changed since the last update, when not all of them have to be looked at again
        static readonly HashSet<ChiselDecalBaseComponent> s_ChangedDecals = new();
        // the states of the decals this update found changed or moved; one can be in it more than once
        static readonly List<DecalState> s_ChangedStates = new();
        // an update that failed may have lost what it found changed: the next one applies all decals
        static bool s_Unfinished;
        // how many times the last update described a decal, for the tests
        internal static int DescribedCount { get; private set; }
        // how many decals that follow surfaces the last update worked out again, for the tests
        internal static int FollowedCount { get; private set; }
        // the decals that draw nothing as they're set (ChiselDecalBaseComponent.DrawsNothing), found again whenever a
        // decal changes
        static readonly List<ChiselDecalBaseComponent> s_DrawingNothing = new();
        // ChiselDecalStore.Version when the trees' decal counts were last compared with what was applied to them
        static int s_SeenDecalsVersion = -1;

        // The decal states split by how a move is found, made again whenever s_DecalStates changes (SplitStates):
        // the decals that follow their surfaces (trims, polygons, a box on every brush of a part), worked out again when
        // one of their brushes changed (FindChangedSources),
        static readonly List<DecalState> s_FollowingStates = new();
        // and the other box decals. The transforms of all are read together (ReadBoxTransformsJob): these, then the others
        static readonly List<DecalState> s_BoxStates = new();
        static TransformAccessArray s_BoxTransforms;
        // The brushes the following decals are on, a decal's one after another, each with its state when it was last
        // compared and its decal. Gathered again when a decal is on other brushes
        static NativeList<NodeID>          s_SourceBrushes;
        static NativeList<BrushShapeState> s_SourceStates;
        static NativeList<int>             s_SourcesChanged;
        static readonly List<DecalState>   s_SourceOwners = new();
        static readonly List<NodeID>       s_Sources = new();
        static readonly List<CSGTreeBrush> s_SourceParts = new();
        static bool s_SourcesDirty = true;
        // each decal's localToWorld at the last update, which ones this update found moved, and how many
        static NativeList<float4x4> s_BoxMatrices;
        static NativeList<int> s_BoxMoved;
        static NativeArray<int> s_BoxMovedCount;
        static bool s_SplitDirty = true;

        // Where a decal's instances are in a model's list
        struct Placement
        {
            public ModelState model;
            public int        first;
            public int        count;
        }

        sealed class DecalState
        {
            public ChiselDecalBaseComponent decal;
            // one for each model that has it
            public readonly List<Placement> placements = new();
            // what it was last described from besides its transform: both depend on its material's metadata
            public bool                     described;
            public ChiselDecalSettings      settings;
            public Rect                     imageRect;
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
            // a trim decal (ChiselTrimDecals): its halves, worked out from its surfaces
            public ChiselDecalComponent    trimDecal;
            public bool                    trimValid;
            public ChiselModelComponent    trimModel;
            public readonly List<ChiselDecalInstance> trimPieces = new();
            public readonly List<ChiselDecalTarget[]> trimTargets = new();
            // a polygon decal: where its surface has its points now (ChiselSurfaceShapes.Resolve), in localToWorld's XY, and
            // the edges round the shape it had at shapeVersion
            public bool                       hasSides;     // on a side of a 2D shape, which its points can renumber
            public ChiselPolygonDecalComponent polygonDecal;
            public readonly List<Vector2>  corners    = new();
            public readonly List<float2x2> shapeEdges = new();
            public int shapeVersion;
            // a box decal on every brush of a part: its first target, and where its copies were at the last update
            public ChiselDecalSurfaceTarget everyPart;
            public readonly List<float4x4> copies = new();

            // Of a decal that follows its surfaces: whether it, or something it is worked out from, changed since it was
            public bool lookAgain = true;
            // the brushes it is worked out from
            public readonly List<NodeID> sources = new();
            // not all of them were there: nothing says when they are, so it is worked out in every update
            public bool sourceMissing;
            // also from how many brushes a generator has and their order,
            public bool fromParts;
            // and from which of their surfaces are drawn
            public bool fromDrawn;
        }

        sealed class ModelState
        {
            public CSGTree tree;
            // this update's model.transform.worldToLocalMatrix
            public Matrix4x4 worldToLocal;
            // CSGTree.StructureVersion, and the tree's number of updates, when its brushes were last compared
            public ulong structureVersion;
            public int   updateCount;
            // what was applied to the tree, when applied is set
            public List<ChiselDecalInstance> decals = new();
            public List<ChiselDecalTarget>   targets = new();
            public List<float2x2>            shapeEdges = new();
            public bool applied;
            // whether the lists before these were applied
            public bool previousApplied;
            // the lists before these, to compare with while they are made again
            public List<ChiselDecalInstance> previous = new();
            public List<ChiselDecalTarget>   previousTargets = new();
            public List<float2x2>            previousShapeEdges = new();
            // the decals that changed in this update, as indices into decals
            public readonly List<int> changed = new();

            public void StartAgain()
            {
                (decals, previous)          = (previous, decals);
                (targets, previousTargets)  = (previousTargets, targets);
                (shapeEdges, previousShapeEdges) = (previousShapeEdges, shapeEdges);
                decals.Clear();
                targets.Clear();
                shapeEdges.Clear();
                previousApplied = applied;
                applied = false;
            }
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
            if (s_SourceBrushes.IsCreated) s_SourceBrushes.Dispose();
            if (s_SourceStates.IsCreated) s_SourceStates.Dispose();
            if (s_SourcesChanged.IsCreated) s_SourcesChanged.Dispose();
            s_SourceBrushes = default;
            s_SourceStates = default;
            s_SourcesChanged = default;
            ForgetSplit();
        }

        // The split is made again at the next update; until then it refers to nothing, so a removed decal (and its model)
        // isn't kept loaded
        static void ForgetSplit()
        {
            s_BoxStates.Clear();
            s_FollowingStates.Clear();
            s_SourceOwners.Clear();
            s_SplitDirty = s_SourcesDirty = true;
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
            s_ChangedDecals.Clear();
            s_ChangedStates.Clear();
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
            s_ChangedDecals.Remove(decal);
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

        /// <summary>Makes the next update look at one decal again: something of it changed, but not its place in the
        /// hierarchy. The cost doesn't depend on how many other decals there are.</summary>
        public static void SetDirty(ChiselDecalBaseComponent decal)
        {
            // one that isn't registered is looked at when it is
            if (!s_Dirty && s_Decals.Contains(decal))
                s_ChangedDecals.Add(decal);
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
                // only a moved decal or model goes unannounced: anything else sets s_Dirty, or is in s_ChangedDecals.
                // All of the models' lists are made again for a moved model, or decals that came, went or stack otherwise;
                // otherwise only the decals that changed are described again
                var all = s_Unfinished;
                s_Unfinished = true;
                DescribedCount = 0;
                FollowedCount = 0;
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
                    s_ChangedDecals.Clear();
                    s_DrawingNothing.Clear();
                    s_Dirty = false;
                    s_Unfinished = false;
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
                    if (state.tree != model.Node || (countsMayDiffer && state.tree.GetDecalCount() != state.decals.Count))
                    {
                        state.tree = model.Node;
                        state.applied = false;
                        s_Dirty = true;
                    }
                    var worldToLocal = model.transform.worldToLocalMatrix;
                    if (!worldToLocal.Equals(state.worldToLocal))
                    {
                        state.worldToLocal = worldToLocal;
                        all = true;
                    }
                }

                foreach (var decal in s_ChangedDecals)
                {
                    if (s_Dirty)
                        break;
                    if (!LookAgain(decal))
                        SetDirty();
                }
                s_ChangedDecals.Clear();

                if (s_Dirty || s_OrderDirty)
                {
                    Order();
                    s_OrderDirty = false;
                    all = true;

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
                        var state = new DecalState();
                        if (TryLookAt(decal, state))
                            s_DecalStates[decal] = state;
                    }
                }

                if (s_SplitDirty)
                    SplitStates();
                ReadBoxMoves();
                FindChangedSources();
                foreach (var decalState in s_FollowingStates)
                {
                    if (!all && !decalState.lookAgain && !decalState.sourceMissing)
                        continue;
                    FollowedCount++;
                    FindSources(decalState);
                    var changed = false;
                    // the points of its brush's shape changed: its surface is still the same side
                    if (decalState.hasSides && decalState.decal.FollowSides())
                    {
                        changed = true;
                        if (decalState.targets != null)
                            decalState.targets = new[] { new ChiselDecalTarget { brushEntityID = decalState.targets[0].brushEntityID, surfaceIndex = decalState.decal.Targets[0].surfaceIndex } };
                        if (decalState.everyPart.brush != null)
                            decalState.everyPart = decalState.decal.Targets[0];
                    }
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
                    if (decalState.transform != null)
                    {
                        var localToWorld = decalState.transform.localToWorldMatrix;
                        // a polygon decal follows its surface: its plane, and the edges its points are on
                        if (decalState.polygonDecal != null)
                        {
                            ChiselSurfaceShapes.Resolve(decalState.polygonDecal, out localToWorld, s_Corners);
                            if (UpdateShapeParts(decalState))
                                changed = true;
                        }
                        if (!localToWorld.Equals(decalState.localToWorld))
                        {
                            decalState.localToWorld = localToWorld;
                            changed = true;
                        }
                    }
                    if (changed)
                        s_ChangedStates.Add(decalState);
                    decalState.lookAgain = false;
                }
                if (s_SourcesDirty)
                    GatherSources();

                if (!all && !s_Dirty && s_ChangedStates.Count == 0)
                {
                    s_Unfinished = false;
                    return;
                }

                if (all || s_Dirty || !ApplyChangedDecals())
                    ApplyAllDecals();
                // what this update gave the trees moved the version, and is what they have now
                s_SeenDecalsVersion = ChiselDecalStore.Version;
                s_Dirty = false;
                s_Unfinished = false;
            }
            finally
            {
                // Do not retain temporary model references between updates.
                s_ModelList.Clear();
                s_ModelSet.Clear();
                s_Stale.Clear();
                s_ChangedStates.Clear();
                Profiler.EndSample();
            }
        }

        // Every decal of every model described again, and applied to the models' trees that don't have them like that
        static void ApplyAllDecals()
        {
            foreach (var model in s_ModelList)
                s_Models[model].StartAgain();

            foreach (var decal in s_Ordered)
            {
                if (decal == null || !s_DecalStates.TryGetValue(decal, out var decalState))
                    continue;
                decalState.placements.Clear();
                if (!decal.isActiveAndEnabled)
                    continue;
                if (decalState.trimDecal != null)
                {
                    if (decalState.trimValid && s_Models.TryGetValue(decalState.trimModel, out var trimModelState))
                        Place(trimModelState, decalState);
                    continue;
                }
                if (decalState.parentModel != null)
                {
                    if (s_Models.TryGetValue(decalState.parentModel, out var state))
                        Place(state, decalState);
                    continue;
                }
                var scene = decal.gameObject.scene;
                foreach (var model in s_ModelList)
                {
                    if (model.gameObject.scene == scene)
                        Place(s_Models[model], decalState);
                }
            }

            foreach (var model in s_ModelList)
            {
                var state = s_Models[model];
                if (!s_Dirty && state.previousApplied && Same(state.decals, state.previous) &&
                    Same(state.targets, state.previousTargets) && Same(state.shapeEdges, state.previousShapeEdges))
                {
                    state.applied = true;
                    continue;
                }
                var decals   = new NativeArray<ChiselDecalInstance>(state.decals.Count, Allocator.Temp);
                var targets  = new NativeArray<ChiselDecalTarget>(state.targets.Count, Allocator.Temp);
                var edges    = new NativeArray<float2x2>(state.shapeEdges.Count, Allocator.Temp);
                try
                {
                    for (int i = 0; i < state.decals.Count; i++)
                    {
                        decals[i] = state.decals[i];
                        ChiselDecalFades.Register(state.decals[i]);
                    }
                    for (int i = 0; i < state.targets.Count; i++)
                        targets[i] = state.targets[i];
                    for (int i = 0; i < state.shapeEdges.Count; i++)
                        edges[i] = state.shapeEdges[i];
                    state.tree.SetDecals(decals, targets, edges);
                }
                finally
                {
                    decals.Dispose();
                    targets.Dispose();
                    edges.Dispose();
                }
                state.applied = true;
            }
        }

        // Only the decals of s_ChangedStates described again, and applied to the trees that have them. False when that isn't
        // enough (a decal has more or fewer instances than it had, or is on other surfaces): then all have to be applied
        static bool ApplyChangedDecals()
        {
            foreach (var model in s_ModelList)
            {
                var state = s_Models[model];
                if (!state.applied)
                    return false;
                state.changed.Clear();
            }
            foreach (var decalState in s_ChangedStates)
            {
                if (!DescribeAgain(decalState))
                    return false;
            }
            foreach (var model in s_ModelList)
            {
                var state = s_Models[model];
                if (state.changed.Count > 0 && !ApplyChanged(state))
                    return false;
            }
            return true;
        }

        static bool ApplyChanged(ModelState state)
        {
            var count     = state.changed.Count;
            var edgeCount = 0;
            foreach (var index in state.changed)
                edgeCount += state.decals[index].edgeCount;
            var decals    = new NativeArray<ChiselDecalInstance>(count, Allocator.Temp);
            var sequences = new NativeArray<int>(count, Allocator.Temp);
            var edges     = new NativeArray<float2x2>(edgeCount, Allocator.Temp);
            try
            {
                var next = 0;
                for (int i = 0; i < count; i++)
                {
                    var decal = state.decals[state.changed[i]];
                    ChiselDecalFades.Register(decal);
                    var start = decal.edgeStart;
                    decal.edgeStart = next;
                    for (int p = 0; p < decal.edgeCount; p++)
                        edges[next++] = state.shapeEdges[start + p];
                    decals[i]    = decal;
                    sequences[i] = state.changed[i];
                }
                state.applied = ChiselDecalStore.UpdateDecals(state.tree, sequences, decals, edges);
            }
            finally
            {
                decals.Dispose();
                sequences.Dispose();
                edges.Dispose();
            }
            return state.applied;
        }

        // A decal's instances replaced in the lists of the models that have it, and noted as changed there
        static bool DescribeAgain(DecalState decalState)
        {
            if (decalState.decal == null || !decalState.decal.isActiveAndEnabled)
                return false;
            if (decalState.trimDecal != null)
            {
                // on another model's surfaces, or drawn now and not before, or the other way round
                ModelState trimModel = null;
                if (decalState.trimValid)
                    s_Models.TryGetValue(decalState.trimModel, out trimModel);
                if (decalState.placements.Count != (trimModel != null ? 1 : 0) ||
                    (trimModel != null && decalState.placements[0].model != trimModel))
                    return false;
            }
            foreach (var placement in decalState.placements)
            {
                var state = placement.model;
                DescribeIn(state, decalState);
                if (s_Tiles.Count != placement.count)
                    return false;
                for (int t = 0; t < s_Tiles.Count; t++)
                {
                    var index   = placement.first + t;
                    var before  = state.decals[index];
                    var decal   = s_Tiles[t];
                    var targets = TargetsOf(decalState, t);
                    if (decal.edgeCount != before.edgeCount || (targets != null ? targets.Length : 0) != before.targetCount)
                        return false;
                    for (int i = 0; i < before.targetCount; i++)
                    {
                        if (!targets[i].Equals(state.targets[before.targetStart + i]))
                            return false;
                    }
                    decal.targetStart  = before.targetStart;
                    decal.targetCount  = before.targetCount;
                    decal.edgeStart = before.edgeStart;
                    var changed = !decal.Equals(before);
                    for (int p = 0; p < decal.edgeCount; p++)
                    {
                        var edge = decalState.shapeEdges[p];
                        if (edge.Equals(state.shapeEdges[decal.edgeStart + p]))
                            continue;
                        state.applied = false;
                        state.shapeEdges[decal.edgeStart + p] = edge;
                        changed = true;
                    }
                    if (!changed)
                        continue;
                    // until its tree has them
                    state.applied = false;
                    state.decals[index] = decal;
                    state.changed.Add(index);
                }
            }
            return true;
        }

        // What a decal's state holds besides where it is; false when it has nothing to draw
        static bool TryLookAt(ChiselDecalBaseComponent decal, DecalState state)
        {
            // a trim's edge is looked for again by the update, only when it has a material
            if (decal is ChiselDecalComponent trim)
                SetTrimEdgeMissing(trim, false);
            if (decal == null || decal.Material == null)
                return false;
            var boxDecal = decal as ChiselDecalComponent;
            state.decal            = decal;
            state.transform        = decal.transform;
            state.entityID         = EntityId.ToULong(decal.GetEntityId());
            state.renderMaterial   = EntityId.ToULong(decal.Material.GetEntityId());
            state.destinationFlags = GetDestinationFlags(decal.Material);
            state.drawnWithOpaque  = DrawnWithOpaque(decal.Material);
            state.parentModel      = null;
            state.targets          = null;
            state.trimDecal        = null;
            state.polygonDecal     = null;
            decal.FollowSides();
            state.hasSides         = decal.HasSides;
            state.everyPart        = default;
            if (boxDecal != null && boxDecal.Shape == ChiselDecalShape.Trim)
            {
                state.trimDecal = boxDecal;
                return true;
            }
            // A box decal's target is its first; the rest are a trim's, kept for switching back
            if (decal.Targets.Count > 0)
            {
                var target = decal.Targets[0];
                // Limited to a surface that is gone: it draws nothing
                if (target.brush == null)
                    return false;
                state.targets = new[]
                {
                    new ChiselDecalTarget
                    {
                        brushEntityID = EntityId.ToULong(target.brush.GetEntityId()),
                        surfaceIndex  = target.surfaceIndex
                    }
                };
            }
            state.parentModel  = decal.GetComponentInParent<ChiselModelComponent>();
            state.polygonDecal = decal as ChiselPolygonDecalComponent;
            state.everyPart    = boxDecal != null && boxDecal.OnEveryPart ? boxDecal.Targets[0] : default;
            return true;
        }

        // Looks at one changed decal again. False when all have to be: it draws something now and didn't before (or the other
        // way round), is found moved another way, belongs to another model, or its material changed for other decals too
        static bool LookAgain(ChiselDecalBaseComponent decal)
        {
            if (decal == null || !decal.isActiveAndEnabled)
                return false;
            var material = decal.Material;
            if (material != null)
                s_MaterialFlags.Remove(EntityId.ToULong(material.GetEntityId()));
            var known = s_DecalStates.TryGetValue(decal, out var state);
            if (!known)
                state = new DecalState();
            var follows  = Follows(state);
            var model    = state.parentModel;
            var drawnAs  = state.renderMaterial;
            var flags    = state.destinationFlags;
            var isTrim   = state.trimDecal != null;
            var draws    = TryLookAt(decal, state);
            ListIfDrawingNothing(decal);
            if (draws != known)
                return false;
            if (!draws)
                return true;
            if (follows != Follows(state) || isTrim != (state.trimDecal != null) || model != state.parentModel ||
                (drawnAs == state.renderMaterial && flags != state.destinationFlags))
                return false;
            state.lookAgain = true;
            s_ChangedStates.Add(state);
            return true;
        }

        // Whether a decal follows its surfaces (s_FollowingStates)
        static bool Follows(DecalState state) => state.trimDecal != null || state.polygonDecal != null || state.everyPart.part.all || state.hasSides;

        static void SplitStates()
        {
            s_FollowingStates.Clear();
            s_BoxStates.Clear();
            foreach (var state in s_DecalStates.Values)
            {
                if (Follows(state))
                    s_FollowingStates.Add(state);
                else if (state.transform != null)
                    s_BoxStates.Add(state);
            }

            if (!s_BoxMatrices.IsCreated)
            {
                s_BoxMatrices   = new NativeList<float4x4>(Allocator.Persistent);
                s_BoxMoved      = new NativeList<int>(Allocator.Persistent);
                s_BoxMovedCount = new NativeArray<int>(1, Allocator.Persistent);
            }
            var transforms = new Transform[s_BoxStates.Count + s_FollowingStates.Count];
            s_BoxMatrices.Clear();
            for (int i = 0; i < transforms.Length; i++)
            {
                var state = i < s_BoxStates.Count ? s_BoxStates[i] : s_FollowingStates[i - s_BoxStates.Count];
                transforms[i] = state.transform;
                s_BoxMatrices.Add(state.localToWorld);
            }
            s_BoxMoved.Resize(transforms.Length, NativeArrayOptions.ClearMemory);
            if (s_BoxTransforms.isCreated)
                s_BoxTransforms.SetTransforms(transforms);
            else
                s_BoxTransforms = new TransformAccessArray(transforms);
            s_SplitDirty = false;
        }

        // The box decals that moved since the last update get their new localToWorld, and are noted as changed; the others
        // are worked out again
        static void ReadBoxMoves()
        {
            if (s_BoxMatrices.Length == 0)
                return;
            s_BoxMovedCount[0] = 0;
            new ReadBoxTransformsJob
            {
                matrices   = s_BoxMatrices.AsArray(),
                moved      = s_BoxMoved.AsArray(),
                movedCount = s_BoxMovedCount
            }.RunReadOnly(s_BoxTransforms);
            var movedCount = s_BoxMovedCount[0];
            for (int i = 0; i < movedCount; i++)
            {
                var index = s_BoxMoved[i];
                if (index >= s_BoxStates.Count)
                {
                    s_FollowingStates[index - s_BoxStates.Count].lookAgain = true;
                    continue;
                }
                var state = s_BoxStates[index];
                state.localToWorld = s_BoxMatrices[index];
                s_ChangedStates.Add(state);
            }
        }

        // Each transform's localToWorldMatrix (the same as Transform.localToWorldMatrix), compared with the one before as
        // Matrix4x4.Equals does; run on the calling thread, one transform after another
        [BurstCompile]
        struct ReadBoxTransformsJob : IJobParallelForTransform
        {
            public NativeArray<float4x4> matrices;
            // the moved transforms, movedCount[0] of them
            [NativeDisableParallelForRestriction] public NativeArray<int> moved;
            [NativeDisableParallelForRestriction] public NativeArray<int> movedCount;

            public void Execute(int index, TransformAccess transform)
            {
                if (!transform.isValid)
                    return;
                float4x4 localToWorld = transform.localToWorldMatrix;
                if (Same(localToWorld.c0, matrices[index].c0) && Same(localToWorld.c1, matrices[index].c1) &&
                    Same(localToWorld.c2, matrices[index].c2) && Same(localToWorld.c3, matrices[index].c3))
                    return;
                matrices[index] = localToWorld;
                moved[movedCount[0]++] = index;
            }

            // as float.Equals: equal values, or both NaN
            static bool Same(float4 a, float4 b) { return math.all((a == b) | (math.isnan(a) & math.isnan(b))); }
        }

        // Has the following decals worked out again whose brushes changed since this was last asked
        static void FindChangedSources()
        {
            bool structureChanged = false, drawnChanged = false;
            foreach (var state in s_Models.Values)
            {
                if (!state.tree.Valid)
                    continue;
                var structureVersion = state.tree.StructureVersion;
                var updateCount      = ChiselTreeLookup.Value.HasTree(state.tree) ? ChiselTreeLookup.Value[state.tree].updateCount : 0;
                structureChanged |= structureVersion != state.structureVersion;
                drawnChanged     |= updateCount      != state.updateCount;
                state.structureVersion = structureVersion;
                state.updateCount      = updateCount;
            }
            if (structureChanged || drawnChanged)
            {
                foreach (var state in s_FollowingStates)
                    state.lookAgain |= (structureChanged && state.fromParts) || (drawnChanged && state.fromDrawn);
            }

            if (s_SourceOwners.Count == 0)
                return;
            var changedCount = CompactHierarchyManager.FindChangedBrushes(s_SourceBrushes.AsArray(), s_SourceStates.AsArray(), s_SourcesChanged.AsArray());
            for (int i = 0; i < changedCount; i++)
                s_SourceOwners[s_SourcesChanged[i]].lookAgain = true;
        }

        // The brushes a following decal is worked out from now
        static void FindSources(DecalState state)
        {
            s_Sources.Clear();
            state.sourceMissing = state.fromParts = state.fromDrawn = false;
            var targets = state.decal.Targets;
            // the others are on their first target only
            var count = state.trimDecal != null ? targets.Count : Mathf.Min(targets.Count, 1);
            ChiselNodeComponent last = null;
            for (int i = 0; i < count; i++)
            {
                var target = targets[i];
                state.fromDrawn |= state.trimDecal != null && target.part.valid && target.part.all;
                if (i > 0 && target.brush == last)
                    continue;
                last = target.brush;
                var node = target.brush is ChiselGeneratorComponent generator && generator ? generator.TopTreeNode : default;
                if (!node.Valid)
                {
                    state.sourceMissing = true;
                    continue;
                }
                if (node.Type == CSGNodeType.Brush)
                {
                    s_Sources.Add(node.NodeID);
                    continue;
                }
                state.fromParts = true;
                ChiselGeneratorParts.BrushesOf((ChiselGeneratorComponent)target.brush, s_SourceParts);
                foreach (var brush in s_SourceParts)
                    s_Sources.Add(brush.NodeID);
            }
            if (Same(s_Sources, state.sources))
                return;
            state.sources.Clear();
            state.sources.AddRange(s_Sources);
            s_SourcesDirty = true;
        }

        static void GatherSources()
        {
            if (!s_SourceBrushes.IsCreated)
            {
                s_SourceBrushes  = new NativeList<NodeID>(Allocator.Persistent);
                s_SourceStates   = new NativeList<BrushShapeState>(Allocator.Persistent);
                s_SourcesChanged = new NativeList<int>(Allocator.Persistent);
            }
            s_SourceBrushes.Clear();
            s_SourceOwners.Clear();
            foreach (var state in s_FollowingStates)
            {
                foreach (var brush in state.sources)
                {
                    s_SourceBrushes.Add(brush);
                    s_SourceOwners.Add(state);
                }
            }
            s_SourceStates.Resize(s_SourceBrushes.Length, NativeArrayOptions.ClearMemory);
            s_SourcesChanged.Resize(s_SourceBrushes.Length, NativeArrayOptions.ClearMemory);
            // as they are now, which is what the decals were worked out from in this update
            CompactHierarchyManager.FindChangedBrushes(s_SourceBrushes.AsArray(), s_SourceStates.AsArray(), s_SourcesChanged.AsArray());
            s_SourcesDirty = false;
        }

        /// <summary>Whether a trim decal's halves are no longer what the last update gave its tree (its surfaces changed since)</summary>
        public static bool TrimsChanged()
        {
            // before the first update all are to be looked at
            if (!s_SplitDirty)
                FindChangedSources();
            foreach (var state in s_DecalStates.Values)
            {
                if (state.trimDecal == null || !(s_SplitDirty || state.lookAgain || state.sourceMissing))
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
            state.described = true;
            state.settings  = state.trimDecal.Settings;
            state.imageRect = state.trimDecal.ImageRect;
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
            ListIfDrawingNothing(decal);
        }

        static void ListIfDrawingNothing(ChiselDecalBaseComponent decal)
        {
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

        // Adds a decal's instances to a model's lists
        static void Place(ModelState state, DecalState decalState)
        {
            DescribeIn(state, decalState);
            decalState.placements.Add(new Placement { model = state, first = state.decals.Count, count = s_Tiles.Count });
            for (int t = 0; t < s_Tiles.Count; t++)
            {
                var decal = s_Tiles[t];
                if (decal.edgeCount > 0)
                {
                    decal.edgeStart = state.shapeEdges.Count;
                    state.shapeEdges.AddRange(decalState.shapeEdges);
                }
                var targets = TargetsOf(decalState, t);
                if (targets != null)
                {
                    decal.targetStart = state.targets.Count;
                    decal.targetCount = targets.Length;
                    state.targets.AddRange(targets);
                }
                state.decals.Add(decal);
            }
        }

        static ChiselDecalTarget[] TargetsOf(DecalState decalState, int instance)
        {
            return decalState.trimDecal != null ? decalState.trimTargets[instance] : decalState.targets;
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

        static readonly List<Vector2>  s_Corners    = new();
        static readonly List<float2x2> s_ShapeEdges = new();

        // The edges round a polygon decal's shape with its points at s_Corners; whether they are others than before. They are
        // only made again when its shape changed, or its surface has its points elsewhere
        static bool UpdateShapeParts(DecalState decalState)
        {
            var decal = decalState.polygonDecal;
            if (decalState.shapeVersion == decal.ShapeVersion && SameCorners(s_Corners, decalState.corners))
                return false;
            decalState.shapeVersion = decal.ShapeVersion;
            decalState.corners.Clear();
            decalState.corners.AddRange(s_Corners);
            ChiselDecalOutline.GetEdges(ChiselSurfaceShapes.WithPositions(decal.StoredShape, s_Corners), decal.CurveSegments, s_ShapeEdges);
            if (Same(s_ShapeEdges, decalState.shapeEdges))
                return false;
            decalState.shapeEdges.Clear();
            decalState.shapeEdges.AddRange(s_ShapeEdges);
            return true;
        }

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

        // A decal's instances in a model, in s_Tiles, without where their targets and edges are in the model's lists
        static void DescribeIn(ModelState state, DecalState decalState)
        {
            DescribedCount++;
            if (decalState.trimDecal != null)
            {
                s_Tiles.Clear();
                s_Tiles.AddRange(decalState.trimPieces);
            } else
            {
                Describe(decalState.decal, decalState, state.worldToLocal, s_Tiles);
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
            }
            if (!decalState.drawnWithOpaque)
                return;
            // Nothing says whether it would be drawn before or after a surface at the same depth. It hides all it covers,
            // so it can be drawn in its place
            for (int t = 0; t < s_Tiles.Count; t++)
            {
                var decal = s_Tiles[t];
                if (!decal.settings.IsTransparentCut)
                    continue;
                decal.settings.transparent = false;
                s_Tiles[t] = decal;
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
            decalState.described = true;
            decalState.settings  = settings;
            decalState.imageRect = rect;
            var instance = new ChiselDecalInstance
            {
                entityID         = decalState.entityID,
                decalToTree      = decalToTree,
                renderMaterial   = decalState.renderMaterial,
                destinationFlags = decalState.destinationFlags
            };
            // a polygon decal is one decal, the edges of its shape added with it (Place)
            if (decalState.polygonDecal != null)
            {
                settings.projection = ChiselDecalProjection.Polygon;
                instance.edgeCount  = decalState.shapeEdges.Count;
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

        /// <summary>Looks at the decals again when one's material changed in a way they depend on: how it is drawn, or its
        /// metadata's decal settings or layout</summary>
        public static void RefreshMaterials()
        {
            foreach (var (decal, state) in s_DecalStates)
            {
                if (decal == null || decal.Material == null)
                    continue;
                if (DrawnWithOpaque(decal.Material) != state.drawnWithOpaque ||
                    (state.described && (!decal.Settings.Equals(state.settings) ||
                                         (decal is ChiselDecalComponent box && box.ImageRect != state.imageRect))))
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
