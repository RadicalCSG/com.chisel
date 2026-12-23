using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The Move, Rotate, Scale and Rect tools: Unity's handles, as a 2D view has them, on the selected points. They move,
    // turn and size those points together, round the middle of them or the shape's origin as Unity's Pivot/Center toggle
    // says, or where the ring round that was dragged to. A drag is undone in one step
    public sealed partial class ChiselShapeWindow
    {
        static bool IsTransformTool(Tool which) => which is Tool.Move or Tool.Rotate or Tool.Scale or Tool.Rect;

        // the shape as it was when a handle was pressed, and the points it changes
        [System.NonSerialized] Curve2D transformFrom;
        int[] transformPoints;
        int   transformGroup = -1;

        // how big the tool's handle was when it was last drawn, in the shape
        internal float HandleSize { get; private set; }

        // Where the selected points are turned round, for the places they were seen at: the box round them is another once they
        // are turned, so its middle is what they are turned round only the first time. Undo puts them back at a place in it
        readonly Dictionary<Hash128, Vector2> pivots = new();
        // the points and the toggle it is for
        int[]     pivotPoints = System.Array.Empty<int>();
        PivotMode pivotsMode;
        // dragged to by the user: it stays there when the points are changed another way
        Vector2?  placedPivot;
        // while a handle is held, as it was pressed
        Vector2   transformPivot;

        /// <summary>What the selected points are turned and sized round now</summary>
        internal Vector2 Pivot => transformFrom != null ? transformPivot : PivotFor(Shape, SelectedIndices());

        Vector2 PivotFor(Curve2D shape, List<int> selected)
        {
            if (pivotsMode != Tools.pivotMode || !System.MemoryExtensions.SequenceEqual<int>(pivotPoints, selected.ToArray()))
            {
                pivotPoints = selected.ToArray();
                pivotsMode  = Tools.pivotMode;
                ResetPivot();
            }
            if (pivots.Count > 0 && pivots.TryGetValue(PlacesOf(shape, selected), out var pivot))
                return pivot;
            return placedPivot ?? PivotOf(shape, selected);
        }

        static Hash128 PlacesOf(Curve2D shape, IReadOnlyList<int> points)
        {
            var hash = new Hash128();
            foreach (var p in points)
            {
                hash.Append(shape.controlPoints[p].position.x);
                hash.Append(shape.controlPoints[p].position.y);
            }
            return hash;
        }

        /// <summary>Whether the pivot of the selected points was put elsewhere</summary>
        bool IsPivotPlaced
        {
            get
            {
                // forgets the one of points that were selected before
                PivotFor(Shape, SelectedIndices());
                return placedPivot.HasValue;
            }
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

        // what the pivot can be put on: the points of the shape, and the middle of the selected ones
        static List<Vector2> PivotPlaces(Curve2D shape, List<int> selected)
        {
            var places = new List<Vector2>(shape.controlPoints.Length + 1);
            foreach (var point in shape.controlPoints)
                places.Add(point.position);
            places.Add(BoundsOf(shape, selected).center);
            return places;
        }

        /// <summary>What Unity's toggle has the selected points turned and sized round: the middle of them, or the shape's origin, which is
        /// where the generator using it is</summary>
        internal static Vector2 PivotOf(Curve2D shape, IReadOnlyList<int> points)
        {
            if (Tools.pivotMode == PivotMode.Pivot)
                return Vector2.zero;
            return BoundsOf(shape, points).center;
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
            var from      = transformFrom ?? shape;
            // where it was when a handle was pressed, or it would go round with what is turned
            var pivot     = transformFrom != null ? transformPivot : PivotFor(shape, selected);
            var size      = HandleUtility.GetHandleSize(pivot);
            HandleSize    = size;
            if (tool != Tool.Move)
            {
                // before the tool's own handle, which has what is on both
                var placed = SceneHandles.Pivot2DHandle(pivot, size, PivotPlaces(shape, selected));
                if (placed != pivot)
                    PlacePivot(shape, selected, placed);
            }
            var hotBefore = GUIUtility.hotControl;
            var done      = Matrix4x4.identity;
            switch (tool)
            {
                case Tool.Move:
                {
                    var points = new Vector3[selected.Count];
                    for (int i = 0; i < points.Length; i++)
                        points[i] = shape.controlPoints[selected[i]].position;
                    var moved = SceneHandles.PositionHandle(points, MovedPivot(from, shape, selected, pivot), Quaternion.identity, Axes.X | Axes.Y);
                    // the slider gives where the points it was pressed on went
                    done = Matrix4x4.Translate((Vector2)(moved[0] - (Vector3)from.controlPoints[selected[0]].position));
                    break;
                }
                case Tool.Rotate:
                    done = SceneHandles.Turned2D(pivot, SceneHandles.Rotation2DHandle(pivot, size));
                    break;
                case Tool.Scale:
                    done = SceneHandles.Sized2D(pivot, SceneHandles.Scale2DHandle(pivot, size));
                    break;
                case Tool.Rect:
                    done = SceneHandles.Rect2DHandle(BoundsOf(shape, selected), pivot);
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
                KeepPivot(transformFrom, shape, selected);
                transformFrom  = null;
                transformGroup = -1;
            }
        }

        // what the handle held did to the points so far
        Matrix4x4 transformDone;

        // the pivot goes with the points when they are moved; the shape's origin doesn't
        bool PivotFollows => Tools.pivotMode == PivotMode.Center || placedPivot.HasValue;

        // where the move handle is: with the points it moved
        Vector2 MovedPivot(Curve2D from, Curve2D shape, List<int> selected, Vector2 pivot) =>
            transformFrom == null || !PivotFollows ? pivot : pivot + shape.controlPoints[selected[0]].position - from.controlPoints[selected[0]].position;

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
            Tool.Move   => "Move 2D Points",
            Tool.Rotate => "Rotate 2D Points",
            Tool.Scale  => "Scale 2D Points",
            _           => "Resize 2D Points",
        };
    }
}
