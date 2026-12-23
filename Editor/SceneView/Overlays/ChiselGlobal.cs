using System;
using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;

// Just a misc. collections of buttons we don't have a more sensible place for
namespace Chisel.Editors
{
    [EditorToolContext("Chisel Tools")]
    [Icon(ChiselNodeComponent.kIconBasePath + "chisel_tools" + ChiselNodeComponent.kIconExtension)]
    public class ChiselToolsContext : EditorToolContext
    {
        // Chisel's tools name this context in their [EditorTool]s, with these priorities: the editor shows a context's
        // tools in the order of their priorities, and tools of equal priority in an order that changes each time it starts
        internal const int kPlacementToolPriority     = 100;
        internal const int kEditGeneratorToolPriority = 110;
        internal const int kExtrudeToolPriority       = 120;
        internal const int kClipToolPriority          = 130;
        internal const int kUVToolPriority            = 140;
        internal const int kPaintToolPriority         = 150;
        internal const int kPolygonDecalToolPriority  = 160;
        internal const int kMovePivotToolPriority     = 170;

        public override void OnActivated()
        {
        }

        public override void OnWillBeDeactivated()
        {

		}


        public override void OnToolGUI(EditorWindow window)
        {
        }

        // the Scene view's context menu, opened with a right click
        public override void PopulateMenu(DropdownMenu menu)
        {
            ChiselPointTypeMenu.Populate(menu);
        }
    }


    [EditorToolbarElement(id, typeof(SceneView))]
    class CenterPivotOnSelectionButton : EditorToolbarButton
    {
        public const string id       = nameof(ChiselGlobalToolbar) + "/" + nameof(CenterPivotOnSelectionButton);
        public const string kTooltip = "Center Pivot On Selection Center";


        public CenterPivotOnSelectionButton()
        {
            ChiselToolbarUtility.SetupToolbarElement(this, ChiselIcon.CenterPivotOnSelectionCenter, kTooltip);
            this.clicked += OnClicked;
            ChiselToolbarUtility.ListenWhileShown(this,
                () => { ChiselSelectionManager.GeneratorSelectionUpdated += UpdateEnabledState; UpdateEnabledState(); },
                () => ChiselSelectionManager.GeneratorSelectionUpdated -= UpdateEnabledState);
        }

        protected void UpdateEnabledState()
        {
            bool enabled = ChiselSelectionManager.AreNodesSelected;
            if (this.enabledSelf != enabled)
                this.SetEnabled(enabled);
        }

        private void OnClicked()
        {
            PIvotUtility.CenterPivotOnSelection();
        }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class CenterPivotOnEachNodeInSelectionButton : EditorToolbarButton
    {
        public const string id          = nameof(ChiselGlobalToolbar) + "/" + nameof(CenterPivotOnEachNodeInSelectionButton);
        public const string kTooltip    = "Center Pivot On Each Node In Selection";


        public CenterPivotOnEachNodeInSelectionButton()
        {
            ChiselToolbarUtility.SetupToolbarElement(this, ChiselIcon.CenterPivotOnEach, kTooltip);
            this.clicked += OnClicked;
            ChiselToolbarUtility.ListenWhileShown(this,
                () => { ChiselSelectionManager.GeneratorSelectionUpdated += UpdateEnabledState; UpdateEnabledState(); },
                () => ChiselSelectionManager.GeneratorSelectionUpdated -= UpdateEnabledState);
        }

        protected void UpdateEnabledState()
        {
            bool enabled = ChiselSelectionManager.AreNodesSelected;
            if (this.enabledSelf != enabled)
                this.SetEnabled(enabled);
        }

        private void OnClicked()
        {
            PIvotUtility.CenterPivotOnEachNodeInSelection();
        }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class RebuildAllButton : EditorToolbarButton
    {
        public const string id          = nameof(ChiselGlobalToolbar) + "/" + nameof(RebuildAllButton);
        public const string kTooltip    = "Rebuild everything: clears all of Chisel's caches and builds every model in the open scenes again";
        // Unity's own Refresh icon; the editor picks the skin's file
        const string kIconName          = "Refresh";

        public RebuildAllButton()
        {
            ChiselToolbarUtility.SetupToolbarElement(this, EditorGUIUtility.IconContent(kIconName).image as Texture2D, kTooltip);
            this.clicked += OnClicked;
        }

        private void OnClicked()
        {
            UnityEngine.Profiling.Profiler.BeginSample("Rebuild");
            try { ChiselNodeHierarchyManager.Rebuild(); }
            finally { UnityEngine.Profiling.Profiler.EndSample(); }
        }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ConvertToBrushesButton : EditorToolbarButton
    {
        public const string id          = nameof(ChiselGlobalToolbar) + "/" + nameof(ConvertToBrushesButton);
        public const string kTooltip    = "Convert generator to brush(es)";
        

        public ConvertToBrushesButton()  
        {
            ChiselToolbarUtility.SetupToolbarElement(this, ChiselIcon.ConvertToBrush, kTooltip);
            this.clicked += OnClicked;
            ChiselToolbarUtility.ListenWhileShown(this,
                () => { ChiselSelectionManager.GeneratorSelectionUpdated += UpdateEnabledState; UpdateEnabledState(); },
                () => ChiselSelectionManager.GeneratorSelectionUpdated -= UpdateEnabledState);
        }

        void UpdateEnabledState()
        {
            bool enabled = ChiselSelectionManager.AreGeneratorsSelected;
            if (this.enabledSelf != enabled)
                this.SetEnabled(enabled);
        }

        private void OnClicked()
        {
            UnityEngine.Profiling.Profiler.BeginSample("ConvertToBrushes");
            try
            {
                bool modified = false;
                foreach (var generator in ChiselSelectionManager.SelectedGenerators)
                {
                    if (!generator.TopTreeNode.Valid)
                        continue;
                    modified = ConvertToBrushes(generator) || modified;
                }

                if (modified)
                    EditorGUIUtility.ExitGUI();
            }
            finally { UnityEngine.Profiling.Profiler.EndSample(); }
        }

        public static bool ConvertToBrushes(ChiselGeneratorComponent chiselNode)
        {
            chiselNode.OnValidate();
            if (!chiselNode.TopTreeNode.Valid)
                return false;
            // the brushes take the generator's place, in its scene
            if (!ChiselEditability.TryMakeEditable(new UnityEngine.Object[] { chiselNode }))
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.LockReason(chiselNode));
                return false;
            }

            var topGameObject       = chiselNode.gameObject;
            var gameObjectIsActive  = topGameObject.activeSelf;
            var surfaceDefinition   = chiselNode.SurfaceDefinition;
            var nodeTypeName        = chiselNode.ChiselNodeTypeName;

            // Destroying this Generator Component will destroy the treeNode
            // So we need to copy the treeNode
            var topNode = chiselNode.TopTreeNode;
            // Set the treeNode to default in the component
            // (so when we destroy it the original treeNode doesn't get destroyed)
            chiselNode.ResetTreeNodes(doNotDestroy: true);
            // Destroy the component
            ChiselEditability.TryDestroy(chiselNode);
            // ... and then destroy the treeNode ourselves after we're done with it

            // one brush, or a branch of one, converts to one brush
            var oneBrush = topNode.Type == CSGNodeType.Brush || topNode.Count <= 1;

            bool result = false;
            try
            {
                // We set the gameobject to not be active, this will prevent a lot of messages to 
                // be send by Unity while we're still building the entire sub-hierarchy
                topGameObject.SetActive(false);
                var topComponent = ConvertTreeNodeToBrushes(topGameObject, in surfaceDefinition, topNode, chiselNode.PivotOffset);
                result = topComponent != null;
            }
            finally 
            { 
                // Activate the gameobject again (if it was active in the first place)
                topGameObject.SetActive(gameObjectIsActive);

                // Destroy the treeNode that was part of the original Generator Component
                if (topNode.Valid)
                {
                    topNode.DestroyChildren(); // destroying a node only detaches the nodes inside it
                    topNode.Destroy();
                }
            }
            UnityEditor.Undo.SetCurrentGroupName(oneBrush ? $"Converted {nodeTypeName} to brush" : $"Converted {nodeTypeName} to multiple brushes");
            return result;
        }
        
        static ChiselNodeComponent ConvertTreeNodeToBrushes(GameObject parent, in ChiselSurfaceArray surfaceDefinition, CSGTreeNode node, Vector3 pivotOffset)
        {
            if (node.Type == CSGNodeType.Brush)
            {
                var brushNode       = (CSGTreeBrush)node;
                var brushComponent  = ChiselComponentFactory.AddComponent<ChiselBrushComponent>(parent);
                if (!brushComponent)
                    return null;
                //brushComponent.transform.SetLocal(brushNode.LocalTransformation);
                brushComponent.Operation = brushNode.Operation;
                brushComponent.PivotOffset = pivotOffset;

                ConvertBrush(brushNode, in surfaceDefinition, out var brushMesh, out var newSurfaceDefinition);
                brushComponent.surfaceArray = newSurfaceDefinition;
                brushComponent.definition = new ChiselBrushDefinition { BrushOutline = brushMesh };
                return brushComponent;
            }

            if (node.Count == 1)
                return ConvertTreeNodeToBrushes(parent, in surfaceDefinition, node[0], pivotOffset);
            
            var compositeComponent = ChiselComponentFactory.AddComponent<ChiselCompositeComponent>(parent);
            if (!compositeComponent)
                return null;
            //compositeComponent.transform.SetLocal(node.LocalTransformation);
            compositeComponent.Operation = node.Operation;
            var parentTransform = compositeComponent.transform;
            for (int i = 0; i < node.Count; i++)
                ConvertChildTreeNodesToGameObjects(parentTransform, in surfaceDefinition, node[i]);
            return compositeComponent;
        }
        
        static bool ConvertBrush(CSGTreeBrush srcBrush, in ChiselSurfaceArray srcSurfaceDefinition, out BrushMesh newBrushMesh, out ChiselSurfaceArray newSurfaceDefinition)
        {
            var brushMeshBlob = BrushMeshManager.GetBrushMeshBlob(srcBrush.BrushMesh.BrushMeshID);
            newBrushMesh = BrushMeshManager.ConvertToBrushMesh(brushMeshBlob);

            newSurfaceDefinition = new ChiselSurfaceArray
            {
                surfaces = new ChiselSurface[newBrushMesh.polygons.Length]
            };
            ref var blobPolygons = ref brushMeshBlob.Value.polygons;
            for (int p = 0; p < newBrushMesh.polygons.Length; p++)
            {
                var oldDescriptionIndex = newBrushMesh.polygons[p].descriptionIndex;
                // the polygon's own details, as the generator made them (its uvs run on from the faces beside it), with its
                // surface's material: the surface's details are only where the generator started from
                var source  = srcSurfaceDefinition.surfaces[oldDescriptionIndex];
                var surface = ChiselSurface.Create(source.HasMaterial ? source.RenderMaterial : null,
                                                   p < blobPolygons.Length ? blobPolygons[p].surface.details : source.surfaceDetails);
                surface.paintSpacing = source.paintSpacing;
                newSurfaceDefinition.surfaces[p] = surface;
                newBrushMesh.polygons[p].descriptionIndex = p;
            }
            return true;
        }

        static ChiselNodeComponent ConvertChildTreeNodesToGameObjects(Transform parent, in ChiselSurfaceArray surfaceDefinition, CSGTreeNode node)
        {
            if (node.Type == CSGNodeType.Brush)
            {
                var brushNode       = (CSGTreeBrush)node;
                var brushComponent  = ChiselComponentFactory.Create<ChiselBrushComponent>("Brush", parent);
                if (!brushComponent)
                    return null;
                brushComponent.transform.SetLocal(brushNode.LocalTransformation);
                brushComponent.Operation                 = brushNode.Operation;

                ConvertBrush(brushNode, in surfaceDefinition, out var brushMesh, out var newSurfaceDefinition);
                brushComponent.surfaceArray = newSurfaceDefinition;
                brushComponent.definition = new ChiselBrushDefinition { BrushOutline = brushMesh };
                return brushComponent;
            } 
            
            var compositeComponent = ChiselComponentFactory.Create<ChiselCompositeComponent>("Composite", parent);
            if (!compositeComponent)
                return null;
            //compositeComponent.transform.SetLocal(node.LocalTransformation);
            //compositeComponent.LocalTransformation = Matrix4x4.identity;
            compositeComponent.Operation = node.Operation;
            var parentTransform = compositeComponent.transform;
            for (int i = 0; i < node.Count; i++)
                ConvertChildTreeNodesToGameObjects(parentTransform, in surfaceDefinition, node[i]);
            return compositeComponent;
        }
    }

    // On when every selected node has this operation; switching it on gives them all this operation
    abstract class ChiselOperationToggle : ChiselToggle
    {
        readonly CSGOperationType operation;

        protected ChiselOperationToggle(CSGOperationType operation, ChiselIcon icon)
            : base(icon, operation + " boolean Operation")
        {
            this.operation = operation;
            ChiselToolbarUtility.ListenWhileShown(this, Listen, StopListening);
        }

        void Listen()
        {
            ChiselSelectionManager.OperationNodesSelectionUpdated += UpdateEnabledState;
            ChiselSelectionManager.NodeOperationUpdated           += UpdateValue;
            UpdateEnabledState();
            UpdateValue();
        }

        void StopListening()
        {
            ChiselSelectionManager.OperationNodesSelectionUpdated -= UpdateEnabledState;
            ChiselSelectionManager.NodeOperationUpdated           -= UpdateValue;
        }

        protected override void SetValue(bool newValue)
        {
            if (newValue)
                ChiselSelectionManager.SetOperationForSelection(operation);
        }

        protected override void UpdateEnabledState()
        {
            bool enabled = ChiselSelectionManager.AreOperationNodesSelected;
            if (this.enabledSelf != enabled)
                this.SetEnabled(enabled);
        }

        void UpdateValue()
        {
            var currentOperation = ChiselSelectionManager.OperationOfSelectedNodes;
            bool newValue = currentOperation.HasValue && currentOperation.Value == operation;
            if (this.value != newValue)
                this.SetValueWithoutNotify(newValue);
        }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ChiselSetAdditiveOperationToggle : ChiselOperationToggle
    {
        public const string id = nameof(ChiselGlobalToolbar) + "/" + nameof(ChiselSetAdditiveOperationToggle);
        public ChiselSetAdditiveOperationToggle() : base(CSGOperationType.Additive, ChiselIcon.Additive) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ChiselSetSubtractiveOperationToggle : ChiselOperationToggle
    {
        public const string id = nameof(ChiselGlobalToolbar) + "/" + nameof(ChiselSetSubtractiveOperationToggle);
        public ChiselSetSubtractiveOperationToggle() : base(CSGOperationType.Subtractive, ChiselIcon.Subtractive) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ChiselSetIntersectingOperationToggle : ChiselOperationToggle
    {
        public const string id = nameof(ChiselGlobalToolbar) + "/" + nameof(ChiselSetIntersectingOperationToggle);
        public ChiselSetIntersectingOperationToggle() : base(CSGOperationType.Intersecting, ChiselIcon.Intersecting) { }
    }

    // on, a generator or decal being edited shows no move gizmo
    [EditorToolbarElement(id, typeof(SceneView))]
    class MoveGizmoToggle : EditorToolbarToggle
    {
        public const string id       = nameof(ChiselGlobalToolbar) + "/" + nameof(MoveGizmoToggle);
        public const string kTooltip = "Hide the move gizmo on a generator or decal while editing it";

        public MoveGizmoToggle()
        {
            text    = string.Empty;
            tooltip = kTooltip;
            // Unity's own move tool icon, for the move gizmo it shows
            onIcon  = EditorGUIUtility.IconContent("MoveTool On").image as Texture2D;
            offIcon = EditorGUIUtility.IconContent("MoveTool").image as Texture2D;
            SetValueWithoutNotify(!ChiselEditorSettings.ShowMoveGizmo);
            this.RegisterValueChangedCallback(evt =>
            {
                ChiselEditorSettings.ShowMoveGizmo = !evt.newValue;
                ChiselEditorSettings.Save();
                SceneView.RepaintAll();
            });
        }
    }

    [Overlay(typeof(SceneView), "Chisel Global")]
    [Icon(ChiselNodeComponent.kIconBasePath + "chisel_tools" + ChiselNodeComponent.kIconExtension)]
    public class ChiselGlobalToolbar : ToolbarOverlay
    {
        ChiselGlobalToolbar() : base(
            ConvertToBrushesButton.id,
            ChiselSetAdditiveOperationToggle.id,
            ChiselSetSubtractiveOperationToggle.id,
            ChiselSetIntersectingOperationToggle.id,
            CenterPivotOnSelectionButton.id,
            CenterPivotOnEachNodeInSelectionButton.id,
            BoundsSnappingToggle.id,
            PivotSnappingToggle.id,
            EdgeSnappingToggle.id,
            VertexSnappingToggle.id,
            SurfaceSnappingToggle.id,
            UVGridSnappingToggle.id,
            UVEdgeSnappingToggle.id,
            UVVertexSnappingToggle.id,
            MoveGizmoToggle.id,
            RebuildAllButton.id)
        {
        }
    }
}
