using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A row of buttons after the label, one per value of the enum, the chosen one pressed: icons when every value names
    // one (EnumToggleIconAttribute), else the values' names. With several objects selected that differ, none is pressed,
    // and a click sets them all
    [CustomPropertyDrawer(typeof(EnumToggleButtonsAttribute))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class EnumToggleButtonsPropertyDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            using var scope = new EditorGUI.PropertyScope(position, label, property);
            position = EditorGUI.PrefixLabel(position, scope.content);
            if (property.propertyType != SerializedPropertyType.Enum)
            {
                EditorGUI.LabelField(position, "EnumToggleButtons needs an enum");
                return;
            }

            var names = property.enumDisplayNames;
            if (names.Length == 0)
                return;
            // drawn after the label, not indented again
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            try
            {
                var icons = IconsOf(fieldInfo.FieldType, property.enumNames);
                if (icons != null)
                    IconButtons(position, property, icons);
                else
                    NameButtons(position, property, names);
            }
            finally
            {
                EditorGUI.indentLevel = indent;
            }
        }

        // as the placement toggles and the operation choices are: icons, right aligned
        static void IconButtons(Rect position, SerializedProperty property, GUIContent[][] icons)
        {
            var chosen = property.hasMultipleDifferentValues ? -1 : property.enumValueIndex;
            var size   = ToggleFlagsPropertyDrawer.Styles.kButtonSize;
            var x      = Mathf.Max(position.x, position.xMax - icons.Length * size);
            using var iconSize = new EditorGUIUtility.IconSizeScope(ToggleFlagsPropertyDrawer.Styles.kIconSize);
            for (int i = 0; i < icons.Length; i++)
            {
                var style  = i == 0 ? IconStyles.left : i == icons.Length - 1 ? IconStyles.right : IconStyles.mid;
                var button = new Rect(x + i * size, position.y, size, position.height);
                if (GUI.Toggle(button, i == chosen, i == chosen ? icons[i][1] : icons[i][0], style) && i != chosen)
                    property.enumValueIndex = i;
            }
        }

        static class IconStyles
        {
            public static readonly GUIStyle left  = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandLeft"));
            public static readonly GUIStyle mid   = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandMid"));
            public static readonly GUIStyle right = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandMid"));
        }

        static readonly System.Collections.Generic.Dictionary<System.Type, GUIContent[][]> s_Icons = new();

        /// <summary>Each value's icons (inactive, active), in the order of names; null unless every value has an
        /// EnumToggleIconAttribute</summary>
        internal static GUIContent[][] IconsOf(System.Type enumType, string[] names)
        {
            if (s_Icons.TryGetValue(enumType, out var icons))
                return icons;
            icons = new GUIContent[names.Length][];
            for (int i = 0; i < names.Length; i++)
            {
                var field = enumType.GetField(names[i]);
                var attribute = field == null ? null : (EnumToggleIconAttribute)System.Attribute.GetCustomAttribute(field, typeof(EnumToggleIconAttribute));
                if (attribute == null)
                {
                    icons = null;
                    break;
                }
                icons[i] = ChiselEditorResources.GetIconContent(new ChiselIcon(attribute.Icon), attribute.Description);
            }
            s_Icons[enumType] = icons;
            return icons;
        }

        static void NameButtons(Rect position, SerializedProperty property, string[] names)
        {
            if (s_Widths.Length < names.Length)
                s_Widths = new float[names.Length];
            ButtonWidths(names, position.width, s_Widths);
            var chosen = property.hasMultipleDifferentValues ? -1 : property.enumValueIndex;
            var x = position.x;
            for (int i = 0; i < names.Length; i++)
            {
                var style  = names.Length == 1 ? EditorStyles.miniButton : i == 0 ? EditorStyles.miniButtonLeft : i == names.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                var button = new Rect(x, position.y, s_Widths[i], position.height);
                x += s_Widths[i];
                if (GUI.Toggle(button, i == chosen, names[i], style) && i != chosen)
                    property.enumValueIndex = i;
            }
        }

        static float[] s_Widths = new float[4];
        static readonly GUIContent s_Measured = new();

        /// <summary>The buttons' widths, filling available: each its name's width, and what is left (or missing) shared by
        /// how long the names are, so a long name isn't cut off beside a short one</summary>
        internal static void ButtonWidths(string[] names, float available, float[] widths)
        {
            float total = 0;
            for (int i = 0; i < names.Length; i++)
            {
                s_Measured.text = names[i];
                widths[i] = EditorStyles.miniButtonMid.CalcSize(s_Measured).x;
                total += widths[i];
            }
            if (total <= 0)
                return;
            var scale = available / total;
            for (int i = 0; i < names.Length; i++)
                widths[i] *= scale;
        }
    }
}
