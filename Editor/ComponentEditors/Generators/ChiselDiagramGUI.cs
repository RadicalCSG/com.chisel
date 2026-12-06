using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The sizes and their names in an inspector's picture; positions are in the picture, y going down
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDiagramGUI
    {
        static GUIStyle s_Label;
        static GUIStyle Label => s_Label ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };

        public static void Vertical(Rect picture, float x, float from, float to, Color color)
        {
            EditorGUI.DrawRect(new Rect(picture.x + x, picture.y + from, 1, to - from + 1), color);
            EditorGUI.DrawRect(new Rect(picture.x + x - 3, picture.y + from, 7, 1), color);
            EditorGUI.DrawRect(new Rect(picture.x + x - 3, picture.y + to, 7, 1), color);
        }

        public static void Horizontal(Rect picture, float from, float to, float y, Color color)
        {
            EditorGUI.DrawRect(new Rect(picture.x + from, picture.y + y, to - from + 1, 1), color);
            EditorGUI.DrawRect(new Rect(picture.x + from, picture.y + y - 3, 1, 7), color);
            EditorGUI.DrawRect(new Rect(picture.x + to, picture.y + y - 3, 1, 7), color);
        }

        // to the right of a point, to the left of it, or centered on it
        public static void Text(Rect picture, Vector2 at, string text, Color color, bool right = false, bool centered = false)
        {
            var content = new GUIContent(text);
            var size    = Label.CalcSize(content);
            var x       = centered ? at.x - size.x * 0.5f : right ? at.x : at.x - size.x;
            var rect    = new Rect(picture.x + x, picture.y + at.y - size.y * 0.5f, size.x, size.y);
            EditorGUI.DrawRect(rect, ChiselEditorColors.PictureBackground(0.85f));
            var previous = Label.normal.textColor;
            Label.normal.textColor = color;
            Label.Draw(rect, content, false, false, false, false);
            Label.normal.textColor = previous;
        }
    }
}
