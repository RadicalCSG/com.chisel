using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The Rotate, Scale and Rect tools, on the selected points. Rotate and Scale turn and size those points together, round
    // the middle of them or the shape's origin as Unity's Pivot/Center toggle says, or where the circle there was dragged
    // to. Rotate has a ring and Scale its two axes. Rect sizes by the sides and corners of its rectangle, without a pivot. With them points, sides and outlines are selected but not
    // dragged: that is moving them, which the Move tool does, and it has no handle or pivot of its own. A drag is undone
    // in one step
    public sealed partial class ChiselShapeWindow
    {
        static readonly List<Vector2> s_NoLines = new();

        static bool IsTransformTool(Tool which) => which is Tool.Rotate or Tool.Scale or Tool.Rect;

        // The tools with a pivot, which is shown and can be put elsewhere. The Rect tool sizes from the sides of its rectangle,
        // and has none
        static bool HasPivot(Tool which) => which is Tool.Rotate or Tool.Scale;

        // the shape as it was when a handle was pressed, and the points it changes
        [System.NonSerialized] Curve2D transformFrom;
        int[] transformPoints;
        int   transformGroup = -1;

        // how big the tool's handle was when it was last drawn, in the shape
        internal float HandleSize { get; private set; }

        // The pivot is that of the outlines the selected points are in, whichever of their points are selected: the middle of
        // those outlines, the shape's origin, or where it was put. Where it is, for the places the outlines' points were seen
        // at: the box round them is another once they are turned, so its middle is what they are turned round only the first
        // time. Undo puts them back at a place in it
        readonly Dictionary<Hash128, Vector2> pivots = new();
        // the outlines and the toggle it is for
        int[]     pivotOutlines = System.Array.Empty<int>();
        PivotMode pivotsMode;
        // dragged to by the user: it stays there when the points are changed another way
        Vector2?  placedPivot;
        // while a handle is held, as it was pressed
        Vector2   transformPivot;

        /// <summary>What the selected points are turned and sized round now</summary>
        internal Vector2 Pivot => transformFrom != null ? transformPivot : PivotFor(Shape, SelectedIndices());

        Vector2 PivotFor(Curve2D shape, List<int> selected)
        {
            var outlines = OutlinesOf(shape, selected);
            if (pivotsMode != Tools.pivotMode || !System.MemoryExtensions.SequenceEqual<int>(pivotOutlines, outlines))
            {
                pivotOutlines = outlines;
                pivotsMode    = Tools.pivotMode;
                ResetPivot();
            }
            if (pivots.Count > 0 && pivots.TryGetValue(PlacesOf(shape, selected), out var pivot))
                return pivot;
            return placedPivot ?? PivotOf(shape, selected);
        }

        // the outlines some points are in, in order
        static int[] OutlinesOf(Curve2D shape, IReadOnlyList<int> points)
        {
            var outlines = new List<int>();
            foreach (var p in points)
            {
                var outline = shape.OutlineOf(p);
                if (!outlines.Contains(outline))
                    outlines.Add(outline);
            }
            outlines.Sort();
            return outlines.ToArray();
        }

        /// <summary>Every point of the outlines that some points are in</summary>
        internal static List<int> OutlinePointsOf(Curve2D shape, IReadOnlyList<int> points)
        {
            var all = new List<int>();
            foreach (var outline in OutlinesOf(shape, points))
            {
                for (int p = shape.OutlineStart(outline); p < shape.OutlineEnd(outline); p++)
                    all.Add(p);
            }
            return all;
        }

        // where the points of the outlines that some points are in are
        static Hash128 PlacesOf(Curve2D shape, IReadOnlyList<int> points)
        {
            var hash = new Hash128();
            foreach (var p in OutlinePointsOf(shape, points))
            {
                hash.Append(shape.controlPoints[p].position.x);
                hash.Append(shape.controlPoints[p].position.y);
            }
            return hash;
        }

        /// <summary>Has the selected points turned and sized round what Unity's Pivot/Center toggle says again</summary>
        internal void ResetPivot()
        {
            pivots.Clear();
            placedPivot = null;
        }

        void PlacePivot(Curve2D shape, List<int> selected, Vector2 pivot)
        {
            pivots.Clear();
            pivots[PlacesOf(shape, selected)] = pivot;
            placedPivot = pivot;
        }

        // the points the pivot can be put on: those of the shape, and the middle of the outlines the selected ones are in
        static List<Vector2> PivotPoints(Curve2D shape, List<int> selected)
        {
            var places = new List<Vector2>(shape.controlPoints.Length + 1);
            foreach (var point in shape.controlPoints)
                places.Add(point.position);
            places.Add(BoundsOf(shape, OutlinePointsOf(shape, selected)).center);
            return places;
        }

        // the lines the pivot can be put on: the shape's sides as they are drawn, the ends of each piece one after the other
        static List<Vector2> PivotLines(Curve2D shape)
        {
            var outline = SceneHandles.Curve2DHandleUtility.GetOutline(shape, SceneHandles.kCurveEdges);
            var lines   = new List<Vector2>(outline.points.Length * 2);
            for (int side = 0; side + 1 < outline.sideStarts.Length; side++)
            {
                for (int p = outline.sideStarts[side]; p + 1 < outline.sideStarts[side + 1]; p++)
                {
                    lines.Add(outline.points[p]);
                    lines.Add(outline.points[p + 1]);
                }
            }
            return lines;
        }

        /// <summary>The middle of the selected points: of an outline selected whole, the middle of that outline</summary>
        internal Vector2 SelectionCenter() => BoundsOf(Shape, SelectedIndices()).center;

        // the pivot's control while its circle is held, and where the pivot was when it was pressed
        int      pivotControl;
        Vector2? pivotBeforePlaced;
        readonly Dictionary<Hash128, Vector2> pivotsBefore = new();

        bool IsPivotHeld => pivotControl != 0 && GUIUtility.hotControl == pivotControl;

        // the pivot back where it was when its circle was pressed
        void PutPivotBack()
        {
            placedPivot = pivotBeforePlaced;
            pivots.Clear();
            foreach (var known in pivotsBefore)
                pivots.Add(known.Key, known.Value);
            pivotControl = 0;
        }

        /// <summary>Whether the pivot can be put somewhere now: with a tool that has one, and points selected</summary>
        internal bool CanPlacePivot => HasPivot(tool) && SelectedIndices().Count > 0;

        /// <summary>Puts the pivot in the middle of the selected points</summary>
        internal bool MovePivotToSelectionCenter() => CanPlacePivot && MovePivotTo(SelectionCenter());

        /// <summary>Puts the pivot on the shape's origin</summary>
        internal bool MovePivotToOrigin() => CanPlacePivot && MovePivotTo(Vector2.zero);

        /// <summary>Puts the pivot on a point of the shape</summary>
        internal bool PlacePivotAtPoint(int point) =>
            CanPlacePivot && point >= 0 && point < Shape.controlPoints.Length && MovePivotTo(Shape.controlPoints[point].position);

        /// <summary>Puts the pivot on the point under the mouse</summary>
        internal bool PlacePivotAtPointUnderMouse() => PlacePivotAtPoint(SceneHandles.Curve2DHandleLogic.PointUnderMouse(handleId));

        /// <summary>Puts the place the selected points are turned and sized round somewhere, as dragging it there does</summary>
        internal bool MovePivotTo(Vector2 place)
        {
            var selected = SelectedIndices();
            if (selected.Count == 0)
                return false;
            // forgets the one of points that were selected before
            PivotFor(Shape, selected);
            PlacePivot(Shape, selected, place);
            Repaint();
            return true;
        }

        /// <summary>What Unity's toggle has the selected points turned and sized round: the middle of the outlines they are in,
        /// whichever of their points are selected, or the shape's origin, which is where the generator using it is</summary>
        internal static Vector2 PivotOf(Curve2D shape, IReadOnlyList<int> points)
        {
            if (Tools.pivotMode == PivotMode.Pivot)
                return Vector2.zero;
            return BoundsOf(shape, OutlinePointsOf(shape, points)).center;
        }

        internal static Rect BoundsOf(Curve2D shape, IReadOnlyList<int> points)
        {
            if (points.Count == 0)
                return default;
            Vector2 min = shape.controlPoints[points[0]].position, max = min;
            foreach (var p in points)
            {
                min = Vector2.Min(min, shape.controlPoints[p].position);
                max = Vector2.Max(max, shape.controlPoints[p].position);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>The shape with some of its points moved, turned or sized by a transformation in its plane: their tangents
        /// with them, and the radius of a rounded one sized as much as the area is</summary>
        internal static Curve2D Transformed(Curve2D shape, IReadOnlyList<int> points, Matrix4x4 transformation)
        {
            var after = new Curve2D(shape);
            var sized = Mathf.Sqrt(Mathf.Abs(transformation.m00 * transformation.m11 - transformation.m01 * transformation.m10));
            foreach (var p in points)
            {
                ref var point = ref after.controlPoints[p];
                point.position = (Vector2)SnappingUtility.Quantize(transformation.MultiplyPoint3x4(point.position));
                point.tangent1 = transformation.MultiplyVector(point.tangent1);
                point.tangent2 = transformation.MultiplyVector(point.tangent2);
                point.radius  *= sized;
            }
            return after;
        }

        // The handle of the tool on the selected points, which is pressed before the points and sides under it
        void TransformHandle(Event evt)
        {
            if (!IsTransformTool(tool) || lockReason != null)
                return;
            var shape    = Shape;
            var selected = transformFrom != null ? new List<int>(transformPoints) : SelectedIndices();
            if (selected.Count == 0)
                return;
            // where it was when a handle was pressed, or it would go round with what is turned
            // the Rect tool has none: its handle is the size it is at the middle of its rectangle
            var pivot     = transformFrom != null ? transformPivot : HasPivot(tool) ? PivotFor(shape, selected) : BoundsOf(shape, selected).center;
            var size      = HandleUtility.GetHandleSize(pivot);
            HandleSize    = size;
            // before the tool's own handle, which has what is on both. It only looks at the lines while it is dragged
            if (GUIUtility.hotControl == 0)
                pivotControl = 0;
            if (HasPivot(tool))
            {
                var wasHeld = GUIUtility.hotControl != 0;
                var placed  = SceneHandles.Pivot2DHandle(pivot, size, PivotPoints(shape, selected), evt.type == EventType.MouseDrag ? PivotLines(shape) : s_NoLines);
                if (!wasHeld && GUIUtility.hotControl != 0)
                {
                    // pressed: where it is, for Escape to put it back
                    pivotControl      = GUIUtility.hotControl;
                    pivotBeforePlaced = placedPivot;
                    pivotsBefore.Clear();
                    foreach (var known in pivots)
                        pivotsBefore.Add(known.Key, known.Value);
                }
                if (placed != pivot)
                    PlacePivot(shape, selected, placed);
            }
            var hotBefore = GUIUtility.hotControl;
            var done      = Matrix4x4.identity;
            switch (tool)
            {
                case Tool.Rotate:
                    done = SceneHandles.Turned2D(pivot, SceneHandles.Rotation2DHandle(pivot, size));
                    break;
                case Tool.Scale:
                    done = SceneHandles.Sized2D(pivot, SceneHandles.Scale2DHandle(pivot, size));
                    break;
                case Tool.Rect:
                    done = SceneHandles.Rect2DHandle(BoundsOf(shape, selected));
                    break;
            }
            var hotAfter = GUIUtility.hotControl;
            if (hotBefore == 0 && hotAfter != 0)
            {
                transformFrom   = shape;
                transformPoints = selected.ToArray();
                transformPivot  = pivot;
                transformDone   = Matrix4x4.identity;
                transformGroup  = Undo.GetCurrentGroup();
                return;
            }
            if (transformFrom == null)
                return;
            if (hotAfter != 0 && evt.type == EventType.Used)
            {
                var after = Transformed(transformFrom, transformPoints, done);
                if (Change(TransformName(tool), _ => after))
                    transformDone = done;
            }
            if (hotAfter == 0)
            {
                Undo.CollapseUndoOperations(transformGroup);
                if (HasPivot(tool))
                    KeepPivot(transformFrom, shape, selected);
                transformFrom  = null;
                transformGroup = -1;
            }
        }

        // what the handle held did to the points so far
        Matrix4x4 transformDone;

        // the pivot goes with the points when they are moved; the shape's origin doesn't
        bool PivotFollows => Tools.pivotMode == PivotMode.Center || placedPivot.HasValue;

        // The outlines the selected points are in were moved whole, by dragging them: a pivot that was put somewhere goes
        // with them, and back when undo puts them back
        void PivotFollowsMoved(Curve2D before, Curve2D after)
        {
            if (transformFrom != null || !placedPivot.HasValue || before.controlPoints.Length != after.controlPoints.Length)
                return;
            var selected = SelectedIndices();
            if (selected.Count == 0)
                return;
            var points = OutlinePointsOf(before, selected);
            var moved  = after.controlPoints[points[0]].position - before.controlPoints[points[0]].position;
            if (moved == Vector2.zero)
                return;
            foreach (var p in points)
            {
                if ((after.controlPoints[p].position - before.controlPoints[p].position - moved).sqrMagnitude > 1e-10f)
                    return;
            }
            var pivot = PivotFor(before, selected);
            pivots[PlacesOf(before, selected)] = pivot;
            pivots[PlacesOf(after,  selected)] = pivot + moved;
            placedPivot = pivot + moved;
        }

        // a handle was let go: the points are turned round the same place the next time, and when undo puts them back
        void KeepPivot(Curve2D before, Curve2D after, List<int> selected)
        {
            if (!PivotFollows)
                return;
            var moved = (Vector2)transformDone.MultiplyPoint3x4(transformPivot);
            pivots[PlacesOf(before, selected)] = transformPivot;
            pivots[PlacesOf(after,  selected)] = moved;
            if (placedPivot.HasValue)
                placedPivot = moved;
        }

        static string TransformName(Tool which) => which switch
        {
            Tool.Rotate => "Rotate 2D Points",
            Tool.Scale  => "Scale 2D Points",
            _           => "Resize 2D Points",
        };
    }
}
