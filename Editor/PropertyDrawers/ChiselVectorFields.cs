using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// Unity.Mathematics vectors (float2, float3) drawn with Unity's own vector fields, so they look like the Transform's
    /// in each Unity version: Unity 7 draws vectors differently from Unity 6, but not Unity.Mathematics ones.
    /// </summary>
    static class ChiselVectorFields
    {
        /// <summary>A float2 or float3 property, on its own line(s). Of the objects edited, only the components changed
        /// are set, so editing one keeps the others each object has.</summary>
        internal static void Layout(SerializedProperty property, GUIContent label)
        {
            var x = property.FindPropertyRelative("x");
            var y = property.FindPropertyRelative("y");
            var z = property.FindPropertyRelative("z");
            var type = z != null ? SerializedPropertyType.Vector3 : SerializedPropertyType.Vector2;
            var rect = EditorGUILayout.GetControlRect(true, EditorGUI.GetPropertyHeight(type, label));
            using var scope = new EditorGUI.PropertyScope(rect, label, property);
            var mixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = x.hasMultipleDifferentValues || y.hasMultipleDifferentValues || (z != null && z.hasMultipleDifferentValues);
            EditorGUI.BeginChangeCheck();
            if (z == null)
            {
                var before = new Vector2(x.floatValue, y.floatValue);
                var after  = EditorGUI.Vector2Field(rect, scope.content, before);
                if (EditorGUI.EndChangeCheck())
                {
                    if (after.x != before.x) x.floatValue = after.x;
                    if (after.y != before.y) y.floatValue = after.y;
                }
            } else
            {
                var before = new Vector3(x.floatValue, y.floatValue, z.floatValue);
                var after  = EditorGUI.Vector3Field(rect, scope.content, before);
                if (EditorGUI.EndChangeCheck())
                {
                    if (after.x != before.x) x.floatValue = after.x;
                    if (after.y != before.y) y.floatValue = after.y;
                    if (after.z != before.z) z.floatValue = after.z;
                }
            }
            EditorGUI.showMixedValue = mixed;
        }
    }
}
