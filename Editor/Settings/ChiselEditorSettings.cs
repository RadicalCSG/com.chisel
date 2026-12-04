using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Chisel.Core;
using Chisel.Components;

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselEditorSettings
    {
        public static bool				AxisLockX		{ get { return Snapping.AxisLockX; } set { Snapping.AxisLockX = value; } }
        public static bool				AxisLockY		{ get { return Snapping.AxisLockY; } set { Snapping.AxisLockY = value; } }
        public static bool				AxisLockZ		{ get { return Snapping.AxisLockZ; } set { Snapping.AxisLockZ = value; } }

        internal static bool IsInToolBox(string toolName, bool defaultValue)
        {
            if (!s_InToolBoxSettings.TryGetValue(toolName, out bool found))
                return defaultValue;
            return found;
        }

        internal static void SetInToolBox(string toolName, bool value)
        {
            s_InToolBoxSettings[toolName] = value;
        }

        public static bool				MoveSnapping	{ get { return BoundsSnapping || PivotSnapping; } }
        public static bool				BoundsSnapping  { get { return Snapping.BoundsSnappingEnabled; } set { Snapping.BoundsSnappingEnabled = value; } }
        public static bool				PivotSnapping   { get { return Snapping.PivotSnappingEnabled; } set { Snapping.PivotSnappingEnabled = value; } }
        public static float				UniformSnapSize { get { return Snapping.MoveSnappingSteps.x; } set { Snapping.MoveSnappingSteps = new UnityEngine.Vector3(value, value, value); } }

        public static bool				ShowAllAxi      { get; set; } = false;
        // a move gizmo on a generator being edited, to move it with
        public static bool				ShowMoveGizmo   { get; set; } = false;
        // the unit lengths are shown and typed in
        public static DistanceUnit		DistanceUnit	{ get { return Units.ActiveDistanceUnit; } set { Units.ActiveDistanceUnit = value; } }
        // the UV scale new brushes start with
        public static float				DefaultUVScale	{ get; set; } = 1;
        // a brush drawn on a Chisel surface takes its material and UV scale (ChiselMatchSurface)
        public static bool				MatchSurface	{ get; set; } = true;

        /// <summary>Which helper surfaces (collider, shadow-only, discarded, ...) are drawn in the
        /// scene view on top of the regular geometry. Read by <see cref="ChiselDrawModes"/> every
        /// time it refreshes a scene view camera's draw mode.</summary>
        public static DrawModeFlags		HelperSurfaceFlags { get; set; } = DrawModeFlags.Default;

        // the outlines of subtractive and of intersecting brushes drawn whether they're selected or not, as on their own
        // they can't be seen (ChiselCarvingOutlines)
        public static bool				ShowSubtractiveOutlines   { get; set; }
        public static bool				ShowIntersectingOutlines  { get; set; }
        // every brush a generator is built from outlined, rather than its shape as a whole (ChiselShapeOutline)
        public static bool				ShowBrushPieces           { get; set; }
        // while a brush is edited, the vertices, edges and faces on its faces turned away from the camera are shown and
        // can be selected too (ChiselEditableOutline)
        public static bool				SelectBackFaces           { get; set; }
        // what the clip tool keeps of the brushes it cuts
        public static ChiselClipMode	ClipMode                  { get; set; }

        public static bool				RotateSnapping  { get { return Snapping.RotateSnappingEnabled; } set { Snapping.RotateSnappingEnabled = value; } }
        public static float 			RotateSnap      { get { return Snapping.RotateSnappingStep; } set { Snapping.RotateSnappingStep = value; } }

        public static bool				ScaleSnapping   { get { return Snapping.ScaleSnappingEnabled; } set { Snapping.ScaleSnappingEnabled = value; } }
        public static float 			ScaleSnap       { get { return Snapping.ScaleSnappingStep; } set { Snapping.ScaleSnappingStep = value; } }

        readonly static Dictionary<string, bool> s_InToolBoxSettings = new();

        public static void Load()
        {
            AxisLockX		= EditorPrefs.GetBool ("LockAxisX",			false);
            AxisLockY		= EditorPrefs.GetBool ("LockAxisY",			false);
            AxisLockZ		= EditorPrefs.GetBool ("LockAxisZ",			false);

            BoundsSnapping	= EditorPrefs.GetBool ("BoundsSnapping",	true);
            PivotSnapping	= EditorPrefs.GetBool ("PivotSnapping",		false);
            ShowAllAxi		= !EditorPrefs.GetBool("UniformGrid",		true);
            ShowMoveGizmo	= EditorPrefs.GetBool ("ShowMoveGizmo",		false);

            DistanceUnit	= (DistanceUnit)EditorPrefs.GetInt("DistanceUnit", (int)DistanceUnit.Meters);
            DefaultUVScale	= EditorPrefs.GetFloat("DefaultUVScale", 1);
            MatchSurface	= EditorPrefs.GetBool ("MatchSurface",		true);

            HelperSurfaceFlags = (DrawModeFlags)EditorPrefs.GetInt("HelperSurfaceFlags", (int)DrawModeFlags.Default);
            ShowSubtractiveOutlines  = EditorPrefs.GetBool("ShowSubtractiveOutlines",  false);
            ShowIntersectingOutlines = EditorPrefs.GetBool("ShowIntersectingOutlines", false);
            ShowBrushPieces          = EditorPrefs.GetBool("ShowBrushPieces",          false);
            SelectBackFaces          = EditorPrefs.GetBool("SelectBackFaces",          false);
            ClipMode                 = (ChiselClipMode)EditorPrefs.GetInt("ClipMode", (int)ChiselClipMode.KeepBehind);

            RotateSnapping	= EditorPrefs.GetBool ("RotateSnapping",	true);

            ScaleSnapping	= EditorPrefs.GetBool ("ScaleSnapping",		true);

            Snapping.SnapSettings = (SnapSettings)EditorPrefs.GetInt("SnapSettings", (int)SnapSettings.All);
            Snapping.TransformSettings = (ActiveTransformSnapping)EditorPrefs.GetInt("TransformSettings", (int)ActiveTransformSnapping.All);

            var toolBoxValues = EditorPrefs.GetString("InToolBox").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            s_InToolBoxSettings.Clear();
            if (toolBoxValues.Length > 0)
            {
                foreach (var item in toolBoxValues)
                {
                    var itemState = item.Split('=');
                    s_InToolBoxSettings[itemState[0]] = (itemState[1][0] == '1');
                }
            }

            ChiselGeneratorManager.GeneratorIndex = EditorPrefs.GetInt("GeneratorIndex", (int)1);
        }

        public static void Save()
        {
            EditorPrefs.SetBool("LockAxisX",		AxisLockX);
            EditorPrefs.SetBool("LockAxisY",		AxisLockY);
            EditorPrefs.SetBool("LockAxisZ",		AxisLockZ);

            EditorPrefs.SetBool("BoundsSnapping",	BoundsSnapping);
            EditorPrefs.SetBool("PivotSnapping",	PivotSnapping);
            EditorPrefs.SetBool("UniformGrid",		!ShowAllAxi);
            EditorPrefs.SetBool("ShowMoveGizmo",	ShowMoveGizmo);

            EditorPrefs.SetInt  ("DistanceUnit",	(int)DistanceUnit);
            EditorPrefs.SetFloat("DefaultUVScale",	DefaultUVScale);
            EditorPrefs.SetBool ("MatchSurface",	MatchSurface);

            EditorPrefs.SetInt("HelperSurfaceFlags", (int)HelperSurfaceFlags);
            EditorPrefs.SetBool("ShowSubtractiveOutlines",  ShowSubtractiveOutlines);
            EditorPrefs.SetBool("ShowIntersectingOutlines", ShowIntersectingOutlines);
            EditorPrefs.SetBool("ShowBrushPieces",          ShowBrushPieces);
            EditorPrefs.SetBool("SelectBackFaces",          SelectBackFaces);
            EditorPrefs.SetInt("ClipMode",                  (int)ClipMode);

            EditorPrefs.SetBool("RotateSnapping",	RotateSnapping);

            EditorPrefs.SetBool("ScaleSnapping",	ScaleSnapping);

            EditorPrefs.SetInt("SnapSettings",	    (int)Snapping.SnapSettings);
            EditorPrefs.SetInt("TransformSettings",	(int)Snapping.TransformSettings);

            var values = new StringBuilder();
            foreach (var pair in s_InToolBoxSettings)
            {
                if (values.Length > 0)
                    values.Append(',');
                values.Append(pair.Key);
                values.Append('=');
                if (pair.Value) values.Append('1');
                else values.Append('0');
            }
            EditorPrefs.SetString("InToolBox", values.ToString());

            EditorPrefs.SetInt("GeneratorIndex", ChiselGeneratorManager.GeneratorIndex);
        }
    };
}
