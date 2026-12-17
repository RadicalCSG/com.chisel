using System;
using System.Collections.Generic;
using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    [CustomPropertyDrawer(typeof(ConditionalNameAttribute))]
    [CustomPropertyDrawer(typeof(ConditionalHideAttribute))]
    [CustomPropertyDrawer(typeof(ConditionalHideIfAllAttribute))]
    [CustomPropertyDrawer(typeof(ConditionalPairAttribute))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ConditionalFieldAttributeDrawer : PropertyDrawer
	{
        readonly static Dictionary<int, string> s_PathLookup = new();
        static SerializedProperty GetSiblingByName(SerializedProperty property, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || property == null)
                return null;
            
            var hash = (property.propertyPath.GetHashCode() * 31) + name.GetHashCode();
            if (!s_PathLookup.TryGetValue(hash, out var siblingPath))
            {
                siblingPath = property.propertyPath.Remove(property.propertyPath.LastIndexOf('.') + 1) + name;
                s_PathLookup[hash] = siblingPath;
            }
            return property.serializedObject.FindProperty(siblingPath);
        }

#if !UNITY_2023_1_OR_NEWER
        public override bool CanCacheInspectorGUI(SerializedProperty property) { return false; }
#endif

        readonly static Dictionary<string, string> s_FoundParts = new();
        bool TryGetName(SerializedProperty property, out string name)
        {
            name = null;
            if (property == null)
                return false;

            var conditionalNames = fieldInfo.GetCustomAttributes(typeof(ConditionalNameAttribute), true);
            if (conditionalNames == null ||
                conditionalNames.Length == 0)
                return false;

            if (conditionalNames.Length > 1)
            {
                Debug.LogWarning("A field can only have one ConditionalName");
                return false;
            }

            // without parts the name is the name as it is
            var conditionalNameParts = fieldInfo.GetCustomAttributes(typeof(ConditionalNamePartAttribute), true);
            s_FoundParts.Clear();
            foreach (var attribute in conditionalNameParts)
            {
                var conditionalNamePart = attribute as ConditionalNamePartAttribute;
                if (IsVisible(property, conditionalNamePart.Condition)) s_FoundParts[conditionalNamePart.Pattern] = conditionalNamePart.TrueName;
                else                                                    s_FoundParts[conditionalNamePart.Pattern] = conditionalNamePart.FalseName;
            }

            var conditionalName = conditionalNames[0] as ConditionalNameAttribute;
            if (conditionalName == null)
                return false;

            name = conditionalName.Name;
            foreach (var part in s_FoundParts)
                name = name.Replace(part.Key, part.Value);
            return true;
        }

        bool IsVisible(SerializedProperty property)
        {
            if (property == null)
                return true;

            var conditionalFlags = fieldInfo.GetCustomAttributes(typeof(ConditionalHideAttribute), true);
            foreach (var attribute in conditionalFlags)
            {
                var conditionalFlag = attribute as ConditionalHideAttribute;
                if (!IsVisible(property, conditionalFlag.Condition))
                    return false;
            }
            // hidden when every field named has the value
            foreach (var attribute in fieldInfo.GetCustomAttributes(typeof(ConditionalHideIfAllAttribute), true))
            {
                var hideIfAll = attribute as ConditionalHideIfAllAttribute;
                var all = hideIfAll.FieldsToCheck.Length > 0;
                foreach (var field in hideIfAll.FieldsToCheck)
                    all &= !IsVisible(property, new Condition(field, new[] { hideIfAll.Value }));
                if (all)
                    return false;
            }
            return true;
        }

        static bool IsVisible(SerializedProperty property, in Condition condition)
        {
            if (property == null)
                return true;
            var fieldToCheckProperty = GetSiblingByName(property, condition.FieldToCheck);
            if (fieldToCheckProperty.propertyType == SerializedPropertyType.Boolean)
                return fieldToCheckProperty.boolValue;
            if (fieldToCheckProperty.propertyType == SerializedPropertyType.Enum)
            {
                if (condition.ValuesToCompareWith == null ||
                    condition.ValuesToCompareWith.Length == 0)
                {
                    Debug.LogWarning("Nothing to compare to");
                    return true;
                }

                try
                {
                    for (int i = 0; i < condition.ValuesToCompareWith.Length; i++)
                    {
                        if (fieldToCheckProperty.intValue == Convert.ToInt32(condition.ValuesToCompareWith[i]))
                            return false;
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
            return true;
        }

        // the field shown on one row with its pair, always or while the pair's condition is on
        bool TryGetPair(SerializedProperty property, out SerializedProperty other)
        {
            other = null;
            if (fieldInfo.GetCustomAttributes(typeof(ConditionalPairAttribute), true) is not ConditionalPairAttribute[] { Length: 1 } pairs ||
                (pairs[0].Condition.FieldToCheck != null && !IsVisible(property, pairs[0].Condition)))
                return false;
            other = GetSiblingByName(property, pairs[0].Other);
            return other != null;
        }

        // the unit of this field's numbers, from its value attribute
        ChiselValueKind? Kind()
        {
            if (fieldInfo.IsDefined(typeof(DistanceValueAttribute), true)) return ChiselValueKind.Distance;
            if (fieldInfo.IsDefined(typeof(AngleValueAttribute), true))    return ChiselValueKind.Angle;
            if (fieldInfo.IsDefined(typeof(ScaleValueAttribute), true))    return ChiselValueKind.Scale;
            return null;
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (!IsVisible(property))
                return -EditorGUIUtility.standardVerticalSpacing;
            if (ChiselIconRows.Collects(fieldInfo, property))
                return ChiselIconRows.NoHeight;
            if (TryGetPair(property, out _))
                return EditorGUI.GetPropertyHeight(SerializedPropertyType.Vector2, label);
            return base.GetPropertyHeight(property, label);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!IsVisible(property))
                return;

            if (TryGetName(property, out var name))
                label = EditorGUIUtility.TrTextContent(name, label.tooltip, label.image);

            if (TryGetPair(property, out var other))
                ChiselVectorFields.Pair(position, property, other, label, null, Kind());
            else
                EditorGUI.PropertyField(position, property, label);
        }
    }
}
