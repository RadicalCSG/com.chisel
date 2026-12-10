using System;
using Chisel.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A position on a ring's outline as a percentage of the way round it, dragged round and round: past 100% it goes on
    // from 0%. Each object's own outline turns the percentage into its position, so a straight side with length counts in
    // one and not in another
    [CustomPropertyDrawer(typeof(RingPartAttribute))]
    public class RingPartDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight;
        }

        static SerializedProperty Sibling(SerializedProperty property, string name)
        {
            var path = property.propertyPath;
            return property.serializedObject.FindProperty(path.Remove(path.LastIndexOf('.') + 1) + name);
        }

        // the outline's pieces depend only on which of its straight sides have length
        internal static RingOutline Outline(SerializedProperty property, RingPartAttribute ring)
        {
            var x = Sibling(property, ring.StraightLengthX);
            var z = Sibling(property, ring.StraightLengthZ);
            return new RingOutline(new float2(1), new float2(x?.floatValue ?? 0, z?.floatValue ?? 0));
        }

        // in percent: the part of the way round the property is at, the same for all its objects, or null
        internal static float? Percentage(SerializedProperty property, RingPartAttribute ring)
        {
            float? found = null;
            foreach (var target in property.serializedObject.targetObjects)
            {
                using var serializedObject = new SerializedObject(target);
                var own     = serializedObject.FindProperty(property.propertyPath);
                var percent = Outline(own, ring).PartOf(own.floatValue) * 100;
                if (found.HasValue && math.abs(found.Value - percent) > 1e-4f)
                    return null;
                found = percent;
            }
            return found;
        }

        // in percent: the same place, from 0 up to 100
        internal static float Wrapped(float percent)
        {
            var wrapped = percent - 100 * math.floor(percent / 100);
            return wrapped >= 100 ? 0 : wrapped;
        }

        // each object's position at a part of the way round it
        internal static void SetPercentage(SerializedProperty property, RingPartAttribute ring, float percent)
        {
            ChiselEditability.TryApply(property.serializedObject);
            foreach (var target in property.serializedObject.targetObjects)
            {
                using var serializedObject = new SerializedObject(target);
                var own = serializedObject.FindProperty(property.propertyPath);
                own.floatValue = Outline(own, ring).AtPart(Wrapped(percent) / 100);
                ChiselEditability.TryApply(serializedObject);
            }
            property.serializedObject.Update();
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.Float || attribute is not RingPartAttribute ring)
            {
                EditorGUI.PropertyField(position, property, label);
                return;
            }
            label = EditorGUI.BeginProperty(position, label, property);
            try
            {
                var percent = Percentage(property, ring);
                EditorGUI.showMixedValue = !percent.HasValue;
                EditorGUI.BeginChangeCheck();
                // its label dragged, the value goes on without a limit
                var value = EditorGUI.FloatField(position, label, percent ?? 0);
                if (EditorGUI.EndChangeCheck())
                    SetPercentage(property, ring, value);
            }
            catch (ExitGUIException) { throw; }
            catch (Exception ex) { Debug.LogException(ex); }
            finally
            {
                EditorGUI.showMixedValue = false;
                EditorGUI.EndProperty();
            }
        }
    }
}
