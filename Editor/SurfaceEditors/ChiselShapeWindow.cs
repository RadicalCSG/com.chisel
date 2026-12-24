using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Draws a 2D shape flat, a generator's own or a shared one, and edits it with the handle it has in the scene: points,
    // sides, tangents and radiuses are dragged on the grid, Shift adds a point on a side and a click on the point selected changes how
    // the sides meet there. Several points are selected with a rectangle. Unity's Move, Rotate, Scale and Rect tools have
    // their handles on the selected points, and the Draw tool clicks the corners of another outline. Unity's Edit menu
    // selects, deletes and frames the points. Middle, right or Alt drag pans and the wheel zooms.
    public sealed partial class ChiselShapeWindow : EditorWindow, IHasCustomMenu
    {
        const float kStatusHeight  = 20;
        const float kPointGrab     = 8;
        const float kMinGridPixels = 8;
        const float kMinZoom       = 0.5f, kMaxZoom = 20000;
        const float kFitPart       = 0.8f;   // of the canvas a fitted shape takes up
        const float kCameraDepth   = 10;
        const int   kFillSegments  = 16;
        static readonly int   kSelectHash = "ChiselShapeWindowSelect".GetHashCode();

        internal enum Tool { Move, Rotate, Scale, Rect, Draw }

        // the generator whose own shape it is, or the shared shape
        [SerializeField] Object  edited;
        [SerializeField] bool    isLocked;           // to the shape, whatever is selected
        [SerializeField] Vector2 center;             // the place in the middle of the canvas
        [SerializeField] float   pixelsPerUnit = 64;
        [SerializeField] bool    showGrid = true;

        // an image to trace, of this window and not of the shape
        const float kMinImageWidth = 0.001f;
        [SerializeField] internal Texture2D image;
        [SerializeField] internal float     imageWidth   = 4;
        [SerializeField] internal float     imageOpacity = 0.25f;

        readonly Curve2DSelection selection = new();
        // a domain reload keeps the fields Unity can serialize, also private ones, but none that are readonly: an outline
        // half drawn is kept with the tool that draws it, and what goes with a field that isn't kept isn't either
        [SerializeField] List<Vector2> drawn = new();
        Tool     tool;
        Camera   camera;
        Rect     canvas;
        bool     fitWhenShown = true;
        Vector2? cursor;
        Vector2  selectFrom, selectTo;
        // what was pressed on the canvas: an outline's surface (-1 beside them), whether the mouse has been dragged since,
        // whether that drag moves the outline (selected once it is a drag), and the shape as it was when it started moving
        int      pressedOutline = -1;
        bool     pressDragged;
        bool     pressMoves;
        // which copy of the outline that was: a mirror image is dragged as the mouse goes, so the outline goes the other way
        int           pressedCopy;
        ShapeSymmetry pressedSymmetry;
        [System.NonSerialized] Curve2D moveFrom;
        Vector2  movePoint;
        readonly Snapping2D moveSnapping = new();
        int      undoGroup = -1;

        // the shape's filled triangles, three corners each, kept while it stays the same
        readonly List<Vector3> fill = new();
        [System.NonSerialized] internal Hash128 filledShape;

        [MenuItem("Window/Chisel/2D Shape")]
        public static void Open() { Open(ShapeOf(Selection.activeObject)); }

        public static void Open(Object shape)
        {
            var window = WindowFor(shape, Resources.FindObjectsOfTypeAll<ChiselShapeWindow>());
            // beside the ones there are, which are locked to other shapes
            if (!window)
                window = CreateWindow<ChiselShapeWindow>(typeof(ChiselShapeWindow));
            if (shape)
                window.Edit(shape);
            window.Show();
            window.Focus();
        }

        /// <summary>The window to open a shape in: the one that has it, or else one that isn't locked to another. Null
        /// when there is none; without a shape any will do</summary>
        internal static ChiselShapeWindow WindowFor(Object shape, IReadOnlyList<ChiselShapeWindow> windows)
        {
            shape = ShapeOf(shape);
            ChiselShapeWindow free = null;
            foreach (var window in windows)
            {
                if (!shape || ReferenceEquals(window.edited, shape))
                    return window;
                if (!free && !window.IsLocked)
                    free = window;
            }
            return free;
        }

        /// <summary>Whether the window keeps its shape when something else is selected, as Unity's Inspector does when it
        /// is locked. Unlocked, it shows what is selected again; without a shape there is nothing to lock it to</summary>
        internal bool IsLocked
        {
            get => isLocked && edited;
            set
            {
                if (value == IsLocked)
                    return;
                isLocked = value && edited;
                FollowSelection();
                Repaint();
            }
        }

        const string kLockName = "Lock";
        const string kLockText = "keep this shape open when the selection changes";
        static readonly GUIContent kLockContent = new();

        // called by Unity for a window's tab, where the Inspector has its lock too
        void ShowButton(Rect rect)
        {
            kLockContent.tooltip = ChiselShapeWindowShortcuts.Tooltip(ChiselShapeWindowShortcuts.kToggleLockId, kLockName, kLockText);
            using (new EditorGUI.DisabledScope(!edited))
                IsLocked = GUI.Toggle(rect, IsLocked, kLockContent, LockStyle);
        }

        internal const string kLockStyle = "IN LockButton";
        static GUIStyle LockStyle => kLockStyle;

        /// <summary>The menu of the window's tab</summary>
        public void AddItemsToMenu(GenericMenu menu)
        {
            var content = new GUIContent(kLockName);
            if (edited) menu.AddItem(content, IsLocked, () => IsLocked = !IsLocked);
            else        menu.AddDisabledItem(content, false);
        }

        /// <summary>What is edited for an object: itself when it is a shared shape, a polygon decal, a generator, or the
        /// shared shape that uses; null when it has none</summary>
        internal static Object ShapeOf(Object obj)
        {
            if (obj is GameObject gameObject)
            {
                var shared = gameObject.GetComponent<IChiselSharedShape>() as Object;
                obj = shared ? shared : gameObject.GetComponent<IChiselHasShape>() as Object;
            }
            if (!obj)
                return null;
            if (obj is IChiselUsesShape generator)
                return generator.SharedShape ? generator.SharedShape : obj;
            return obj is IChiselHasShape ? obj : null;
        }

        internal Object           Edited         => edited;
        internal Curve2DSelection SelectedPoints => selection;
        internal Tool             CurrentTool    => tool;

        /// <summary>The shape that is edited; null without one, and while what has it is destroyed (undo can bring that
        /// back, FindEditedAgain)</summary>
        internal Curve2D Shape => edited ? (edited as IChiselHasShape)?.Shape : null;

        internal void Edit(Object shape)
        {
            shape = ShapeOf(shape);
            // not ==, for which what was edited before it was destroyed is the same as the one undo brought back
            if (ReferenceEquals(edited, shape))
                return;
            edited = shape;
            selection.Clear();
            SetTool(Tool.Move);
            fitWhenShown = true;
            Repaint();
        }

        void OnEnable()
        {
            // also when the editor opens it again with its layout
            titleContent   = new GUIContent("2D Shape", ChiselEditorResources.LoadIconImages(ChiselIcon.ShapeWindow)?[0]);
            wantsMouseMove = true;
            // what the mouse was over is no longer when it leaves
            wantsMouseEnterLeaveWindow = true;
            Undo.undoRedoPerformed     += Repaint;
            Selection.selectionChanged += FollowSelection;
            Grid.GridModified          += Repaint;
            EditorApplication.modifierKeysChanged += Repaint;
            var cameraObject = EditorUtility.CreateGameObjectWithHideFlags("ChiselShapeWindow", HideFlags.HideAndDontSave, typeof(Camera));
            camera = cameraObject.GetComponent<Camera>();
            camera.enabled      = false;
            camera.orthographic = true;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane  = kCameraDepth * 2;
            camera.cameraType    = CameraType.Preview;
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed     -= Repaint;
            Selection.selectionChanged -= FollowSelection;
            Grid.GridModified          -= Repaint;
            EditorApplication.modifierKeysChanged -= Repaint;
            if (camera)
                DestroyImmediate(camera.gameObject);
        }

        // Undo brings back what was destroyed as another object with the same id
        void FindEditedAgain()
        {
            if (edited is not null && !edited && EditorUtility.EntityIdToObject(edited.GetEntityId()) is var found && found)
                edited = found;
        }

        /// <summary>Shows the shape of what is selected, as the Inspector shows what is selected: nothing when that has no
        /// shape, or nothing is selected. Locked, it keeps what it shows</summary>
        internal void FollowSelection()
        {
            if (IsLocked)
                return;
            var shape = ShapeOf(Selection.activeObject);
            // what it was locked to may be gone; until something with a shape is selected undo can bring it back, still locked
            if (!shape && isLocked)
                return;
            isLocked = false;
            Edit(shape);
        }

        // a shape changed somewhere else is shown as it is now
        void OnInspectorUpdate()
        {
            if (Shape is { } shape && HashOf(shape) != filledShape)
                Repaint();
        }

        static Hash128 HashOf(Curve2D shape)
        {
            var hash = new Hash128();
            shape.AppendTo(ref hash);
            return hash;
        }

        /// <summary>Changes the shape, undone in one step, for every generator using it when it is shared. False, with
        /// nothing changed, when it is locked or change gives null</summary>
        /// <summary>A change to points and sides on the canvas, which only the Move tool makes: with a tool that turns or
        /// sizes (Rotate, Scale, Rect) it is not made. The outline list changes outlines with any tool (Change)</summary>
        internal bool ChangeOnCanvas(string name, System.Func<Curve2D, Curve2D> change) => CanChangeOnCanvas && Change(name, change);

        internal bool Change(string name, System.Func<Curve2D, Curve2D> change)
        {
            var before = Shape;
            var after  = before == null ? null : change(before);
            if (after == null)
                return false;
            if (edited is IChiselSharedShape shared)
            {
                if (!ChiselSharedData.TryRecord(edited, null, name))
                {
                    ChiselLockGUI.ShowRefused(ChiselEditability.LockReason(edited));
                    return false;
                }
                PivotFollowsMoved(before, after);
                shared.Shape = after;
            } else
            {
                if (!ChiselLockGUI.TryRecord(edited, name))
                    return false;
                PivotFollowsMoved(before, after);
                ((IChiselHasShape)edited).Shape = after;
            }
            Repaint();
            return true;
        }

        // why the shape can't be changed, null when it can
        string lockReason;

        // the canvas's controls, taken before any other: a drag is lost when the id it started with changes
        int handleId, selectId;

        /// <summary>The control of the handle that edits the shape</summary>
        internal int HandleId => handleId;

        void OnGUI()
        {
            handleId = GUIUtility.GetControlID(SceneHandles.kCurve2DDHash, FocusType.Keyboard);
            selectId = GUIUtility.GetControlID(kSelectHash, FocusType.Passive);
            windowOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            BeginHover(Event.current);
            FindEditedAgain();
            // a generator's shape may have been shared, or its shared one unlinked
            if (edited is IChiselUsesShape { SharedShape: var sharedShape } && sharedShape)
                Edit(sharedShape);
            lockReason = edited ? ChiselEditability.LockReason(edited) : null;
            Toolbar();
            var top   = EditorStyles.toolbar.fixedHeight > 0 ? EditorStyles.toolbar.fixedHeight : EditorGUIUtility.singleLineHeight + 4;
            var area  = new Rect(0, top, position.width, position.height - top - kStatusHeight);
            var left  = HierarchyWidth(area.width);
            var right = area.x + left + kSplitterWidth;
            var shape = edited ? Shape : null;
            if (shape != null)
            {
                // a point being put on a side is selected before the shape has it
                if (GUIUtility.hotControl == 0 && (selection.selectedPoints == null || selection.selectedPoints.Length != shape.controlPoints.Length))
                    selection.selectedPoints = new bool[shape.controlPoints.Length];
                Commands(Event.current);
                // as the Edit menu's commands left it: a pasted outline is selected, and drawn, with the rest of the shape
                shape = Shape;
                KeepSelectedGroups(shape);
            }
            var imageHeight     = ImageAreaHeight();
            var hierarchyHeight = Mathf.Max(0, area.height - imageHeight - kSplitterWidth);
            HierarchyPane(new Rect(area.x, area.y, left, hierarchyHeight), shape);
            ImageArea(new Rect(area.x, area.y + hierarchyHeight, left, area.height - hierarchyHeight));
            hierarchyDragged ??= x => HierarchyWidthAt(x);
            Splitter(new Rect(area.x + left, area.y, kSplitterWidth, area.height), hierarchyDragged);
            if (shape == null)
            {
                GUILayout.BeginArea(new Rect(right, area.y, area.xMax - right, area.height));
                EditorGUILayout.HelpBox("Select something that has a 2D shape, or a shared 2D shape (Assets > Create > Chisel > 2D Shape).", MessageType.Info);
                GUILayout.EndArea();
                EndHover();
                return;
            }
            canvas = new Rect(right, area.y, Mathf.Max(kMinCanvasWidth, area.xMax - right), Mathf.Max(32, area.height));
            // laid out, the window has its size
            if (fitWhenShown && Event.current.type == EventType.Repaint)
            {
                Fit(null);
                fitWhenShown = false;
            }

            // over the canvas, so it has the mouse first and is drawn last
            BeginWindows();
            PointsOverlay();
            // last: it draws with a camera of its own
            Canvas();
            EndWindows();
            // after everything that uses the shape: its buttons may change it
            StatusBar(new Rect(0, area.yMax, position.width, kStatusHeight));
            EndHover();
        }

        // what the splitter sets when dragged, made once
        [System.NonSerialized] System.Action<float> hierarchyDragged;

        // what each tool's button shows: Unity's icons for what Unity's tools do, Chisel's for the others
        static readonly (Tool tool, string unityIcon, ChiselIcon chiselIcon, string name, string tooltip)[] kTools =
        {
            (Tool.Move,   "MoveTool",   default,                "Move",   "move points, sides and outlines"),
            (Tool.Rotate, "RotateTool", default,                "Rotate", "turn the selected points around the pivot"),
            (Tool.Scale,  "ScaleTool",  default,                "Scale",  "size the selected points from the pivot"),
            (Tool.Rect,   "RectTool",   default,                "Rect",   "size the selected points by their rectangle"),
            (Tool.Draw,   null,         ChiselIcon.ShapeDraw,   "Draw",   "draw an outline"),
        };
        static readonly GUIContent[] s_ToolContents = System.Array.ConvertAll(kTools, _ => new GUIContent());

        // Unity's own icons for these, as its Scene view's grid toolbar and its Hierarchy's Create button have them
        internal const string kShowGridIcon    = "GridVisible";
        internal const string kShowGridOnIcon  = "GridVisible On";
        internal const string kGridSnapIcon    = "SceneViewSnap";
        internal const string kGridSnapOnIcon  = "SceneViewSnap On";
        internal const string kGridSizeIcon    = "SnapIncrement";
        internal const string kCreateIcon      = "CreateAddNew";
        internal const string kCheckAgainIcon  = "Refresh";
        internal static readonly string[] kUnityIcons = { kShowGridIcon, kShowGridOnIcon, kGridSnapIcon, kGridSnapOnIcon, kGridSizeIcon, kCreateIcon, kCheckAgainIcon };

        static readonly GUIContent kShowGridContent   = new();
        static readonly GUIContent kGridSnapContent   = new();
        static readonly GUIContent kGridSizeContent   = new();
        static readonly GUIContent kFlipXContent      = new();
        static readonly GUIContent kFlipYContent      = new();
        static readonly GUIContent kSnapToGridContent = new();
        static readonly GUIContent kFrameContent      = new();
        const string kShowGridName    = "Show Grid";
        const string kShowGridText    = "show the grid";
        const string kGridSnapName    = "Grid Snapping";
        const string kGridSnapText    = "snap points to the grid";
        const string kGridSizeText    = "grid size";
        const string kFlipXName       = "Flip Horizontally";
        const string kFlipXText       = "mirror the points left to right";
        const string kFlipYName       = "Flip Vertically";
        const string kFlipYText       = "mirror the points top to bottom";
        const string kSnapToGridName  = "Snap to Grid";
        const string kSnapToGridText  = "move the points onto the grid";
        static readonly GUIContent kPivotContent      = new("Pivot");
        static readonly GUIContent kCenterContent     = new("Center");
        static readonly GUIContent kCheckAgainContent = new();
        const string kFrameName       = "Frame Selected";
        const string kFrameText       = "frame the selection, or the whole shape";
        const string kPivotText       = "turn and size around the shape's origin";
        const string kCenterText      = "turn and size around the middle of the outline";
        const string kCheckAgainName  = "Check Locks Again";
        const string kCheckAgainText  = "a lock may be gone, a checkout that failed may work now";
        // Unity's Frame Selected, which the Edit menu sends the window under the mouse as a command
        internal const string kUnityFrameSelectedId = "Main Menu/Edit/Frame Selected in Window under Cursor";

        // A tool's button: its icon, or its name while that isn't there, and what it's for with the key for it
        internal static GUIContent ToolContent(Tool which, bool on)
        {
            var index = System.Array.FindIndex(kTools, known => known.tool == which);
            var (_, unityIcon, chiselIcon, name, tooltip) = kTools[index];
            var image    = unityIcon != null ? EditorGUIUtility.IconContent(on ? unityIcon + " On" : unityIcon).image
                                             : ChiselEditorResources.GetIconContent(chiselIcon)[on ? 1 : 0].image;
            var shortcut = UnityEditor.ShortcutManagement.ShortcutManager.instance.GetShortcutBinding(ChiselShapeWindowShortcuts.IdOf(which)).ToString();
            var content  = s_ToolContents[index];
            content.image   = image;
            content.text    = image ? null : name;
            content.tooltip = string.IsNullOrEmpty(shortcut) ? $"{name}: {tooltip}" : $"{name} ({shortcut}): {tooltip}";
            return content;
        }

        // The toolbar's buttons: an icon, Chisel's where Unity has none for it, and a tooltip with the name, key and what it does
        static GUIContent IconButton(GUIContent content, Texture image, string id, string name, string what)
        {
            content.image = image;
            return Keyed(content, id, name, what);
        }

        static Texture ImageOf(ChiselIcon icon) => ChiselEditorResources.GetIconContent(icon)[0].image;

        internal static GUIContent FlipContent(bool horizontally) => horizontally
            ? IconButton(kFlipXContent, ImageOf(ChiselIcon.FlipHorizontal), ChiselShapeWindowShortcuts.kFlipHorizontallyId, kFlipXName, kFlipXText)
            : IconButton(kFlipYContent, ImageOf(ChiselIcon.FlipVertical),   ChiselShapeWindowShortcuts.kFlipVerticallyId,   kFlipYName, kFlipYText);
        internal static GUIContent SnapToGridContent() =>
            IconButton(kSnapToGridContent, ImageOf(ChiselIcon.SnapToGrid), ChiselShapeWindowShortcuts.kSnapToGridId, kSnapToGridName, kSnapToGridText);
        internal static GUIContent FrameContent() =>
            IconButton(kFrameContent, ImageOf(ChiselIcon.FrameSelected), kUnityFrameSelectedId, kFrameName, kFrameText);
        internal static GUIContent CheckAgainContent() =>
            IconButton(kCheckAgainContent, EditorGUIUtility.IconContent(kCheckAgainIcon).image, ChiselShapeWindowShortcuts.kCheckLocksAgainId, kCheckAgainName, kCheckAgainText);

        static readonly GUIContent kSymmetricXContent    = new();
        static readonly GUIContent kSymmetricYContent    = new();
        static readonly GUIContent kApplySymmetryContent = new();
        const string kSymmetricXName    = "Symmetric Horizontally";
        const string kSymmetricYName    = "Symmetric Vertically";
        const string kApplySymmetryName = "Apply Symmetry";
        const string kSymmetricXText    = "keep left and right alike";
        const string kSymmetricYText    = "keep top and bottom alike";
        const string kApplySymmetryText = "make the mirror images outlines of their own";

        internal static GUIContent SymmetryContent(ShapeSymmetry across, bool on)
        {
            var horizontal = across == ShapeSymmetry.Horizontal;
            var image      = ChiselEditorResources.GetIconContent(horizontal ? ChiselIcon.SymmetricHorizontally : ChiselIcon.SymmetricVertically)[on ? 1 : 0].image;
            return horizontal ? IconButton(kSymmetricXContent, image, ChiselShapeWindowShortcuts.kSymmetricHorizontallyId, kSymmetricXName, kSymmetricXText)
                              : IconButton(kSymmetricYContent, image, ChiselShapeWindowShortcuts.kSymmetricVerticallyId,   kSymmetricYName, kSymmetricYText);
        }
        internal static GUIContent ApplySymmetryContent() =>
            IconButton(kApplySymmetryContent, ImageOf(ChiselIcon.ApplySymmetry), ChiselShapeWindowShortcuts.kApplySymmetryId, kApplySymmetryName, kApplySymmetryText);

        // Unity's toggle, with Unity's icons
        internal static GUIContent PivotContent(PivotMode mode)
        {
            var content = mode == PivotMode.Pivot ? Keyed(kPivotContent, ChiselShapeWindowShortcuts.kTogglePivotId, kPivotText)
                                                  : Keyed(kCenterContent, ChiselShapeWindowShortcuts.kTogglePivotId, kCenterText);
            content.image = EditorGUIUtility.IconContent(mode == PivotMode.Pivot ? "ToolHandlePivot" : "ToolHandleCenter").image;
            return content;
        }

        /// <summary>Switches Unity's Pivot/Center toggle, which the handles here follow</summary>
        internal void TogglePivotMode()
        {
            Tools.pivotMode = Tools.pivotMode == PivotMode.Pivot ? PivotMode.Center : PivotMode.Pivot;
            ResetPivot();
            Repaint();
        }

        void Toolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (lockReason != null)
                {
                    GUILayout.Label(new GUIContent(ChiselLockGUI.LockIcon, ChiselLockGUI.LockedText(lockReason)), EditorStyles.toolbarButton);
                    if (GUILayout.Button(CheckAgainContent(), EditorStyles.toolbarButton))
                        ChiselEditability.ClearFailedCheckouts();
                }
                GUILayout.Space(6);
                using (new EditorGUI.DisabledScope(!edited))
                {
                    foreach (var known in kTools)
                    {
                        // a locked shape can only be looked at
                        using (new EditorGUI.DisabledScope(known.tool != Tool.Move && lockReason != null))
                        {
                            var isOn = tool == known.tool;
                            if (GUILayout.Toggle(isOn, ToolContent(known.tool, isOn), EditorStyles.toolbarButton) && !isOn)
                                PickTool(known.tool);
                        }
                    }
                    GUILayout.Space(6);
                    // the Rect tool sizes from its own sides: nothing goes by the toggle while it is picked
                    using (new EditorGUI.DisabledScope(tool == Tool.Rect))
                    {
                        if (GUILayout.Button(PivotContent(Tools.pivotMode), EditorStyles.toolbarButton))
                            TogglePivotMode();
                    }
                    GUILayout.Space(6);
                    GridButtons();
                    GUILayout.Space(6);
                    // as their keys do: on the selected points, or on every point when none are. Grayed out with a tool
                    // that only turns and sizes the points
                    using (new EditorGUI.DisabledScope(!CanChangeOnCanvas || Shape == null))
                    {
                        if (GUILayout.Button(FlipContent(horizontally: true), EditorStyles.toolbarButton))
                            Flip(horizontally: true);
                        if (GUILayout.Button(FlipContent(horizontally: false), EditorStyles.toolbarButton))
                            Flip(horizontally: false);
                        if (GUILayout.Button(SnapToGridContent(), EditorStyles.toolbarButton))
                            SnapSelectedToGrid();
                    }
                    GUILayout.Space(6);
                    SymmetryButtons();
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(FrameContent(), EditorStyles.toolbarButton))
                        Fit(selection);
                }
            }
        }

        // Whether the outlines with selected points are mirrored, and making their mirror images outlines of their own. An
        // open shape is a line, not an area with mirror images
        void SymmetryButtons()
        {
            var shape    = Shape;
            var outlines = shape != null && shape.closed && CanChangeOnCanvas ? OutlinesWithSelection() : null;
            using (new EditorGUI.DisabledScope(outlines == null || outlines.Count == 0))
            {
                SymmetryToggle(shape, outlines, ShapeSymmetry.Horizontal);
                SymmetryToggle(shape, outlines, ShapeSymmetry.Vertical);
            }
            using (new EditorGUI.DisabledScope(outlines == null || !outlines.Exists(o => shape.GetSymmetry(o) != ShapeSymmetry.None)))
            {
                if (GUILayout.Button(ApplySymmetryContent(), EditorStyles.toolbarButton) && ApplySymmetry())
                    GUIUtility.ExitGUI();
            }
        }

        // on when every outline with selected points is mirrored that way
        void SymmetryToggle(Curve2D shape, List<int> outlines, ShapeSymmetry across)
        {
            var isSet = outlines != null && outlines.Count > 0 && outlines.TrueForAll(o => (shape.GetSymmetry(o) & across) != 0);
            if (GUILayout.Toggle(isSet, SymmetryContent(across, isSet), EditorStyles.toolbarButton) != isSet)
                SetSymmetry(across, !isSet);
        }

        // As the Scene view's grid toolbar: whether the grid shows, Unity's grid snapping, and the grid's size
        void GridButtons()
        {
            kShowGridContent.image = EditorGUIUtility.IconContent(showGrid ? kShowGridOnIcon : kShowGridIcon).image;
            if (GUILayout.Toggle(showGrid, Keyed(kShowGridContent, ChiselShapeWindowShortcuts.kToggleGridId, kShowGridName, kShowGridText), EditorStyles.toolbarButton) != showGrid)
                ToggleGrid();
            // Unity's snap toggle, which Chisel's snapping follows (Snapping.TranslateSnappingActive)
            var snapping = EditorSnapSettings.snapEnabled;
            kGridSnapContent.image = EditorGUIUtility.IconContent(snapping ? kGridSnapOnIcon : kGridSnapIcon).image;
            if (GUILayout.Toggle(snapping, Keyed(kGridSnapContent, ChiselShapeWindowShortcuts.kUnityToggleSnappingId, kGridSnapName, kGridSnapText), EditorStyles.toolbarButton) != snapping)
                EditorSnapSettings.snapEnabled = !snapping;
            kGridSizeContent.image   = EditorGUIUtility.IconContent(kGridSizeIcon).image;
            kGridSizeContent.tooltip = $"Grid Size: {kGridSizeText}";
            var button = GUILayoutUtility.GetRect(kGridSizeContent, EditorStyles.toolbarDropDown, GUILayout.ExpandWidth(false));
            if (EditorGUI.DropdownButton(button, kGridSizeContent, FocusType.Passive, EditorStyles.toolbarDropDown))
                PopupWindow.Show(button, new GridSizePopup(this));
        }

        /// <summary>Shows or hides the grid</summary>
        internal void ToggleGrid()
        {
            showGrid = !showGrid;
            Repaint();
        }

        internal bool ShowsGrid => showGrid;

        /// <summary>Makes the grid this many times its size, everywhere, as Chisel's keys for it do in the scene</summary>
        internal static void ScaleGridSize(float factor)
        {
            SnappingKeyboard.MultiplyGridSnapDistance(factor);
            SceneView.RepaintAll();
            foreach (var window in Resources.FindObjectsOfTypeAll<ChiselShapeWindow>())
                window.Repaint();
        }

        // the grid's size, and keys that halve and double it
        sealed class GridSizePopup : PopupWindowContent
        {
            static readonly GUIContent kSizeContent   = new("Grid Size", "The size of the grid points snap to, the same as in the scene");
            static readonly GUIContent kHalveContent  = new("Halve");
            static readonly GUIContent kDoubleContent = new("Double");
            readonly ChiselShapeWindow window;

            public GridSizePopup(ChiselShapeWindow window) { this.window = window; }

            public override Vector2 GetWindowSize() => new(220, EditorGUIUtility.singleLineHeight * 2 + 14);

            public override void OnGUI(Rect rect)
            {
                EditorGUIUtility.labelWidth = 70;
                EditorGUI.BeginChangeCheck();
                var size = ChiselValueFieldGUI.Layout(kSizeContent, ChiselEditorSettings.UniformSnapSize, ChiselValueKind.Distance, delayed: true);
                if (EditorGUI.EndChangeCheck() && size > 0)
                {
                    ChiselEditorSettings.UniformSnapSize = size;
                    ChiselEditorSettings.Save();
                    window.Repaint();
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(Keyed(kHalveContent, ChiselShapeWindowShortcuts.kHalveGridSizeId, "Halve Grid Size", "make the grid half as big"), EditorStyles.miniButtonLeft))
                        ScaleGridSize(0.5f);
                    if (GUILayout.Button(Keyed(kDoubleContent, ChiselShapeWindowShortcuts.kDoubleGridSizeId, "Double Grid Size", "make the grid twice as big"), EditorStyles.miniButtonRight))
                        ScaleGridSize(2);
                }
            }
        }

        /// <summary>Picks a tool, as its button and key do: none but Move for a locked shape</summary>
        internal void PickTool(Tool which)
        {
            if (which != Tool.Move && lockReason != null)
                return;
            if (which != tool)
                SetTool(which);
        }

        // an outline being drawn is dropped
        internal void SetTool(Tool which)
        {
            tool = which;
            drawn.Clear();
            splitFrom = -1;
            Repaint();
        }

        // short enough for the status bar; the tools' tooltips tell the rest
        const string kMoveHint = "Click an outline, side or point to select it, drag to move, Shift-drag a side to add a point, right-click for more";
        const string kHandleHint = "Drag the handle to change the selected points; click or drag a rectangle to select";
        const string kDrawHint   = "Click corners, then the first one again or Enter; drag from point to point to split";
        const string kSplitHint  = "Let go on another point of the outline to split it there";
        const string kCloseHint  = "Click to close the outline";

        static readonly GUIContent kFinishContent   = new("Finish", "Finish (Enter): add the outline drawn to the shape");
        static readonly GUIContent kTakeBackContent = new("Take Back Point");
        static readonly GUIContent kCancelContent   = new("Cancel", "Cancel (Escape): stop drawing, keeping nothing drawn");
        // where the buttons for drawing were put in the status bar: Finish, Take Back Point and Cancel; none when not shown
        readonly Rect[] drawingButtons = new Rect[3];

        internal Rect DrawingButtonRect(int button) => drawingButtons[button];

        void StatusBar(Rect area)
        {
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(area.x, area.y, area.width, kSplitterWidth), ChiselEditorColors.Separator);
            System.Array.Clear(drawingButtons, 0, drawingButtons.Length);
            if (tool == Tool.Draw && lockReason == null)
                area.xMax = DrawingButtons(area);
            kHintContent.text  = kHintContent.tooltip = StatusHint;
            kPlaceContent.text = StatusPlace;
            var hint  = area;
            hint.width = StatusHintWidth(area.width, EditorStyles.miniLabel.CalcSize(kHintContent).x, EditorStyles.miniLabel.CalcSize(kPlaceContent).x);
            GUI.Label(hint, kHintContent, EditorStyles.miniLabel);
            GUI.Label(new Rect(hint.xMax, area.y, area.xMax - hint.xMax, area.height), kPlaceContent, EditorStyles.miniLabel);
        }

        static readonly GUIContent kHintContent = new(), kPlaceContent = new();
        const float kPlaceSpacing = 12;

        /// <summary>How much of the status bar what can be done has: all it needs, so it stays put while the place after
        /// it changes. It is cut off where the bar is too narrow for both, the place isn't</summary>
        internal static float StatusHintWidth(float width, float hint, float place) => Mathf.Max(0, Mathf.Min(hint + kPlaceSpacing, width - place));

        // while an outline is drawn, its keys as buttons at the status bar's right end, so they can be found; where the
        // rest of the status bar ends
        float DrawingButtons(Rect area)
        {
            Keyed(kTakeBackContent, ChiselShapeWindowShortcuts.kTakeBackPointId, "take back the last corner drawn");
            var x = area.xMax - 2;
            for (int i = drawingButtons.Length - 1; i >= 0; i--)
            {
                var width = DrawingButtonStyle(i).CalcSize(DrawingButtonContent(i)).x;
                x -= width;
                drawingButtons[i] = new Rect(x, area.y + 1, width, area.height - 2);
            }
            for (int i = 0; i < drawingButtons.Length; i++)
            {
                var enabled = i switch { 0 => drawn.Count >= 3, 1 => drawn.Count > 0, _ => true };
                using (new EditorGUI.DisabledScope(!enabled))
                {
                    if (!GUI.Button(drawingButtons[i], DrawingButtonContent(i), DrawingButtonStyle(i)))
                        continue;
                }
                switch (i)
                {
                    case 0:  FinishDrawing(); break;
                    case 1:  TakeBackPoint(); break;
                    default: SetTool(Tool.Move); break;
                }
            }
            return x - 4;
        }

        static GUIContent DrawingButtonContent(int button) => button switch { 0 => kFinishContent, 1 => kTakeBackContent, _ => kCancelContent };
        static GUIStyle   DrawingButtonStyle(int button)   => button switch { 0 => EditorStyles.miniButtonLeft, 1 => EditorStyles.miniButtonMid, _ => EditorStyles.miniButtonRight };

        string StatusHint => lockReason != null ? ChiselLockGUI.LockedText(lockReason) : tool == Tool.Draw ? (splitFrom >= 0 ? kSplitHint : cursor.HasValue && ClosesAt(cursor.Value) ? kCloseHint : kDrawHint) : IsTransformTool(tool) ? kHandleHint : kMoveHint;

        // the place the status bar shows, null when there is none
        Vector2? shownPlace;

        // Where the point is that is held or under the mouse, there or in the hierarchy, or that a click there would add;
        // without one where the mouse is
        Vector2? PlaceToShow()
        {
            // held, also when it is dragged off the canvas
            if (tool != Tool.Draw && (cursor.HasValue || GUIUtility.hotControl == handleId) && SceneHandles.Curve2DHandleLogic.TryGetPointPlace(handleId, Shape, out var place))
                return place;
            if (!cursor.HasValue)
                return hoversRow && hoveredPoints.Count == 1 && hoveredPoints[0] < Shape.controlPoints.Length ? Shape.controlPoints[hoveredPoints[0]].position : null;
            if (tool != Tool.Draw || splitFrom >= 0)
                return cursor;
            return ClosesAt(cursor.Value) ? drawn[0] : Snapped(cursor.Value);
        }

        /// <summary>The place the status bar shows after what can be done, in the distance unit; empty without one</summary>
        internal string StatusPlace =>
            shownPlace.HasValue ? $"{Units.ToDistanceString(shownPlace.Value.x)}, {Units.ToDistanceString(shownPlace.Value.y)}" : "";

        // between places in the shape and on the canvas, whose y goes down
        internal Vector2 ToCanvas(Vector2 place) => canvas.size * 0.5f + new Vector2(place.x - center.x, center.y - place.y) * pixelsPerUnit;
        Vector2 ToShape (Vector2 local) => center + new Vector2(local.x - canvas.width * 0.5f, canvas.height * 0.5f - local.y) / pixelsPerUnit;

        // the place in the shape the mouse is at, null when it isn't over the canvas
        internal Vector2? Cursor => cursor;

        // where a place in the shape is in the window, as its events have it
        internal Vector2 ToWindow(Vector2 place)      => canvas.position + ToCanvas(place);
        internal Vector2 FromWindow(Vector2 position) => ToShape(position - canvas.position);
        internal Vector2 CanvasCenter => canvas.center;
        internal Vector2 CanvasSize   => canvas.size;

        static float GridSize => Mathf.Max(ChiselEditorSettings.UniformSnapSize, 1e-4f);

        static Grid CanvasGrid => new(Matrix4x4.identity, new Vector3(GridSize, GridSize, GridSize));

        // where a corner put at a place goes: onto the grid when points snap to it
        static Vector2 Snapped(Vector2 place)
        {
            return Snapping.GridSnappingActive ? OnGrid(place) : SnappingUtility.Quantize(place);
        }

        // the nearest place on the grid
        static Vector2 OnGrid(Vector2 place)
        {
            var size = GridSize;
            return SnappingUtility.Quantize(new Vector2(SnappingUtility.SnapValue(place.x, size), SnappingUtility.SnapValue(place.y, size)));
        }

        // Shows the selected points, or everything without a selection of at least two, with its mirror images
        void Fit(Curve2DSelection which)
        {
            var shape   = Shape;
            var points  = shape.controlPoints;
            var several = which?.selectedPoints != null && System.Array.FindAll(which.selectedPoints, selected => selected).Length > 1;
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            for (int p = 0; p < points.Length; p++)
            {
                if (several && !which.selectedPoints[p])
                    continue;
                var symmetry = several || !shape.closed ? ShapeSymmetry.None : shape.GetSymmetry(shape.OutlineOf(p));
                for (int copy = 0; copy < ShapeSymmetries.CopyCount(symmetry); copy++)
                {
                    Vector2 place = ShapeSymmetries.Mirrored(points[p].position, symmetry, copy);
                    min = Vector2.Min(min, place);
                    max = Vector2.Max(max, place);
                }
            }
            if (points.Length == 0)
                min = max = Vector2.zero;
            var size = Vector2.Max(max - min, Vector2.one * GridSize);
            center        = (min + max) * 0.5f;
            pixelsPerUnit = Mathf.Clamp(Mathf.Min(Mathf.Min(canvas.width / size.x, canvas.height / size.y) * kFitPart, ZoomBesideOverlay(size)), kMinZoom, kMaxZoom);
            Repaint();
        }

        void Canvas()
        {
            var evt = Event.current;
            GUI.BeginClip(canvas);
            var local  = evt.mousePosition;
            var inside = new Rect(0, 0, canvas.width, canvas.height).Contains(local) && !overlayRect.Contains(local + canvas.position);
            // wherever the mouse is, a drag of the canvas has it
            if (evt.type == EventType.KeyDown && evt.keyCode == ChiselKeyboardDefaults.kCancelKey && !EditorGUIUtility.editingTextField && CancelDrag())
                evt.Use();
            if (evt.type == EventType.MouseMove || evt.type == EventType.MouseDrag)
            {
                cursor = inside ? ToShape(local) : null;
                Repaint();
            }
            if (!ViewEvents(evt, local, inside))
            {
                if (evt.type == EventType.Repaint)
                    DrawGrid();

                var previous = Camera.current;
                camera.transform.position = new Vector3(center.x, center.y, -kCameraDepth);
                camera.orthographicSize   = canvas.height * 0.5f / pixelsPerUnit;
                camera.aspect             = canvas.width / canvas.height;
                Handles.SetCamera(new Rect(0, 0, canvas.width, canvas.height), camera);
                // what is under the mouse is found as if the camera's view started at the window's bottom left
                if (evt.type != EventType.Repaint)
                {
                    camera.pixelRect = new Rect(Vector2.zero, camera.pixelRect.size);
                    Camera.SetupCurrent(camera);
                }
                // the handles' cursors over the whole canvas, as they are over the whole Scene view
                SceneHandles.CursorArea = new Rect(0, 0, canvas.width, canvas.height);
                try
                {
                    using (new Handles.DrawingScope(SceneHandles.HandleColor, Matrix4x4.identity))
                    {
                        if (evt.type == EventType.Repaint)
                        {
                            DrawFill();
                            DrawHoveredPoints();
                        }
                        else if (evt.type == EventType.MouseMove && inside && GUIUtility.hotControl == 0 && tool != Tool.Draw)
                            HoverOnCanvas(local);
                        EditShape(evt, inside);
                        TransformHandle(evt);
                        if (tool == Tool.Draw)
                            DrawEvents(evt, local, inside);
                        else
                            SelectEvents(evt, local, inside);
                        if (evt.type != EventType.Layout)
                            shownPlace = PlaceToShow();
                    }
                }
                finally { SceneHandles.CursorArea = null; }
                if (evt.type == EventType.Repaint)
                {
                    // back to drawing the window
                    Handles.BeginGUI();
                    DrawWarnings();
                    Handles.EndGUI();
                }
                if (previous)
                    Camera.SetupCurrent(previous);
                // the window's keys wherever the mouse is in it, unless a field is being typed in
                if (evt.type == EventType.KeyDown && !EditorGUIUtility.editingTextField)
                    Keys(evt);
                if (inside && evt.type == EventType.ContextClick && lockReason == null)
                {
                    evt.Use();
                    MenuAt(local).ShowAsContext();
                }
            }
            GUI.EndClip();
        }

        // how far the mouse went since the right button was pressed on the canvas; null when it's not for panning
        Vector2? rightMoved;
        bool     rightPans;

        void Pan(Vector2 moved) { center += new Vector2(-moved.x, moved.y) / pixelsPerUnit; }

        // panning and zooming; true when the event was for that
        bool ViewEvents(Event evt, Vector2 local, bool inside)
        {
            switch (evt.type)
            {
                case EventType.MouseDown when evt.button == 1:
                    rightMoved = inside && GUIUtility.hotControl == 0 ? Vector2.zero : null;
                    rightPans  = false;
                    return true;
                case EventType.MouseDrag when evt.button == 1:
                {
                    if (!rightMoved.HasValue)
                        return true;
                    rightMoved += evt.delta;
                    if (!rightPans && rightMoved.Value.magnitude <= SceneHandleUtility.kDragThreshold)
                        return true;
                    // the first time with what it moved before it was a drag
                    Pan(rightPans ? evt.delta : rightMoved.Value);
                    rightPans = true;
                    evt.Use();
                    return true;
                }
                case EventType.MouseUp when evt.button == 1:
                    rightMoved = null;
                    return true;
                // the click that comes after letting go of the button
                case EventType.ContextClick when rightPans:
                    rightPans = false;
                    evt.Use();
                    return true;
                case EventType.ScrollWheel when inside:
                {
                    var under = ToShape(local);
                    pixelsPerUnit = Mathf.Clamp(pixelsPerUnit * (evt.delta.y > 0 ? 1 / 1.15f : 1.15f), kMinZoom, kMaxZoom);
                    center += under - ToShape(local);
                    evt.Use();
                    return true;
                }
                case EventType.MouseDrag when evt.button == 2 || (evt.button == 0 && evt.alt && GUIUtility.hotControl == 0):
                {
                    Pan(evt.delta);
                    evt.Use();
                    return true;
                }
                // so no handle takes them
                case EventType.MouseDown when evt.button == 2 || (evt.button == 0 && evt.alt):
                    return true;
            }
            return false;
        }

        // where the warning at a point is, from it and how big, in pixels
        static readonly Rect kWarning = new(8, -24, 16, 16);

        // a point on the one after it looks like one point
        void DrawWarnings()
        {
            var shape = Shape;
            foreach (var p in PointsOnTheNext(shape))
            {
                var at = ToCanvas(shape.controlPoints[p].position);
                GUI.DrawTexture(new Rect(at + kWarning.position, kWarning.size), ChiselHierarchyDecorator.WarningIcon, ScaleMode.ScaleToFit);
            }
        }

        // where the warning at a point in this place is drawn, its middle
        internal static Vector2 WarningOffset => kWarning.center;

        // The image to trace, and over it the grid's lines, as few as keep them apart, and the two through the origin
        void DrawGrid()
        {
            EditorGUI.DrawRect(new Rect(0, 0, canvas.width, canvas.height), ChiselEditorColors.Canvas);
            if (image)
            {
                var size = new Vector2(imageWidth, imageWidth * image.height / image.width) * pixelsPerUnit;
                GUI.DrawTexture(new Rect(ToCanvas(Vector2.zero) - size * 0.5f, size), image, ScaleMode.StretchToFill, true, 0, new Color(1, 1, 1, imageOpacity), 0, 0);
            }
            if (!showGrid)
                return;
            var step = GridSize;
            while (step * pixelsPerUnit < kMinGridPixels)
                step *= 2;
            var min = ToShape(new Vector2(0, canvas.height));
            var max = ToShape(new Vector2(canvas.width, 0));
            for (var x = Mathf.Ceil(min.x / step) * step; x <= max.x; x += step)
                EditorGUI.DrawRect(new Rect(ToCanvas(new Vector2(x, 0)).x, 0, 1, canvas.height), ChiselEditorColors.GridLine);
            for (var y = Mathf.Ceil(min.y / step) * step; y <= max.y; y += step)
                EditorGUI.DrawRect(new Rect(0, ToCanvas(new Vector2(0, y)).y, canvas.width, 1), ChiselEditorColors.GridLine);
            var origin = ToCanvas(Vector2.zero);
            EditorGUI.DrawRect(new Rect(origin.x, 0, 1, canvas.height), ChiselEditorColors.GridAxis);
            EditorGUI.DrawRect(new Rect(0, origin.y, canvas.width, 1), ChiselEditorColors.GridAxis);
        }

        void DrawFill()
        {
            var shape = Shape;
            var hash  = HashOf(shape);
            if (hash != filledShape)
            {
                filledShape = hash;
                GetFill(shape, fill);
            }
            var material = SceneHandleMaterialManager.CustomDotMaterial;
            if (fill.Count == 0 || !material || !material.SetPass(0))
                return;
            GL.Begin(GL.TRIANGLES);
            GL.Color(ChiselColors.ShapeFill.Value);
            foreach (var corner in fill)
                GL.Vertex(corner);
            GL.End();
        }

        // what the shape fills, in triangles of three corners each
        internal static void GetFill(Curve2D shape, List<Vector3> triangles)
        {
            triangles.Clear();
            if (shape.controlPoints.Length < 3)
                return;
            using var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp);
            var filled = blob.Value.ConvexPartition(kFillSegments, out var corners, out var ends, Allocator.Temp);
            for (int piece = 0, start = 0; filled && piece < ends.Length; start = ends[piece], piece++)
            {
                for (int c = start + 2; c < ends[piece]; c++)
                {
                    triangles.Add((Vector2)corners[start].position);
                    triangles.Add((Vector2)corners[c - 1].position);
                    triangles.Add((Vector2)corners[c].position);
                }
            }
            corners.Dispose();
            ends.Dispose();
        }

        // the shape with its handle, which a locked shape or an outline being drawn turns off
        void EditShape(Event evt, bool inside)
        {
            var id = handleId;
            // the handle's own events only start on the canvas
            if (!inside && GUIUtility.hotControl != id && evt.type != EventType.Repaint && evt.type != EventType.Layout)
                return;
            var shape       = Shape;
            var wasHot      = GUIUtility.hotControl == id;
            var wasDisabled = SceneHandles.Disabled;
            var group       = Undo.GetCurrentGroup();
            SceneHandles.Disabled = wasDisabled || lockReason != null || tool == Tool.Draw;
            var changed  = shape;
            var selected = ShownSelection(evt);
            try
            {
                // with a tool that turns or sizes, points and sides are selected and not changed: dragging them is moving
                // them, which the Move tool does
                if (IsTransformTool(tool))
                    SceneHandles.Curve2DSelectHandle(id, shape, ref selected, hoveredOutlines);
                else
                    changed = SceneHandles.Curve2DHandle(id, shape, ref selected, CanvasGrid, hoveredOutlines);
            }
            finally { SceneHandles.Disabled = wasDisabled; }
            if (evt.type == EventType.Layout)
                HandleUtility.AddDefaultControl(selectId);

            var isHot = GUIUtility.hotControl == id;
            if (isHot && !wasHot)
                undoGroup = group;
            if (changed != shape)
                Change("Edit 2D Shape", _ => changed);
            if (wasHot && !isHot && undoGroup >= 0)
            {
                Undo.CollapseUndoOperations(undoGroup);
                undoGroup = -1;
            }
            if (evt.type == EventType.Used)
                Repaint();
        }

        // A click on an outline's surface selects it; a drag from it selects it and moves everything selected with it. A
        // press beside every outline, or with Shift or Control, starts a rectangle that selects the points in it; a click
        // there selects nothing
        void SelectEvents(Event evt, Vector2 local, bool inside)
        {
            var id    = selectId;
            var isHot = GUIUtility.hotControl == id;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.MouseDown when inside && evt.button == 0 && HandleUtility.nearestControl == id && GUIUtility.hotControl == 0:
                    GUIUtility.hotControl = id;
                    GUI.FocusControl(null);
                    selectFrom     = selectTo = local;
                    pressDragged   = false;
                    pressedOutline  = Shape.OutlineAt(ToShape(local), out pressedCopy);
                    pressedSymmetry = pressedOutline >= 0 ? Shape.GetSymmetry(pressedOutline) : ShapeSymmetry.None;
                    moveFrom       = null;
                    // nothing is selected or moved before the press has become a drag
                    pressMoves     = pressedOutline >= 0 && !IsTransformTool(tool) && ChiselRectSelectionManager.GetSelectionType(evt) == SelectionType.Replace;
                    evt.Use();
                    break;
                case EventType.MouseDrag when isHot:
                    selectTo = local;
                    if (!pressDragged && Vector2.Distance(selectFrom, local) > SceneHandleUtility.kDragThreshold)
                    {
                        pressDragged = true;
                        if (pressMoves)
                            StartMovingPressed();
                    }
                    if (moveFrom != null)
                        MoveSelected(OnPressedOutline(local));
                    evt.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when isHot:
                    GUIUtility.hotControl = 0;
                    if (pressedOutline >= 0 && !pressDragged)
                        SelectOutline(pressedOutline, ChiselRectSelectionManager.GetSelectionType(evt));
                    else if (moveFrom != null)
                        Undo.CollapseUndoOperations(undoGroup);
                    else if (!pressMoves)
                        SelectIn(ToShape(selectFrom), ToShape(local), ChiselRectSelectionManager.GetSelectionType(evt));
                    undoGroup  = -1;
                    moveFrom   = null;
                    pressMoves = false;
                    evt.Use();
                    Repaint();
                    break;
                case EventType.Repaint when IsRectangleDragged:
                    SceneHandleUtility.DrawSelectionRectangle(Rect.MinMaxRect(Mathf.Min(selectFrom.x, selectTo.x), Mathf.Min(selectFrom.y, selectTo.y),
                                                                              Mathf.Max(selectFrom.x, selectTo.x), Mathf.Max(selectFrom.y, selectTo.y)));
                    break;
                case EventType.Repaint when inside && lockReason == null && !IsTransformTool(tool) && (pressMoves || (GUIUtility.hotControl == 0 && Shape.OutlineAt(ToShape(local)) >= 0)):
                    SceneHandles.SetCursor(id, MouseCursor.MoveArrow);
                    break;
            }
        }

        // a place on the canvas as it is on the pressed outline itself, when a mirror image of it was pressed
        Vector2 OnPressedOutline(Vector2 local) => pressedCopy == 0 ? local : ToCanvas(ShapeSymmetries.Mirrored(ToShape(local), pressedSymmetry, pressedCopy));

        // The press on an outline has become a drag: the outline is selected, and what is selected moves from where the
        // press was, in an undo group of its own
        void StartMovingPressed()
        {
            if (!IsOutlineSelected(pressedOutline))
                SelectOutline(pressedOutline);
            if (lockReason != null)
                return;
            undoGroup = Undo.GetCurrentGroup();
            StartMoving(OnPressedOutline(selectFrom));
        }

        // what is selected is moved as the handle moves points: the one nearest to the mouse is put on the grid
        void StartMoving(Vector2 local)
        {
            var place    = ToShape(local);
            var selected = new List<Vector3>();
            var nearest  = float.PositiveInfinity;
            moveFrom  = Shape;
            foreach (var p in SelectedIndices())
            {
                var position = moveFrom.controlPoints[p].position;
                selected.Add(position);
                if (Vector2.Distance(position, place) >= nearest)
                    continue;
                nearest   = Vector2.Distance(position, place);
                movePoint = position;
            }
            moveSnapping.Initialize(SceneHandles.Curve2DHandleLogic.SlideGrid(CanvasGrid, Matrix4x4.identity), local, movePoint, Matrix4x4.identity);
            moveSnapping.CalculateExtents(selected.ToArray());
        }

        void MoveSelected(Vector2 local)
        {
            SceneHandles.Curve2DHandleLogic.FollowGridSize(moveSnapping.WorldSlideGrid, CanvasGrid, Matrix4x4.identity);
            if (!moveSnapping.DragTo(local))
                return;
            var moved = (Vector2)(SnappingUtility.Quantize((Vector3)movePoint + moveSnapping.WorldSnappedDelta) - (Vector3)movePoint);
            var after = SceneHandles.Curve2DHandleUtility.MoveCurvePoint(moveFrom, selection, -1, moved);
            Change("Move 2D Outlines", _ => after);
        }

        // a rectangle being dragged from beside the outlines, or with Shift or the action key, selects when it is let go
        bool IsRectangleDragged => GUIUtility.hotControl == selectId && selectId != 0 && !pressMoves && pressDragged && splitFrom < 0;

        // the selection as it would be if the rectangle were let go now
        readonly Curve2DSelection rectanglePreview = new();

        /// <summary>The selection the points are drawn with: while a rectangle is dragged, as it would be if it were let
        /// go now, with the keys held now</summary>
        internal Curve2DSelection ShownSelection(Event evt)
        {
            if (!IsRectangleDragged)
                return selection;
            var count = Shape.controlPoints.Length;
            if (rectanglePreview.selectedPoints == null || rectanglePreview.selectedPoints.Length != count)
                rectanglePreview.selectedPoints = new bool[count];
            SelectedIn(ToShape(selectFrom), ToShape(selectTo), ChiselRectSelectionManager.GetSelectionType(evt), rectanglePreview.selectedPoints);
            return rectanglePreview;
        }

        internal void SelectIn(Vector2 from, Vector2 to, SelectionType selectionType)
        {
            // another array: the handle may still have the one there was
            selection.selectedPoints = SelectedIn(from, to, selectionType, new bool[Shape.controlPoints.Length]);
        }

        // which points are selected after a rectangle between two places selects, put in an array as long as the shape's
        bool[] SelectedIn(Vector2 from, Vector2 to, SelectionType selectionType, bool[] selected)
        {
            Vector2 min = Vector2.Min(from, to), max = Vector2.Max(from, to);
            var points   = Shape.controlPoints;
            for (int p = 0; p < points.Length; p++)
            {
                var position = points[p].position;
                var isInside = position.x >= min.x && position.y >= min.y && position.x <= max.x && position.y <= max.y;
                var was      = selection.selectedPoints != null && p < selection.selectedPoints.Length && selection.selectedPoints[p];
                selected[p]  = selectionType switch
                {
                    SelectionType.Additive    => was || isInside,
                    SelectionType.Subtractive => was && !isInside,
                    _                         => isInside,
                };
            }
            return selected;
        }

        // the point a drag that splits its outline started from, -1 without one; and where the mouse was pressed
        int     splitFrom = -1;
        Vector2 splitPress;

        // Clicks add corners to the outline drawn; its first corner or Enter finishes it. What a click there would do is
        // shown: the outline closed, in the color of what is selected. Before the first corner, a drag from a point to
        // another of its outline splits the outline there; a press on a point that isn't dragged is a corner there
        void DrawEvents(Event evt, Vector2 local, bool inside)
        {
            switch (evt.type)
            {
                case EventType.MouseDown when inside && evt.button == 0:
                    GUI.FocusControl(null);
                    splitFrom = drawn.Count == 0 && lockReason == null ? PointAt(local) : -1;
                    if (splitFrom >= 0)
                    {
                        // so the canvas has the mouse until it is let go, wherever that is
                        GUIUtility.hotControl = selectId;
                        splitPress = local;
                    } else
                        PlaceCorner(ToShape(local));
                    evt.Use();
                    Repaint();
                    break;
                case EventType.MouseDrag when splitFrom >= 0:
                    evt.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when splitFrom >= 0 && evt.button == 0:
                {
                    var from = splitFrom;
                    splitFrom = -1;
                    if (GUIUtility.hotControl == selectId)
                        GUIUtility.hotControl = 0;
                    if (Vector2.Distance(splitPress, local) <= SceneHandleUtility.kDragThreshold)
                        PlaceCorner(ToShape(splitPress));
                    else if (PointAt(local) is var to && to >= 0 && to != from)
                        Split(from, to);
                    evt.Use();
                    Repaint();
                    break;
                }
                case EventType.Repaint when splitFrom >= 0:
                {
                    // to the point it would be split to, in the color of what is selected when it can be
                    var shape = Shape;
                    var to    = PointAt(local);
                    var can   = to >= 0 && shape.SplitRefusal(splitFrom, to) == ShapeSplitRefusal.None;
                    var color = SceneHandles.Color;
                    SceneHandles.Color = SceneHandles.StateColor(color, isSelected: can);
                    SceneHandles.DrawAAPolyLine(can ? 4 : 3, 2, new Vector3[] { shape.controlPoints[splitFrom].position, to >= 0 ? shape.controlPoints[to].position : ToShape(local) });
                    SceneHandles.Color = color;
                    break;
                }
                case EventType.Repaint:
                {
                    // where the status bar has the mouse
                    var place  = cursor.HasValue ? Snapped(cursor.Value) : drawn.Count > 0 ? drawn[^1] : default;
                    var closes = cursor.HasValue && ClosesAt(cursor.Value);
                    var color  = SceneHandles.Color;
                    SceneHandles.Color = SceneHandles.StateColor(color, isSelected: closes);
                    for (int c = 0; c < drawn.Count; c++)
                    {
                        var next = c + 1 < drawn.Count ? drawn[c + 1] : closes ? drawn[0] : place;
                        SceneHandles.DrawAAPolyLine(closes ? 4 : 3, 2, new Vector3[] { drawn[c], next });
                    }
                    for (int c = 0; c < drawn.Count; c++)
                        Corner(drawn[c], closes && c == 0 ? kClosingCornerSize : 1);
                    if (cursor.HasValue && !closes)
                        Corner(place, 1);
                    SceneHandles.Color = color;
                    break;
                }
            }

            static void Corner(Vector2 at, float size) =>
                SceneHandles.RenderBorderedDot(at, HandleUtility.GetHandleSize(at) * SceneHandles.Curve2DHandleUtility.kCurvePointSize * size);
        }

        // the points whose row in the hierarchy the mouse is over, bigger behind their handles in the color of what is
        // hovered. The handle shows the one under the mouse on the canvas itself
        void DrawHoveredPoints()
        {
            if (!hoversRow)
                return;
            var points = Shape.controlPoints;
            var color  = SceneHandles.Color;
            SceneHandles.Color = SceneHandles.StateColor(color, isPreSelected: true);
            foreach (var point in hoveredPoints)
            {
                if (point >= points.Length)
                    continue;
                Vector2 at = points[point].position;
                SceneHandles.RenderBorderedDot(at, HandleUtility.GetHandleSize(at) * SceneHandles.Curve2DHandleUtility.kCurvePointSize * kHoveredPointSize);
            }
            SceneHandles.Color = color;
        }

        // how much bigger a point is drawn behind its handle while its row in the hierarchy is hovered
        const float kHoveredPointSize = 1.8f;

        // how much bigger the first corner is when a click closes the outline on it
        const float kClosingCornerSize = 1.8f;

        // Whether a click at a place closes the outline drawn: near its first corner, or when the corner it would add is on
        // that one
        bool ClosesAt(Vector2 place)
        {
            return drawn.Count >= 3 && (Snapped(place) == drawn[0] || Vector2.Distance(drawn[0], place) * pixelsPerUnit <= kPointGrab);
        }

        void PlaceCorner(Vector2 place)
        {
            if (ClosesAt(place))
                FinishDrawing();
            else
                AddCorner(Snapped(place));
        }

        // not on the corner before it, or the first one, which is where the outline ends
        internal void AddCorner(Vector2 place)
        {
            if (drawn.Count == 0 || (drawn[^1] != place && drawn[0] != place))
                drawn.Add(place);
        }

        static string SplitRefusalText(ShapeSplitRefusal refusal) => refusal switch
        {
            ShapeSplitRefusal.OpenShape         => "An open shape is a line: it has no outline to split",
            ShapeSplitRefusal.NextToEachOther   => "These points already have a side between them",
            ShapeSplitRefusal.OtherOutline      => "Both points have to be of the same outline",
            ShapeSplitRefusal.RoundedCorner     => "A rounded point can't be split at: its arc would be cut off",
            ShapeSplitRefusal.LineLeavesOutline => "The line between the points has to run inside their outline",
            _                                   => null,
        };

        /// <summary>Splits the outline of two points in two between them, see Curve2D.WithOutlineSplit, and selects both
        /// halves. When it can't, says why</summary>
        internal bool Split(int a, int b)
        {
            var shape   = Shape;
            var refusal = shape.SplitRefusal(a, b);
            if (refusal != ShapeSplitRefusal.None)
            {
                if (SplitRefusalText(refusal) is { } text)
                    ShowNotification(new GUIContent(text));
                return false;
            }
            var outline = shape.OutlineOf(a);
            if (!Change("Split 2D Outline", before => before.WithOutlineSplit(a, b)))
                return false;
            SelectOutlines(new[] { outline, outline + 1 });
            return true;
        }

        /// <summary>Adds the outline drawn to the shape, a hole when it is inside of it, and selects it</summary>
        internal bool FinishDrawing()
        {
            if (drawn.Count < 3)
                return false;
            var points = drawn.ConvertAll(place => new CurveControlPoint2D(place)).ToArray();
            if (!Change("Draw 2D Outline", shape => shape.WithOutline(points, shape.OperationFor(points))))
                return false;
            SelectOutline(Shape.OutlineCount - 1);
            SetTool(Tool.Move);
            return true;
        }

        void Keys(Event evt)
        {
            switch (evt.keyCode)
            {
                case ChiselKeyboardDefaults.kCancelKey when tool == Tool.Draw:
                    SetTool(Tool.Move);
                    break;
                // with nothing going on, the points are deselected
                case ChiselKeyboardDefaults.kCancelKey when SelectedIndices().Count > 0:
                    selection.selectedPoints = new bool[Shape.controlPoints.Length];
                    break;
                case ChiselKeyboardDefaults.kFinishKey or ChiselKeyboardDefaults.kFinishKeypadKey when tool == Tool.Draw:
                    FinishDrawing();
                    break;
                default:
                    return;
            }
            evt.Use();
            Repaint();
        }

        /// <summary>Ends the drag going on, of the canvas, a point or side, or a tool's handle, with everything it changed
        /// put back as it was: Escape. False when nothing is dragged</summary>
        internal bool CancelDrag()
        {
            var hot = GUIUtility.hotControl;
            if (hot == 0)
                return false;
            int group;
            if (hot == selectId)
            {
                // a rectangle or a split selects or changes nothing until the mouse is let go
                group          = moveFrom != null ? undoGroup : -1;
                moveFrom       = null;
                pressedOutline = -1;
                pressDragged   = false;
                pressMoves     = false;
                splitFrom      = -1;
            } else if (transformFrom != null)
            {
                group          = transformGroup;
                transformFrom  = null;
                transformGroup = -1;
            } else if (IsPivotHeld)
            {
                // back where it was; it is no change to the shape
                PutPivotBack();
                group = -1;
            } else if (hot == handleId)
                group = undoGroup;
            else
                return false;
            GUIUtility.hotControl = 0;
            undoGroup = -1;
            if (group >= 0)
                Undo.RevertAllDownToGroup(group);
            Repaint();
            return true;
        }

        /// <summary>Whether corners of another outline are being drawn, so one can be taken back</summary>
        internal bool IsDrawingPoints => tool == Tool.Draw && drawn.Count > 0;

        /// <summary>Takes back the last corner drawn, as Delete and its own key do</summary>
        internal void TakeBackPoint()
        {
            if (drawn.Count == 0)
                return;
            drawn.RemoveAt(drawn.Count - 1);
            Repaint();
        }

        // Unity's Edit menu, its keys included, does to the points what it does to objects in the Scene view. A field being
        // typed in has the menu to itself
        void Commands(Event evt)
        {
            if ((evt.type != EventType.ValidateCommand && evt.type != EventType.ExecuteCommand) || EditorGUIUtility.editingTextField)
                return;
            var execute  = evt.type == EventType.ExecuteCommand;
            var selected = SelectedIndices().Count > 0;
            // where the shape can't be changed (it is locked, or the tool only turns or sizes) what would change it is not
            // taken, so the Edit menu shows it can't be done. Unity does nothing with a command the focused window leaves
            var editable = CanChangeOnCanvas;
            switch (evt.commandName)
            {
                case ChiselUnityCommands.kSelectAll:
                    if (execute) selection.SelectAll(Shape.controlPoints.Length);
                    break;
                case ChiselUnityCommands.kDeselectAll:
                    if (execute) selection.selectedPoints = new bool[Shape.controlPoints.Length];
                    break;
                case ChiselUnityCommands.kInvertSelection:
                    if (execute) InvertSelection();
                    break;
                case ChiselUnityCommands.kFrameSelected:
                    if (execute) Fit(selection);
                    break;
                case ChiselUnityCommands.kSoftDelete or ChiselUnityCommands.kDelete when tool == Tool.Draw:
                    if (drawn.Count == 0)
                        return;
                    if (execute) TakeBackPoint();
                    break;
                case ChiselUnityCommands.kSoftDelete or ChiselUnityCommands.kDelete:
                    if (!selected || !editable)
                        return;
                    if (execute) RemoveSelected();
                    break;
                default:
                    if (!ClipboardCommand(evt.commandName, execute, editable))
                        return;
                    break;
            }
            evt.Use();
            Repaint();
        }

        void InvertSelection()
        {
            var count    = Shape.controlPoints.Length;
            var selected = new bool[count];
            for (int p = 0; p < count; p++)
                selected[p] = selection.selectedPoints == null || p >= selection.selectedPoints.Length || !selection.selectedPoints[p];
            selection.selectedPoints = selected;
        }

        internal List<int> SelectedIndices()
        {
            var selected = new List<int>();
            var count    = Mathf.Min(selection.selectedPoints?.Length ?? 0, Shape.controlPoints.Length);
            for (int p = 0; p < count; p++)
            {
                if (selection.selectedPoints[p])
                    selected.Add(p);
            }
            return selected;
        }

        /// <summary>Removes the selected points, and outlines left with fewer than three. Not the last outline</summary>
        internal bool RemoveSelected()
        {
            if (selectedGroups.Count > 0)
                return RemoveSelectedRows();
            var selected = SelectedIndices();
            if (selected.Count == 0)
                return false;
            if (Shape.WithoutPoints(selected) == null)
            {
                ShowNotification(new GUIContent("A shape has at least one outline, of three points"));
                return false;
            }
            if (!Change("Delete 2D Points", shape => shape.WithoutPoints(selected)))
                return false;
            selection.Clear();
            return true;
        }

        /// <summary>Whether the shape can be changed now</summary>
        /// <summary>Whether the shape can be changed: it isn't locked. The outline list goes by it, with any tool</summary>
        internal bool CanChange => edited && lockReason == null;

        /// <summary>Whether what changes points and sides on the canvas is on: only with the Move tool (and while drawing),
        /// not with a tool that turns and sizes the points that are there (Rotate, Scale, Rect). The canvas, its menu, the
        /// toolbar's buttons, the Edit menu's keys and the points' fields go by it</summary>
        internal bool CanChangeOnCanvas => CanChange && !IsTransformTool(tool);

        /// <summary>Selects the points of these outlines, and no others</summary>
        internal void SelectOutlines(IEnumerable<int> outlines)
        {
            var shape    = Shape;
            var selected = new bool[shape.controlPoints.Length];
            foreach (var outline in outlines)
            {
                for (int p = shape.OutlineStart(outline); p < shape.OutlineEnd(outline); p++)
                    selected[p] = true;
            }
            selection.selectedPoints = selected;
            Repaint();
        }

        /// <summary>The outlines whose points are all selected</summary>
        internal List<int> SelectedOutlines()
        {
            var shape    = Shape;
            var outlines = new List<int>();
            var selected = selection.selectedPoints;
            if (selected == null || selected.Length != shape.controlPoints.Length)
                return outlines;
            for (int o = 0; o < shape.OutlineCount; o++)
            {
                var all = true;
                for (int p = shape.OutlineStart(o); p < shape.OutlineEnd(o) && all; p++)
                    all = selected[p];
                if (all)
                    outlines.Add(o);
            }
            return outlines;
        }

        /// <summary>Shows the selected points, or the whole shape when none are</summary>
        internal void FrameSelected() => Fit(selection);

        internal void SelectOutline(int outline, SelectionType selectionType = SelectionType.Replace)
        {
            var shape    = Shape;
            var selected = new bool[shape.controlPoints.Length];
            if (selectionType != SelectionType.Replace)
            {
                foreach (var p in SelectedIndices())
                    selected[p] = true;
            }
            for (int p = shape.OutlineStart(outline); p < shape.OutlineEnd(outline); p++)
                selected[p] = selectionType != SelectionType.Subtractive;
            selection.selectedPoints = selected;
            Repaint();
        }

        bool IsOutlineSelected(int outline)
        {
            var shape    = Shape;
            var selected = SelectedIndices();
            for (int p = shape.OutlineStart(outline); p < shape.OutlineEnd(outline); p++)
            {
                if (!selected.Contains(p))
                    return false;
            }
            return true;
        }

        int PointAt(Vector2 local)
        {
            var points  = Shape.controlPoints;
            var nearest = -1;
            var closest = kPointGrab;
            for (int p = 0; p < points.Length; p++)
            {
                var distance = Vector2.Distance(ToCanvas(points[p].position), local);
                if (distance > closest)
                    continue;
                closest = distance;
                nearest = p;
            }
            return nearest;
        }

        /// <summary>Selects what the context menu at a place on the canvas is for, unless it is selected: the point there, the
        /// two points of the side there (isPoint for both), or the outline whose surface is there. With a tool that turns
        /// or sizes, what is selected stays selected. Returns the outline, -1 without one</summary>
        internal int SelectForMenu(Vector2 local, out bool isPoint)
        {
            var shape = Shape;
            var point = PointAt(local);
            // with a tool that turns or sizes, the menu is for what is selected already: where its pivot goes
            var keeps = IsTransformTool(tool) && SelectedIndices().Count > 0;
            isPoint = point >= 0;
            if (isPoint)
            {
                if (!keeps && !SelectedIndices().Contains(point))
                {
                    selection.selectedPoints        = new bool[shape.controlPoints.Length];
                    selection.selectedPoints[point] = true;
                    Repaint();
                }
                return shape.OutlineOf(point);
            }
            var side    = SceneHandles.Curve2DHandleLogic.SideUnderMouse(handleId);
            if (side >= 0 && side < shape.controlPoints.Length)
            {
                isPoint = true;
                var next     = shape.NextPoint(side);
                var selected = SelectedIndices();
                if (!keeps && (!selected.Contains(side) || !selected.Contains(next)))
                    SelectPoints(new[] { side, next });
                return shape.OutlineOf(side);
            }
            var outline = shape.OutlineAt(ToShape(local));
            if (!keeps && outline >= 0 && !IsOutlineSelected(outline))
                SelectOutline(outline);
            return outline;
        }

        // Unity's menu, with a line between groups of items only where both have items
        sealed class Menu
        {
            public readonly GenericMenu items = new();
            bool line;

            /// <summary>The items after this are a group of their own</summary>
            public void Line() => line = items.GetItemCount() > 0;

            public void Add(string text, bool isSet, GenericMenu.MenuFunction chosen)
            {
                BeforeItem();
                items.AddItem(new GUIContent(text), isSet, chosen);
            }

            public void AddDisabled(string text, bool isSet)
            {
                BeforeItem();
                items.AddDisabledItem(new GUIContent(text), isSet);
            }

            void BeforeItem()
            {
                if (line)
                    items.AddSeparator(string.Empty);
                line = false;
            }
        }

        /// <summary>The context menu for a place on the canvas, with what it is for selected: what is done to the selected
        /// points, to the outlines they are in, and to the shape, in groups of their own</summary>
        internal GenericMenu MenuAt(Vector2 local)
        {
            var shape   = Shape;
            var point   = PointAt(local);
            var outline = SelectForMenu(local, out var isPoint);
            var menu    = new Menu();
            // What changes points and sides is the Move tool's: with a tool that turns or sizes it is there, grayed out
            var canEdit = CanChangeOnCanvas;
            void Edit(string name, bool isSet, GenericMenu.MenuFunction chosen)
            {
                if (canEdit) menu.Add(name, isSet, chosen);
                else         menu.AddDisabled(name, isSet);
            }
            if (outline >= 0)
            {
                var selected = SelectedIndices();
                if (point >= 0 && HasPivot(tool))
                    menu.Add(kPlacePivotAtPoint, false, () => PlacePivotAtPoint(point));
                AddPivotItems(menu);
                menu.Line();
                foreach (var (type, name, _) in kPointTypes)
                {
                    var chosen = type;
                    Edit(name, selected.TrueForAll(p => shape.controlPoints[p].constraint1 == chosen), () => SetType(chosen));
                }
                menu.Line();
                Edit("Flip Horizontally", false, () => Flip(horizontally: true));
                Edit("Flip Vertically",   false, () => Flip(horizontally: false));
                menu.Line();
                Edit("Snap to Grid",      false, () => SnapSelectedToGrid());
                if (selected.Count >= 3)
                    Edit("Shape from Selection", false, () => ShapeFromSelection());
                if (isPoint)
                    Edit(selected.Count > 1 ? "Delete Points" : "Delete Point", false, () => RemoveSelected());

                var outlines = OutlinesWithSelection();
                menu.Line();
                if (shape.closed)
                {
                    AddOperations(menu, canEdit);
                    menu.Line();
                    AddSymmetry(menu, shape, outlines, "Symmetric Horizontally", ShapeSymmetry.Horizontal, canEdit);
                    AddSymmetry(menu, shape, outlines, "Symmetric Vertically",   ShapeSymmetry.Vertical, canEdit);
                    if (outlines.Exists(o => shape.GetSymmetry(o) != ShapeSymmetry.None))
                        Edit("Apply Symmetry", false, () => ApplySymmetry());
                    menu.Line();
                }
                if (isPoint && !IsOutlineSelected(outline))
                    menu.Add("Select Outline", false, () => SelectOutline(outline));
                if (SelectedOutlines().Count > 0)
                {
                    if (shape.closed)
                        Edit("Group Selection", false, () => GroupSelection());
                    Edit("Cut",       false, () => ClipboardCommand(ChiselUnityCommands.kCut, true, true));
                    menu.Add("Copy",  false, () => ClipboardCommand(ChiselUnityCommands.kCopy, true, true));
                    Edit("Duplicate", false, () => ClipboardCommand(ChiselUnityCommands.kDuplicate, true, true));
                }
                if (!isPoint)
                    Edit("Delete Outline", false, () => RemoveSelected());
            }
            else
                AddPivotItems(menu);
            menu.Line();
            if (OutlinesOnClipboard() != null)
                Edit("Paste", false, () => ClipboardCommand(ChiselUnityCommands.kPaste, true, true));
            Edit("Draw Outline", false, () => SetTool(Tool.Draw));
            return menu.items;
        }

        internal const string kPlacePivotAtPoint = "Place Pivot at Point";

        // Where the selected points are turned and sized round, whatever Unity's Pivot/Center toggle says: with the tools
        // that have a pivot
        void AddPivotItems(Menu menu)
        {
            if (!HasPivot(tool) || SelectedIndices().Count == 0)
                return;
            menu.Add("Move Pivot to Selection Center", false, () => MovePivotToSelectionCenter());
            menu.Add("Move Pivot to Origin",           false, () => MovePivotToOrigin());
        }

        void AddSymmetry(Menu menu, Curve2D shape, List<int> outlines, string name, ShapeSymmetry across, bool editable)
        {
            var isSet = outlines.TrueForAll(o => (shape.GetSymmetry(o) & across) != 0);
            if (editable) menu.Add(name, isSet, () => SetSymmetry(across, !isSet));
            else          menu.AddDisabled(name, isSet);
        }

        // What the selected outlines and groups do; set when they all do it. The first outline is always additive: there
        // is nothing yet to cut it out of
        void AddOperations(Menu menu, bool editable)
        {
            var shape    = Shape;
            var outlines = OutlinesWithSelection();
            var groups   = System.Array.FindAll(shape.ValidGroups, group => selectedGroups.Contains(group.id));
            var settable = editable && (groups.Length > 0 || outlines.Exists(o => o > 0));
            foreach (var operation in ChiselShapeOutlineTreeView.kOperations)
            {
                var chosen = operation;
                var isSet  = (outlines.Count + groups.Length) > 0
                          && outlines.TrueForAll(o => shape.GetOperation(o) == chosen)
                          && System.Array.TrueForAll(groups, group => group.operation == chosen);
                if (settable) menu.Add(operation.ToString(), isSet, () => SetOperationOfSelected(chosen));
                else          menu.AddDisabled(operation.ToString(), isSet);
            }
        }
    }
}