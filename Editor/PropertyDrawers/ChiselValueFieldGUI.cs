using System;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    public enum ChiselValueKind
    {
        Distance,   // stored in meters, shown in the active distance unit
        Angle,      // degrees
        Scale       // a factor, shown as it is (1 unchanged), as a transform's scale is
    }

    // Draws a float or vector field marked with a value attribute, its numbers shown in their unit with the unit after them
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselValueFieldGUI
    {
        const string kDegreesSuffix = "\u00B0";
        const float  kSuffixPadding = 4;

        readonly static GUIContent   kSuffixContent   = new();
        static GUIStyle s_SuffixStyle;

        public static string Suffix(ChiselValueKind kind)
        {
            switch (kind)
            {
                case ChiselValueKind.Distance: return Units.GetUnitString(Units.ActiveDistanceUnit);
                case ChiselValueKind.Angle:    return kDegreesSuffix;
            }
            return string.Empty;
        }

        public static float ToShown(ChiselValueKind kind, float value)
        {
            switch (kind)
            {
                case ChiselValueKind.Distance: return (float)Units.UnityToDistanceUnit(Units.ActiveDistanceUnit, value);
            }
            return value;
        }

        public static float FromShown(ChiselValueKind kind, float shown)
        {
            switch (kind)
            {
                case ChiselValueKind.Distance: return Units.DistanceUnitToUnity(Units.ActiveDistanceUnit, shown);
            }
            return shown;
        }

        public static Vector3 ToShown(ChiselValueKind kind, Vector3 value)
        {
            return new Vector3(ToShown(kind, value.x), ToShown(kind, value.y), ToShown(kind, value.z));
        }

        // Only the components that were changed are converted back, so the others keep their exact values
        public static Vector3 Edited(ChiselValueKind kind, Vector3 value, Vector3 shownBefore, Vector3 shownAfter)
        {
            for (int i = 0; i < 3; i++)
            {
                if (shownAfter[i] != shownBefore[i])
                    value[i] = FromShown(kind, shownAfter[i]);
            }
            return value;
        }

        public static float GetPropertyHeight(SerializedProperty property)
        {
            if (property.propertyType == SerializedPropertyType.Float)
                return EditorGUIUtility.singleLineHeight;
            return EditorGUIUtility.singleLineHeight * (EditorGUIUtility.wideMode ? 1f : 2f);
        }

        public static void PropertyField(Rect position, SerializedProperty property, GUIContent label, ChiselValueKind kind)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Float:
                {
                    EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
                    var newValue = FloatField(position, label, property.floatValue, kind);
                    EditorGUI.showMixedValue = false;
                    if (newValue.HasValue)
                        property.floatValue = newValue.Value;
                    return;
                }
                case SerializedPropertyType.Vector2:
                case SerializedPropertyType.Vector3:
                    ChiselVectorFields.Field(position, property, label, null, kind);
                    return;
                case SerializedPropertyType.Generic:
                    // a Unity.Mathematics float2 or float3
                    if (property.FindPropertyRelative("x")?.propertyType == SerializedPropertyType.Float &&
                        property.FindPropertyRelative("y")?.propertyType == SerializedPropertyType.Float)
                    {
                        ChiselVectorFields.Field(position, property, label, null, kind);
                        return;
                    }
                    break;
            }
            EditorGUI.PropertyField(position, property, label);
        }

        /// <summary>A float property on its own line, shown in kind's unit</summary>
        internal static void Layout(SerializedProperty property, GUIContent label, ChiselValueKind kind)
        {
            PropertyField(EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight), property, label, kind);
        }

        /// <summary>A float on its own line, shown in kind's unit; the value, changed or not. Delayed: changed only once
        /// the typing is done (Enter, or the field losing focus)</summary>
        internal static float Layout(GUIContent label, float value, ChiselValueKind kind, bool delayed = false)
        {
            return FloatField(EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight), label, value, kind, delayed) ?? value;
        }

        /// <summary>An angle property as a slider on its own line, the degree sign after its number</summary>
        internal static void AngleSliderLayout(SerializedProperty property, float min, float max, GUIContent label)
        {
            var rect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            EditorGUI.Slider(rect, property, min, max, label);
            // the slider's number is at its right end
            DrawSuffix(rect, ChiselValueKind.Angle);
        }

        /// <summary>A float in position, shown in kind's unit; the new value when it was changed. While
        /// EditorGUI.showMixedValue any number typed is a change, also the one it hides</summary>
        internal static float? Field(Rect position, GUIContent label, float value, ChiselValueKind kind) => FloatField(position, label, value, kind);

        // The new value when it was changed
        static float? FloatField(Rect position, GUIContent label, float value, ChiselValueKind kind, bool delayed = false)
        {
            var shown = ToShown(kind, value);
            EditorGUI.BeginChangeCheck();
            var newShown = delayed ? EditorGUI.DelayedFloatField(position, label, shown) : EditorGUI.FloatField(position, label, shown);
            var rect = position;
            if (ChiselGUIUtility.LabelHasContent(label))
                rect.xMin += EditorGUIUtility.labelWidth;
            DrawSuffix(rect, kind);
            if (!EditorGUI.EndChangeCheck() || (newShown == shown && !EditorGUI.showMixedValue))
                return null;
            return FromShown(kind, newShown);
        }

        // the numbers being edited, reused so drawing allocates nothing
        static readonly float[] s_Shown2 = new float[2];
        static readonly float[] s_Shown3 = new float[3];

        // The new value when it was changed; a vector of count components, drawn as Unity draws its vectors, with the
        // unit at the right of each number
        public static Vector3? VectorField(Rect position, GUIContent label, Vector3 value, int count, ChiselValueKind kind, bool mixed)
        {
            var shown  = ToShown(kind, value);
            var values = count == 3 ? s_Shown3 : s_Shown2;
            for (int i = 0; i < count; i++)
                values[i] = shown[i];
            if (!ChiselVectorFields.Numbers(position, label, null, values, kind, mixed))
                return null;
            var newShown = shown;
            for (int i = 0; i < count; i++)
                newShown[i] = values[i];
            if (newShown == shown)
                return null;
            return Edited(kind, value, shown, newShown);
        }

        // The unit, dimmed at the right end of a number field
        internal static void DrawSuffix(Rect fieldRect, ChiselValueKind kind)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            s_SuffixStyle ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, normal = { textColor = new Color(0.5f, 0.5f, 0.5f) } };
            kSuffixContent.text = Suffix(kind);
            var rect = fieldRect;
            rect.xMax -= kSuffixPadding;
            s_SuffixStyle.Draw(rect, kSuffixContent, false, false, false, false);
        }
    }
}
