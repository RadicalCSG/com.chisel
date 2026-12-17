using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The two choices of an on/off setting as icon buttons after its label, or the one that turns it on and off
    // (BoolToggleIconsAttribute)
    [CustomPropertyDrawer(typeof(BoolToggleIconsAttribute))]
    public sealed class BoolToggleIconsPropertyDrawer : PropertyDrawer
    {
        GUIContent[][] icons;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return ChiselIconRows.InGroup && property.propertyType == SerializedPropertyType.Boolean ? ChiselIconRows.NoHeight : EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var choices = (BoolToggleIconsAttribute)attribute;
            label.text = choices.Label;
            icons ??= new[]
            {
                ChiselEditorResources.GetIconContent(new ChiselIcon(choices.OffIcon), choices.OffDescription),
                ChiselEditorResources.GetIconContent(new ChiselIcon(choices.OnIcon),  choices.OnDescription)
            };
            if (ChiselIconRows.InGroup && property.propertyType == SerializedPropertyType.Boolean)
            {
                // the property given may be moved on to the next one
                var own = property.Copy();
                ChiselIconRows.Add(label, icons[0][0].image, choices.SingleButton ? 1 : icons.Length, (rect, name) =>
                {
                    using (new EditorGUI.PropertyScope(rect, GUIContent.none, own))
                        Buttons(rect, own, name);
                });
                return;
            }

            using var scope = new EditorGUI.PropertyScope(position, label, property);
            position = EditorGUI.PrefixLabel(position, scope.content);
            if (property.propertyType != SerializedPropertyType.Boolean)
            {
                EditorGUI.LabelField(position, "BoolToggleIcons needs a bool");
                return;
            }

            Buttons(position, property);
        }

        void Buttons(Rect position, SerializedProperty property, string name = null)
        {
            if (((BoolToggleIconsAttribute)attribute).SingleButton)
            {
                var on = !property.hasMultipleDifferentValues && property.boolValue;
                if (EnumToggleButtonsPropertyDrawer.IconToggle(position, on, icons[on ? 1 : 0], name) != on)
                    property.boolValue = !on;
                return;
            }

            var chosen  = property.hasMultipleDifferentValues ? -1 : property.boolValue ? 1 : 0;
            var clicked = EnumToggleButtonsPropertyDrawer.IconButtons(position, chosen, icons, name);
            if (clicked != chosen)
                property.boolValue = clicked == 1;
        }
    }
}
