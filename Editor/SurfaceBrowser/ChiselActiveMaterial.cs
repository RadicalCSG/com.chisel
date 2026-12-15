using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // New brushes get the active material, the one last picked in the Surface Browser, on every surface
    public static class ChiselActiveMaterial
    {
        /// <summary>The material a new brush gets when it matches no surface: the active one, the default wall material
        /// when there is none</summary>
        public static Material ForNewBrushes
        {
            get
            {
                var material = ChiselSurfaceBrowserPrefs.ActiveMaterial;
                return material != null ? material : ChiselProjectSettings.DefaultWallMaterial;
            }
        }

        static readonly int kRowHash = "ChiselActiveMaterialRow".GetHashCode();

        // as high as three rows beside it
        static float ThumbnailSize => 3 * EditorGUIUtility.singleLineHeight + 2 * EditorGUIUtility.standardVerticalSpacing;
        const float kColumnMinWidth  = 210;
        internal const float kColumnLabelWidth = 64;
        const float kGap             = 4;
        static readonly GUIContent kOpenContent = new(string.Empty, "Click to open the Surface Browser on it");

        /// <summary>A block showing a material a tool uses: its thumbnail, which opens the Surface Browser on it, and to
        /// its right the tool's options, one line each (rows, drawn in the rects they are given, their labels
        /// kColumnLabelWidth wide), with Chisel's material field under them, whose pick goes to picked. The column is at
        /// least columnMinWidth wide, so the options fit. noMaterial is shown when there is none</summary>
        public static void RowGUI(Material material, GUIContent noMaterial, System.Action<Material> picked, System.Action<Rect>[] rows = null,
                                  float columnMinWidth = 0)
        {
            var field = BlockGUI(material, false, rows, columnMinWidth);
            ChiselMaterialField.Draw(field, material, false, false, noMaterial, picked);
        }

        /// <summary>The same block for a material property, such as the selected decals' (a dash when they differ)</summary>
        public static void RowGUI(SerializedProperty property, System.Action<Rect>[] rows = null, float columnMinWidth = 0)
        {
            var mixed = property.hasMultipleDifferentValues;
            var field = BlockGUI(mixed ? null : property.objectReferenceValue as Material, mixed, rows, columnMinWidth);
            ChiselMaterialField.Draw(field, property);
        }

        // One rect the full width, as the rows above and below get, laid out by hand: the thumbnail at its left, and the
        // rows stacked from its bottom up, so the field, the last, ends level with the thumbnail. Returns the field's rect
        static Rect BlockGUI(Material material, bool mixed, System.Action<Rect>[] rows, float columnMinWidth)
        {
            var line    = EditorGUIUtility.singleLineHeight;
            var spacing = EditorGUIUtility.standardVerticalSpacing;
            var size    = ThumbnailSize;
            var count   = (rows?.Length ?? 0) + 1;
            var height  = Mathf.Max(size, count * line + (count - 1) * spacing);
            var block   = EditorGUILayout.GetControlRect(false, height, GUILayout.MinWidth(size + kGap + Mathf.Max(kColumnMinWidth, columnMinWidth)));

            ThumbnailGUI(new Rect(block.x, block.yMax - size, size, size), material, mixed);

            var column = Rect.MinMaxRect(block.x + size + kGap, block.y, block.xMax, block.yMax);
            Rect RowRect(int index) => new(column.x, column.yMax - (count - index) * line - (count - 1 - index) * spacing, column.width, line);
            if (rows != null)
            {
                var labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = kColumnLabelWidth;
                try
                {
                    for (int i = 0; i < rows.Length; i++)
                        rows[i](RowRect(i));
                }
                finally
                {
                    EditorGUIUtility.labelWidth = labelWidth;
                }
            }
            return RowRect(count - 1);
        }

        // the one preview drawn last
        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        static readonly ChiselKeptPreviews s_Previews = new();

        static void ThumbnailGUI(Rect thumbnail, Material material, bool mixed)
        {
            var id = GUIUtility.GetControlID(kRowHash, FocusType.Passive, thumbnail);
            var current = Event.current;
            switch (current.type)
            {
                case EventType.MouseDown when current.button == 0 && thumbnail.Contains(current.mousePosition):
                    current.Use();
                    if (material != null) ChiselSurfaceBrowserWindow.Open(material);
                    else ChiselSurfaceBrowserWindow.Open();
                    GUIUtility.ExitGUI();
                    break;
                case EventType.Layout when !mixed:
                    ChiselMaterialThumbnail.Draw(thumbnail, material, null, s_Previews);
                    break;
                case EventType.Repaint:
                {
                    // the frame's own background first, the preview on it
                    EditorStyles.objectFieldThumb.Draw(thumbnail, GUIContent.none, id, false, thumbnail.Contains(current.mousePosition));
                    var inner = new Rect(thumbnail.x + 2, thumbnail.y + 2, thumbnail.width - 4, thumbnail.height - 4);
                    EditorGUI.DrawRect(inner, ChiselEditorColors.ThumbnailBackground);
                    // painted again until the preview has loaded
                    if (!mixed && !ChiselMaterialThumbnail.Draw(inner, material, null, s_Previews))
                        HandleUtility.Repaint();
                    s_Previews.EndPaint();
                    break;
                }
            }
            GUI.Label(thumbnail, kOpenContent);
        }

        /// <summary>A surface for a face an edit makes: the active material, the default wall material when there is none</summary>
        public static ChiselSurface NewSurface()
        {
            var surface  = ChiselSurfaceArray.CreateNewSurface();
            var material = ChiselSurfaceBrowserPrefs.ActiveMaterial;
            if (material != null)
                surface.SetMaterial(material);
            return surface;
        }

        /// <summary>Gives every surface of a new generator the active material; false when there is none</summary>
        public static bool GiveTo(ChiselGeneratorComponent generator) => GiveTo(generator, ChiselSurfaceBrowserPrefs.ActiveMaterial);

        /// <summary>Gives every surface of a new generator this material; false when there is none</summary>
        public static bool GiveTo(ChiselGeneratorComponent generator, Material material)
        {
            if (material == null || !generator)
                return false;
            if (generator.SurfaceDefinition?.surfaces == null)
                generator.OnValidate();
            var surfaces = generator.SurfaceDefinition?.surfaces;
            if (surfaces == null)
                return false;
            var changed = false;
            foreach (var surface in surfaces)
            {
                if (surface == null || (surface.HasMaterial && surface.RenderMaterial == material))
                    continue;
                surface.SetMaterial(material);
                changed = true;
            }
            if (changed)
                EditorUtility.SetDirty(generator);
            return true;
        }
    }
}
