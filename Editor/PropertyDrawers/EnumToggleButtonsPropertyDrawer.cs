using System.Collections.Generic;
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
            return IsCollected(property, fieldInfo.FieldType) ? ChiselIconRows.NoHeight : EditorGUIUtility.singleLineHeight;
        }

        internal static bool IsCollected(SerializedProperty property, System.Type enumType)
        {
            return ChiselIconRows.InGroup && property.propertyType == SerializedPropertyType.Enum && IconsOf(enumType, property.enumNames) != null;
        }

        /// <summary>The same on a row of its own in the layout, or with the other settings with icons in its group</summary>
        internal static void LayoutField(SerializedProperty property, GUIContent label, System.Type enumType)
        {
            if (IsCollected(property, enumType) ? ChiselIconRows.AddsIcons : !ChiselIconRows.AddsIcons)
                Field(ChiselIconRows.AddsIcons ? default : EditorGUILayout.GetControlRect(), property, label, enumType);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) => Field(position, property, label, fieldInfo.FieldType);

        /// <summary>A property of an enum type as its label and a row of buttons</summary>
        internal static void Field(Rect position, SerializedProperty property, GUIContent label, System.Type enumType)
        {
            if (IsCollected(property, enumType))
            {
                // the property given may be moved on to the next one
                var own   = property.Copy();
                var looks = IconsOf(enumType, property.enumNames);
                ChiselIconRows.Add(label, looks, (rect, name) =>
                {
                    using (new EditorGUI.PropertyScope(rect, GUIContent.none, own))
                        ValueButtons(rect, own, looks, name);
                });
                return;
            }
            Buttons(position, property, label, enumType);
        }

        /// <summary>The label and the row of buttons in position, never collected into a group's row of icons</summary>
        internal static void Buttons(Rect position, SerializedProperty property, GUIContent label, System.Type enumType)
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
                var icons = IconsOf(enumType, property.enumNames);
                if (icons != null)
                    ValueButtons(position, property, icons);
                else
                    NameButtons(position, property, names);
            }
            finally
            {
                EditorGUI.indentLevel = indent;
            }
        }

        static void ValueButtons(Rect position, SerializedProperty property, GUIContent[][] icons, string name = null)
        {
            var chosen  = property.hasMultipleDifferentValues ? -1 : property.enumValueIndex;
            var clicked = IconButtons(position, chosen, icons, name);
            if (clicked != chosen)
                property.enumValueIndex = clicked;
        }

        // as the placement toggles and the operation choices are: icons (inactive, active), right aligned. Where the row
        // has room for every choice's name next to its icon, the buttons show them and share the row equally. Returns the
        // one clicked, else the one that was chosen (-1: none). With a name, what they set, that is in their tooltips
        internal static int IconButtons(Rect position, int chosen, GUIContent[][] icons, string name = null)
        {
            var clicked = chosen;
            using var iconSize = new EditorGUIUtility.IconSizeScope(ToggleFlagsPropertyDrawer.Styles.kIconSize);
            var showNames = TryPlaceNamedButtons(position, icons);
            for (int i = 0; i < icons.Length; i++)
            {
                var content = i == chosen ? icons[i][1] : icons[i][0];
                var style   = showNames ? NamedStyle(i, icons.Length) : i == 0 ? IconStyles.left : i == icons.Length - 1 ? IconStyles.right : IconStyles.mid;
                var button  = showNames ? s_NamedButtons[i] : IconButton(position, i, icons.Length);
                if (GUI.Toggle(button, i == chosen, Named(showNames ? WithName(content) : content, button, name), style) && i != chosen)
                    clicked = i;
            }
            return clicked;
        }

        /// <summary>A choice's name: what its tooltip starts with, up to its colon; null when it has none</summary>
        internal static string ChoiceName(string tooltip)
        {
            var end = tooltip == null ? -1 : tooltip.IndexOf(':');
            return end > 0 ? tooltip.Substring(0, end) : null;
        }

        // the least width of a button that shows its name, so the buttons of short names aren't cramped
        internal const float kMinNamedWidth = 104;

        /// <summary>Where count buttons go that each show their name next to their icon: they share the row, all the
        /// same width. False when one has no name (widths: none for it), or when a share of the row is less than the
        /// widest needs or than minWidth</summary>
        internal static bool TryPlaceNamedButtons(Rect row, float[] widths, int count, float minWidth, Rect[] buttons)
        {
            var needed = minWidth;
            for (int i = 0; i < count; i++)
            {
                if (widths[i] <= 0)
                    return false;
                needed = Mathf.Max(needed, widths[i]);
            }
            var width = row.width / count;
            if (width < needed)
                return false;
            for (int i = 0; i < count; i++)
                buttons[i] = new Rect(row.x + i * width, row.y, width, row.height);
            return true;
        }

        static float[] s_NamedWidths  = new float[4];
        static Rect[]  s_NamedButtons = new Rect[4];
        // an icon's content with its choice's name as its text, made once for each
        static readonly Dictionary<GUIContent, GUIContent> s_WithNames = new();

        static GUIContent WithName(GUIContent icon)
        {
            if (!s_WithNames.TryGetValue(icon, out var withName))
                s_WithNames[icon] = withName = new GUIContent(ChoiceName(icon.tooltip), icon.image, icon.tooltip);
            return withName;
        }

        // Unity's own buttons that are joined in a row, in every state their background and text color, with the icon
        // and the name at the left
        static GUIStyle NamedStyle(int index, int count)
        {
            return count == 1 ? NamedStyles.single : index == 0 ? NamedStyles.left : index == count - 1 ? NamedStyles.right : NamedStyles.mid;
        }

        static class NamedStyles
        {
            const int kSidePadding = 6;
            public static readonly GUIStyle single = LeftAligned(EditorStyles.miniButton);
            public static readonly GUIStyle left   = LeftAligned(EditorStyles.miniButtonLeft);
            public static readonly GUIStyle mid    = LeftAligned(EditorStyles.miniButtonMid);
            public static readonly GUIStyle right  = LeftAligned(EditorStyles.miniButtonRight);

            static GUIStyle LeftAligned(GUIStyle buttonStyle)
            {
                return new GUIStyle(buttonStyle)
                {
                    padding       = new RectOffset(kSidePadding, kSidePadding, buttonStyle.padding.top, buttonStyle.padding.bottom),
                    imagePosition = ImagePosition.ImageLeft,
                    alignment     = TextAnchor.MiddleLeft
                };
            }
        }

        // measures the buttons with their names, and places them in s_NamedButtons when the row has room for them
        static bool TryPlaceNamedButtons(Rect row, GUIContent[][] icons)
        {
            var count = icons.Length;
            if (s_NamedWidths.Length < count)
            {
                s_NamedWidths  = new float[count];
                s_NamedButtons = new Rect[count];
            }
            for (int i = 0; i < count; i++)
            {
                var withName = WithName(icons[i][0]);
                s_NamedWidths[i] = string.IsNullOrEmpty(withName.text) ? 0 : NamedStyle(i, count).CalcSize(withName).x;
            }
            return TryPlaceNamedButtons(row, s_NamedWidths, count, kMinNamedWidth, s_NamedButtons);
        }

        // one button of the same look that is pressed while on, its icons inactive and active. Returns whether it is on
        internal static bool IconToggle(Rect position, bool on, GUIContent[] icons, string name = null)
        {
            using var iconSize = new EditorGUIUtility.IconSizeScope(ToggleFlagsPropertyDrawer.Styles.kIconSize);
            var button = IconButton(position, 0, 1);
            return GUI.Toggle(button, on, Named(on ? icons[1] : icons[0], button, name), IconStyles.left);
        }

        // an icon with a name in front of its tooltip, while the mouse is over its button
        static GUIContent Named(GUIContent icon, Rect button, string name)
        {
            return name != null && button.Contains(Event.current.mousePosition) ? new GUIContent(icon.text, icon.image, name + "\n" + icon.tooltip) : icon;
        }

        // where one of count buttons is in their row, narrower where the row has no room for them all
        internal static Rect IconButton(Rect row, int index, int count)
        {
            var size = Mathf.Min(row.width / count, ToggleFlagsPropertyDrawer.Styles.kButtonSize);
            return new Rect(row.xMax - (count - index) * size, row.y, size, row.height);
        }

        static class IconStyles
        {
            public static readonly GUIStyle left  = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandLeft"));
            public static readonly GUIStyle mid   = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandMid"));
            public static readonly GUIStyle right = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandMid"));
        }

        static readonly Dictionary<System.Type, GUIContent[][]> s_Icons = new();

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
            ButtonWidths(names, position.width, s_Widths, s_NameWidth);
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
        // how wide a button with a name is; only while a GUI is drawn, as the editor's styles are there only then
        static readonly System.Func<string, float> s_NameWidth = name =>
        {
            s_Measured.text = name;
            return EditorStyles.miniButtonMid.CalcSize(s_Measured).x;
        };

        /// <summary>The buttons' widths, filling available: each its name's width (nameWidth), and what is left (or
        /// missing) shared by how long the names are, so a long name isn't cut off beside a short one</summary>
        internal static void ButtonWidths(string[] names, float available, float[] widths, System.Func<string, float> nameWidth)
        {
            float total = 0;
            for (int i = 0; i < names.Length; i++)
            {
                widths[i] = nameWidth(names[i]);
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
