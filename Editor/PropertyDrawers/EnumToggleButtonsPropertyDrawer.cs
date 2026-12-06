using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A row of buttons after the label, one per value of the enum, the chosen one pressed. With several objects selected
    // that differ, none is pressed, and a click sets them all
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
            var width  = position.width / names.Length;
            var chosen = property.hasMultipleDifferentValues ? -1 : property.enumValueIndex;
            for (int i = 0; i < names.Length; i++)
            {
                var style  = names.Length == 1 ? EditorStyles.miniButton : i == 0 ? EditorStyles.miniButtonLeft : i == names.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                var button = new Rect(position.x + i * width, position.y, width, position.height);
                if (GUI.Toggle(button, i == chosen, names[i], style) && i != chosen)
                    property.enumValueIndex = i;
            }
            EditorGUI.indentLevel = indent;
        }
    }
}
