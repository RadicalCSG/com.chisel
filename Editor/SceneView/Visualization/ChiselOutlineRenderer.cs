using System.Linq;
using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    public enum VisualizationMode
    {
        None = 0,
        Outline = 1,
        SimpleOutline = 2,
        Surface = 4
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselOutlineRenderer : ScriptableObject
    {
        #region BrushOutline
        sealed class BrushOutline
        {
            public BrushOutline(Transform transform, CSGTreeBrush brush)
            {
                this.transform = transform;
                this.brush = brush;
            }
            public Transform    transform;
            public CSGTreeBrush brush;
            
            #region Comparison
            public static bool operator == (BrushOutline left, BrushOutline right) { return left.brush == right.brush; }
            public static bool operator != (BrushOutline left, BrushOutline right) { return left.brush != right.brush; }

            public override bool Equals(object obj) { if (!(obj is BrushOutline)) return false; var type = (BrushOutline)obj; return brush == type.brush; }
            public override int GetHashCode() { return brush.GetHashCode() ; }		
            #endregion
        }
        #endregion

        [System.NonSerialized] bool showSelectedSurfaces;
        [System.NonSerialized] readonly HashSet<GeneratorSurface> highlightedSurfaces = new();

        /// <summary>Whether the selected surfaces' outlines show in every tool, not only the surface tools</summary>
        public static bool ShowSelectedSurfaces
        {
            get => Instance.showSelectedSurfaces;
            set
            {
                if (Instance.showSelectedSurfaces == value)
                    return;
                Instance.showSelectedSurfaces = value;
                s_UpdateSurfaceSelection = true;
                SceneView.RepaintAll();
            }
        }

        /// <summary>The surfaces another window points at (the Surface Browser's part under the mouse), outlined in the
        /// pre-select color in every tool. Kept apart from the surface tools' hover, which they replace as they go.</summary>
        public static IReadOnlyCollection<GeneratorSurface> HighlightedSurfaces => Instance.highlightedSurfaces;

        /// <summary>Highlights these surfaces instead of the ones before; null or none for no highlight</summary>
        public static void HighlightSurfaces(ICollection<GeneratorSurface> surfaces)
        {
            var highlighted = Instance.highlightedSurfaces;
            if (surfaces == null || surfaces.Count == 0)
            {
                if (highlighted.Count == 0)
                    return;
                highlighted.Clear();
            } else
            {
                if (highlighted.SetEquals(surfaces))
                    return;
                highlighted.Clear();
                highlighted.UnionWith(surfaces);
            }
            s_UpdateSurfaceSelection = true;
            SceneView.RepaintAll();
        }

        // as long as Unity outlines what uses a material clicked on
        const double kPingSeconds   = 1;
        const float  kPingThickness = 2;

        [System.NonSerialized] readonly HashSet<GeneratorSurface> pingedSurfaces = new();
        [System.NonSerialized] double pingStart;
        [System.NonSerialized] bool   pingDrawn;

        /// <summary>The surfaces outlined for a moment, such as those using a material that was clicked on</summary>
        public static IReadOnlyCollection<GeneratorSurface> PingedSurfaces => Instance.pingedSurfaces;

        /// <summary>Outlines these surfaces in every tool, fading out, instead of the ones before; null or none ends it.
        /// Kept apart from the highlighted ones, which come and go with the mouse</summary>
        public static void PingSurfaces(ICollection<GeneratorSurface> surfaces)
        {
            var instance = Instance;
            if (instance.pingedSurfaces.Count == 0 && (surfaces == null || surfaces.Count == 0))
                return;
            instance.pingedSurfaces.Clear();
            instance.pingedBorders.Clear();
            if (surfaces != null)
                instance.pingedSurfaces.UnionWith(surfaces);
            instance.pingStart = EditorApplication.timeSinceStartup;
            instance.pingDrawn = false;
            s_UpdatePingLines = true;
            SceneView.RepaintAll();
        }

        // How much of the outline is left this long after it was asked for
        internal static float PingAlpha(double seconds) => Mathf.SmoothStep(1, 0, (float)(seconds / kPingSeconds));

        /// <summary>Whether surface outlines are drawn: always in the surface tools, elsewhere the selected surfaces while
        /// asked for and the highlighted ones whenever there are some</summary>
        internal static bool DrawsSurfaces(bool surfaceTool, bool showSelected, int selected, int highlighted)
        {
            return surfaceTool || (showSelected && selected > 0) || highlighted > 0;
        }

        #region Instance
        static ChiselOutlineRenderer s_Instance;
        public static ChiselOutlineRenderer Instance
        {
            get
            {
                if (s_Instance)
                    return s_Instance;

				var foundInstances = UnityEngine.Object.FindObjectsByType<ChiselOutlineRenderer>(FindObjectsInactive.Exclude);
                if (foundInstances == null ||
                    foundInstances.Length == 0)
                {
                    s_Instance = ScriptableObject.CreateInstance<ChiselOutlineRenderer>();					
                    s_Instance.hideFlags = HideFlags.HideAndDontSave;
                    return s_Instance;
                }

                s_Instance = foundInstances[0];
                return s_Instance;
            }
        }
        #endregion

        ChiselRenderer	brushOutlineRenderer;
        ChiselRenderer	surfaceOutlineRenderer;
        ChiselRenderer	pingOutlineRenderer;

        readonly static Dictionary<SurfaceReference, ChiselWireframe> s_SurfaceOutlineCache = new();

		// NOTE: handle-renderers often take the orientation of the camera into account (for example: backfaced surfaces) so they need to be camera specific
		readonly Dictionary<Camera, ChiselRenderer>          handleRenderers        = new();

        // the surfaces outlined (selected, hovered, highlighted), each by its border, and the borders of the generators
        // they're of, kept while some of theirs are outlined
        readonly HashSet<GeneratorSurface>                   outlinedSurfaces       = new();
        readonly Dictionary<ChiselGeneratorComponent, ChiselSurfaceBorders> surfaceBorders = new();
        readonly List<ChiselGeneratorComponent>              unusedBorders          = new();
        // those of the generators the pinged surfaces are of, until the ping ends
        readonly Dictionary<ChiselGeneratorComponent, ChiselSurfaceBorders> pingedBorders = new();

        readonly Dictionary<BrushOutline, ChiselWireframe>   brushOutlines		    = new();
        readonly Dictionary<BrushOutline, ChiselWireframe>   brushOutlineFixes	    = new();
        readonly HashSet<CSGTreeBrush>		                 brushDirectlySelected	= new();
        readonly HashSet<CSGTreeBrush>		                 foundTreeBrushes		= new();
        readonly HashSet<BrushOutline>		                 foundBrushOutlines		= new();
        readonly HashSet<BrushOutline>		                 removedBrushes			= new();
        // the brushes of selected generators, and the subtractive or intersecting ones shown whether selected or not
        readonly HashSet<CSGTreeBrush>		                 brushSelected		    = new();
        // the brushes of selected generators Chisel may not change (ChiselEditability), as of locksVersion
        readonly HashSet<CSGTreeBrush>		                 brushLocked		    = new();
        int                                                  locksVersion;
        readonly Dictionary<CSGTreeBrush, CSGOperationType>  brushCarving		    = new();
        // the brushes of generators with a problem (ChiselGeneratorComponent.Problem), drawn always, in its color
        readonly Dictionary<CSGTreeBrush, ChiselShapeProblem> brushProblems	    = new();
        // generators whose settings make no shape: drawn as their last good shape, or as a box without one
        readonly List<ChiselGeneratorComponent>              shapelessGenerators    = new();
        // the selected generators with a shape, whose outlines are kept as their last good shape
        readonly List<ChiselGeneratorComponent>              selectedGenerators     = new();
        readonly List<ChiselGeneratorComponent>              unusedLastGoodShapes   = new();

        // What a generator's outline was while it had a shape, in its own space
        sealed class LastGoodShape
        {
            public readonly List<ChiselWireframe> wireframes  = new();
            public readonly List<Matrix4x4>       toGenerator = new();
        }
        readonly Dictionary<ChiselGeneratorComponent, LastGoodShape> lastGoodShapes = new();

        // kept from one update to the next, so they're not made again every time
        readonly Dictionary<CSGTreeBrush, BrushOutline>      carvingOutlines	    = new();
        readonly HashSet<CSGTreeBrush>		                 generatorBrushes	    = new();
        // the brushes of brushOutlines and their states, in its order (GetOutlineStates)
        NativeList<NodeID>                                   outlineNodeIDs;
        NativeList<BrushOutlineState>                        outlineStates;
        // the brush outlines of a pass drawn at once (FlushOutlineLines)
        NativeList<OutlineLines>                             outlineLines;
        NativeList<float4x4>                                 outlineMatrices;

        // A generator built from several brushes, outlined as its shape (unless its pieces are shown), in its own space
        sealed class ShapeOutline
        {
            public Transform        modelTransform;
            public CSGTreeNode      node;
            public bool             keepBrushEdges;
            public ChiselWireframe  wireframe;
            public bool             selected;
            public bool             locked;
            public CSGOperationType carving;
            public ChiselShapeProblem problem;
            public bool             found;
        }
        readonly Dictionary<CSGTreeNode, ShapeOutline>       shapeOutlines	        = new();
        readonly List<CSGTreeNode>                           removedShapes	        = new();

        static bool IsOutlinedAsAShape(ChiselGeneratorComponent generator)
        {
            return !ChiselCarvingOutlines.BrushPiecesShown && generator.TopTreeNode.Valid && generator.TopTreeNode.Type == CSGNodeType.Branch;
        }

        void MarkShape(ChiselGeneratorComponent generator, Transform modelTransform, bool selected, bool locked, CSGOperationType carving,
                       ChiselShapeProblem problem = ChiselShapeProblem.None)
        {
            var node = generator.TopTreeNode;
            if (!shapeOutlines.TryGetValue(node, out var shape))
                shapeOutlines[node] = shape = new ShapeOutline { node = node, keepBrushEdges = generator.OutlinesBrushEdges };
            shape.modelTransform = modelTransform;
            shape.found          = true;
            if (problem != ChiselShapeProblem.None) shape.problem = problem;
            else if (selected) { shape.selected = true; shape.locked = locked; }
            else          shape.carving  = carving;
        }

        static bool s_UpdateBrushSelection	= false;
        static bool s_UpdateBrushWireframe	= false;
        static bool s_UpdateBrushLineCache	= false;

        static bool s_UpdateSurfaceSelection = false;
        static bool s_UpdateSurfaceWireframe = false;
        static bool s_UpdateSurfaceLineCache = false;
        static bool s_ClearSurfaceCache	     = false;
        static bool s_UpdatePingLines        = false;

        static VisualizationMode s_VisualizationMode = VisualizationMode.Outline;
        public static VisualizationMode VisualizationMode
        {
            get { return s_VisualizationMode; }
            set
            {
                s_VisualizationMode       = value;
                s_UpdateBrushWireframe	= true;
                s_UpdateSurfaceWireframe	= true;
            }
        }


        void OnEnable()
        {
            brushOutlineRenderer	= new ChiselRenderer();
            surfaceOutlineRenderer	= new ChiselRenderer();
            pingOutlineRenderer	    = new ChiselRenderer();
            handleRenderers.Clear();
            outlineNodeIDs          = new NativeList<NodeID>(Allocator.Persistent);
            outlineStates           = new NativeList<BrushOutlineState>(Allocator.Persistent);
            outlineLines            = new NativeList<OutlineLines>(Allocator.Persistent);
            outlineMatrices         = new NativeList<float4x4>(Allocator.Persistent);
        }

        void OnDisable()
        {
            foreach(var item in handleRenderers)
                item.Value.Destroy();
            handleRenderers.Clear();
            brushOutlineRenderer	.Destroy();
            surfaceOutlineRenderer	.Destroy();
            pingOutlineRenderer	    .Destroy();

            brushOutlines	.Clear();
            outlinedSurfaces.Clear();
            surfaceBorders	.Clear();
            pingedSurfaces  .Clear();
            pingedBorders   .Clear();
            if (outlineNodeIDs.IsCreated) outlineNodeIDs.Dispose();
            if (outlineStates.IsCreated)  outlineStates.Dispose();
            if (outlineLines.IsCreated)    outlineLines.Dispose();
            if (outlineMatrices.IsCreated) outlineMatrices.Dispose();
        }

        // The states of the brushes of brushOutlines, in the order brushOutlines goes through them while it isn't changed
        void GetOutlineStates()
        {
            outlineNodeIDs.Clear();
            foreach (var outline in brushOutlines.Keys)
                outlineNodeIDs.Add(outline.brush.NodeID);
            outlineStates.ResizeUninitialized(outlineNodeIDs.Length);
            CompactHierarchyManager.GetBrushOutlineStates(outlineNodeIDs.AsArray(), outlineStates.AsArray());
        }

        internal void OnReset()
        {
            Reset();
        }

        internal void OnEditModeChanged()
        {
            // Defer since we could potentially get several events before we actually render
            // also, not everything might be set up correctly just yet.
            s_UpdateBrushSelection = true;
            s_UpdateSurfaceSelection = true;
        }

        internal void OnSelectionChanged()
        {
            // Defer since we could potentially get several events before we actually render
            // also, not everything might be set up correctly just yet.
            s_UpdateBrushSelection = true;
            s_UpdateSurfaceSelection = true;
        }

        internal void OnSurfaceSelectionChanged()
        {
            // Defer since we could potentially get several events before we actually render
            s_UpdateSurfaceSelection = true;
        }
        
        internal void OnSurfaceHoverChanged()
        {
            // Defer since we could potentially get several events before we actually render
            s_UpdateSurfaceSelection = true;
        }
        
        static internal void OnUndoRedoPerformed()
        {
            s_ClearSurfaceCache = true;
        }


        internal void OnGeneratedMeshesChanged()
        {
            // Defer since we could potentially get several events before we actually render
            // also, not everything might be set up correctly just yet.
            s_UpdateBrushWireframe = true;
            s_UpdateSurfaceWireframe = true;
            s_UpdatePingLines = true;
            s_ClearSurfaceCache = true;
            // a brush made again, or its operation changed; a generator made again from other nodes; a problem found or gone
            s_UpdateBrushSelection = true;
        }

        internal static void OnOutlineOptionsChanged()
        {
            s_UpdateBrushSelection = true;
        }

        // The lines are cached with their colors
        internal static void OnColorsChanged()
        {
            s_UpdateBrushLineCache = true;
            s_UpdateSurfaceLineCache = true;
            s_UpdatePingLines = true;
        }

        internal void OnTransformationChanged()
        {
            // Defer since we could potentially get several events before we actually render
            // also, not everything might be set up correctly just yet.
            s_UpdateBrushLineCache = true;
            s_UpdateSurfaceLineCache = true;
            s_UpdatePingLines = true;
            s_ClearSurfaceCache = true;
        }


        public void Reset()
        {
            outlinedSurfaces.Clear();
            surfaceBorders.Clear();
            pingedBorders.Clear();
            s_UpdatePingLines = true;

            brushOutlines.Clear();
            brushOutlineFixes.Clear();
            foundTreeBrushes.Clear();
            foundBrushOutlines.Clear();
            removedBrushes.Clear();
            brushSelected.Clear();
            brushLocked.Clear();
            brushCarving.Clear();
            carvingOutlines.Clear();
            shapeOutlines.Clear();
            brushProblems.Clear();
            shapelessGenerators.Clear();
            selectedGenerators.Clear();
            lastGoodShapes.Clear();

            s_UpdateBrushSelection = true;
            s_UpdateBrushWireframe = false;
            s_UpdateBrushLineCache = false;

            s_UpdateSurfaceSelection = true;
            s_UpdateSurfaceWireframe = false;
            s_UpdateSurfaceLineCache = false;
            s_ClearSurfaceCache = true;
        }

        void UpdateBrushSelection()
        {
            brushDirectlySelected.Clear();
            brushSelected.Clear();
            brushLocked.Clear();
            selectedGenerators.Clear();
            locksVersion = ChiselEditability.LocksVersion;
            foreach (var shape in shapeOutlines.Values)
            {
                shape.found    = false;
                shape.selected = false;
                shape.locked   = false;
                shape.carving  = CSGOperationType.Additive;
                shape.problem  = ChiselShapeProblem.None;
            }
            var objects = Selection.objects;
            if (objects.Length > 0)
            {
                for (int i = 0; i < objects.Length; i++)
                {
                    var obj = objects[i];
                    ChiselNodeComponent[] nodes = null;
                    var gameObject = obj as GameObject;
                    if (!Equals(null, gameObject))
                    {
                        nodes = gameObject.GetComponentsInChildren<ChiselNodeComponent>();
                    } else
                    {
                        var behaviour = obj as Behaviour;
                        if (!Equals(null, behaviour))
                        {
                            nodes = behaviour.GetComponents<ChiselNodeComponent>();
                        }
                    }

                    if (nodes != null &&
                        nodes.Length > 0)
                    {
                        for (int n = 0; n < nodes.Length; n++)
                        {
                            var node = nodes[n] as ChiselGeneratorComponent;
                            if (node == null)
                                continue;
                            foundTreeBrushes.Clear();
							ChiselModelManager.Instance.GetAllTreeBrushes(node, foundTreeBrushes);
                            if (foundTreeBrushes.Count > 0)
                            {
                                var directSelected = (// if component is directly select
                                                      (gameObject == null) ||
                                                      // or when the component is part of the selected gameObject
                                                      (gameObject == node.gameObject)) &&
                                                      // if we find CSGTreeBrushes directly on this node, but this node
                                                      // can also have child nodes, then we assume the CSGTreeBrushes are generated
                                                      // and we don't want to show those as directly selected
                                                      !node.IsContainer;
                                var transform = ChiselNodeHierarchyManager.FindModelTransformOfTransform(node.hierarchyItem.Transform);
                                var asAShape  = IsOutlinedAsAShape(node);
                                var locked    = ChiselEditability.IsLocked(node);
                                if (!selectedGenerators.Contains(node))
                                    selectedGenerators.Add(node);
                                if (asAShape)
                                    MarkShape(node, transform, selected: true, locked, CSGOperationType.Additive);
                                foreach (var treeBrush in foundTreeBrushes)
                                {
                                    if (directSelected)
                                        brushDirectlySelected.Add(treeBrush);
                                    brushSelected.Add(treeBrush);
                                    if (locked)
                                        brushLocked.Add(treeBrush);
                                    if (asAShape)
                                        continue;
                                    var outline = new BrushOutline(transform, treeBrush);
                                    foundBrushOutlines.Add(outline);
                                }
                            }
                        }
                    }
                }
            }

            brushCarving.Clear();
            if (ChiselCarvingOutlines.AnyShown)
            {
                foreach (var sceneHierarchy in ChiselNodeHierarchyManager.sceneHierarchies.Values)
                {
                    foreach (var item in sceneHierarchy.RootItems)
                        FindCarvingBrushes(item, CSGOperationType.Additive);
                }
            }
            brushProblems.Clear();
            shapelessGenerators.Clear();
            foreach (var sceneHierarchy in ChiselNodeHierarchyManager.sceneHierarchies.Values)
            {
                foreach (var item in sceneHierarchy.RootItems)
                    FindProblems(item);
            }
            ForgetUnusedLastGoodShapes();

            // the outlines of brushes no longer shown aren't kept
            if (carvingOutlines.Count > brushCarving.Count)
            {
                generatorBrushes.Clear();
                foreach (var brush in carvingOutlines.Keys)
                {
                    if (!brushCarving.ContainsKey(brush))
                        generatorBrushes.Add(brush);
                }
                foreach (var brush in generatorBrushes)
                    carvingOutlines.Remove(brush);
                generatorBrushes.Clear();
            }
            removedShapes.Clear();
            foreach (var pair in shapeOutlines)
            {
                if (!pair.Value.found || !pair.Key.Valid)
                    removedShapes.Add(pair.Key);
            }
            foreach (var node in removedShapes)
                shapeOutlines.Remove(node);
            removedShapes.Clear();

            if (foundBrushOutlines.Count == 0)
            {
                brushOutlines.Clear();
                brushOutlineRenderer.Clear();
            } else
            {
                foreach (var outline in brushOutlines.Keys)
                {
                    if (!foundBrushOutlines.Contains(outline) ||
                        !outline.brush.Valid ||
                        outline.brush.BrushMesh == BrushMeshInstance.InvalidInstance)
                        removedBrushes.Add(outline);
                }
                
                if (removedBrushes.Count > 0)
                {
                    foreach(var outline in removedBrushes)
                        brushOutlines.Remove(outline);
                }
                removedBrushes.Clear();
                
                foreach (var outline in foundBrushOutlines)
                {
                    if (brushOutlines.ContainsKey(outline))
                        continue;

                    if (!outline.brush.Valid ||
                        outline.brush.BrushMesh == BrushMeshInstance.InvalidInstance)
                        continue;
                    
                    var wireframe = ChiselWireframe.CreateWireframe(outline.brush);
                    brushOutlines[outline] = wireframe;
                }
            }
            
            foundBrushOutlines.Clear();
            s_UpdateBrushWireframe = true;
        }
        
        // The brushes of the generators under item that carve: each takes the operation of the nearest of it and the
        // composites above it that isn't additive, so a brush in a subtractive composite carves too. A generator's own
        // brushes (the parts it is built from) go with it, as they do when it is selected
        void FindCarvingBrushes(ChiselHierarchyItem item, CSGOperationType carving)
        {
            var component = item.Component;
            if (!component || !component.isActiveAndEnabled)
                return;
            switch (component)
            {
                case ChiselModelComponent:
                    carving = CSGOperationType.Additive;
                    break;
                case ChiselCompositeComponent composite:
                    if (composite.Operation != CSGOperationType.Additive)
                        carving = composite.Operation;
                    break;
                case ChiselGeneratorComponent generator:
                    if (generator.Operation != CSGOperationType.Additive)
                        carving = generator.Operation;
                    if (ChiselCarvingOutlines.Shows(carving))
                        AddCarvingOutlines(generator, carving);
                    break;
            }
            for (int c = 0; c < item.Children.Count; c++)
                FindCarvingBrushes(item.Children[c], carving);
        }

        void AddCarvingOutlines(ChiselGeneratorComponent generator, CSGOperationType carving)
        {
            generatorBrushes.Clear();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, generatorBrushes);
            if (generatorBrushes.Count == 0)
                return;
            var transform = ChiselNodeHierarchyManager.FindModelTransformOfTransform(generator.hierarchyItem.Transform);
            var asAShape  = IsOutlinedAsAShape(generator);
            if (asAShape)
                MarkShape(generator, transform, selected: false, locked: false, carving);
            foreach (var brush in generatorBrushes)
            {
                brushCarving[brush] = carving;
                if (asAShape)
                    continue;
                if (carvingOutlines.TryGetValue(brush, out var outline))
                    outline.transform = transform;
                else
                    carvingOutlines[brush] = outline = new BrushOutline(transform, brush);
                foundBrushOutlines.Add(outline);
            }
            generatorBrushes.Clear();
        }

        // The generators under item with a problem (ChiselGeneratorComponent.Problem): those that made no shape are drawn
        // as their last good shape, the others as their brushes or shape
        void FindProblems(ChiselHierarchyItem item)
        {
            var component = item.Component;
            if (!component || !component.isActiveAndEnabled)
                return;
            if (component is ChiselGeneratorComponent generator)
            {
                var problem = generator.Problem;
                if (problem == ChiselShapeProblem.NoShape)
                    shapelessGenerators.Add(generator);
                else if (problem != ChiselShapeProblem.None)
                    AddProblemOutlines(generator, problem);
            }
            for (int c = 0; c < item.Children.Count; c++)
                FindProblems(item.Children[c]);
        }

        void AddProblemOutlines(ChiselGeneratorComponent generator, ChiselShapeProblem problem)
        {
            generatorBrushes.Clear();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, generatorBrushes);
            if (generatorBrushes.Count == 0)
                return;
            var transform = ChiselNodeHierarchyManager.FindModelTransformOfTransform(generator.hierarchyItem.Transform);
            var asAShape  = IsOutlinedAsAShape(generator);
            if (asAShape)
                MarkShape(generator, transform, selected: false, locked: false, CSGOperationType.Additive, problem);
            foreach (var brush in generatorBrushes)
            {
                brushProblems[brush] = problem;
                if (!asAShape)
                    foundBrushOutlines.Add(new BrushOutline(transform, brush));
            }
            generatorBrushes.Clear();
        }

        // a last good shape is kept while its generator is selected or has none
        void ForgetUnusedLastGoodShapes()
        {
            foreach (var generator in lastGoodShapes.Keys)
            {
                if (!generator || (!selectedGenerators.Contains(generator) && !shapelessGenerators.Contains(generator)))
                    unusedLastGoodShapes.Add(generator);
            }
            foreach (var generator in unusedLastGoodShapes)
                lastGoodShapes.Remove(generator);
            unusedLastGoodShapes.Clear();
        }

        // The outlines of the selected generators that have a shape, as they are now, in each generator's own space
        void KeepLastGoodShapes()
        {
            foreach (var generator in selectedGenerators)
            {
                if (!generator || !generator.BuiltAShape)
                    continue;
                if (!lastGoodShapes.TryGetValue(generator, out var lastGood))
                    lastGoodShapes[generator] = lastGood = new LastGoodShape();
                lastGood.wireframes.Clear();
                lastGood.toGenerator.Clear();
                var modelTransform  = ChiselNodeHierarchyManager.FindModelTransformOfTransform(generator.hierarchyItem.Transform);
                var modelToWorld    = modelTransform ? modelTransform.localToWorldMatrix : Matrix4x4.identity;
                var worldToGenerator = generator.transform.worldToLocalMatrix;
                if (shapeOutlines.TryGetValue(generator.TopTreeNode, out var shape) && shape.wireframe != null)
                {
                    lastGood.wireframes.Add(shape.wireframe);
                    lastGood.toGenerator.Add(worldToGenerator * modelToWorld * (Matrix4x4)shape.node.NodeToTreeSpaceMatrix);
                    continue;
                }
                generatorBrushes.Clear();
                ChiselModelManager.Instance.GetAllTreeBrushes(generator, generatorBrushes);
                foreach (var brush in generatorBrushes)
                {
                    if (!brushOutlines.TryGetValue(new BrushOutline(null, brush), out var wireframe) || wireframe == null)
                        continue;
                    lastGood.wireframes.Add(wireframe);
                    lastGood.toGenerator.Add(worldToGenerator * modelToWorld * (Matrix4x4)brush.NodeToTreeSpaceMatrix);
                }
                generatorBrushes.Clear();
            }
        }

        static readonly Vector3[] kBoxCorners =
        {
            new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1),
            new(0, 1, 0), new(1, 1, 0), new(1, 1, 1), new(0, 1, 1)
        };

        // A generator that made no shape: its last good shape, or a box of one unit in its own space without one
        void DrawShapeless(ChiselGeneratorComponent generator, Color color)
        {
            var toWorld = generator.transform.localToWorldMatrix;
            if (lastGoodShapes.TryGetValue(generator, out var lastGood) && lastGood.wireframes.Count > 0)
            {
                for (int i = 0; i < lastGood.wireframes.Count; i++)
                    brushOutlineRenderer.DrawOutlines(toWorld * lastGood.toGenerator[i], lastGood.wireframes[i], color, thickness: 1.0f, onlyInnerLines: false);
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                brushOutlineRenderer.DrawLine(toWorld, kBoxCorners[i],     kBoxCorners[(i + 1) % 4],     color);
                brushOutlineRenderer.DrawLine(toWorld, kBoxCorners[i + 4], kBoxCorners[(i + 1) % 4 + 4], color);
                brushOutlineRenderer.DrawLine(toWorld, kBoxCorners[i],     kBoxCorners[i + 4],           color);
            }
        }

        void UpdateSurfaceSelection()
        {
            ChiselSurfaceSelectionManager.Clean();
            outlinedSurfaces.Clear();
            outlinedSurfaces.UnionWith(ChiselSurfaceSelectionManager.SelectedSurfaces);
            outlinedSurfaces.UnionWith(ChiselSurfaceSelectionManager.HoveredSurfaces);
            outlinedSurfaces.UnionWith(highlightedSurfaces);
            outlinedSurfaces.RemoveWhere(surface => !surface.generator);
            foreach (var generator in surfaceBorders.Keys)
            {
                if (!generator || !IsOutlined(generator))
                    unusedBorders.Add(generator);
            }
            foreach (var generator in unusedBorders)
                surfaceBorders.Remove(generator);
            unusedBorders.Clear();
        }

        bool IsOutlined(ChiselGeneratorComponent generator)
        {
            foreach (var surface in outlinedSurfaces)
            {
                if (ReferenceEquals(surface.generator, generator))
                    return true;
            }
            return false;
        }

        // A surface's border, in its generator's space; null when it has none to draw
        ChiselWireframe BorderOf(GeneratorSurface surface) => BorderOf(surface, surfaceBorders);

        static ChiselWireframe BorderOf(GeneratorSurface surface, Dictionary<ChiselGeneratorComponent, ChiselSurfaceBorders> surfaceBorders)
        {
            var generator = surface.generator;
            if (!generator)
                return null;
            var node = generator.TopTreeNode;
            if (!node.Valid)
                return null;
            if (!surfaceBorders.TryGetValue(generator, out var borders) || borders.Node != node)
                surfaceBorders[generator] = borders = new ChiselSurfaceBorders(node);
            return borders.BorderOf(surface.descriptionIndex);
        }

        /// <summary>The border a surface is outlined with, in its generator's space: the edges of its faces on the
        /// generator's shape, without those two of its faces share</summary>
        internal static ChiselWireframe SurfaceBorderOf(GeneratorSurface surface) => Instance.BorderOf(surface);

        static void CleanUpHandleRenderers()
        {
            var handleRenderers = Instance.handleRenderers;

            bool haveInvalidCameras = false;
            foreach (var camera in handleRenderers.Keys)
            {
                if (camera)
                    continue;
                haveInvalidCameras = true;
                break;
            }

            if (!haveInvalidCameras)
                return;

            var allCameras = handleRenderers.Keys.ToArray();
            foreach (var camera in allCameras)
            {
                if (camera)
                    continue;
                handleRenderers[camera].Destroy();
                handleRenderers.Remove(camera);
            }
        }

        static ChiselRenderer GetHandleRenderer(Camera camera)
        {
            var handleRenderers = Instance.handleRenderers;
			if (handleRenderers.TryGetValue(camera, out ChiselRenderer renderer))
				return renderer;

			CleanUpHandleRenderers();

            renderer = new ChiselRenderer();
            handleRenderers[camera] = renderer;
            return renderer;
        }
        
        static ChiselRenderer HandleRenderer { get { return GetHandleRenderer(Camera.current); } }
        #region Vector3 versions
        public static void DrawLine(Matrix4x4 transformation, Vector3 from, Vector3 to, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(transformation, from, to, color, lineMode, thickness, dashSize); }
        public static void DrawLine(Matrix4x4 transformation, Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(transformation, from, to, lineMode, thickness, dashSize); }
        public static void DrawLine(Vector3 from, Vector3 to, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(from, to, color, lineMode, thickness, dashSize); }
        public static void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(from, to, lineMode, thickness, dashSize); }


        public static void DrawContinuousLines(Matrix4x4 transformation, Vector3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(transformation, points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawContinuousLines(Matrix4x4 transformation, Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(transformation, points, startIndex, length, lineMode, thickness, dashSize); }
        public static void DrawContinuousLines(Vector3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(points, startIndex, length, lineMode, thickness, dashSize); }

        public static void DrawLineLoop(Matrix4x4 transformation, List<Vector3> points, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(transformation, points, 0, points.Count, color, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(Matrix4x4 transformation, Vector3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(transformation, points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(Matrix4x4 transformation, Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(transformation, points, startIndex, length, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(Vector3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(points, startIndex, length, lineMode, thickness, dashSize); }
        
        public static void DrawPolygon(Matrix4x4 transformation, Vector3[] points, int[] indices, Color color) { HandleRenderer.DrawPolygon(transformation, points, indices, color); }
        public static void DrawPolygon(Matrix4x4 transformation, Vector3[] points, Color color) { HandleRenderer.DrawPolygon(transformation, points, color); }
        public static void DrawPolygon(Matrix4x4 transformation, List<Vector3> points, Color color) { HandleRenderer.DrawPolygon(transformation, points, color); }
        #endregion

        #region float3 versions
        public static void DrawLine(float4x4 transformation, float3 from, float3 to, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(transformation, from, to, color, lineMode, thickness, dashSize); }
        public static void DrawLine(float4x4 transformation, float3 from, float3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(transformation, from, to, lineMode, thickness, dashSize); }
        public static void DrawLine(float3 from, float3 to, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(from, to, color, lineMode, thickness, dashSize); }
        public static void DrawLine(float3 from, float3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLine(from, to, lineMode, thickness, dashSize); }


        public static void DrawContinuousLines(float4x4 transformation, float3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(transformation, points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawContinuousLines(float4x4 transformation, float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(transformation, points, startIndex, length, lineMode, thickness, dashSize); }
        public static void DrawContinuousLines(float3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawContinuousLines(points, startIndex, length, lineMode, thickness, dashSize); }

        public static void DrawLineLoop(float4x4 transformation, float3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(transformation, points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(float4x4 transformation, float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(transformation, points, startIndex, length, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(float3[] points, int startIndex, int length, Color color, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(points, startIndex, length, color, lineMode, thickness, dashSize); }
        public static void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { HandleRenderer.DrawLineLoop(points, startIndex, length, lineMode, thickness, dashSize); }
        
        public static void DrawPolygon(float4x4 transformation, float3[] points, int[] indices, Color color) { HandleRenderer.DrawPolygon(transformation, points, indices, color); }
        public static void DrawPolygon(float4x4 transformation, float3[] points, Color color) { HandleRenderer.DrawPolygon(transformation, points, color); }
        public static void DrawPolygon(float4x4 transformation, List<float3> points, Color color) { HandleRenderer.DrawPolygon(transformation, points, color); }
        #endregion

        void UpdateBrushWireframe()
        {
            GetOutlineStates();
            var index = 0;
            foreach (var pair in brushOutlines)
            {
                var state = outlineStates[index++];
                var wireframe = pair.Value;
                var outline = pair.Key;
                var brush = outline.brush;
                var hasMesh = state.valid && state.hasMesh;
                if (wireframe == null)
                {
                    if (hasMesh)
                        brushOutlineFixes[outline] = ChiselWireframe.CreateWireframe(brush);
                    else
                        brushOutlineFixes[outline] = null;
                    continue;
                } else
                {
                    if (!hasMesh)
                    {
                        brushOutlineFixes[outline] = null;
                        continue;
                    }
                }

                if (!wireframe.IsDirty(in state))
                    continue;
                
                wireframe.UpdateWireframe();
            }
            foreach (var pair in brushOutlineFixes)
            {
                brushOutlines[pair.Key] = pair.Value;
            }
            brushOutlineFixes.Clear();

            // a shape is worked out again only when what it's made of changed (ChiselShapeOutline.Hash)
            foreach (var shape in shapeOutlines.Values)
            {
                if (!shape.node.Valid)
                    shape.wireframe = null;
                else if (shape.wireframe == null)
                    shape.wireframe = ChiselWireframe.CreateShapeWireframe(shape.node, shape.keepBrushEdges);
                else if (shape.wireframe.Dirty)
                    shape.wireframe.UpdateWireframe();
            }
            KeepLastGoodShapes();
            s_UpdateBrushLineCache = true;
        }

        public static ChiselWireframe GetSurfaceWireframe(SurfaceReference surface)
        {
            if (!s_SurfaceOutlineCache.TryGetValue(surface, out ChiselWireframe wireframe))
            {
                wireframe = ChiselWireframe.CreateWireframe(surface.TreeBrush, surface.surfaceIndex);
                s_SurfaceOutlineCache[surface] = wireframe;
            }
            return wireframe;
        }
        
        // How a brush's outline is drawn: a selected generator's brushes in the outline color (the selected one, thicker,
        // in the UV tools; the locked one when Chisel may not change it), a carving brush that isn't selected in its
        // operation's color; false when it isn't drawn
        internal bool TryGetOutlineColor(CSGTreeBrush brush, out Color color, out float thickness)
        {
            brushProblems.TryGetValue(brush, out var problem);
            if (brushSelected.Contains(brush))
                return OutlineColor(problem, true, brushLocked.Contains(brush), CSGOperationType.Additive, out color, out thickness);
            if (!brushCarving.TryGetValue(brush, out var carving))
                carving = CSGOperationType.Additive;
            return OutlineColor(problem, false, false, carving, out color, out thickness);
        }

        // the color of a problem, which is drawn in it whether it is selected or not, so it is always found
        static Color ProblemColor(ChiselShapeProblem problem)
        {
            return problem == ChiselShapeProblem.NothingLeft ? ColorManager.RemovedOutlineColor : ColorManager.ProblemOutlineColor;
        }

        // the same for a generator's shape, as for all of its brushes
        static bool OutlineColor(ChiselShapeProblem problem, bool selected, bool locked, CSGOperationType carving, out Color color, out float thickness)
        {
            if (problem != ChiselShapeProblem.None)
            {
                color     = ProblemColor(problem);
                thickness = selected && ChiselUVTool.IsActive() ? 3.0f : 1.0f;
                return true;
            }
            if (selected)
            {
                var uvTool = ChiselUVTool.IsActive();
                color     = locked ? ColorManager.LockedOutlineColor : uvTool ? ColorManager.SelectedOutlineColor : ColorManager.UnselectedOutlineColor;
                thickness = uvTool ? 3.0f : 1.0f;
                return true;
            }
            if (carving != CSGOperationType.Additive)
            {
                color     = carving == CSGOperationType.Subtractive ? ColorManager.SubtractiveOutlineColor : ColorManager.IntersectingOutlineColor;
                thickness = 1.0f;
                return true;
            }
            color     = default;
            thickness = 0;
            return false;
        }

        // a generator that made no shape is drawn: as its last good shape (true), or as a box
        internal bool IsDrawnShapeless(ChiselGeneratorComponent generator, out bool asItsLastGoodShape)
        {
            asItsLastGoodShape = lastGoodShapes.TryGetValue(generator, out var lastGood) && lastGood.wireframes.Count > 0;
            return shapelessGenerators.Contains(generator);
        }

        internal bool HasOutline(CSGTreeBrush brush)
        {
            return brushOutlines.TryGetValue(new BrushOutline(null, brush), out var wireframe) && wireframe != null;
        }

        // the outline of a generator's shape, in its own space, when it's drawn as one
        internal ChiselWireframe ShapeOutlineOf(CSGTreeNode node)
        {
            return shapeOutlines.TryGetValue(node, out var shape) ? shape.wireframe : null;
        }

        // which outlines are drawn worked out now, rather than when the scene view is next drawn (which draws them): all
        // of it again, or only what has changed since, as the scene view does
        internal void UpdateBrushOutlinesNow(bool all = true)
        {
            if (all)
                s_UpdateBrushSelection = true;
            UpdateBrushOutlines();
        }

        void UpdateBrushOutlines()
        {
            if (locksVersion != ChiselEditability.LocksVersion)
                s_UpdateBrushSelection = true;
            if (s_UpdateBrushSelection)
            {
                s_UpdateBrushSelection = false;
                UpdateBrushSelection();
                s_UpdateBrushWireframe = true;
            }
            if (s_UpdateBrushWireframe)
            {
                s_UpdateBrushWireframe = false;
                UpdateBrushWireframe();
                s_UpdateBrushLineCache = true;
            }
        }

        // draws the brush outlines collected so far
        void FlushOutlineLines()
        {
            brushOutlineRenderer.DrawOutlines(outlineLines.AsArray(), outlineMatrices.AsArray());
            outlineLines.Clear();
            outlineMatrices.Clear();
        }

        void UpdateBrushState()
        {
            UpdateBrushOutlines();
            if (s_UpdateBrushLineCache)
            {
                s_UpdateBrushLineCache = false;
                brushOutlineRenderer.Begin();
                GetOutlineStates();
                OutlineColor(ChiselShapeProblem.None, true, false, CSGOperationType.Additive, out var selectedColor, out var selectedThickness);
                var lockedColor = ColorManager.LockedOutlineColor;

                // the carving brushes first, so the selected ones and those with a problem are drawn over them
                for (int pass = 0; pass < 2; pass++)
                {
                    var index = 0;
                    foreach (var pair in brushOutlines)
                    {
                        var state = outlineStates[index++];
                        var wireframe = pair.Value;
                        if (wireframe == null)
                            continue;

                        if (!state.valid)
                            continue;

                        // as TryGetOutlineColor
                        var outline  = pair.Key;
                        var brush    = outline.brush;
                        var selected = brushSelected.Contains(brush);
                        var hasProblem = brushProblems.TryGetValue(brush, out var problem);
                        if ((selected || hasProblem) != (pass == 1))
                            continue;
                        Color color;
                        float thickness;
                        if (hasProblem)
                            OutlineColor(problem, selected, false, CSGOperationType.Additive, out color, out thickness);
                        else if (selected)
                        {
                            color     = brushLocked.Contains(brush) ? lockedColor : selectedColor;
                            thickness = selectedThickness;
                        } else
                        {
                            if (!brushCarving.TryGetValue(brush, out var carving))
                                carving = CSGOperationType.Additive;
                            if (!OutlineColor(ChiselShapeProblem.None, false, false, carving, out color, out thickness))
                                continue;
                        }

                        var modelTransform	= outline.transform;
                        Matrix4x4 transformation;
                        if (modelTransform)
                            transformation = modelTransform.localToWorldMatrix * (Matrix4x4)state.nodeToTree;
                        else
                            transformation = state.nodeToTree;

                        var drawOutline       = (VisualizationMode & VisualizationMode.Outline) == VisualizationMode.Outline;
                        var drawSimpleOutline = (VisualizationMode & VisualizationMode.SimpleOutline) == VisualizationMode.SimpleOutline;
                        var simpleColor       = selected && !hasProblem ? ColorManager.UnselectedOutlineColor : color;

                        // the wireframe is a copy of the brush's outline, unless it's out of date
                        if (state.hasOutline && wireframe.outlineHash == state.outlineHash)
                        {
                            var matrixIndex = outlineMatrices.Length;
                            outlineMatrices.Add(transformation);
                            if (drawOutline)       ChiselRenderer.AddOutlineLines(outlineLines, state.outline, matrixIndex, color, thickness);
                            if (drawSimpleOutline) ChiselRenderer.AddSimpleOutlineLines(outlineLines, state.outline, matrixIndex, simpleColor);
                            continue;
                        }

                        FlushOutlineLines();
                        if (drawOutline)
                            brushOutlineRenderer.DrawOutlines(transformation, wireframe, color, thickness: thickness, onlyInnerLines: false);

                        if (drawSimpleOutline)
                            brushOutlineRenderer.DrawSimpleOutlines(transformation, wireframe, simpleColor);
                    }
                    FlushOutlineLines();

                    foreach (var shape in shapeOutlines.Values)
                    {
                        var shapeProblem = shape.problem != ChiselShapeProblem.None;
                        if (shape.wireframe == null || !shape.node.Valid || (shape.selected || shapeProblem) != (pass == 1))
                            continue;
                        if (!OutlineColor(shape.problem, shape.selected, shape.locked, shape.carving, out var color, out var thickness))
                            continue;
                        Matrix4x4 transformation = shape.node.NodeToTreeSpaceMatrix;
                        if (shape.modelTransform)
                            transformation = shape.modelTransform.localToWorldMatrix * transformation;

                        if ((VisualizationMode & VisualizationMode.Outline) == VisualizationMode.Outline)
                            brushOutlineRenderer.DrawOutlines(transformation, shape.wireframe, color, thickness: thickness, onlyInnerLines: false);

                        if ((VisualizationMode & VisualizationMode.SimpleOutline) == VisualizationMode.SimpleOutline)
                            brushOutlineRenderer.DrawSimpleOutlines(transformation, shape.wireframe, shape.selected && !shapeProblem ? ColorManager.UnselectedOutlineColor : color);
                    }
                }
                foreach (var generator in shapelessGenerators)
                {
                    if (generator)
                        DrawShapeless(generator, ColorManager.ProblemOutlineColor);
                }
                brushOutlineRenderer.End();
            }
        }

        static readonly HashSet<GeneratorSurface> s_NoSurfaces = new();

        void UpdateSurfaceState()
        {
            if (s_ClearSurfaceCache)
            {
                s_SurfaceOutlineCache.Clear();
                s_ClearSurfaceCache = false;
            }
            if (s_UpdateSurfaceSelection)
            {
                s_UpdateSurfaceSelection = false;
                UpdateSurfaceSelection();
                s_UpdateSurfaceLineCache = true;
            }
            // the borders are made again as they're drawn, of the generators whose shapes changed
            if (s_UpdateSurfaceWireframe)
            {
                s_UpdateSurfaceWireframe = false;
                s_UpdateSurfaceLineCache = true;
            }
            if (s_UpdateSurfaceLineCache)
            {
                // outside the surface tools, their selection and hover only while asked for; the highlight always
                var showSelection = (VisualizationMode & VisualizationMode.Surface) == VisualizationMode.Surface || showSelectedSurfaces;
                var selection	= showSelection ? ChiselSurfaceSelectionManager.SelectedSurfaces : s_NoSurfaces;
                var hovered		= showSelection ? ChiselSurfaceSelectionManager.HoveredSurfaces  : s_NoSurfaces;
                s_UpdateSurfaceLineCache = false;
                surfaceOutlineRenderer.Begin();
                // the selected ones first, the hovered and highlighted ones over them
                for (int pass = 0; pass < 2; pass++)
                {
                    foreach (var surface in outlinedSurfaces)
                    {
                        var isSelected = selection.Contains(surface);
                        var isHovered  = hovered.Contains(surface) || highlightedSurfaces.Contains(surface);
                        if (isHovered != (pass == 1) || (!isHovered && !isSelected))
                            continue;
                        var wireframe = BorderOf(surface);
                        if (wireframe == null)
                            continue;

                        var color = !isHovered ? ColorManager.SelectedOutlineColor
                                  : isSelected ? ColorManager.SelectedHoverOutlineColor
                                               : ColorManager.PreSelectedOutlineColor;
                        surfaceOutlineRenderer.DrawOutlines(ToWorld(surface.generator), wireframe, color, thickness: 1.0f);
                    }
                }
                surfaceOutlineRenderer.End();
            }
        }

        // from a generator's space, which its surfaces' borders are in
        static Matrix4x4 ToWorld(ChiselGeneratorComponent generator)
        {
            var modelTransform = ChiselNodeHierarchyManager.FindModelTransformOfTransform(generator.hierarchyItem.Transform);
            Matrix4x4 transformation = generator.TopTreeNode.NodeToTreeSpaceMatrix;
            return modelTransform ? modelTransform.localToWorldMatrix * transformation : transformation;
        }

        // The lines are made once and fade as they're drawn
        void DrawPing(Camera camera)
        {
            if (pingedSurfaces.Count == 0)
                return;
            var alpha = PingAlpha(EditorApplication.timeSinceStartup - pingStart);
            if (alpha <= 0)
            {
                PingSurfaces(null);
                return;
            }
            if (s_UpdatePingLines)
            {
                s_UpdatePingLines = false;
                pingOutlineRenderer.Begin();
                foreach (var surface in pingedSurfaces)
                {
                    var wireframe = BorderOf(surface, pingedBorders);
                    if (wireframe != null)
                        pingOutlineRenderer.DrawOutlines(ToWorld(surface.generator), wireframe, ColorManager.PreSelectedOutlineColor, thickness: kPingThickness);
                }
                pingOutlineRenderer.End();
                // the borders of many surfaces take a while to make the first time: it fades from when it's seen
                if (!pingDrawn)
                {
                    pingDrawn = true;
                    pingStart = EditorApplication.timeSinceStartup;
                    alpha     = 1;
                }
            }
            SceneHandleMaterialManager.LineAlphaMultiplier = alpha;
            pingOutlineRenderer.RenderAll(camera);
            SceneView.RepaintAll();
        }

        int prevFocus = 0;

        public void OnSceneGUI(SceneView sceneView)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            var camera = sceneView.camera;

            if (Tools.current != Tool.Custom)
                VisualizationMode = VisualizationMode.Outline;

            // defer surface updates when it's not currently visible
            if ((VisualizationMode & VisualizationMode.Surface) == VisualizationMode.Surface)
            {
                UpdateSurfaceState();
                surfaceOutlineRenderer.RenderAll(camera);
            } else
            {
                if ((VisualizationMode & (VisualizationMode.Outline | VisualizationMode.SimpleOutline)) != VisualizationMode.None)
                {
                    UpdateBrushState();
                    brushOutlineRenderer.RenderAll(camera);
                    ChiselDecalGizmos.DrawDecalsDrawingNothing();
                }
                // the selected surfaces shown in any tool while asked (a part picked in the Surface Browser), and the
                // highlighted ones (a part under the mouse there)
                if (DrawsSurfaces(false, showSelectedSurfaces, ChiselSurfaceSelectionManager.Selection.Count, highlightedSurfaces.Count))
                {
                    UpdateSurfaceState();
                    surfaceOutlineRenderer.RenderAll(camera);
                }
            }

            DrawPing(camera);

            var handleRenderer = GetHandleRenderer(camera);
            handleRenderer.End();
            handleRenderer.RenderAll(camera);
            handleRenderer.Begin();
            Measurements.PaintDeferredLabels();

            var focus = Chisel.Editors.SceneHandleUtility.FocusControl;
            if (prevFocus != focus)
            {
                prevFocus = focus;
                SceneView.RepaintAll();
            }
        }
    }
}
