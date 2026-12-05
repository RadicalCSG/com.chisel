using System.Linq;
using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using CanEditMultipleObjects = UnityEditor.CanEditMultipleObjects;
using CustomEditor           = UnityEditor.CustomEditor;
using Undo                   = UnityEditor.Undo;
using GUIUtility             = UnityEngine.GUIUtility;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselBrushComponent))]
    [CanEditMultipleObjects]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselBrushEditor : ChiselGeneratorEditor<ChiselBrushComponent>
    {
        readonly static Dictionary<ChiselBrushComponent, ChiselEditableOutline> s_ActiveOutlines = new();
		static bool s_GeneratorModified = false;

		protected override void OnUndoRedoPerformed()
        {
            base.OnUndoRedoPerformed();
            var activeGenerators = s_ActiveOutlines.Keys.ToArray();
            foreach (var generator in activeGenerators)
            {
                generator.definition.ResetValidState();
				generator.definition.BrushOutline.Validate();
                generator.definition.BrushOutline.CalculatePlanes();
                s_ActiveOutlines[generator] = new ChiselEditableOutline(generator);
                UpdateEditableOutline(generator);
            }
        }


        protected override void OnGeneratorSelected(ChiselBrushComponent generator)
        {
            if (generator.definition.IsValid)
                CommitChanges();
            else
                CancelChanges();

            s_ActiveOutlines[generator] = new ChiselEditableOutline(generator);
        }

        protected override void OnGeneratorDeselected(ChiselBrushComponent generator)
        {
            if (generator.definition.IsValid)
                CommitChanges();
            else
                CancelChanges();

            ChiselTopologySelectionManager.DeselectAll(generator);
            s_ActiveOutlines.Remove(generator);
            if (generator.definition.EnsurePlanarPolygons())
            {
                generator.NumberSurfacesByFaces(ChiselActiveMaterial.NewSurface);
                generator.OnValidate();
            }
        }

		protected override void OnScene(IChiselHandles handles, ChiselBrushComponent generator)
        {
            if (!s_ActiveOutlines.TryGetValue(generator, out ChiselEditableOutline editableOutline) ||
                editableOutline == null)
                return;

            if (editableOutline.DoHandles(handles, generator.definition.IsInsideOut))
                UpdateEditableOutline(generator);

            if (ShouldCommit(s_GeneratorModified, GUIUtility.hotControl))
                CommitChanges();
        }

        // Changes are committed once the operation that made them is over: when no handle holds the mouse. Committing
        // replaces the editable outlines, so while a handle holds the mouse (from the press that starts a drag on) it
        // would take away what that drag works from. A change made without holding the mouse, like a delete, is over at
        // once.
        internal static bool ShouldCommit(bool modified, int hotControl) => modified && hotControl == 0;

        // Creates a new optimized/fixed brushMesh based on the brushMesh inside of the generator
        // this will not be copied to the generator until the current operation is complete. 
        // This prevents, for example, dragging an edge over another edge DURING a dragging operation messing things up.
        void UpdateEditableOutline(ChiselBrushComponent generator)
        {
            s_GeneratorModified = true;
            var outline = s_ActiveOutlines[generator];

            var internalBrushMesh = new BrushMesh(outline.brushMesh);
            
            // Removes infinitely thin polygons (for instance, when snapping edges to edges)
            internalBrushMesh.RemoveDegenerateTopology(out outline.edgeRemap, out outline.polygonRemap);

            generator.OnValidate();

			internalBrushMesh.CalculatePlanes();

			generator.definition.BrushOutline = internalBrushMesh;

            if (generator.definition.EnsurePlanarPolygons())
                generator.OnValidate();

            outline.Rebuild();
        }

        // When moving an edge/vertex we want to keep using the original mesh since we might be collapsing polygons 
        // when snapping vertices/edges together. If we always use the current mesh then we'd suddenly may be moving
        // something else than we started out with. When we're done with the movement and release the mouse we want
        // this to become permanent however, and that's what this method does.
        void CommitChanges()
        {
            if (!s_GeneratorModified)
                return;

            var activeGenerators = s_ActiveOutlines.Keys.ToList();
            for (int i = activeGenerators.Count - 1; i >= 0; i--)
                if (activeGenerators[i] == null) activeGenerators.RemoveAt(i);
            if (activeGenerators.Count > 0)
            {
                if (!ChiselEditability.TryRecord(activeGenerators.ToArray(), activeGenerators.Count == 1 ? "Modified brush" : "Modified brushes"))
                {
                    s_GeneratorModified = false;
                    return;
                }

                foreach (var generator in activeGenerators)
                    Commit(generator, s_ActiveOutlines[generator]);

                // Create new outlines for our generators
                foreach (var generator in activeGenerators)
                    s_ActiveOutlines[generator] = new ChiselEditableOutline(generator);
            }

            s_GeneratorModified = false;
        }

        // What an edit leaves once it is done: no unused vertices, the selection following them, and the surfaces in the
        // order of the faces (ChiselBrushComponent.NumberSurfacesByFaces)
        internal static void Commit(ChiselBrushComponent generator, ChiselEditableOutline outline)
        {
            // We remove redundant vertices here since in editableOutline we make the assumption that the vertices
            // between the original and the 'fixed' brushMesh are identical.
            // This makes it a lot easier to find 'soft edges'.
            outline.vertexRemap = generator.definition.BrushOutline.RemoveUnusedVertices();
            ChiselEditableOutline.RemapSelection(generator.definition.BrushOutline, outline.selection, outline.vertexRemap, outline.edgeRemap, outline.polygonRemap);

            var renumbered = generator.NumberSurfacesByFaces(ChiselActiveMaterial.NewSurface);

            // Ensure Undo registers any changes
            generator.definition.BrushOutline = new BrushMesh(generator.definition.BrushOutline);
            if (renumbered)
                generator.OnValidate();
        }

        void CancelChanges()
        {
            if (!s_GeneratorModified)
                return;

            s_GeneratorModified = false;
            var activeGenerators = s_ActiveOutlines.Keys.ToArray();
            foreach (var generator in activeGenerators)
                s_ActiveOutlines[generator] = new ChiselEditableOutline(generator);
            UndoAllChanges();
        }
    }
}