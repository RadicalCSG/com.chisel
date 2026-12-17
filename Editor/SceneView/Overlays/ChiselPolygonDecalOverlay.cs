using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Overlays;
using UnityEngine;

namespace Chisel.Editors
{
    // A polygon decal's material: while drawing, the one a decal drawn now gets, and Match Surface; with another tool,
    // the selected polygon decals' own
    [Overlay(typeof(SceneView), kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "polygon_decal" + ChiselNodeComponent.kIconExtension)]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselPolygonDecalOverlay : IMGUIOverlay, ITransientOverlay
    {
        const string kOverlayTitle = "Polygon Decal";

        public bool visible => Drawing || IsPolygonDecal(Selection.activeGameObject);

        static bool Drawing => ToolManager.activeToolType == typeof(ChiselPolygonDecalTool);

        static bool IsPolygonDecal(GameObject gameObject) => gameObject != null && gameObject.TryGetComponent<ChiselPolygonDecalComponent>(out _);

        static readonly GUIContent kMatchSurface = new("Match Surface", "A polygon decal takes the material of the surface " +
                                                       "it is drawn on, to be extruded out of it; off, it gets the active material");

        // while drawing, beside the material's thumbnail, under its field
        static readonly System.Action<Rect>[] kDrawingRows = { rect => ChiselMatchSurface.ToggleGUI(rect, kMatchSurface) };

        // the selected polygon decals, kept while the selection stays the same
        SerializedObject selectedDecals;

        /// <summary>The selected polygon decals, as one serialized object; null when none is selected</summary>
        internal static SerializedObject SelectedDecals(SerializedObject previous)
        {
            var decals = new List<Object>();
            foreach (var gameObject in Selection.gameObjects)
                if (gameObject != null && gameObject.TryGetComponent<ChiselPolygonDecalComponent>(out var decal))
                    decals.Add(decal);
            if (decals.Count == 0)
            {
                previous?.Dispose();
                return null;
            }
            if (previous != null && previous.targetObjects.Length == decals.Count &&
                System.Linq.Enumerable.SequenceEqual(previous.targetObjects, decals))
                return previous;
            previous?.Dispose();
            return new SerializedObject(decals.ToArray());
        }

        /// <summary>The material of the selected polygon decals; null and mixed when they differ</summary>
        internal static Material SelectedMaterial(out bool mixed)
        {
            using var decals = SelectedDecals(null);
            var material = decals?.FindProperty(ChiselDecalBaseComponent.kMaterialName);
            mixed = material != null && material.hasMultipleDifferentValues;
            return material == null || mixed ? null : material.objectReferenceValue as Material;
        }

        // drawing: a material picked is the active one, which needs Match Surface off to be used
        internal static void PickForDrawing(Material material)
        {
            ChiselSurfaceBrowserPrefs.ActiveMaterial = material;
            if (!ChiselEditorSettings.MatchSurface)
                return;
            ChiselEditorSettings.MatchSurface = false;
            ChiselEditorSettings.Save();
        }

        /// <summary>The material shown while drawing: the one a decal drawn on a surface with this material gets; without a
        /// surface under the mouse (null), as the other tools show, what a new brush gets</summary>
        internal static Material ShownMaterial(Material surfaceMaterial)
        {
            var material = ChiselMatchSurface.DecalMaterial(surfaceMaterial);
            return material != null ? material : ChiselActiveMaterial.ForNewBrushes;
        }

        public override void OnGUI()
        {
            if (Drawing)
            {
                ChiselPolygonDecalTool.TryGetSurfaceMaterial(out var surfaceMaterial);
                ChiselActiveMaterial.RowGUI(ShownMaterial(surfaceMaterial), GUIContent.none, PickForDrawing, kDrawingRows);
                return;
            }
            selectedDecals = SelectedDecals(selectedDecals);
            if (selectedDecals == null)
                return;
            selectedDecals.Update();
            EditorGUI.BeginChangeCheck();
            ChiselActiveMaterial.RowGUI(selectedDecals.FindProperty(ChiselDecalBaseComponent.kMaterialName));
            if (EditorGUI.EndChangeCheck())
                ChiselEditability.TryApply(selectedDecals);
        }

        public override void OnWillBeDestroyed()
        {
            selectedDecals?.Dispose();
            selectedDecals = null;
            base.OnWillBeDestroyed();
        }
    }
}
