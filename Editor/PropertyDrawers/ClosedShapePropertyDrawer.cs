using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // a shape that is always closed has nothing to choose there: only its points are drawn, under the field's label
    [CustomPropertyDrawer(typeof(ClosedShapeAttribute))]
    public sealed class ClosedShapePropertyDrawer : PropertyDrawer
    {
        static SerializedProperty Points(SerializedProperty property) { return property.FindPropertyRelative(nameof(Curve2D.controlPoints)); }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var points = Points(property);
            return points == null ? EditorGUI.GetPropertyHeight(property, label, true) : EditorGUI.GetPropertyHeight(points, label, true);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var points = Points(property);
            EditorGUI.PropertyField(position, points ?? property, label, true);
        }
    }
}
