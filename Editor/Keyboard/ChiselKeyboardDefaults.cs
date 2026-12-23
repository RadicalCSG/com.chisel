using UnityEngine;
using UnityEditor.ShortcutManagement;

namespace Chisel.Editors
{
    public class ChiselKeyboardDefaults
    {
        public const KeyCode kCancelKey = KeyCode.Escape;
        // Enter, as Return and on the keypad; Unity refuses both as shortcut keys
        public const KeyCode kFinishKey       = KeyCode.Return;
        public const KeyCode kFinishKeypadKey = KeyCode.KeypadEnter;

        public const string     ShortCutCreateBase      = "Chisel/Create/";
        public const string     ShortCutEditModeBase    = "Chisel/Edit Mode/";
        
        public const KeyCode SwitchToCreateEditMode     = KeyCode.F1;
        //public const KeyCode SwitchToObjectEditMode   = KeyCode.F2;
        public const KeyCode SwitchToShapeEditMode      = KeyCode.F2;
        public const KeyCode SwitchToUVMode             = KeyCode.F3;
        public const KeyCode SwitchToPivotEditMode      = KeyCode.F6;
        public const KeyCode SwitchToClipEditMode       = KeyCode.F7;
        public const KeyCode SwitchToExtrudeEditMode    = KeyCode.F8;

        // in the clip tool: the next of what it keeps of the brushes it cuts
        public const KeyCode CycleClipModeKey           = KeyCode.Tab;


        // picking a generator to draw, in the Scene view while Chisel's tools are active; as in RealtimeCSG where it had them
        public const KeyCode BoxGeneratorKey            = KeyCode.B;
        public const KeyCode CylinderGeneratorKey       = KeyCode.C;
        public const KeyCode CapsuleGeneratorKey        = KeyCode.Alpha3;
        public const KeyCode SphereGeneratorKey         = KeyCode.K;
        public const KeyCode HemisphereGeneratorKey     = KeyCode.Alpha5;
        public const KeyCode StadiumGeneratorKey        = KeyCode.Alpha6;
        public const KeyCode TorusGeneratorKey          = KeyCode.Alpha7;
        public const KeyCode LinearStairsGeneratorKey   = KeyCode.L;
        public const KeyCode SpiralStairsGeneratorKey   = KeyCode.P;
        public const KeyCode PathedStairsGeneratorKey   = KeyCode.Alpha0;
        public const KeyCode FreeDrawGeneratorKey       = KeyCode.N;
        public const KeyCode RevolvedShapeGeneratorKey  = KeyCode.Alpha4;

        // the handle on a brush's selected vertices while it is edited; Unity's Move, Rotate and Scale keys
        public const KeyCode MoveVerticesKey            = KeyCode.W;
        public const KeyCode RotateVerticesKey          = KeyCode.E;
        public const KeyCode ScaleVerticesKey           = KeyCode.R;

        // in the UV tool, its modes; Unity's View, Move, Rotate and Scale keys
        public const KeyCode UVSelectModeKey            = KeyCode.Q;
        public const KeyCode UVMoveModeKey              = KeyCode.W;
        public const KeyCode UVRotateModeKey            = KeyCode.E;
        public const KeyCode UVScaleModeKey             = KeyCode.R;

        // in the 2D Shape window, its tools; Unity's View, Move, Rotate, Scale and Rect keys
        public const KeyCode ShapeSelectKey             = KeyCode.Q;
        public const KeyCode ShapeMoveKey               = KeyCode.W;
        public const KeyCode ShapeRotateKey             = KeyCode.E;
        public const KeyCode ShapeScaleKey              = KeyCode.R;
        public const KeyCode ShapeRectKey               = KeyCode.T;
        public const KeyCode ShapeDrawKey               = KeyCode.D;
        public const KeyCode ShapeTakeBackPointKey      = KeyCode.Backspace;
        public const KeyCode ShapeTogglePivotKey        = KeyCode.Z;    // Unity's Pivot/Center key
        // Unity's Create Empty and Create Empty Parent keys, for an empty group and for a group of what is selected
        public const KeyCode            ShapeCreateGroupKey             = KeyCode.N;
        public const ShortcutModifiers  ShapeCreateGroupModifiers       = ShortcutModifiers.Action | ShortcutModifiers.Shift;
        public const KeyCode            ShapeGroupSelectionKey          = KeyCode.G;
        public const ShortcutModifiers  ShapeGroupSelectionModifiers    = ShortcutModifiers.Action | ShortcutModifiers.Shift;

        // on the selected surfaces, in the UV tool
        public const KeyCode UVLeftKey                  = KeyCode.LeftArrow;
        public const KeyCode UVRightKey                 = KeyCode.RightArrow;
        public const KeyCode UVUpKey                    = KeyCode.UpArrow;
        public const KeyCode UVDownKey                  = KeyCode.DownArrow;
        public const KeyCode FrameSurfacesKey           = KeyCode.F;


        public const KeyCode            HalfGridSizeKey                 = KeyCode.LeftBracket;
        public const ShortcutModifiers  HalfGridSizeModifiers           = ShortcutModifiers.None;
        public const KeyCode            DoubleGridSizeKey               = KeyCode.RightBracket;
        public const ShortcutModifiers  DoubleGridSizeModifiers         = ShortcutModifiers.None;

        public const KeyCode            ToggleShowGridKey               = KeyCode.G;
        public const ShortcutModifiers  ToggleShowGridModifiers         = ShortcutModifiers.Shift;

        public const KeyCode            ToggleBoundsSnappingKey         = KeyCode.B;
        public const ShortcutModifiers  ToggleBoundsSnappingModifiers   = ShortcutModifiers.Shift;
        public const KeyCode            TogglePivotSnappingKey          = KeyCode.P;
        public const ShortcutModifiers  TogglePivotSnappingModifiers    = ShortcutModifiers.Shift;
    }
}