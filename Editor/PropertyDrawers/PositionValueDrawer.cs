using System;
using UnityEngine;
using UnityEditor;
using Chisel.Core;

namespace Chisel.Editors
{
    [CustomPropertyDrawer(typeof(PositionValueAttribute))]
    public class PositionValuesDrawer : PropertyDrawer
    {

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property.propertyType == SerializedPropertyType.Float)
                return EditorGUIUtility.singleLineHeight;
             return EditorGUIUtility.singleLineHeight * (EditorGUIUtility.wideMode ? 1f : 2f);
        }

        void ResetValues(object userdata)
        {
            var property = (SerializedProperty)userdata;
            if (property.propertyType == SerializedPropertyType.Float) property.floatValue = 0;
            if (property.propertyType == SerializedPropertyType.Vector2) property.vector2Value = Vector2.zero;
            if (property.propertyType == SerializedPropertyType.Vector3) property.vector3Value = Vector3.zero;
            ChiselEditability.TryApply(property.serializedObject);
        }

        static readonly GUIContent kResetValuesContent = new("Reset Values");
        
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            try
            {
                Event e = Event.current;
     
                if (e.type == EventType.MouseDown && e.button == 1 && position.Contains(e.mousePosition)) {
         
                    var context = new GenericMenu ();
         
                    context.AddItem (kResetValuesContent, false, ResetValues, property);
         
                    context.ShowAsContext ();
                }
                
                // a position is a distance from the origin: shown in the same unit, and as wide, as the distances around it
                ChiselValueFieldGUI.PropertyField(position, property, label, ChiselValueKind.Distance);
            }
            catch (ExitGUIException) { }
            catch (Exception ex) { Debug.LogException(ex); }
            EditorGUI.EndProperty();
        }
    }
}
