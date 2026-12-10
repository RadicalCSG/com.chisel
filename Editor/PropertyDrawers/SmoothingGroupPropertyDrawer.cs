using System;
using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    [CustomPropertyDrawer(typeof(SmoothingGroup))]
    public sealed class SmoothingGroupPropertyDrawer : PropertyDrawer
    {
        const int kBitsWide = 8;
        const int kBitsHigh = 4;

        // each group's toggle: its number, and what it does
        readonly static GUIContent[] kBits = CreateBits();
        static GUIContent[] CreateBits()
        {
            var bits = new GUIContent[kBitsWide * kBitsHigh];
            for (int i = 0; i < bits.Length; i++)
                bits[i] = new GUIContent((i + 1).ToString(), $"In smoothing group {i + 1}: smoothed together with the faces of the same brush or shape in it");
            return bits;
        }
        internal static GUIContent BitContent(int i) => kBits[i];

        readonly static GUIContent s_TooltipContent = new(string.Empty);
        const float kSpacing = 2.0f;

        public static float GetDefaultHeight(string propertyPath, bool hasLabel)
        {
            var height = EditorGUI.GetPropertyHeight(SerializedPropertyType.Generic, GUIContent.none);
            if (!hasLabel || SessionState.GetBool(propertyPath, false))
                height += (EditorGUI.GetPropertyHeight(SerializedPropertyType.Boolean, GUIContent.none) + kSpacing) * kBitsHigh;
            return height;
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return GetDefaultHeight(property.propertyPath, label != null);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            bool visible = true;
            // Draw label
            if (ChiselGUIUtility.LabelHasContent(label))
            {
                EditorGUI.BeginChangeCheck();
                visible = SessionState.GetBool(property.propertyPath, false);
                var foldOutPosition = position;
                foldOutPosition.height = EditorGUI.GetPropertyHeight(SerializedPropertyType.Generic, GUIContent.none);
                visible = EditorGUI.Foldout(foldOutPosition, visible, label);
                // a foldout doesn't show its label's tooltip; a label without text over it does
                if (!string.IsNullOrEmpty(label.tooltip))
                {
                    s_TooltipContent.tooltip = label.tooltip;
                    var labelPosition = foldOutPosition;
                    labelPosition.width = EditorGUIUtility.labelWidth;
                    GUI.Label(labelPosition, s_TooltipContent);
                }
                if (EditorGUI.EndChangeCheck())
                    SessionState.SetBool(property.propertyPath, visible);
                position.yMin += foldOutPosition.height;
            }

            if (visible)
            {
                position.xMin += EditorGUIUtility.labelWidth;
                
                // Don't make child fields be indented
                var indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;

                var leftStyle   = EditorStyles.miniButtonLeft;
                var rightStyle  = EditorStyles.miniButtonRight;
                var middleStyle = EditorStyles.miniButtonMid;
            
                bool prevShowMixedValue			= EditorGUI.showMixedValue;
                EditorGUI.showMixedValue        = prevShowMixedValue || property.hasMultipleDifferentValues;
                try
                {
                    SerializedProperty ValueProp    = property.FindPropertyRelative(nameof(SmoothingGroup.value));
                    var smoothingGroup              = (uint)ValueProp.intValue;
                
                    EditorGUI.BeginChangeCheck();
                    {
                        var startPosition = position;
                        position.width /= kBitsWide;
                        position.height = EditorGUI.GetPropertyHeight(SerializedPropertyType.Boolean, GUIContent.none);
                        for (int y = 0, i = 0; y < kBitsHigh; y++)
                        {
                            position.x = startPosition.x;
                            for (int x = 0; x < kBitsWide; x++, i++)
                            {
                                var toggleStyle = (x == 0        ) ? leftStyle :
                                                  (x == kBitsWide - 1) ? rightStyle :
                                                                     middleStyle;
                                var bit = (1u << i);
                                var enabled = GUI.Toggle(position, (smoothingGroup & bit) != 0, kBits[i], toggleStyle);
                                if (enabled)
                                    smoothingGroup = (smoothingGroup | bit);
                                else
                                    smoothingGroup = (smoothingGroup & ~bit);
                                position.x += position.width;
                            }
                            position.y += position.height + kSpacing;
                        }
                    }
                    if (EditorGUI.EndChangeCheck())
                    {
                        ValueProp.intValue = (int)smoothingGroup;
                    }
                }
                catch (ExitGUIException) { }
                catch (Exception ex) { Debug.LogException(ex); }
            
                // Set indent back to what it was
                EditorGUI.indentLevel = indent;
                EditorGUI.showMixedValue = prevShowMixedValue;
            }
            EditorGUI.EndProperty();
        }
    }
}
