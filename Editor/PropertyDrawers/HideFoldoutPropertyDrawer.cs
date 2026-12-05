using Chisel.Core;
using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    [CustomPropertyDrawer(typeof(HideFoldoutAttribute))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class HideFoldoutPropertyDrawer : PropertyDrawer
	{
#if !UNITY_2023_1_OR_NEWER
        public override bool CanCacheInspectorGUI(SerializedProperty property) { return true; }
#endif

		static GUIContent s_TempGUIContent = new();

        // drawn whole by a drawer of their own, not field by field here
        static bool DrawnWhole(SerializedProperty property) { return property.type == nameof(Unity.Mathematics.MinMaxAABB); }

		public override float GetPropertyHeight(SerializedProperty iterator, GUIContent label)
        {
            float totalHeight = 0;
            int startingDepth = iterator.depth;
            EditorGUIUtility.wideMode = true;
            if (iterator.NextVisible(true))
            {
                do
                {
                    s_TempGUIContent.text = iterator.displayName;
                    var whole = DrawnWhole(iterator);
                    totalHeight += EditorGUI.GetPropertyHeight(iterator, s_TempGUIContent, includeChildren: whole) + EditorGUIUtility.standardVerticalSpacing;
                    if (!iterator.NextVisible(iterator.isExpanded && !whole))
                        break;
                }
                while (iterator.depth > startingDepth);
            }
            totalHeight += EditorGUIUtility.standardVerticalSpacing;
            return totalHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty iterator, GUIContent label)
        {
            var indentLevel = EditorGUI.indentLevel;
            try
            {
                EditorGUIUtility.wideMode = true;
                EditorGUI.BeginChangeCheck();
                float y = position.y + EditorGUIUtility.standardVerticalSpacing;
                if (iterator.NextVisible(true))
                {
                    int startingDepth = iterator.depth;
                    do
                    {
                        EditorGUI.indentLevel = iterator.depth - startingDepth;
                        s_TempGUIContent.text = iterator.displayName;
                        var whole  = DrawnWhole(iterator);
                        var height = EditorGUI.GetPropertyHeight(iterator, s_TempGUIContent, includeChildren: whole);
                        EditorGUI.PropertyField(new Rect(position.x, y, position.width, height), iterator, s_TempGUIContent, whole);
                        y += height + EditorGUIUtility.standardVerticalSpacing;
                        if (!iterator.NextVisible(iterator.isExpanded && !whole))
                            break;
                    }
                    while (iterator.depth >= startingDepth);
                }
                if (EditorGUI.EndChangeCheck())
                    ChiselEditability.TryApply(iterator.serializedObject);
            }
            finally
            {
                EditorGUI.indentLevel = indentLevel;
            }
        }
    }
}
