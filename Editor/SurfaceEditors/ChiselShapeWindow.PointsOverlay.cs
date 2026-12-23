using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The selected points' values, in a window of their own over the canvas while there are any. Unity's overlays lie over
    // the whole of an editor window, its toolbar and hierarchy too, so this isn't one of them: it stays on the canvas,
    // where it is dragged by its title
    public sealed partial class ChiselShapeWindow
    {
        const float kOverlayWidth   = 268;
        const float kOverlayTitle   = 20;
        const float kOverlayPadding = 4;
        const float kOverlayMargin  = 8;
        // what a straight or rounded point has: only points with tangents have more
        const int   kOverlayFitRows = 5;
        static readonly int        kOverlayHash         = "ChiselShapeWindowSelectedPoints".GetHashCode();
        static readonly GUIContent kOverlayTitleContent = new("Selected Points", "The values of the selected points: one they differ in is shown mixed, and set for them all once it is changed. Drag this to move the window");

        // the canvas's corners, clockwise
        enum Corner { TopRight, BottomRight, BottomLeft, TopLeft }
        const int kCornerCount = 4;

        // Which corner of the canvas it is in, and how far from it: it stays there when the window is resized
        [SerializeField] Corner  overlayAt     = Corner.BottomRight;
        [SerializeField] Vector2 overlayOffset = new(kOverlayMargin, kOverlayMargin);
        // dragged somewhere, it is left there
        [SerializeField] bool    overlayDragged;
        // the points that were selected when its corner was chosen
        [System.NonSerialized] bool[] overlayChosenFor;
        // where it is in the window, empty when it isn't shown
        Rect overlayRect;
        [System.NonSerialized] GUI.WindowFunction overlayGUI;

        /// <summary>Where the selected points' values are in the window, empty while they aren't shown</summary>
        internal Rect PointsOverlayRect => overlayRect;

        // drawing, nothing is done to the selected points, and the corners may go where it is
        bool ShowsPointsOverlay => HasSelectedPoints && tool != Tool.Draw;

        // before the canvas, which leaves the mouse to it; between BeginWindows and EndWindows
        void PointsOverlay()
        {
            if (Event.current.type == EventType.Layout || overlayRect.width == 0 || !ShowsPointsOverlay)
            {
                if (ShowsPointsOverlay)
                    ChooseOverlayCorner();
                overlayRect = ShowsPointsOverlay ? OverlayPlace(overlayAt) : default;
            }
            if (overlayRect.width == 0)
                return;
            overlayGUI ??= OverlayGUI;
            var place = GUI.Window(kOverlayHash, overlayRect, overlayGUI, GUIContent.none, GUIStyle.none);
            if (place.position == overlayRect.position)
                return;
            // kept from the nearest corner, on the canvas
            place.x = Mathf.Clamp(place.x, canvas.x, Mathf.Max(canvas.x, canvas.xMax - place.width));
            place.y = Mathf.Clamp(place.y, canvas.y, Mathf.Max(canvas.y, canvas.yMax - place.height));
            var right  = place.center.x >= canvas.center.x;
            var bottom = place.center.y >  canvas.center.y;
            overlayDragged = true;
            overlayAt      = right ? (bottom ? Corner.BottomRight : Corner.TopRight) : (bottom ? Corner.BottomLeft : Corner.TopLeft);
            overlayOffset  = new Vector2(right ? canvas.xMax - place.xMax : place.x - canvas.x, bottom ? canvas.yMax - place.yMax : place.y - canvas.y);
            overlayRect    = place;
            Repaint();
        }

        // In the bottom right, or where a selected point would be under it there, in the next corner without one: a point is
        // mostly selected to be dragged. Only looked at when others are selected, so it stays put while they are dragged
        void ChooseOverlayCorner()
        {
            var selected = selection.selectedPoints;
            if (overlayDragged || fitWhenShown || GUIUtility.hotControl != 0 ||
                (overlayChosenFor != null && System.MemoryExtensions.SequenceEqual<bool>(overlayChosenFor, selected)))
                return;
            overlayChosenFor = (bool[])selected.Clone();
            for (int i = 0; i < kCornerCount; i++)
            {
                var corner = (Corner)(((int)Corner.BottomRight + i) % kCornerCount);
                if (CoversSelected(OverlayPlace(corner)))
                    continue;
                overlayAt = corner;
                return;
            }
            overlayAt = Corner.BottomRight;
        }

        bool CoversSelected(Rect place)
        {
            var points = Shape.controlPoints;
            for (int p = 0; p < points.Length && p < selection.selectedPoints.Length; p++)
            {
                if (selection.selectedPoints[p] && place.Contains(ToWindow(points[p].position)))
                    return true;
            }
            return false;
        }

        // How far something of this size, in the middle of the canvas, can be zoomed in with its corners beside, above or
        // below the overlay in a corner of the canvas; at least half of the canvas is used, however small that is
        float ZoomBesideOverlay(Vector2 size)
        {
            var room = canvas.size - 2 * (new Vector2(kOverlayWidth, OverlayHeight(kOverlayFitRows)) + Vector2.one * (kOverlayMargin * 2));
            return Mathf.Max(Mathf.Max(room.x / size.x, room.y / size.y), Mathf.Min(canvas.width / size.x, canvas.height / size.y) * 0.5f);
        }

        static float OverlayHeight(int rows) => kOverlayTitle + kOverlayPadding * 2 + rows * (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing);

        // as big as what it shows, and wholly on the canvas
        Rect OverlayPlace(Corner corner)
        {
            var width  = Mathf.Min(kOverlayWidth, canvas.width);
            var height = OverlayHeight(SelectedPointsRows());
            var x = corner is Corner.TopRight    or Corner.BottomRight ? canvas.xMax - overlayOffset.x - width  : canvas.x + overlayOffset.x;
            var y = corner is Corner.BottomRight or Corner.BottomLeft  ? canvas.yMax - overlayOffset.y - height : canvas.y + overlayOffset.y;
            return new Rect(Mathf.Clamp(x, canvas.x, Mathf.Max(canvas.x, canvas.xMax - width)),
                            Mathf.Clamp(y, canvas.y, Mathf.Max(canvas.y, canvas.yMax - height)), width, height);
        }

        void OverlayGUI(int id)
        {
            var evt   = Event.current;
            var all   = new Rect(0, 0, overlayRect.width, overlayRect.height);
            var title = new Rect(0, 0, all.width, kOverlayTitle);
            if (evt.type == EventType.Repaint)
            {
                // a border, then what is in it
                EditorGUI.DrawRect(all, ChiselEditorColors.Tag(1));
                EditorGUI.DrawRect(new Rect(1, 1, all.width - 2, all.height - 2), ChiselEditorColors.PictureBackground());
                EditorGUI.DrawRect(new Rect(1, 1, title.width - 2, title.height - 1), ChiselEditorColors.Header);
            }
            GUI.Label(new Rect(title.x + kOverlayPadding, title.y, title.width - kOverlayPadding, title.height), kOverlayTitleContent, EditorStyles.boldLabel);
            GUILayout.BeginArea(new Rect(kOverlayPadding, kOverlayTitle + kOverlayPadding, all.width - kOverlayPadding * 2, all.height - kOverlayTitle - kOverlayPadding));
            SelectedPointsGUI(all.width - kOverlayPadding * 2);
            GUILayout.EndArea();
            GUI.DragWindow(title);
            // what is under it isn't clicked, zoomed or panned through it; a click beside its fields ends typing in one
            if (evt.type == EventType.MouseDown)
                GUI.FocusControl(null);
            if (evt.type is EventType.MouseDown or EventType.ScrollWheel or EventType.ContextClick)
                evt.Use();
        }
    }
}
