using UnityEditor;
using UnityEngine;
using Chisel.Core;

namespace Chisel.Editors
{
    public sealed partial class SceneHandles
    {

        public static bool InCameraOrbitMode
        {
            get
            {
                return Tools.current == Tool.View ||
                       Tools.current == Tool.None ||
                       Event.current.alt;
            } 
        }

        /// <summary>Where a cursor set by a handle applies when handles are drawn in a window other than the Scene view, in
        /// the coordinates of the GUI drawing them; none: handles set cursors only in the Scene view</summary>
        public static Rect? CursorArea { get; set; }

        public static void SetArrowCursor(MouseCursor cursor)
        {
            Rect rect;
            var sceneView = SceneView.currentDrawingSceneView;
            if (sceneView)
            {
                if (InCameraOrbitMode)
                    return;
                rect = sceneView.position;
                rect.min = Vector2.zero;
            } else if (CursorArea is { } area)
            {
                // Alt drags the view there too
                if (Event.current.alt)
                    return;
                rect = area;
            } else
                return;
            EditorGUIUtility.AddCursorRect(rect, cursor);
        }

        public static void SetCursor(int id, MouseCursor cursor)
        {
            if (UnityEditor.HandleUtility.nearestControl != id && 
                EditorGUIUtility.hotControl != id)
                return;

            SetArrowCursor(cursor);
        }

        public static void SetCursor(int id, Vector3 from, Vector3 to)
        {
            if (UnityEditor.HandleUtility.nearestControl != id && 
                EditorGUIUtility.hotControl != id)
                return;

            SetArrowCursor(SceneHandleUtility.GetCursorForEdge(from, to));
        }

        readonly static Vector3[] s_LinePoints = new Vector3[2];
        public static void DrawEdgeHandle(int id, Vector3 from, Vector3 to, bool setCursor, bool renderEdge = true, bool setControl = true, MouseCursor? cursor = null)
        {
            var evt = Event.current;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                {
                    if (setCursor && setControl)
                    {
                        if (InCameraOrbitMode)
                            break;
                        UnityEditor.HandleUtility.AddControl(id, UnityEditor.HandleUtility.DistanceToLine(from, to) * 0.5f);
                    }
                    break;
                }
                case EventType.Repaint:
                {
                    if (setCursor &&
                        !InCameraOrbitMode)
                    {
                        if (!cursor.HasValue)
                            SetCursor(id, from, to);
                        else
                            SetCursor(id, cursor.Value);
                    }

                    if (renderEdge)
                    {
                        s_LinePoints[0] = from;
                        s_LinePoints[1] = to;
                        if (EditorGUIUtility.keyboardControl == id)
                            SceneHandles.DrawAAPolyLine(3.5f, s_LinePoints);
                        else
                            SceneHandles.DrawAAPolyLine(2.5f, s_LinePoints);
                    }
                    break;
                }
            }
        }

        public static Vector3 Edge2DHandleTangentOffset(int id, Vector3 from, Vector3 to, CapFunction capFunction = null, Vector3? snappingSteps = null, bool setCursor = true, bool renderEdge = true)
        {
            var edgeDelta   = from - to;
            var grid        = Grid.ActiveGrid;
            var edgeAxis    = grid.GetClosestAxis(edgeDelta);
            var axes        = grid.GetTangentAxesForAxis(edgeAxis, out Vector3 slideDir1, out Vector3 slideDir2);
            var midPoint    = (from + to) * 0.5f;
            var handleDir   = Vector3.Cross(slideDir1, slideDir2);
            return SceneHandles.Edge2DHandleOffset(id, from, to, midPoint, handleDir, slideDir1, slideDir2, 0, capFunction, axes, snappingSteps, setCursor: setCursor, renderEdge: renderEdge);
        }

        public static Vector3 Edge2DHandleOffset(int id, Vector3 from, Vector3 to, Vector3 slideDir1, Vector3 slideDir2, CapFunction capFunction = null, Axes axes = Axes.None, Vector3? snappingSteps = null, bool setCursor = true, bool renderEdge = true)
        {
            var midPoint = (from + to) * 0.5f;
            var handleDir = Vector3.Cross(slideDir1, slideDir2);
            return SceneHandles.Edge2DHandleOffset(id, from, to, midPoint, handleDir, slideDir1, slideDir2, 0, capFunction, axes, snappingSteps, setCursor: setCursor, renderEdge: renderEdge);
        }

        public static Vector3 Edge2DHandleOffset(int id, Vector3 from, Vector3 to, Vector3 position, Vector3 handleDir, Vector3 slideDir1, Vector3 slideDir2, float handleSize, CapFunction capFunction, Axes axes = Axes.None, Vector3? snappingSteps = null, bool setCursor = true, bool renderEdge = true)
        {
            DrawEdgeHandle(id, from, to, setCursor: setCursor, renderEdge: renderEdge);

            var points = new Vector3[] { from, to };
            var result = Slider2D.Do(id, points, position, Vector3.zero, handleDir, slideDir1, slideDir2, handleSize, capFunction, axes, snappingSteps: snappingSteps);
            return result[0] - from;
        }

        public static Vector3 Slider2DHandleTangentOffset(int id, Vector3 from, Vector3 to, CapFunction capFunction = null, Vector3? snappingSteps = null)
        {
            var edgeDelta = from - to;
            var grid = Grid.ActiveGrid;
            var edgeAxis = grid.GetClosestAxis(edgeDelta);
            var axes = grid.GetTangentAxesForAxis(edgeAxis, out Vector3 slideDir1, out Vector3 slideDir2);
            return Slider2DEdgeHandleOffset(id, from, to, slideDir1, slideDir2, axes, capFunction, snappingSteps);
        }

        // An edge dragged on the plane through slideDir1 and slideDir2
        public static Vector3 Slider2DEdgeHandleOffset(int id, Vector3 from, Vector3 to, Vector3 slideDir1, Vector3 slideDir2, Axes axes, CapFunction capFunction = null, Vector3? snappingSteps = null)
        {
            var midPoint = (from + to) * 0.5f;
            var handleDir = Vector3.Cross(slideDir1, slideDir2);

            var points = new Vector3[] { from, to };
            var result = Slider2D.Do(id, points, midPoint, Vector3.zero, handleDir, slideDir1, slideDir2, 0, capFunction, axes, snappingSteps: snappingSteps);
            return result[0] - from;
        }
    }
}
