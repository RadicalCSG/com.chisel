using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselTorusComponent))]
    public sealed class ChiselTorusEditor : ChiselGeneratorDefinitionEditor<ChiselTorusComponent, ChiselTorusDefinition>
    {
        [MenuItem(kGameObjectMenuNodePath + ChiselTorusComponent.kNodeTypeName, false, kGameObjectMenuNodePriority)]
        static void CreateAsGameObject(MenuCommand menuCommand) { CreateAsGameObjectMenuCommand(menuCommand, ChiselTorusComponent.kNodeTypeName); }

        static readonly GUIContent kRoundTheRingContent = new("Round The Ring", "How the faces of the tube meet going round the ring, from piece to piece");
        static readonly GUIContent kRoundTheTubeContent = new("Round The Tube", "How the faces of the tube meet going round the tube, from side to side");
        static readonly GUIContent kSmoothingContent    = new("Smoothing",      "How the faces of the tube meet");

        // the picture, with the settings it shows under it
        protected override void OnInspector()
        {
            OnGroupedInspector(ChiselTorusDiagram.Draw);
        }

        // the smoothing of its tube, by its material layout
        protected override void OnAfterSettingsGUI()
        {
            bool ring = true, tube = true;
            foreach (var target in targets)
            {
                if (target is not ChiselTorusComponent torus)
                    continue;
                ring &= torus.definition.settings.HasRoundTheRingSmoothing;
                tube &= torus.definition.settings.HasRoundTheTubeSmoothing;
            }
            SmoothingField(kRoundTheRingContent, torus => torus.RoundTheRingSmoothing, (torus, value) => torus.RoundTheRingSmoothing = value, visible: ring);
            SmoothingField(kRoundTheTubeContent, torus => torus.RoundTheTubeSmoothing, (torus, value) => torus.RoundTheTubeSmoothing = value, visible: tube);
            SmoothingField(kSmoothingContent,    torus => torus.Smoothing,             (torus, value) => torus.Smoothing = value,             visible: !ring && !tube);
        }

        internal override bool HasHandle(string setting) => setting is
            nameof(ChiselTorus.offsetY) or nameof(ChiselTorus.outerDiameter) or nameof(ChiselTorus.straightLengthX) or
            nameof(ChiselTorus.tubeWidth) or nameof(ChiselTorus.tubeHeight) or nameof(ChiselTorus.start) or
            nameof(ChiselTorus.end);
    }

    // What the torus's values measure: from above, with part of it left open, and beside it its tube cut through
    static class ChiselTorusDiagram
    {
        const int kWidth  = 336;
        const int kHeight = 176;

        // in pixels, y going down: the middle of the view from above, and of the tube
        const float kMiddleX = 104, kMiddleY = 84, kOuter = 62, kTube = 24;
        const float kTubeX = 252, kTubeY = 66, kTubeWidth = 60, kTubeHeight = 48, kOriginY = 136;
        const float kStartAngle = 40, kTotalAngle = 270, kEndAngle = kStartAngle + kTotalAngle;
        const int   kHorizontalSegments = 9, kVerticalSegments = 8;

        public static void Draw()
        {
            var rect = GUILayoutUtility.GetRect(EditorGUIUtility.currentViewWidth - 40, kHeight + 6);
            if (Event.current.type != EventType.Repaint)
                return;
            var picture = new Rect(rect.center.x - kWidth * 0.5f, rect.y, kWidth, kHeight);
            var measure = ChiselEditorColors.Measurement;
            var text    = EditorStyles.label.normal.textColor;
            var fill    = new Color(text.r, text.g, text.b, 0.18f);
            var line    = new Color(text.r, text.g, text.b, 0.65f);
            var previous = Handles.color;
            DrawFromAbove(picture, fill, line, measure);
            DrawTube(picture, fill, line, measure);
            Handles.color = previous;
        }

        // a point of the view from above: at 0 to the left, as the torus is (-x), turning as it does
        static Vector3 At(Rect picture, float angle, float radius)
        {
            var radians = angle * Mathf.Deg2Rad;
            return new Vector3(picture.x + kMiddleX - Mathf.Cos(radians) * radius, picture.y + kMiddleY - Mathf.Sin(radians) * radius);
        }

        static void Arc(Rect picture, float from, float to, float radius, Color color)
        {
            const int kPoints = 32;
            var points = new Vector3[kPoints];
            for (int i = 0; i < kPoints; i++)
                points[i] = At(picture, Mathf.Lerp(from, to, i / (kPoints - 1.0f)), radius);
            Handles.color = color;
            Handles.DrawAAPolyLine(1.5f, points);
            // its arrow, at the end
            var back = Mathf.Sign(from - to) * 8 * 45 / radius;
            Handles.DrawAAPolyLine(1.5f, At(picture, to + back, radius - 4), At(picture, to, radius), At(picture, to + back, radius + 4));
        }

        static void DrawFromAbove(Rect picture, Color fill, Color line, Color measure)
        {
            for (int i = 0; i < kHorizontalSegments; i++)
            {
                var from = kStartAngle + kTotalAngle *  i      / kHorizontalSegments;
                var to   = kStartAngle + kTotalAngle * (i + 1) / kHorizontalSegments;
                Vector3 a = At(picture, from, kOuter), b = At(picture, to, kOuter), c = At(picture, to, kOuter - kTube), d = At(picture, from, kOuter - kTube);
                Handles.color = fill;
                Handles.DrawAAConvexPolygon(a, b, c, d);
                Handles.color = line;
                Handles.DrawAAPolyLine(2, a, b, c, d, a);
            }

            // from where the way round is counted to where it starts, and to where it ends
            Handles.color = line;
            Handles.DrawDottedLine(At(picture, 0, kOuter - kTube), At(picture, 0, kOuter + 8), 2);
            Handles.DrawDottedLine(At(picture, kStartAngle, kOuter), At(picture, kStartAngle, kOuter + 8), 2);
            Arc(picture, 0, kStartAngle, kOuter + 5, measure);
            Arc(picture, 0, kEndAngle, 31, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(2, 34), "Start", measure, right: true);
            ChiselDiagramGUI.Text(picture, new Vector2(kMiddleX, kMiddleY), "End", measure, centered: true);
            ChiselDiagramGUI.Text(picture, new Vector2(kMiddleX, 10), "Horizontal Segments", measure, centered: true);

            var below = kMiddleY + kOuter + 8;
            ChiselDiagramGUI.Horizontal(picture, kMiddleX - kOuter, kMiddleX + kOuter, below, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kMiddleX, below + 11), "Outer Diameter", measure, centered: true);
        }

        static void DrawTube(Rect picture, Color fill, Color line, Color measure)
        {
            // fitted to the tube's width and height, as it is built by default
            var fit    = 1 / Mathf.Cos(Mathf.PI / kVerticalSegments);
            var corner = new Vector3[kVerticalSegments + 1];
            for (int i = 0; i <= kVerticalSegments; i++)
            {
                var radians = (i + 0.5f) * 2 * Mathf.PI / kVerticalSegments;
                corner[i] = new Vector3(picture.x + kTubeX + Mathf.Sin(radians) * kTubeWidth * 0.5f * fit, picture.y + kTubeY - Mathf.Cos(radians) * kTubeHeight * 0.5f * fit);
            }
            Handles.color = fill;
            Handles.DrawAAConvexPolygon(corner);
            Handles.color = line;
            Handles.DrawAAPolyLine(2, corner);
            for (int i = 0; i < kVerticalSegments; i++)
                EditorGUI.DrawRect(new Rect(corner[i].x - 1.5f, corner[i].y - 1.5f, 3, 3), measure);

            ChiselDiagramGUI.Text(picture, new Vector2(kTubeX, 10), "Vertical Segments", measure, centered: true);
            ChiselDiagramGUI.Horizontal(picture, kTubeX - kTubeWidth * 0.5f, kTubeX + kTubeWidth * 0.5f, 32, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(kTubeX + kTubeWidth * 0.5f + 5, 32), "Width", measure, right: true);
            var right = kTubeX + kTubeWidth * 0.5f + 8;
            ChiselDiagramGUI.Vertical(picture, right, kTubeY - kTubeHeight * 0.5f, kTubeY + kTubeHeight * 0.5f, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(right + 5, kTubeY), "Height", measure, right: true);
            ChiselDiagramGUI.Text(picture, new Vector2(kTubeX, kTubeY), "Tube", line, centered: true);

            // from the object's position up to its middle
            var left = kTubeX - kTubeWidth * 0.5f - 8;
            ChiselDiagramGUI.Vertical(picture, left, kTubeY, kOriginY, measure);
            ChiselDiagramGUI.Text(picture, new Vector2(left + 5, (kTubeY + kTubeHeight * 0.5f + kOriginY) * 0.5f), "Offset Y", measure, right: true);
            EditorGUI.DrawRect(new Rect(picture.x + left - 2, picture.y + kOriginY - 2, 5, 5), measure);
        }
    }
}
