using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using UnityEngine;
using Grid = Chisel.Editors.Grid;

namespace Chisel.Editors
{
    // A box is drawn in phases: nothing yet, then its base, then its height
    public enum BoxDrawingPhase { BeforeDrawing, Base, Height }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class RectangleExtrusionHandle
    {
        static Matrix4x4		s_Transformation = Matrix4x4.identity;
        static ChiselModelComponent		s_ModelBeneathCursor;
        static List<Vector3>	s_Points = new();
        static bool             s_ModifyMode = false;
        // which way the last generator was drawn: out of the surface (1) or into it (-1); a height set by the base goes
        // that way too
        static float            s_LastSign = 1.0f;
        // the last box finished, kept to place it again: its base from the point it was started at, and its height
        static Vector3          s_LastBase;
        static float            s_LastHeight;
        static bool             s_HasLastBox;
        // the last box placed again: finished on the next event, after its generator is made
        static bool             s_RepeatPlaced;
        static readonly List<Vector3> s_RepeatPoints = new();

        internal static float LastSign => s_LastSign;

        /// <summary>A finished box: the way its height went, for the next one whose height is set by its base, and the box
        /// itself, to place it again</summary>
        internal static void Finished(Vector3 baseFromStart, float height)
        {
            if (height != 0)
                s_LastSign = Mathf.Sign(height);
            s_LastBase   = baseFromStart;
            s_LastHeight = height;
            s_HasLastBox = true;
        }

        internal struct BoxDrawingKeys
        {
            public bool squareBase;
            public bool heightIsLongestSide;
            public bool lastHeight;
            public bool placeLast;
        }

        /// <summary>What Shift and Control do in each phase of drawing a box. Before it is started, Shift and Control show
        /// the last box at the mouse, a click placing it there. While its base is drawn, Shift squares it. While its height
        /// is drawn, Shift makes it the base's longest side (heightOfLongestSide of it), Shift and Control the last box's
        /// height. A click finishes it.</summary>
        internal static BoxDrawingKeys KeysFor(BoxDrawingPhase phase, bool shift, bool control) => phase switch
        {
            BoxDrawingPhase.BeforeDrawing => new BoxDrawingKeys { placeLast = shift && control },
            BoxDrawingPhase.Base          => new BoxDrawingKeys { squareBase = shift },
            _                             => new BoxDrawingKeys { heightIsLongestSide = shift && !control, lastHeight = shift && control },
        };

        /// <summary>The height a base with sides of these lengths sets (HeightEqualsXZ, HeightEqualsHalfXZ): the shorter
        /// side, or half of it, doubled for a base drawn from its middle (the lengths are then half its sides); going the
        /// way sign says. 0 when the base doesn't set the height.</summary>
        internal static float HeightOfBase(float length1, float length2, PlacementFlags flags, float sign)
        {
            var half = (flags & PlacementFlags.HeightEqualsHalfXZ) == PlacementFlags.HeightEqualsHalfXZ;
            if (!half && (flags & PlacementFlags.HeightEqualsXZ) != PlacementFlags.HeightEqualsXZ)
                return 0;
            var multiplier = half ? 0.5f : 1.0f;
            if ((flags & PlacementFlags.GenerateFromCenterXZ) == PlacementFlags.GenerateFromCenterXZ)
                multiplier *= 2;
            return Mathf.Min(Mathf.Abs(length1), Mathf.Abs(length2)) * multiplier * sign;
        }

        static bool SetsHeight(PlacementFlags flags) =>
            (flags & (PlacementFlags.HeightEqualsHalfXZ | PlacementFlags.HeightEqualsXZ)) != 0;

        /// <summary>The height of the box drawn by these points (its start, the base's other corner, then the height): set
        /// by the base for a generator whose base sets it, going the way the last one went (lastSign); else lastHeight when
        /// given (the last box's); else as dragged, or, with heightFromBase, heightOfLongestSide of the base's longest side,
        /// the way it is dragged. 0 while the base is drawn.</summary>
        internal static float HeightOf(IReadOnlyList<Vector3> points, PlacementFlags flags, Axis upAxis, bool heightFromBase, float lastSign, float? lastHeight = null, float heightOfLongestSide = 1)
        {
            if (points.Count <= 1)
                return 0;
            var corner = (flags & PlacementFlags.SameLengthXZ) == PlacementFlags.SameLengthXZ ? SquaredCorner(points[0], points[1]) : points[1];
            return HeightOf(points, corner, flags, upAxis, heightFromBase, lastSign, lastHeight, heightOfLongestSide);
        }

        /// <summary>The base's corner moved out along its shorter side as far as along its longer one: a square base</summary>
        internal static Vector3 SquaredCorner(Vector3 start, Vector3 corner)
        {
            var xDelta = corner.x - start.x;
            var zDelta = corner.z - start.z;
            var xAbs   = Mathf.Abs(xDelta);
            var zAbs   = Mathf.Abs(zDelta);
            if (xAbs > zAbs)
                corner.z = start.z + xAbs * Mathf.Sign(zDelta);
            else if (zAbs > xAbs)
                corner.x = start.x + zAbs * Mathf.Sign(xDelta);
            return corner;
        }

        // corner: the base's other corner as it is shown (squared or not)
        static float HeightOf(IReadOnlyList<Vector3> points, Vector3 corner, PlacementFlags flags, Axis upAxis, bool heightFromBase, float lastSign, float? lastHeight, float heightOfLongestSide)
        {
            if (points.Count <= 1)
                return 0;
            var axis1 = (((int)upAxis) + 1) % 3;
            var axis2 = (((int)upAxis) + 2) % 3;
            var side  = points[0] - corner;
            if (SetsHeight(flags))
                return HeightOfBase(side[axis1], side[axis2], flags, lastSign);
            if (lastHeight.HasValue)
                return lastHeight.Value;
            if (points.Count <= 2)
                return 0;
            var dragged = (points[2] - points[1])[(int)upAxis];
            if (!heightFromBase)
                return dragged;
            // drawn from its middle, the points give half the base's sides
            var longest = Mathf.Max(Mathf.Abs(side[axis1]), Mathf.Abs(side[axis2]));
            if ((flags & PlacementFlags.GenerateFromCenterXZ) == PlacementFlags.GenerateFromCenterXZ)
                longest *= 2;
            return longest * heightOfLongestSide * (dragged != 0 ? Mathf.Sign(dragged) : lastSign);
        }

        /// <summary>The base drawn by these points (its start and its other corner, squared or drawn from its middle as
        /// flags say) has no area: thinner than minimumSize along either of its sides</summary>
        internal static bool BaseIsFlat(List<Vector3> points, PlacementFlags flags, Axis upAxis, float minimumSize)
        {
            if (points.Count <= 1)
                return true;
            var corner = (flags & PlacementFlags.SameLengthXZ) == PlacementFlags.SameLengthXZ ? SquaredCorner(points[0], points[1]) : points[1];
            var side   = corner - points[0];
            var axis1  = (((int)upAxis) + 1) % 3;
            var axis2  = (((int)upAxis) + 2) % 3;
            // drawn from its middle, the points give half the base's sides
            var scale  = (flags & PlacementFlags.GenerateFromCenterXZ) == PlacementFlags.GenerateFromCenterXZ ? 2 : 1;
            return Mathf.Abs(side[axis1]) * scale < minimumSize ||
                   Mathf.Abs(side[axis2]) * scale < minimumSize;
        }

        /// <summary>The points of the last box finished, started at a point: its base from there, and its height</summary>
        internal static void Repeat(Vector3 at, Vector3 baseFromStart, float height, Axis upAxis, List<Vector3> points)
        {
            points.Clear();
            points.Add(at);
            points.Add(at + baseFromStart);
            var top = at + baseFromStart;
            top[(int)upAxis] += height;
            points.Add(top);
        }

        public static void Reset()
        {
            s_Points.Clear();
            s_Transformation = Matrix4x4.identity;
            s_ModelBeneathCursor = null;
            s_ModifyMode = false;
            s_RepeatPlaced = false;
            GUIUtility.hotControl = 0;
            PointDrawing.Reset();
        }

        internal static Bounds GetBounds(List<Vector3> points, PlacementFlags flags, Axis upAxis, bool heightFromBase, float lastSign, float? lastHeight = null, float heightOfLongestSide = 1)
        {
            if (points.Count == 0) return new Bounds();

            var bounds = new Bounds(points[0], Vector3.zero);
            if (points.Count == 1) return bounds;

            // squared as it is shown, the corner drawn kept as it is: let go of, the base is as drawn again
            var corner = (flags & PlacementFlags.SameLengthXZ) == PlacementFlags.SameLengthXZ ? SquaredCorner(points[0], points[1]) : points[1];
            if ((flags & PlacementFlags.GenerateFromCenterXZ) == PlacementFlags.GenerateFromCenterXZ)
            {
                var radius = corner - points[0];
                bounds.Encapsulate(points[0] - radius);
                bounds.Encapsulate(points[0] + radius);
            } else
                bounds.Encapsulate(corner);

            var height = HeightOf(points, corner, flags, upAxis, heightFromBase, lastSign, lastHeight, heightOfLongestSide);
            if (height == 0)
                return bounds;

            var size = bounds.size;
            size[(int)upAxis] = height;
            bounds.size = size;

            if ((flags & PlacementFlags.GenerateFromCenterY) != PlacementFlags.GenerateFromCenterY)
            {
                var center = bounds.center;
                center[(int)upAxis] += height * 0.5f;
                bounds.center = center;
            }
            return bounds;
        }

        /// <summary>Drawing a box: its base, then its height, with Shift and Control doing what KeysFor says for the phase it
        /// is in; Control held with Shift doesn't switch snapping. drawn goes from where the base was started to its other
        /// corner, in the space transformation is in.</summary>
        public static GeneratorModeState Do(Rect dragArea, out Bounds bounds, out float height, out ChiselModelComponent modelBeneathCursor, out Matrix4x4 transformation, out Vector3 drawn, PlacementFlags flags, Axis upAxis, float? snappingSteps = null,
                                            bool shift = false, bool control = false, float heightOfLongestSide = 1, float minimumSize = ChiselGeneratorLimits.kMinSize)
        {
            // the last box placed again is finished as it was, whatever is held
            var phase = s_RepeatPlaced || s_Points.Count <= 1 ? BoxDrawingPhase.BeforeDrawing :
                        s_ModifyMode                          ? BoxDrawingPhase.Height : BoxDrawingPhase.Base;
            var keys  = KeysFor(phase, shift, control);
            if (keys.squareBase)
                flags |= PlacementFlags.SameLengthXZ;
            var heightFromBase = keys.heightIsLongestSide;
            var lastHeight     = keys.lastHeight && s_HasLastBox ? s_LastHeight : (float?)null;
            var repeat         = keys.placeLast && s_HasLastBox;
            var points         = s_Points;
            var doCommit       = false;
            Snapping.ActionKeyTaken = shift && control;
            try
            {
                if (SceneHandles.InCameraOrbitMode)
                    return GeneratorModeState.None;

                if (s_RepeatPlaced)
                {
                    s_RepeatPlaced = false;
                    doCommit = true;
                    return GeneratorModeState.Commit;
                }

                var evt = Event.current;
                // what Shift and Control change is shown as they are pressed and let go of, not when the mouse next moves
                if ((evt.type == EventType.KeyDown || evt.type == EventType.KeyUp) &&
                    (evt.keyCode == KeyCode.LeftShift || evt.keyCode == KeyCode.RightShift ||
                     evt.keyCode == KeyCode.LeftControl || evt.keyCode == KeyCode.RightControl ||
                     evt.keyCode == KeyCode.LeftCommand || evt.keyCode == KeyCode.RightCommand))
                    UnityEditor.SceneView.RepaintAll();

                if (repeat && s_Points.Count == 1 && evt.type == EventType.MouseDown && evt.button == 0 && GUIUtility.hotControl == 0)
                {
                    Repeat(s_Points[0], s_LastBase, s_LastHeight, upAxis, s_Points);
                    s_RepeatPlaced = true;
                    evt.Use();
                    return GeneratorModeState.Update;
                }

                if (s_Points.Count <= 2)
                {
                    PointDrawing.PointDrawHandle(dragArea, ref s_Points, out s_Transformation, out s_ModelBeneathCursor, releaseOnMouseUp: false, Chisel.Editors.SceneHandles.OutlinedDotHandleCap);
                    points = s_Points;
                    if (s_Points.Count <= 1)
                    {
                        if (repeat && s_Points.Count == 1)
                        {
                            Repeat(s_Points[0], s_LastBase, s_LastHeight, upAxis, s_RepeatPoints);
                            points = s_RepeatPoints;
                        }
                        return GeneratorModeState.None;
                    }
                }
                if (s_Points.Count > 2)
                {
                    if (!s_ModifyMode)
                    {
                        PointDrawing.Release();
                        // the base as it is shown when it is finished: squared, it stays square
                        if ((flags & PlacementFlags.SameLengthXZ) == PlacementFlags.SameLengthXZ)
                            s_Points[1] = SquaredCorner(s_Points[0], s_Points[1]);
                        // a base without area has no height to be drawn: the generator is stopped
                        if (BaseIsFlat(s_Points, flags, upAxis, minimumSize))
                            return GeneratorModeState.Cancel;
                        // a height set by the base: the box is finished with its base
                        if (SetsHeight(flags) && HeightOf(s_Points, flags, upAxis, heightFromBase, s_LastSign) != 0)
                        {
                            doCommit = true;
                            return GeneratorModeState.Commit;
                        }

                        s_Points[2] = s_Points[1];
                        s_ModifyMode = true;
                        return GeneratorModeState.Update;
                    }

                    var oldMatrix = UnityEditor.Handles.matrix;
                    UnityEditor.Handles.matrix *= s_Transformation;
                    var tempPoint = s_Points[2];
                    var extrusionState = ExtrusionHandle.DoHandle(ref tempPoint, upAxis, snappingSteps: snappingSteps);
                    s_Points[2] = tempPoint;
                    UnityEditor.Handles.matrix = oldMatrix;

                    switch (extrusionState)
                    {
                        case ExtrusionState.Cancel:     { s_ModifyMode = false; return GeneratorModeState.Cancel; }
                        case ExtrusionState.Commit:
                        {
                            s_ModifyMode = false;
                            doCommit = true;
                            return GeneratorModeState.Commit;
                        }
                    }
                }
                return GeneratorModeState.Update;
            }
            finally
            {
                Snapping.ActionKeyTaken = false;
                modelBeneathCursor  = s_ModelBeneathCursor;
                bounds			    = GetBounds(points, flags, upAxis, heightFromBase, s_LastSign, points == s_RepeatPoints ? null : lastHeight, heightOfLongestSide);
                height			    = bounds.size[(int)upAxis];
                if (doCommit && points.Count > 1)
                    Finished(points[1] - points[0], height);

                drawn = Vector3.zero;
                if (points.Count > 1)
                {
                    var corner = (flags & PlacementFlags.SameLengthXZ) == PlacementFlags.SameLengthXZ ? SquaredCorner(points[0], points[1]) : points[1];
                    drawn = s_Transformation.MultiplyVector(corner - points[0]);
                }

                var center          = bounds.center;
                if ((flags & PlacementFlags.GenerateFromCenterY) != PlacementFlags.GenerateFromCenterY)
                    center[(int)upAxis] -= height * 0.5f;

                transformation      = s_Transformation * Matrix4x4.TRS(center, Quaternion.identity, Vector3.one);
                // which way it was drawn out of the surface, in the frame (turned with it)
                var extrusion = Vector3.zero;
                extrusion[(int)upAxis] = 1;
                if ((flags & PlacementFlags.AlwaysFaceUp) == PlacementFlags.AlwaysFaceUp)
                    ChiselPlacementTurn.FaceUp(ref transformation, ref bounds, ref extrusion, Grid.ActiveGrid.Up);

                if (!s_ModelBeneathCursor &&
                    (flags & PlacementFlags.AlwaysFaceCameraXZ) == PlacementFlags.AlwaysFaceCameraXZ)
                {
                    var currentForward  = transformation.MultiplyVector(Vector3.forward);
                    var currentRight    = transformation.MultiplyVector(Vector3.right);
                    var cameraOffset    = Camera.current.transform.forward;
                    var cameraForward   = (new Vector3(cameraOffset.x, 0, cameraOffset.z)).normalized;
                    var dotZ = Vector3.Dot(currentForward, cameraForward);
                    var dotX = Vector3.Dot(currentRight,   cameraForward);

                    var angle = 0;
                    if (Mathf.Abs(dotX) < Mathf.Abs(dotZ))
                    {
                        if (dotZ > 0)
                            angle += 180;
                    } else
                    {
                        if (dotX < 0)
                            angle += 90;
                        else
                            angle -= 90;

                        var size = bounds.size;
                        var t = size.x; size.x = size.z; size.z = t;
                        bounds.size = size;
                    }

                    var turn = Quaternion.Euler(0, angle, 0);
                    transformation *= Matrix4x4.Rotate(turn);
                    extrusion = Quaternion.Inverse(turn) * extrusion;
                }

                // the box from where it was drawn out, along the way it was drawn; the frame moved to the middle of its
                // bottom, so a generator built around its frame's middle is in the box also when the box was turned to
                // stand up (drawn out of a wall, its middle is away from the wall, its bottom below where it was drawn)
                if ((flags & PlacementFlags.GenerateFromCenterY) != PlacementFlags.GenerateFromCenterY)
                    ChiselPlacementTurn.FromBottomMiddle(ref transformation, ref bounds, extrusion, height);
                else
                    bounds.center = Vector3.zero;
            }
        }
    }
}
