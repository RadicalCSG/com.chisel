using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselStadiumComponent))]
    public sealed class ChiselStadiumEditor : ChiselGeneratorDefinitionEditor<ChiselStadiumComponent, ChiselStadiumDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselStadiumComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselStadiumComponent.kNodeTypeName); }

        // the picture, with the settings it shows under it
        protected override void OnInspector()
        {
            OnGroupedInspector(ChiselStadiumDiagram.Draw);
        }

        internal override bool HasHandle(string setting) => setting is
            nameof(ChiselStadium.width) or nameof(ChiselStadium.height) or nameof(ChiselStadium.length) or
            nameof(ChiselStadium.frontLength) or nameof(ChiselStadium.backLength) or nameof(ChiselStadium.origin);

        // a flat end has no sides
        internal override bool IsUsed(ChiselStadiumComponent stadium, string setting) => setting switch
        {
            nameof(ChiselStadium.frontSides) => stadium.definition.settings.frontLength > 0,
            nameof(ChiselStadium.backSides)  => stadium.definition.settings.backLength  > 0,
            _ => true
        };
    }

    // What the stadium's values measure: from above, its back to the left and its front to the right, and from the side
    // under it
    static class ChiselStadiumDiagram
    {
        const int kWidth  = 300;
        const int kHeight = 188;

        // in pixels, y going down: the view from above around its middle, and the view from the side from its top to its
        // base. The two ends differ, so it shows that each has its own length and sides
        const float kMiddleX = 150, kMiddleY = 66, kSideTop = 138, kSideBase = 166;
        const float kLength = 168, kAcross = 64, kBackLength = 36, kFrontLength = 60;
        const int   kBackSides = 4, kFrontSides = 6;

        const float kBack  = kMiddleX - kLength * 0.5f;
        const float kFront = kMiddleX + kLength * 0.5f;

        public static void Draw()
        {
            var rect = GUILayoutUtility.GetRect(EditorGUIUtility.currentViewWidth - 40, kHeight + 6);
            if (Event.current.type != EventType.Repaint)
                return;
            var picture = new Rect(rect.center.x - kWidth * 0.5f, rect.y, kWidth, kHeight);
            var measure = ChiselEditorColors.Measurement;
            var text    = EditorStyles.label.normal.textColor;
            DrawShape(picture, new Color(text.r, text.g, text.b, 0.18f), new Color(text.r, text.g, text.b, 0.65f), measure);

            var above = kMiddleY - kAcross * 0.5f - 10;
            ChiselDiagramGUI.Horizontal(picture, kBack, kBack + kBackLength, above, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kBack + kBackLength * 0.5f, above - 11), "Back Length", measure, centered: true);
            ChiselDiagramGUI.Horizontal(picture, kFront - kFrontLength, kFront, above, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kFront - kFrontLength * 0.5f, above - 11), "Front Length", measure, centered: true);

            ChiselDiagramGUI.Text(picture, new Vector2(kBack - 6, kMiddleY), "Back Sides", measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kFront + 6, kMiddleY), "Front Sides", measure, right: true);

            ChiselDiagramGUI.Vertical(picture, kMiddleX, kMiddleY - kAcross * 0.5f, kMiddleY + kAcross * 0.5f, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kMiddleX - 4, kMiddleY), "Width", measure);

            var below = kMiddleY + kAcross * 0.5f + 10;
            ChiselDiagramGUI.Horizontal(picture, kBack, kFront, below, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kMiddleX, below + 11), "Length", measure, centered: true);

            ChiselDiagramGUI.Vertical(picture, kFront + 8, kSideTop, kSideBase, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kFront + 14, (kSideTop + kSideBase) * 0.5f), "Height", measure, right: true);

            // the middle of its base
            EditorGUI.DrawRect(new Rect(picture.x + kMiddleX - 2, picture.y + kSideBase - 2, 5, 5), measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kMiddleX, kSideBase + 12), "Origin", measure, centered: true);
        }

        // across the view from above
        static void DottedLine(Rect picture, float x, Color color)
        {
            const float kDot = 3, kGap = 3;
            for (var y = kMiddleY - kAcross * 0.5f + kGap; y < kMiddleY + kAcross * 0.5f - kGap; y += kDot + kGap)
                EditorGUI.DrawRect(new Rect(picture.x + x - 0.5f, picture.y + y, 1.5f, kDot), color);
        }

        // its outline from above, the sides of its rounded ends marked, and from the side a line for each of its corners
        static void DrawShape(Rect picture, Color fill, Color line, Color measure)
        {
            var definition = new ChiselStadiumDefinition
            {
                settings = new ChiselStadium
                {
                    width       = kAcross,     height     = 1,          length = kLength,
                    frontLength = kFrontLength, frontSides = kFrontSides,
                    backLength  = kBackLength,  backSides  = kBackSides
                }
            };
            Vector3[] vertices = null;
            BrushMeshFactory.GenerateStadiumVertices(definition, ref vertices);
            var outline = new Vector3[vertices.Length / 2];
            for (int i = 0; i < outline.Length; i++)
                outline[i] = new Vector3(picture.x + kMiddleX + vertices[i].z, picture.y + kMiddleY - vertices[i].x);

            var previous = Handles.color;
            Handles.color = fill;
            Handles.DrawAAConvexPolygon(outline);
            EditorGUI.DrawRect(new Rect(picture.x + kBack, picture.y + kSideTop, kLength, kSideBase - kSideTop), fill);

            // a rounded end's corners come one after the other, the back's first
            for (int i = 0; i < outline.Length; i++)
            {
                var next     = outline[(i + 1) % outline.Length];
                var straight = i == kBackSides || i == outline.Length - 1;
                Handles.color = straight ? line : measure;
                Handles.DrawAAPolyLine(2, outline[i], next);

                Handles.color = line;
                Handles.DrawAAPolyLine(1.5f, new Vector3(outline[i].x, picture.y + kSideTop), new Vector3(outline[i].x, picture.y + kSideBase));
            }
            Handles.DrawAAPolyLine(2, new Vector3(picture.x + kBack, picture.y + kSideTop),  new Vector3(picture.x + kFront, picture.y + kSideTop));
            Handles.DrawAAPolyLine(2, new Vector3(picture.x + kBack, picture.y + kSideBase), new Vector3(picture.x + kFront, picture.y + kSideBase));
            Handles.color = previous;

            // where the rounded ends start, the edges that are dragged in the scene
            DottedLine(picture, kBack + kBackLength, line);
            DottedLine(picture, kFront - kFrontLength, line);

            foreach (var corner in outline)
                EditorGUI.DrawRect(new Rect(corner.x - 1.5f, corner.y - 1.5f, 3, 3), measure);
        }
    }
}
