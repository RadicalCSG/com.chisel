using System;
using System.Collections.Generic;
using System.IO;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Chisel.Editors
{
    // Chisel's material field: at its left the material, its thumbnail and name, clicked on as in Unity's own field
    // (ChiselMaterialPing); at its right a button that opens ChiselMaterialPicker. A material dragged onto it is taken.
    // A decal's field takes only decal materials, a surface's any other. What the picker or the eyedropper picks
    // reaches the field on its next draw, inside the caller's change check, so it is applied and undone as any edit of
    // the field is
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselMaterialField
    {
        static readonly int kFieldHash = nameof(ChiselMaterialField).GetHashCode();

        // a material picked for a field (its object and property path), taken when the field is drawn next
        static (UnityEngine.Object target, string path, Material material)? s_Picked;
        // the field the eyedropper picks for, while it is active
        static (UnityEngine.Object target, string path)? s_Eyedropper;

        internal static bool EyedropperActive => s_Eyedropper.HasValue;

        // Picks a material for a field: it takes it when it is drawn next
        internal static void Pick(UnityEngine.Object target, string path, Material material)
        {
            s_Picked = (target, path, material);
            if (material != null)
                ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(material));
            InternalEditorUtility.RepaintAllViews();
        }

        // Gives a material property what was picked for it; true when it took something
        internal static bool ApplyPicked(SerializedProperty property)
        {
            if (!s_Picked.HasValue || property == null)
                return false;
            var picked = s_Picked.Value;
            if (picked.target != property.serializedObject.targetObject || picked.path != property.propertyPath)
                return false;
            s_Picked = null;
            property.objectReferenceValue = picked.material;
            GUI.changed = true;
            return true;
        }

        internal static void ClearPicked() { s_Picked = null; }

        /// <summary>Whether a field for decals, or for surfaces, takes a material</summary>
        internal static bool Accepts(Material material, bool decals)
        {
            return material != null && ChiselSurfaceBrowserDecals.IsDecal(material) == decals;
        }

        public static void Draw(Rect position, SerializedProperty property, bool decals = false)
        {
            ApplyPicked(property);
            var material = property.objectReferenceValue as Material;
            Field(position, material, property.hasMultipleDifferentValues, decals, kNoneContent, () => Open(position, property, decals),
                  dragged => property.objectReferenceValue = dragged);
        }

        /// <summary>The field for a material that is no property, such as the active one: picked or dropped, the material
        /// goes to picked at once; noMaterial is shown when there is none</summary>
        public static void Draw(Rect position, Material material, bool mixed, bool decals, GUIContent noMaterial, Action<Material> picked)
        {
            var current = mixed ? null : material;
            Field(position, material, mixed, decals, noMaterial,
                  () => PopupWindow.Show(position, new ChiselMaterialPicker(current, decals, chosen =>
                  {
                      if (chosen != null)
                          ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(chosen));
                      picked(chosen);
                      InternalEditorUtility.RepaintAllViews();
                  }, null)),
                  picked);
        }

        static readonly GUIContent kNoneContent = new("None");
        const float kButtonWidth = 20;
        const float kButtonGap   = 2;

        static void Field(Rect position, Material material, bool mixed, bool decals, GUIContent noMaterial, Action open, Action<Material> dropped)
        {
            var id = GUIUtility.GetControlID(kFieldHash, FocusType.Keyboard, position);
            var current = Event.current;
            var button  = new Rect(position.xMax - kButtonWidth, position.y, kButtonWidth, position.height);
            var shown   = new Rect(position.x, position.y, position.width - kButtonWidth - kButtonGap, position.height);
            var type    = current.type;
            // grayed out, its material can still be looked at; enabled, the event is only ignored where the field is out of
            // sight
            if (!GUI.enabled && current.rawType == EventType.MouseDown && shown.Contains(current.mousePosition))
            {
                GUI.enabled = true;
                type = current.type;
                GUI.enabled = false;
            }
            switch (type)
            {
                case EventType.DragUpdated:
                case EventType.DragPerform:
                    if (position.Contains(current.mousePosition) && Dragged(decals) is Material dragged)
                    {
                        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                        if (current.type == EventType.DragPerform)
                        {
                            DragAndDrop.AcceptDrag();
                            dropped(dragged);
                            ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(dragged));
                            GUI.changed = true;
                        }
                        current.Use();
                    }
                    break;
                case EventType.MouseDown when current.button == 0 && button.Contains(current.mousePosition):
                    GUIUtility.keyboardControl = id;
                    open();
                    current.Use();
                    break;
                case EventType.MouseDown when current.button == 0 && shown.Contains(current.mousePosition):
                {
                    GUIUtility.keyboardControl = id;
                    current.Use();
                    if (mixed || material == null)
                        break;
                    if (current.clickCount == 1)
                        ChiselMaterialPing.Show(material);
                    else if (current.clickCount == 2)
                    {
                        ChiselMaterialPing.Open(material);
                        // what is selected changed, and with it what is drawn here
                        GUIUtility.ExitGUI();
                    }
                    break;
                }
                case EventType.KeyDown when GUIUtility.keyboardControl == id &&
                                            (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter || current.keyCode == KeyCode.Space):
                    open();
                    current.Use();
                    break;
                case EventType.Repaint:
                {
                    var content = mixed ? new GUIContent(HotspotTileChoice.kDash) : material != null
                        ? new GUIContent(material.name, AssetPreview.GetMiniThumbnail(material))
                        : noMaterial;
                    EditorStyles.objectField.Draw(shown, content, id, false, shown.Contains(current.mousePosition));
                    EditorStyles.popup.Draw(button, GUIContent.none, id, false, button.Contains(current.mousePosition));
                    break;
                }
            }
        }

        static Material Dragged(bool decals)
        {
            foreach (var dragged in DragAndDrop.objectReferences)
                if (dragged is Material material && Accepts(material, decals)) return material;
            return null;
        }

        // the eyedropper takes a surface's material: only for a surface's field
        static void Open(Rect position, SerializedProperty property, bool decals)
        {
            var target = property.serializedObject.targetObject;
            var path = property.propertyPath;
            var current = property.hasMultipleDifferentValues ? null : property.objectReferenceValue as Material;
            PopupWindow.Show(position, new ChiselMaterialPicker(current, decals, picked => Pick(target, path, picked),
                                                                decals ? null : () => StartEyedropper(target, path)));
        }

        // The eyedropper: a click on a Chisel surface in the Scene view picks its material; anywhere else nothing, and
        // Escape stops it
        internal static void StartEyedropper(UnityEngine.Object target, string path)
        {
            s_Eyedropper = (target, path);
            SceneView.duringSceneGui -= EyedropperGUI;
            SceneView.duringSceneGui += EyedropperGUI;
            SceneView.lastActiveSceneView?.Focus();
            SceneView.RepaintAll();
        }

        internal static void StopEyedropper()
        {
            s_Eyedropper = null;
            SceneView.duringSceneGui -= EyedropperGUI;
            SceneView.RepaintAll();
        }

        static readonly int kEyedropperHash = "ChiselMaterialEyedropper".GetHashCode();
        static readonly List<SurfaceReference> s_Found = new();

        // The material of the Chisel surface at a point of a scene view, null when there is none
        static Material MaterialAt(Vector2 mousePosition, out bool overSurface)
        {
            s_Found.Clear();
            overSurface = ChiselClickSelectionManager.FindSurfaceReferences(mousePosition, false, s_Found, out _, out var surface) && surface != null;
            return overSurface ? surface.RenderMaterial : null;
        }

        // Picks the material of a surface for the field the eyedropper picks for, and stops it
        internal static bool PickFrom(SurfaceReference surface)
        {
            if (!s_Eyedropper.HasValue || surface == null)
                return false;
            var field = s_Eyedropper.Value;
            StopEyedropper();
            Pick(field.target, field.path, surface.RenderMaterial);
            return true;
        }

        static void EyedropperGUI(SceneView sceneView)
        {
            if (!s_Eyedropper.HasValue)
            {
                SceneView.duringSceneGui -= EyedropperGUI;
                return;
            }
            var current = Event.current;
            var id = GUIUtility.GetControlID(kEyedropperHash, FocusType.Passive);
            switch (current.GetTypeForControl(id))
            {
                case EventType.Layout:
                    HandleUtility.AddDefaultControl(id);
                    break;
                case EventType.MouseMove:
                    sceneView.Repaint();
                    break;
                case EventType.Repaint:
                {
                    MaterialAt(current.mousePosition, out var over);
                    EditorGUIUtility.AddCursorRect(new Rect(0, 0, sceneView.position.width, sceneView.position.height), over ? MouseCursor.ArrowPlus : MouseCursor.NotAllowed);
                    break;
                }
                case EventType.MouseDown when current.button == 0:
                {
                    MaterialAt(current.mousePosition, out var over);
                    if (over)
                    {
                        s_Found.Clear();
                        ChiselClickSelectionManager.FindSurfaceReferences(current.mousePosition, false, s_Found, out _, out var surface);
                        PickFrom(surface);
                    }
                    current.Use();
                    break;
                }
                case EventType.KeyDown when current.keyCode == KeyCode.Escape:
                    StopEyedropper();
                    current.Use();
                    break;
            }
        }
    }

    // A compact material picker for Chisel's material fields: search, an eyedropper for Chisel surfaces, the favorite and
    // the recently used materials, a grid of every material the field takes (ChiselMaterialCatalog), None, and the
    // Surface Browser.
    // A decal's field takes only decal materials, a surface's only the others. Hidden folders are left out
    sealed class ChiselMaterialPicker : PopupWindowContent
    {
        const float  kWidth       = 360;
        const float  kPad         = 6;
        const float  kHeader      = 18;
        const float  kCell        = 64;
        const float  kThumb       = 56;
        const float  kRecentThumb = 42;
        const int    kGridRows    = 4;
        const double kIndexSeconds = 0.01;
        const string kSearchControl = "ChiselMaterialPickerSearch";

        const string kEyedropperTooltip = "Pick a material from a Chisel surface in the Scene view (Escape stops)";
        static readonly GUIContent kNoneContent    = new("None", "No material");
        static readonly GUIContent kBrowserContent = new("Open Surface Browser", "Open the Surface Browser with this material selected");
        static readonly GUIContent kHotspotContent = new(string.Empty, "Has a hotspot layout");

        readonly Material current;
        readonly bool decals;
        readonly Action<Material> pick;
        readonly Action eyedropper;
        readonly GUIContent eyedropperContent = EyedropperContent();
        readonly List<string> favorites;
        readonly List<string> recent;
        readonly List<string> listed = new();
        string search = string.Empty;
        int highlighted = -1;
        int hovered = -1;
        string hoveredRow;      // the title of the row of thumbnails the mouse is over, and which of them
        int hoveredInRow = -1;
        int columns = 1;
        Vector2 scroll;
        bool focused;
        Texture2D checker;
        ChiselPreviewCache previews;

        public ChiselMaterialPicker(Material current, bool decals, Action<Material> pick, Action eyedropper = null)
        {
            this.current = current;
            this.decals = decals;
            this.pick = pick;
            this.eyedropper = eyedropper;
            bool Accepts(string path) => ChiselMaterialField.Accepts(AssetDatabase.LoadAssetAtPath<Material>(path), decals);
            favorites = MaterialPaths(ChiselSurfaceBrowserPrefs.Favorites, AssetDatabase.GUIDToAssetPath, ChiselProjectSettings.IsHidden, Accepts);
            recent    = MaterialPaths(ChiselSurfaceBrowserPrefs.Recent, AssetDatabase.GUIDToAssetPath, ChiselProjectSettings.IsHidden, Accepts);
            ChiselMaterialCatalog.IndexSome(kIndexSeconds);
            UpdateList();
            var currentPath = current != null ? AssetDatabase.GetAssetPath(current) : null;
            highlighted = listed.Count == 0 ? -1 : Mathf.Max(0, listed.IndexOf(currentPath));
        }

        /// <summary>The paths of the materials in the grid, in order</summary>
        internal List<string> Listed => listed;
        internal IReadOnlyList<string> RecentlyUsed => recent;
        internal IReadOnlyList<string> FavoriteMaterials => favorites;
        internal string Search
        {
            get => search;
            set
            {
                search = value ?? string.Empty;
                UpdateList();
                highlighted = listed.Count == 0 ? -1 : 0;
                scroll = Vector2.zero;
            }
        }

        // Unity's eyedropper icon, as the color field has it
        internal static GUIContent EyedropperContent()
        {
            var icon = EditorGUIUtility.isProSkin ? EditorGUIUtility.FindTexture("d_eyeDropper.Large") : null;
            if (icon == null)
                icon = EditorGUIUtility.FindTexture("eyeDropper.Large");
            return icon != null ? new GUIContent(icon, kEyedropperTooltip) : new GUIContent("Pick", kEyedropperTooltip);
        }

        // Of the items remembered (guids, as the favorites or recently used keep them, in their order), the paths of the
        // materials the field takes that aren't hidden, each once
        internal static List<string> MaterialPaths(IReadOnlyList<string> items, Func<string, string> pathOf, Func<string, bool> isHidden,
                                                 Func<string, bool> takes)
        {
            var paths = new List<string>();
            foreach (var item in items)
            {
                if (item.Contains(":"))
                    continue;   // a decal image of a sheet
                var path = pathOf(item);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) && !isHidden(path) &&
                    !paths.Contains(path) && takes(path))
                    paths.Add(path);
            }
            return paths;
        }

        // the materials indexed so far that the field takes, by name, keeping the highlighted one highlighted
        void UpdateList()
        {
            var highlightedPath = highlighted >= 0 && highlighted < listed.Count ? listed[highlighted] : null;
            listed.Clear();
            foreach (var item in ChiselMaterialCatalog.Applicable(search, decals))
                listed.Add(item.path);
            if (highlightedPath != null)
            {
                var at = listed.IndexOf(highlightedPath);
                highlighted = at >= 0 ? at : Mathf.Min(highlighted, listed.Count - 1);
            }
        }

        static float RowHeight(List<string> paths) => paths.Count > 0 ? kHeader + kRecentThumb + kPad : 0;

        public override Vector2 GetWindowSize()
        {
            return new Vector2(kWidth, kPad + 22 + kPad + RowHeight(favorites) + RowHeight(recent) + kHeader + kGridRows * kCell + kPad + 22 + kPad);
        }

        public override void OnOpen()
        {
            editorWindow.wantsMouseMove = true;
            checker = HotspotSheetView.CreateChecker();
            previews = new ChiselPreviewCache();
        }

        public override void OnClose()
        {
            if (checker != null)
                UnityEngine.Object.DestroyImmediate(checker);
            previews?.Dispose();
        }

        public override void OnGUI(Rect rect)
        {
            var currentEvent = Event.current;
            // the materials not indexed yet are indexed while it's open, a little at a time
            if (currentEvent.type == EventType.Layout && ChiselMaterialCatalog.IsIndexing)
            {
                ChiselMaterialCatalog.IndexSome(kIndexSeconds);
                UpdateList();
                editorWindow.Repaint();
            }
            if (currentEvent.type == EventType.KeyDown)
                Keys(currentEvent);

            // search and the eyedropper
            var y = rect.y + kPad;
            var eyeWidth = eyedropper == null ? 0 : eyedropperContent.image != null ? 28f : 44f;
            GUI.SetNextControlName(kSearchControl);
            EditorGUI.BeginChangeCheck();
            var searchWidth = rect.width - 2 * kPad - (eyeWidth > 0 ? eyeWidth + kPad : 0);
            var typed = EditorGUI.TextField(new Rect(rect.x + kPad, y + 2, searchWidth, 18), search, EditorStyles.toolbarSearchField);
            if (EditorGUI.EndChangeCheck())
                Search = typed;
            if (!focused)
            {
                EditorGUI.FocusTextInControl(kSearchControl);
                focused = true;
            }
            if (eyedropper != null && GUI.Button(new Rect(rect.xMax - kPad - eyeWidth, y, eyeWidth, 22), eyedropperContent, EditorStyles.miniButton))
            {
                eyedropper.Invoke();
                editorWindow.Close();
                GUIUtility.ExitGUI();
            }
            y += 22 + kPad;

            // the favorites, in the order they were made favorites, then the recently used, the latest first
            string newRow = null;
            var newInRow = -1;
            RowGUI(rect, ref y, "FAVORITES", favorites, currentEvent, ref newRow, ref newInRow);
            RowGUI(rect, ref y, "RECENT", recent, currentEvent, ref newRow, ref newInRow);
            if ((currentEvent.type == EventType.MouseMove || currentEvent.type == EventType.Repaint) &&
                (newRow != hoveredRow || newInRow != hoveredInRow))
            {
                hoveredRow = newRow;
                hoveredInRow = newInRow;
                editorWindow.Repaint();
            }

            // every material the field takes; the one under the mouse, or else the highlighted one, named in the header
            var named = hovered >= 0 && hovered < listed.Count ? hovered : highlighted;
            var title = decals ? "DECAL MATERIALS" : "MATERIALS";
            if (named >= 0 && named < listed.Count)
                title += "  " + Path.GetFileNameWithoutExtension(listed[named]);
            else if (listed.Count == 0 && ChiselMaterialCatalog.IsIndexing)
                title += "  (finding them)";
            Header(new Rect(rect.x, y, rect.width, kHeader), title);
            y += kHeader;
            GridGUI(new Rect(rect.x, y, rect.width, kGridRows * kCell), currentEvent);
            if (currentEvent.type == EventType.Repaint)
                previews.EndPaint();
            y += kGridRows * kCell + kPad;

            // None and the browser
            if (GUI.Button(new Rect(rect.x + kPad, y, 70, 22), kNoneContent))
                Choose(null);
            var browserWidth = EditorStyles.miniButton.CalcSize(kBrowserContent).x + 16;
            if (GUI.Button(new Rect(rect.xMax - kPad - browserWidth, y, browserWidth, 22), kBrowserContent))
            {
                var material = current;
                editorWindow.Close();
                if (material != null) ChiselSurfaceBrowserWindow.Open(material);
                else ChiselSurfaceBrowserWindow.Open();
                GUIUtility.ExitGUI();
            }
        }

        // a row of thumbnails under a title, as many as fit; none, and no title, when there are none. As in the grid, the
        // one under the mouse is highlighted and named in the title
        void RowGUI(Rect rect, ref float y, string title, List<string> paths, Event currentEvent, ref string overRow, ref int overIndex)
        {
            if (paths.Count == 0)
                return;
            var named = hoveredRow == title && hoveredInRow < paths.Count ? hoveredInRow : -1;
            Header(new Rect(rect.x, y, rect.width, kHeader), named >= 0 ? title + "  " + Path.GetFileNameWithoutExtension(paths[named]) : title);
            y += kHeader;
            var x = rect.x + kPad;
            for (int i = 0; i < paths.Count; i++)
            {
                if (x + kRecentThumb > rect.xMax - kPad)
                    break;
                var cell = new Rect(x, y + 2, kRecentThumb, kRecentThumb);
                var frame = new Rect(cell.x - 2, cell.y - 2, cell.width + 4, cell.height + 4);
                var material = AssetDatabase.LoadAssetAtPath<Material>(paths[i]);
                var over = frame.Contains(currentEvent.mousePosition);
                if (over)
                {
                    overRow = title;
                    overIndex = i;
                }
                if (currentEvent.type == EventType.Repaint)
                {
                    if (material == current && current != null)
                        EditorGUI.DrawRect(frame, ChiselEditorColors.ChosenRow);
                    else if (over)
                        EditorGUI.DrawRect(frame, ChiselEditorColors.RowHover);
                }
                Thumbnail(cell, material);
                GUI.Label(cell, new GUIContent(string.Empty, material != null ? material.name : paths[i]));
                if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0 && over)
                    Choose(material);
                x += kRecentThumb + 4;
            }
            y += kRecentThumb + kPad;
        }

        // the materials as thumbnails, as many to a row as fit; only the rows in view are drawn
        void GridGUI(Rect gridRect, Event currentEvent)
        {
            const float kScrollbar = 14;
            columns = Mathf.Max(1, Mathf.FloorToInt((gridRect.width - 2 * kPad - kScrollbar) / kCell));
            var rows = (listed.Count + columns - 1) / columns;
            var content = new Rect(0, 0, gridRect.width - kScrollbar, rows * kCell);
            var newHovered = -1;
            scroll = GUI.BeginScrollView(gridRect, scroll, content);
            var firstRow = Mathf.Max(0, Mathf.FloorToInt(scroll.y / kCell));
            var lastRow  = Mathf.Min(rows - 1, Mathf.FloorToInt((scroll.y + gridRect.height) / kCell));
            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    var i = row * columns + column;
                    if (i >= listed.Count)
                        break;
                    var cell = new Rect(kPad + column * kCell, row * kCell, kCell, kCell);
                    var thumb = new Rect(cell.x + (kCell - kThumb) / 2, cell.y + (kCell - kThumb) / 2, kThumb, kThumb);
                    var material = AssetDatabase.LoadAssetAtPath<Material>(listed[i]);
                    var over = cell.Contains(currentEvent.mousePosition);
                    if (over)
                        newHovered = i;
                    if (currentEvent.type == EventType.Repaint)
                    {
                        if (i == highlighted)
                            EditorGUI.DrawRect(cell, ChiselEditorColors.ChosenRow);
                        else if (over)
                            EditorGUI.DrawRect(cell, ChiselEditorColors.RowHover);
                        EditorGUI.DrawRect(thumb, ChiselEditorColors.ThumbnailBackground);
                    }
                    Thumbnail(thumb, material);
                    if (HotspotTransformGUI.LayoutOf(material) != null)
                    {
                        var icon = new Rect(thumb.xMax - 15, thumb.y + 1, 14, 14);
                        if (currentEvent.type == EventType.Repaint)
                            DrawHotspotIcon(icon);
                        GUI.Label(icon, kHotspotContent);
                    }
                    GUI.Label(cell, new GUIContent(string.Empty, Path.GetFileNameWithoutExtension(listed[i])));
                    if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0 && over)
                        Choose(material);
                }
            }
            GUI.EndScrollView();
            if (currentEvent.type == EventType.MouseMove || currentEvent.type == EventType.Repaint)
            {
                if (!gridRect.Contains(currentEvent.mousePosition))
                    newHovered = -1;
                if (newHovered != hovered)
                {
                    hovered = newHovered;
                    editorWindow.Repaint();
                }
            }
        }

        // painted again until the previews have loaded
        void Thumbnail(Rect rect, Material material)
        {
            if (!ChiselMaterialThumbnail.Draw(rect, material, checker, previews))
                editorWindow.Repaint();
        }

        static void Header(Rect rect, string title)
        {
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(rect, ChiselEditorColors.Header);
            GUI.Label(new Rect(rect.x + kPad, rect.y, rect.width - 2 * kPad, rect.height), new GUIContent(title, title), EditorStyles.miniBoldLabel);
        }

        // a small sheet of tiles: a hotspot layout
        static void DrawHotspotIcon(Rect rect)
        {
            const float t = 1.5f;
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, t), ChiselEditorColors.Highlight);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - t, rect.width, t), ChiselEditorColors.Highlight);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, t, rect.height), ChiselEditorColors.Highlight);
            EditorGUI.DrawRect(new Rect(rect.xMax - t, rect.y, t, rect.height), ChiselEditorColors.Highlight);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + rect.height * 0.4f, rect.width, t), ChiselEditorColors.Highlight);
            EditorGUI.DrawRect(new Rect(rect.x + rect.width * 0.45f, rect.y + rect.height * 0.4f, t, rect.height * 0.6f), ChiselEditorColors.Highlight);
        }

        /// <summary>Where the highlighted material moves with an arrow key in a grid this many to a row: left and right by
        /// one, up and down by a row, staying in the grid</summary>
        internal static int Step(int highlighted, KeyCode key, int columns, int count)
        {
            if (count == 0)
                return -1;
            if (highlighted < 0)
                return 0;
            var step = key switch
            {
                KeyCode.LeftArrow  => -1,
                KeyCode.RightArrow => 1,
                KeyCode.UpArrow    => -columns,
                KeyCode.DownArrow  => columns,
                _                  => 0
            };
            var next = highlighted + step;
            return next < 0 || next >= count ? Mathf.Clamp(highlighted, 0, count - 1) : next;
        }

        // The arrows go through the grid, Enter picks, Escape closes
        void Keys(Event currentEvent)
        {
            switch (currentEvent.keyCode)
            {
                case KeyCode.UpArrow:
                case KeyCode.DownArrow:
                case KeyCode.LeftArrow when string.IsNullOrEmpty(search):
                case KeyCode.RightArrow when string.IsNullOrEmpty(search):
                    if (listed.Count == 0)
                        return;
                    highlighted = Step(highlighted, currentEvent.keyCode, columns, listed.Count);
                    var top = (highlighted / columns) * kCell;
                    if (top < scroll.y) scroll.y = top;
                    else if (top + kCell > scroll.y + kGridRows * kCell) scroll.y = top + kCell - kGridRows * kCell;
                    currentEvent.Use();
                    editorWindow.Repaint();
                    break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (highlighted >= 0 && highlighted < listed.Count)
                        Choose(AssetDatabase.LoadAssetAtPath<Material>(listed[highlighted]));
                    currentEvent.Use();
                    break;
                case KeyCode.Escape:
                    editorWindow.Close();
                    currentEvent.Use();
                    GUIUtility.ExitGUI();
                    break;
            }
        }

        void Choose(Material material)
        {
            pick?.Invoke(material);
            editorWindow.Close();
            GUIUtility.ExitGUI();
        }
    }
}
