using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // a shape that is always closed has nothing to choose there: only its outlines are drawn, under the field's label
    [CustomPropertyDrawer(typeof(ClosedShapeAttribute))]
    public sealed class ClosedShapePropertyDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return Curve2DPropertyDrawer.Height(property, label, showsClosed: false);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            Curve2DPropertyDrawer.Draw(position, property, label, showsClosed: false);
        }
    }
}
