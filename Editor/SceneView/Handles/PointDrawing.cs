using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class PointDrawing
    {
        public const float kDistanceEpsilon = 0.001f;

        internal readonly static int kPointDrawingHash = "PointDrawingHash".GetHashCode();
        public static void PointDrawHandle(Rect dragArea, ref List<Vector3> points, out Matrix4x4 transformation, out ChiselModelComponent modelBeneathCursor, bool releaseOnMouseUp = true, Chisel.Editors.SceneHandles.CapFunction capFunction = null)
        {
            var id = GUIUtility.GetControlID(kPointDrawingHash, FocusType.Keyboard);
            PointDrawing.Do(id, dragArea, ref points, out transformation, out modelBeneathCursor, releaseOnMouseUp, capFunction);
        }


        /// <summary>The surface of the Chisel brush drawing started on; null on anything else</summary>
        internal static ChiselSurface SurfaceBeneath => s_StartIntersection?.surface;

        /// <summary>The corners placed so far; the last point follows the mouse and isn't one</summary>
        internal static int PlacedCorners(List<Vector3> points)
        {
            return Mathf.Max(0, points.Count - 1);
        }

        /// <summary>The corner following the mouse (the last point) onto a corner placed before it within reach, or else
        /// its x and z each onto one of theirs within reach, lining up with it along the grid; reach in the points' units.
        /// Never onto the corner placed just before it, which would be placed twice. Which corner it is on, and which it
        /// took its x and z from: -1 for none.</summary>
        internal static Vector3 SnapToOwnCorners(IReadOnlyList<Vector3> points, float reach, out int onCorner, out int xFrom, out int zFrom)
        {
            onCorner = xFrom = zFrom = -1;
            var last = points.Count - 1;
            if (last < 1)
                return last < 0 ? Vector3.zero : points[0];
            var point   = points[last];
            var nearest = reach;
            for (int i = 0; i < last - 1; i++)
            {
                var distance = new Vector2(points[i].x - point.x, points[i].z - point.z).magnitude;
                if (distance >= nearest)
                    continue;
                nearest  = distance;
                onCorner = i;
            }
            if (onCorner >= 0)
                return points[onCorner];

            var snapped  = point;
            var nearestX = reach;
            var nearestZ = reach;
            for (int i = 0; i < last; i++)
            {
                var dx = Mathf.Abs(points[i].x - point.x);
                if (dx < nearestX) { nearestX = dx; xFrom = i; snapped.x = points[i].x; }
                var dz = Mathf.Abs(points[i].z - point.z);
                if (dz < nearestZ) { nearestZ = dz; zFrom = i; snapped.z = points[i].z; }
            }
            if ((snapped - points[last - 1]).sqrMagnitude < kDistanceEpsilon)
            {
                xFrom = zFrom = -1;
                return point;
            }
            return snapped;
        }

        public static void Reset()
        {
            s_CurrentPointIndex = 0;
            s_CommitKeyPressed = false;
			Chisel.Editors.Grid.HoverGrid = null;
            s_MousePosition = Event.current != null ? Event.current.mousePosition : Vector2.zero;
            s_MouseJumping = false;
        }

        private const float kMaxHandleDistance = 3.0f;

        private static PlaneIntersection    s_StartIntersection;			
        private static int					s_CurrentPointIndex = 0;
        private static Matrix4x4            s_Transform;
        private static Matrix4x4            s_InvTransform;
        private static Snapping2D			s_Snapping2D = new Snapping2D();
        private static Vector2			    s_MousePosition = Vector2.zero;
        private static bool			        s_MouseJumping = false;

        public const KeyCode    kCancelKey			= KeyCode.Escape;
        public const KeyCode    kCommitKey			= KeyCode.Return;
        public const string		kSoftDeleteCommand	= "SoftDelete";

        /// <summary>Enter, the main one or the numeric keypad's</summary>
        internal static bool IsCommitKey(Event evt) => evt.keyCode == kCommitKey || evt.keyCode == KeyCode.KeypadEnter;

        // the release of an Enter whose press something else used (to finish a shape) places no point
        static bool s_CommitKeyPressed;

        static Vector3? GetPointAtPosition(Vector2 mousePosition, Rect dragArea)
        {
			Chisel.Editors.Grid.HoverGrid = null;
            if (s_CurrentPointIndex == 0)
            {
				s_StartIntersection = dragArea.Contains(mousePosition) ? ChiselClickSelectionManager.GetPlaneIntersection(mousePosition) : null;
                if (s_StartIntersection != null &&
                    s_StartIntersection.plane.normal.sqrMagnitude > 0)
                {
                    var activeGridUp					= Chisel.Editors.Grid.ActiveGrid.Up;
                    var activeGridForward				= Chisel.Editors.Grid.ActiveGrid.Forward;
                    var activeGridCenter				= Chisel.Editors.Grid.ActiveGrid.Center;
                    var surfaceGridPlane				= s_StartIntersection.plane;
                    var surfaceGridUp					= surfaceGridPlane.normal;

                    var activeGridFromWorldRotation		= Quaternion.LookRotation(activeGridUp, activeGridForward);
                    var worldFromActiveGridRotation		= Quaternion.Inverse(activeGridFromWorldRotation);
                    var activeGridToSurfaceGridRotation	= ChiselPlacementTurn.SurfaceTurn(activeGridUp, Chisel.Editors.Grid.ActiveGrid.Right, surfaceGridUp);


                    // Make sure the center of the new grid is as close to the active grid center as possible
                    Vector3 surfaceGridCenter = activeGridCenter;
                    var forwardRay	= new Ray(activeGridCenter, worldFromActiveGridRotation * Vector3.up);
                    var backRay		= new Ray(activeGridCenter, worldFromActiveGridRotation * Vector3.down);
                    var leftRay		= new Ray(activeGridCenter, worldFromActiveGridRotation * Vector3.left);
                    var rightRay	= new Ray(activeGridCenter, worldFromActiveGridRotation * Vector3.right);
                    var upRay		= new Ray(activeGridCenter, worldFromActiveGridRotation * Vector3.forward);
                    var downRay		= new Ray(activeGridCenter, worldFromActiveGridRotation * Vector3.back);

                    var bestDist = float.PositiveInfinity;
                    float dist;

                    if (surfaceGridPlane.SignedRaycast(forwardRay, out dist)) { var abs_dist = Mathf.Abs(dist); if (abs_dist < bestDist) { bestDist = abs_dist; surfaceGridCenter = forwardRay.GetPoint(dist); } }
                    if (surfaceGridPlane.SignedRaycast(backRay,    out dist)) { var abs_dist = Mathf.Abs(dist); if (abs_dist < bestDist) { bestDist = abs_dist; surfaceGridCenter = backRay   .GetPoint(dist); } }
                    if (surfaceGridPlane.SignedRaycast(leftRay,    out dist)) { var abs_dist = Mathf.Abs(dist); if (abs_dist < bestDist) { bestDist = abs_dist; surfaceGridCenter = leftRay   .GetPoint(dist); } }
                    if (surfaceGridPlane.SignedRaycast(rightRay,   out dist)) { var abs_dist = Mathf.Abs(dist); if (abs_dist < bestDist) { bestDist = abs_dist; surfaceGridCenter = rightRay  .GetPoint(dist); } }
                    if (bestDist > 100000) // prefer rays on the active-grid, only go up/down from the active-grid when we have no other choice
                    {
                        if (surfaceGridPlane.SignedRaycast(upRay,   out dist)) { var abs_dist = Mathf.Abs(dist); if (abs_dist < bestDist) { bestDist = abs_dist; surfaceGridCenter = upRay     .GetPoint(dist); } }
                        if (surfaceGridPlane.SignedRaycast(downRay, out dist)) { var abs_dist = Mathf.Abs(dist); if (abs_dist < bestDist) { bestDist = abs_dist; surfaceGridCenter = downRay   .GetPoint(dist); } }
                    }

                    var center = surfaceGridCenter - activeGridCenter;
                    s_Transform = Matrix4x4.TRS(center, activeGridToSurfaceGridRotation, Vector3.one) *
												Chisel.Editors.Grid.ActiveGrid.GridToWorldSpace;
                    s_InvTransform = s_Transform.inverse;
                    s_Snapping2D.Initialize(new Chisel.Editors.Grid(s_Transform), mousePosition, s_StartIntersection.point, UnityEditor.Handles.matrix);
                }
            }

            if (s_StartIntersection != null)
            {
                if (!dragArea.Contains(mousePosition))
                    return null;

                // the grid size can change while the handle is held, so snap at the spacing of the moment
                s_Snapping2D.WorldSlideGrid.Spacing = Chisel.Editors.Grid.ActiveGrid.Spacing;

                if (s_Snapping2D.DragTo(mousePosition, SnappingMode.Always))
                {
					Chisel.Editors.Grid.HoverGrid = s_Snapping2D.WorldSlideGrid;
                    return s_Snapping2D.WorldSnappedPosition;
                }
            }
            return null;
        }

        static void UpdatePoints(List<Vector3> points, Vector3? point)
        {
            if (point.HasValue)
            {
                FollowMouse(points, s_CurrentPointIndex, s_InvTransform.MultiplyPoint(point.Value));
            } else
            {
                while (points.Count > 0 && points.Count >= s_CurrentPointIndex)
                    points.RemoveAt(points.Count - 1);
            }
        }

        /// <summary>The point following the mouse, after the corners placed, moved to where the mouse is now (in the
        /// drawing grid's space); not where the last corner placed is</summary>
        internal static void FollowMouse(List<Vector3> points, int placed, Vector3 localPosition)
        {
            if (points.Count < placed)
                return;

            // on the corner placed last the point following the mouse stays where it is; there is always one, or what
            // is drawn is only finished when the mouse next moves
            if (placed > 0 && points.Count > placed &&
                (localPosition - points[placed - 1]).sqrMagnitude < kDistanceEpsilon)
                return;

            while (points.Count > 0 && points.Count > placed)
                points.RemoveAt(points.Count - 1);

            while (points.Count <= placed)
                points.Add(localPosition);

            points[placed] = localPosition;
        }

        /// <summary>Takes back the last corner placed, keeping the point that follows the mouse; placed, the number of
        /// corners placed, goes down with it. False when none is placed.</summary>
        internal static bool RemoveLastCorner(List<Vector3> points, ref int placed)
        {
            if (placed <= 0 || points.Count < placed)
                return false;
            points.RemoveAt(placed - 1);
            placed--;
            return true;
        }

        /// <summary>Takes back the last corner placed of what is being drawn (Backspace)</summary>
        internal static bool RemoveLastCorner(List<Vector3> points) => RemoveLastCorner(points, ref s_CurrentPointIndex);

        static void Acquire(int controlID)
        {
            GUIUtility.hotControl = GUIUtility.keyboardControl = controlID;
            EditorGUIUtility.SetWantsMouseJumping(1);
            s_MouseJumping = true;
        }

        public static void Release()
        {
            GUIUtility.hotControl = 0;
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.SetWantsMouseJumping(0);
            // outside of a GUI event (focus lost) there is no mouse position to take
            if (Event.current != null)
                s_MousePosition = Event.current.mousePosition;
            s_MouseJumping = false;
        }

        /// <summary>A corner is placed: something is being drawn</summary>
        internal static bool IsDrawing => s_CurrentPointIndex > 0;

        static void Commit(Event evt, Rect dragArea, ref List<Vector3> points)
        {
            var newPoint = GetPointAtPosition(s_MousePosition, dragArea);
            if (!newPoint.HasValue)
            {
                Cancel(evt, ref points);
                return;
            }

            s_CurrentPointIndex++;
            UpdatePoints(points, newPoint);

            // reset the starting position
            s_StartIntersection = dragArea.Contains(s_MousePosition) ? ChiselClickSelectionManager.GetPlaneIntersection(s_MousePosition) : null;
            evt.Use();
        }

        static void Cancel(Event evt, ref List<Vector3> points)
        {
            Release();

            Reset();
            points.Clear();
        }

        public static void Do(int id, Rect dragArea, ref List<Vector3> points, out Matrix4x4 transformation, out ChiselModelComponent modelBeneathCursor, bool releaseOnMouseUp = true, Chisel.Editors.SceneHandles.CapFunction capFunction = null)
        {
            modelBeneathCursor = null;
            var evt = Event.current;
            var type = evt.GetTypeForControl(id);
            switch (type)
            {
                case EventType.ValidateCommand: { if (evt.commandName == kSoftDeleteCommand) { evt.Use(); break; } break; }
                case EventType.ExecuteCommand:	{ if (evt.commandName == kSoftDeleteCommand) { Cancel(evt, ref points); break; } break; }

                case EventType.KeyDown:
                {
                    if (IsCommitKey(evt))
                        s_CommitKeyPressed = true;
                    else if (evt.keyCode != kCancelKey)
                        break;
                    evt.Use();
                    break;
                }
                case EventType.KeyUp:
                {
                    if (evt.keyCode == kCancelKey)
                        Cancel(evt, ref points);
                    else if (IsCommitKey(evt) && s_CommitKeyPressed)
                    {
                        s_CommitKeyPressed = false;
                        Commit(evt, dragArea, ref points);
                    }
                    break;
                }
                case EventType.Layout:
                {
                    if (SceneHandles.InCameraOrbitMode)
                        break;

                    if (s_StartIntersection == null)
                        break;

                    // We set the id at the maximum handle distance so that other things, such as the axis gizmo, 
                    // will block the click to create a point. If we don't we wouldn't be able to use the axis gizmo.
                    UnityEditor.HandleUtility.AddControl(id, kMaxHandleDistance);
                    break;
                }

                case EventType.Repaint:
                {
                    if (s_StartIntersection == null)
                        break;

                    if (points.Count == 0)
                        break;

                    if (SceneHandleUtility.FocusControl != id)
                        break;

                    using (new UnityEditor.Handles.DrawingScope(Matrix4x4.identity))
                    {
                        var orientation = s_StartIntersection.Orientation;
                        if (capFunction != null)
                        {
                            using (new UnityEditor.Handles.DrawingScope(s_Transform))
                            {
                                for (int i = 0; i < points.Count; i++)
                                    capFunction(id, points[i], orientation, UnityEditor.HandleUtility.GetHandleSize(points[i]) * HandleRendering.kPointScale, type);
                            }
                        }

                        var selectedColor = UnityEditor.Handles.selectedColor;
                        selectedColor.a = 0.5f;
                        using (new UnityEditor.Handles.DrawingScope(selectedColor))
                        {
                            HandleRendering.RenderSnapping3D(s_Snapping2D.WorldSlideGrid, s_Snapping2D.WorldSnappedExtents, s_Snapping2D.GridSnappedPosition, s_Snapping2D.SnapResult, true);

                            using (new UnityEditor.Handles.DrawingScope(s_Transform))
                            {
                                var count = points.Count - 1;
                                for (int i = 0; i < count - 1; i++)
                                {
                                    if ((points[count] - points[i]).sqrMagnitude < kDistanceEpsilon)
                                    {
                                        if (i > 0)
                                            UnityEditor.Handles.color = ChiselColors.Invalid.Value;
                                        capFunction(-1, points[count], orientation, UnityEditor.HandleUtility.GetHandleSize(points[count]) * (HandleRendering.kPointScale * 2.0f), type);
                                    }
                                }
                            }
                        }
                    }
                    break;
                }

                case EventType.MouseMove:
                {
                    if (GUIUtility.hotControl != 0 &&
                        GUIUtility.hotControl != id)
                        break;


                    if (s_MouseJumping)
                        s_MousePosition += evt.delta;
                    else
                        s_MousePosition = Event.current.mousePosition;

                    var newPoint = GetPointAtPosition(s_MousePosition, dragArea);
                    if (newPoint.HasValue)
                        UpdatePoints(points, newPoint);
                    SceneView.RepaintAll();
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (GUIUtility.hotControl != id)
                        break;

                    if (s_MouseJumping)
                        s_MousePosition += evt.delta;
                    else
                        s_MousePosition = Event.current.mousePosition;

                    var newPoint = GetPointAtPosition(s_MousePosition, dragArea);
                    if (newPoint.HasValue)
                        UpdatePoints(points, newPoint);

                    GUI.changed = true;
                    evt.Use();
                    break;
                }
                case EventType.MouseDown:
                {
                    if (SceneHandles.InCameraOrbitMode)
                        break;

                    var hotControl = GUIUtility.hotControl;
                    if (hotControl != 0 &&
                        hotControl != id)
                        break;

                    if ((UnityEditor.HandleUtility.nearestControl != id || evt.button != 0) &&
                        (GUIUtility.keyboardControl != id || evt.button != 2))
                        break;
                        
                    if (s_StartIntersection == null)
                        break;

                    s_CurrentPointIndex++;
                    if (hotControl != id)
                    {
                        Acquire(id);
                        s_MousePosition = evt.mousePosition;
                    }
                    evt.Use();
                    break;
                }
                case EventType.MouseUp:
                {
                    if (GUIUtility.hotControl != id || (evt.button != 0 && evt.button != 2))
                        break;

                    if (releaseOnMouseUp)
                        Release();
                    evt.Use();


                    // reset the starting position
                    var newPoint = GetPointAtPosition(s_MousePosition, dragArea);
                    if (!newPoint.HasValue)
                    {
                        Cancel(evt, ref points);
                        break;
                    }

                    UpdatePoints(points, newPoint);
                    break;
                }
            } 
            if (s_StartIntersection != null)
            {
                modelBeneathCursor = s_StartIntersection.model;
                transformation = s_Transform;
            } else
                transformation = Matrix4x4.identity;
        }
    }
}
