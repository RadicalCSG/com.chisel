using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Bounds as a foldout with a row each for its min and max, in the distance unit
    [CustomPropertyDrawer(typeof(MinMaxAABB))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class MinMaxAABBDrawer : PropertyDrawer
    {
        static readonly GUIContent   kMin  = new("Min");
        static readonly GUIContent   kMax  = new("Max");

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var line = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            return property.isExpanded ? line * 3 - EditorGUIUtility.standardVerticalSpacing : EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            property.isExpanded = EditorGUI.Foldout(row, property.isExpanded, label, true);
            if (property.isExpanded)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    row.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                    Row(row, property.FindPropertyRelative(nameof(MinMaxAABB.Min)), kMin);
                    row.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                    Row(row, property.FindPropertyRelative(nameof(MinMaxAABB.Max)), kMax);
                }
            }
            EditorGUI.EndProperty();
        }

        // a row of its own whatever the width, since the foldout's height counts one line for each
        static void Row(Rect row, SerializedProperty vector, GUIContent label)
        {
            if (vector == null)
                return;
            var wideMode = EditorGUIUtility.wideMode;
            EditorGUIUtility.wideMode = true;
            try { ChiselVectorFields.Field(row, vector, label, null, ChiselValueKind.Distance); }
            finally { EditorGUIUtility.wideMode = wideMode; }
        }
    }
}
