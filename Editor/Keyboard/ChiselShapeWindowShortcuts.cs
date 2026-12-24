using UnityEditor;
using UnityEditor.ShortcutManagement;
using Chisel.Core;

using K = Chisel.Editors.ChiselKeyboardDefaults;

namespace Chisel.Editors
{
    // The 2D Shape window's keys: Unity's tool keys pick its tools, and every button and menu item of it has a shortcut,
    // most without a key, that users can give one. Only while that window has a shape and the keyboard; everywhere else
    // the keys are Unity's
    [InitializeOnLoad]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselShapeWindowShortcuts
    {
        const string kBase = "Chisel/2D Shape/";
        internal const string kMoveId          = kBase + "Move";
        internal const string kRotateId        = kBase + "Rotate";
        internal const string kScaleId         = kBase + "Scale";
        internal const string kRectId          = kBase + "Rect";
        internal const string kDrawId          = kBase + "Draw";
        internal const string kTakeBackPointId = kBase + "Take Back Point";
        internal const string kTogglePivotId   = kBase + "Toggle Pivot Position";

        internal const string kToggleLockId            = kBase + "Toggle Lock";
        internal const string kCreateEmptyGroupId      = kBase + "Create Empty Group";
        internal const string kGroupSelectionId        = kBase + "Group Selection";
        internal const string kUngroupId               = kBase + "Ungroup";
        internal const string kToggleGridId            = kBase + "Toggle Grid Visibility";
        internal const string kHalveGridSizeId         = kBase + "Halve Grid Size";
        internal const string kDoubleGridSizeId        = kBase + "Double Grid Size";
        // Unity's own, which turns grid snapping on and off everywhere
        internal const string kUnityToggleSnappingId   = "Grid and Snap/Toggle Snapping";
        internal const string kSymmetricHorizontallyId = kBase + "Symmetric Horizontally";
        internal const string kSymmetricVerticallyId   = kBase + "Symmetric Vertically";
        internal const string kApplySymmetryId         = kBase + "Apply Symmetry";
        internal const string kFlipHorizontallyId      = kBase + "Flip Horizontally";
        internal const string kFlipVerticallyId        = kBase + "Flip Vertically";
        internal const string kSnapToGridId            = kBase + "Snap to Grid";
        internal const string kShapeFromSelectionId    = kBase + "Shape from Selection";
        internal const string kAdditiveId              = kBase + "Additive";
        internal const string kSubtractiveId           = kBase + "Subtractive";
        internal const string kIntersectingId          = kBase + "Intersecting";
        internal const string kSelectOutlinesId        = kBase + "Select Outlines";
        internal const string kSelectPointsInOnePlaceId = kBase + "Select Points in One Place";
        internal const string kCheckLocksAgainId       = kBase + "Check Locks Again";
        internal const string kStraightPointsId        = kBase + "Straight Points";
        internal const string kSmoothPointsId          = kBase + "Smooth Points";
        internal const string kBrokenPointsId          = kBase + "Broken Points";
        internal const string kRoundedPointsId         = kBase + "Rounded Points";
        internal const string kMovePivotToSelectionCenterId = kBase + "Move Pivot to Selection Center";
        internal const string kMovePivotToOriginId     = kBase + "Move Pivot to Origin";
        internal const string kPlacePivotAtPointId     = kBase + "Place Pivot at Point";

        internal sealed class Context : IShortcutContext
        {
            public bool active => IsInUse(EditorWindow.focusedWindow as ChiselShapeWindow);
        }

        // only while points are being drawn, so the key is Unity's everywhere else
        internal sealed class DrawingContext : IShortcutContext
        {
            public bool active => EditorWindow.focusedWindow is ChiselShapeWindow window && IsInUse(window) && window.IsDrawingPoints;
        }

        static readonly Context        s_Context        = new();
        static readonly DrawingContext s_DrawingContext = new();

        internal static bool IsInUse(ChiselShapeWindow window) => window && window.Shape != null;

        // the shortcut manager isn't there yet while the editor loads
        static ChiselShapeWindowShortcuts()
        {
            EditorApplication.delayCall += () =>
            {
                ShortcutManager.RegisterContext(s_Context);
                ShortcutManager.RegisterContext(s_DrawingContext);
            };
        }

        /// <summary>The key a shortcut is bound to now, empty when it has none or there is no such shortcut</summary>
        internal static string KeyOf(string id)
        {
            try { return ShortcutManager.instance.GetShortcutBinding(id).ToString(); }
            catch (System.ArgumentException) { return string.Empty; }
        }

        /// <summary>A tooltip as "Name (key): what it does", without the key when it has none</summary>
        internal static string Tooltip(string id, string name, string what)
        {
            var key = KeyOf(id);
            return string.IsNullOrEmpty(key) ? $"{name}: {what}" : $"{name} ({key}): {what}";
        }

        static void Do(System.Action<ChiselShapeWindow> action)
        {
            if (EditorWindow.focusedWindow is ChiselShapeWindow window && IsInUse(window))
                action(window);
        }

        static void Pick(ChiselShapeWindow.Tool tool) => Do(window => window.PickTool(tool));

        [Shortcut(kMoveId,   typeof(Context), K.ShapeMoveKey)]   static void Move()   { Pick(ChiselShapeWindow.Tool.Move); }
        [Shortcut(kRotateId, typeof(Context), K.ShapeRotateKey)] static void Rotate() { Pick(ChiselShapeWindow.Tool.Rotate); }
        [Shortcut(kScaleId,  typeof(Context), K.ShapeScaleKey)]  static void Scale()  { Pick(ChiselShapeWindow.Tool.Scale); }
        [Shortcut(kRectId,   typeof(Context), K.ShapeRectKey)]   static void Rect()   { Pick(ChiselShapeWindow.Tool.Rect); }
        [Shortcut(kDrawId,   typeof(Context), K.ShapeDrawKey)]   static void Draw()   { Pick(ChiselShapeWindow.Tool.Draw); }

        // Unity's own Pivot/Center key, which in this window is for the handles of this window
        [Shortcut(kTogglePivotId, typeof(Context), K.ShapeTogglePivotKey)]
        static void TogglePivot() { Do(window => window.TogglePivotMode()); }

        [Shortcut(kTakeBackPointId, typeof(DrawingContext), K.ShapeTakeBackPointKey)]
        static void TakeBackPoint() { Do(window => window.TakeBackPoint()); }

        [Shortcut(kToggleLockId, typeof(Context))] static void ToggleLock() { Do(window => window.IsLocked = !window.IsLocked); }

        [Shortcut(kCreateEmptyGroupId, typeof(Context), K.ShapeCreateGroupKey, K.ShapeCreateGroupModifiers)]
        static void CreateEmptyGroup() { Do(window => window.CreateEmptyGroup()); }
        [Shortcut(kGroupSelectionId, typeof(Context), K.ShapeGroupSelectionKey, K.ShapeGroupSelectionModifiers)]
        static void GroupSelection() { Do(window => window.GroupSelection()); }
        [Shortcut(kUngroupId, typeof(Context))] static void Ungroup() { Do(window => window.UngroupSelection()); }

        // the keys Chisel's grid has in the scene
        [Shortcut(kToggleGridId, typeof(Context), K.ToggleShowGridKey, K.ToggleShowGridModifiers)]
        static void ToggleGrid() { Do(window => window.ToggleGrid()); }
        [Shortcut(kHalveGridSizeId, typeof(Context), K.HalfGridSizeKey, K.HalfGridSizeModifiers)]
        static void HalveGridSize() { Do(_ => ChiselShapeWindow.ScaleGridSize(0.5f)); }
        [Shortcut(kDoubleGridSizeId, typeof(Context), K.DoubleGridSizeKey, K.DoubleGridSizeModifiers)]
        static void DoubleGridSize() { Do(_ => ChiselShapeWindow.ScaleGridSize(2)); }

        /// <summary>The shortcut that adds an outline from the library, by its name</summary>
        internal static string IdOfAdd(string name) => kBase + "Add " + name;

        static void Add(string name) => Do(window => window.AddFromLibrary(name));

        // one for each of ShapeLibrary's outlines
        [Shortcut(kBase + "Add Square",   typeof(Context))] static void AddSquare()   { Add("Square"); }
        [Shortcut(kBase + "Add Circle",   typeof(Context))] static void AddCircle()   { Add("Circle"); }
        [Shortcut(kBase + "Add Triangle", typeof(Context))] static void AddTriangle() { Add("Triangle"); }
        [Shortcut(kBase + "Add Hexagon",  typeof(Context))] static void AddHexagon()  { Add("Hexagon"); }
        [Shortcut(kBase + "Add Octagon",  typeof(Context))] static void AddOctagon()  { Add("Octagon"); }
        [Shortcut(kBase + "Add L Shape",  typeof(Context))] static void AddLShape()   { Add("L Shape"); }
        [Shortcut(kBase + "Add Cross",    typeof(Context))] static void AddCross()    { Add("Cross"); }
        [Shortcut(kBase + "Add Star",     typeof(Context))] static void AddStar()     { Add("Star"); }

        [Shortcut(kSymmetricHorizontallyId, typeof(Context))] static void SymmetricHorizontally() { Do(window => window.ToggleSymmetry(ShapeSymmetry.Horizontal)); }
        [Shortcut(kSymmetricVerticallyId,   typeof(Context))] static void SymmetricVertically()   { Do(window => window.ToggleSymmetry(ShapeSymmetry.Vertical)); }
        [Shortcut(kApplySymmetryId,         typeof(Context))] static void ApplySymmetry()         { Do(window => window.ApplySymmetry()); }
        [Shortcut(kFlipHorizontallyId,      typeof(Context))] static void FlipHorizontally()      { Do(window => window.Flip(horizontally: true)); }
        [Shortcut(kFlipVerticallyId,        typeof(Context))] static void FlipVertically()        { Do(window => window.Flip(horizontally: false)); }
        [Shortcut(kSnapToGridId,            typeof(Context))] static void SnapToGrid()            { Do(window => window.SnapSelectedToGrid()); }
        [Shortcut(kShapeFromSelectionId,    typeof(Context))] static void ShapeFromSelection()    { Do(window => window.ShapeFromSelection()); }
        [Shortcut(kAdditiveId,              typeof(Context))] static void Additive()              { Do(window => window.SetOperationOfSelected(ShapeOperation.Additive)); }
        [Shortcut(kSubtractiveId,           typeof(Context))] static void Subtractive()           { Do(window => window.SetOperationOfSelected(ShapeOperation.Subtractive)); }
        [Shortcut(kIntersectingId,          typeof(Context))] static void Intersecting()          { Do(window => window.SetOperationOfSelected(ShapeOperation.Intersecting)); }
        [Shortcut(kSelectOutlinesId,        typeof(Context))] static void SelectOutlines()        { Do(window => window.SelectOutlines(window.OutlinesWithSelection())); }
        [Shortcut(kSelectPointsInOnePlaceId, typeof(Context))] static void SelectPointsInOnePlace() { Do(window => window.SelectPointsOnTheNext()); }
        [Shortcut(kCheckLocksAgainId,       typeof(Context))] static void CheckLocksAgain()       { Do(_ => ChiselEditability.ClearFailedCheckouts()); }
        [Shortcut(kStraightPointsId,        typeof(Context))] static void StraightPoints()        { Do(window => window.SetType(ControlPointConstraint.Straight)); }
        [Shortcut(kSmoothPointsId,          typeof(Context))] static void SmoothPoints()          { Do(window => window.SetType(ControlPointConstraint.Mirrored)); }
        [Shortcut(kBrokenPointsId,          typeof(Context))] static void BrokenPoints()          { Do(window => window.SetType(ControlPointConstraint.Broken)); }
        [Shortcut(kRoundedPointsId,         typeof(Context))] static void RoundedPoints()         { Do(window => window.SetType(ControlPointConstraint.Rounded)); }

        // where the pivot of the Rotate and Scale tools goes; the last one to the point under the mouse
        [Shortcut(kMovePivotToSelectionCenterId, typeof(Context))] static void MovePivotToSelectionCenter() { Do(window => window.MovePivotToSelectionCenter()); }
        [Shortcut(kMovePivotToOriginId,     typeof(Context))] static void MovePivotToOrigin()     { Do(window => window.MovePivotToOrigin()); }
        [Shortcut(kPlacePivotAtPointId,     typeof(Context))] static void PlacePivotAtPoint()     { Do(window => window.PlacePivotAtPointUnderMouse()); }

        /// <summary>The shortcut that sets the selected points to a type</summary>
        internal static string IdOf(ControlPointConstraint type) => type switch
        {
            ControlPointConstraint.Mirrored => kSmoothPointsId,
            ControlPointConstraint.Broken   => kBrokenPointsId,
            ControlPointConstraint.Rounded  => kRoundedPointsId,
            _                               => kStraightPointsId,
        };

        /// <summary>The shortcut that sets what the selected outlines and groups do</summary>
        internal static string IdOf(ShapeOperation operation) => operation switch
        {
            ShapeOperation.Subtractive  => kSubtractiveId,
            ShapeOperation.Intersecting => kIntersectingId,
            _                           => kAdditiveId,
        };

        internal static string IdOf(ChiselShapeWindow.Tool tool) => tool switch
        {
            ChiselShapeWindow.Tool.Move   => kMoveId,
            ChiselShapeWindow.Tool.Rotate => kRotateId,
            ChiselShapeWindow.Tool.Scale  => kScaleId,
            ChiselShapeWindow.Tool.Rect   => kRectId,
            ChiselShapeWindow.Tool.Draw   => kDrawId,
            _                             => kMoveId,
        };
    }
}
