using System;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // A brush's move gizmo in a Scene view: shown as the Chisel View Options toggle says, moving the selection when there is
    // one and the brush otherwise, and out of the way while a face's handle is dragged
    public sealed class ChiselFaceHandleDragTests
    {
        GameObject              root;
        SceneView               sceneView;
        EditorWindow            focused;
        ChiselBrushComponent    brush;
        ChiselEditableOutline   editable;
        Action<SceneView>       measure;
        Action<SceneView>[]     others;
        bool                    showMoveGizmo;
        TestActiveTool          activeTool;
        SnapToggles             snapToggles;
        // what the last layout found nearest the mouse
        int                     layoutNearest;
        // the window's point that is the Scene view camera's GUI point
        Vector2                 windowOffset;

        [SetUp]
        public void SetUp()
        {
            showMoveGizmo = ChiselEditorSettings.ShowMoveGizmo;
            focused       = EditorWindow.focusedWindow;
            activeTool    = new TestActiveTool();
            snapToggles   = new SnapToggles(all: false);
            // a tool with a handle of its own, such as Move Pivot, can take the press
            Tools.current = Tool.Move;
        }

        [TearDown]
        public void TearDown()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            ChiselEditorSettings.ShowMoveGizmo = showMoveGizmo;
            GUIUtility.hotControl      = 0;
            GUIUtility.keyboardControl = 0;
            if (sceneView)
                TestSceneView.Close(sceneView);
            if (focused)
                focused.Focus();
            if (root)
                Object.DestroyImmediate(root);
            snapToggles.Dispose();
            activeTool.Dispose();
        }

        // A box from min to max, with its top raised on the side of -x by tilt, in a Scene view looking down at pivot
        void CreateBrush(Vector3 min, Vector3 max, float tilt, Vector3 pivot)
        {
            BrushMeshFactory.CreateBox(min, max, out var box);
            for (int v = 0; v < box.vertices.Length; v++)
            {
                if (box.vertices[v].y > (min.y + max.y) * 0.5f && box.vertices[v].x < (min.x + max.x) * 0.5f)
                    box.vertices[v].y += tilt;
            }
            box.CalculatePlanes();
            root  = new GameObject("Brush");
            brush = root.AddComponent<ChiselBrushComponent>();
            brush.definition.BrushOutline = box;
            brush.OnValidate();
            editable = new ChiselEditableOutline(brush);

            sceneView = TestSceneView.Open();
            sceneView.position     = new Rect(100, 100, 800, 600);
            sceneView.orthographic = false;
            sceneView.LookAtDirect(pivot, Quaternion.LookRotation(new Vector3(-1, -0.6f, -1.4f)), 4);

            // the outline's handles come first, as in the Edit Generator tool, where they're drawn before what is
            // subscribed to the Scene view; the subscribers take control ids only while the mouse is over the view,
            // which it never is here, so after the outline they'd take some of its ids on some events
            var field = typeof(SceneView).GetField("duringSceneGui", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            others = (field?.GetValue(null) as Delegate)?.GetInvocationList() is { } list ? Array.ConvertAll(list, d => (Action<SceneView>)d) : Array.Empty<Action<SceneView>>();
            foreach (var other in others)
                SceneView.duringSceneGui -= other;
            SceneView.duringSceneGui += OnSceneGUI;
            foreach (var other in others)
                SceneView.duringSceneGui += other;

            // the first Scene view opened since the scripts loaded reads the saved settings
            var shown  = ChiselEditorSettings.ShowMoveGizmo;
            var origin = Vector2.zero;
            Measure(view => origin = Event.current.mousePosition);
            windowOffset = -origin;
            ChiselEditorSettings.ShowMoveGizmo = shown;
        }

        void OnSceneGUI(SceneView view)
        {
            if (view != sceneView)
                return;
            if (measure != null)
            {
                measure(view);
                return;
            }
            var handles = new ChiselEditorHandles();
            handles.Start(brush, view);
            using (new SceneHandles.DrawingScope(brush.transform.localToWorldMatrix))
                editable.DoHandles(handles, false);
            if (Event.current.type == EventType.Layout)
                layoutNearest = HandleUtility.nearestControl;
        }

        // Runs the action on a layout of the Scene view, without the handles
        void Measure(Action<SceneView> action)
        {
            measure = action;
            try     { sceneView.SendEvent(new Event { type = EventType.Layout }); }
            finally { measure = null; }
        }

        // The control nearest a point of the camera's GUI
        int NearestAt(Vector2 mousePosition)
        {
            sceneView.SendEvent(new Event { type = EventType.Layout, mousePosition = mousePosition + windowOffset });
            return layoutNearest;
        }

        // Sends a mouse event at a point of the camera's GUI, after the layout that finds what is nearest it, as Unity does
        void Send(EventType type, Vector2 mousePosition, Vector2 delta = default)
        {
            var position = mousePosition + windowOffset;
            sceneView.SendEvent(new Event { type = EventType.Layout, mousePosition = position });
            sceneView.SendEvent(new Event { type = type, button = 0, clickCount = 1, mousePosition = position, delta = delta });
        }

        // Presses at from and drags to to in steps, then releases
        void Drag(Vector2 from, Vector2 to)
        {
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            var mouse = from;
            for (int step = 1; step <= 10; step++)
            {
                var next = Vector2.Lerp(from, to, step / 10f);
                Send(EventType.MouseDrag, next, next - mouse);
                mouse = next;
            }
            Send(EventType.MouseUp, mouse);
        }

        // Where a point of the brush is in the camera's GUI
        Vector2 OnScreen(Vector3 localPoint)
        {
            var result = Vector2.zero;
            Measure(view => result = HandleUtility.WorldToGUIPoint(root.transform.TransformPoint(localPoint)));
            return result;
        }

        float HandleSize(Vector3 localPoint)
        {
            var result = 0f;
            Measure(view => result = HandleUtility.GetHandleSize(root.transform.TransformPoint(localPoint)));
            return result;
        }

        int SelectTop()
        {
            var planes = editable.brushMesh.planes;
            var top    = 0;
            for (int p = 1; p < planes.Length; p++)
            {
                if (planes[p].y > planes[top].y)
                    top = p;
            }
            editable.SelectPolygon(top, SelectionType.Replace);
            return top;
        }

        Vector3 PolygonCenter(int polygon)
        {
            var mesh   = editable.brushMesh;
            var center = Vector3.zero;
            var first  = mesh.polygons[polygon].firstEdge;
            var count  = mesh.polygons[polygon].edgeCount;
            for (int e = first; e < first + count; e++)
                center += (Vector3)mesh.vertices[mesh.halfEdges[e].vertexIndex];
            return center / count;
        }

        // The length of a face's normal line, its arrow
        static float NormalLength(float handleSize) => handleSize * HandleRendering.kPointScale * 10;

        [Test]
        public void WithTheMoveGizmoHidden_AFacesArrowAlongTheBrushsAxes_CanBeTakenHoldOf()
        {
            ChiselEditorSettings.ShowMoveGizmo = false;
            CreateBrush(-Vector3.one, Vector3.one, tilt: 0, pivot: Vector3.up);
            var top    = SelectTop();
            var center = PolygonCenter(top);
            var normal = (Vector3)editable.brushMesh.planes[top].xyz;

            // the gizmo's arrow along the same axis would lie over all of it
            var halfway = OnScreen(center + normal * NormalLength(HandleSize(center)) * 0.5f);
            Assert.That(NearestAt(halfway), Is.EqualTo(ChiselEditableOutline.PolygonControlID(top)));
        }

        [Test]
        public void WhileAFacesArrowIsDraggedOverTheMoveGizmo_TheGizmoIsHidden_AndTheFaceKeepsMoving()
        {
            ChiselEditorSettings.ShowMoveGizmo = true;
            // tilted, so its arrow isn't along one of the gizmo's, which lie along the brush's axes
            CreateBrush(-Vector3.one, Vector3.one, tilt: 1, pivot: Vector3.up);
            var top    = SelectTop();
            var center = PolygonCenter(top);
            var normal = (Vector3)editable.brushMesh.planes[top].xyz;
            var size   = HandleSize(center);
            var length = NormalLength(size);

            var overXArrow = OnScreen(center + new Vector3(size * 0.8f, 0, 0));
            Assert.That(ChiselEditableOutline.IsMoveGizmoControl(NearestAt(overXArrow)), Is.True, "the gizmo is there before the face is held");

            // its arrow's end, which the gizmo's squares don't lie over
            var press = OnScreen(center + normal * length * 0.95f);
            Assert.That(NearestAt(press), Is.EqualTo(ChiselEditableOutline.PolygonControlID(top)));

            var path = new[] { press, overXArrow, OnScreen(center + new Vector3(size * 0.2f, 0, size * 0.2f)),
                               OnScreen(center + new Vector3(0, 0, size * 0.8f)), OnScreen(center + normal * length * 3) };
            Send(EventType.MouseMove, press);
            Send(EventType.MouseDown, press);
            var held = GUIUtility.hotControl;
            Assert.That(held, Is.EqualTo(ChiselEditableOutline.PolygonControlID(top)), "the face's arrow is held");

            var mouse         = press;
            var gizmoFound    = false;
            var lastLegCenter = center;
            for (int leg = 1; leg < path.Length; leg++)
            {
                if (leg == path.Length - 1)
                    lastLegCenter = PolygonCenter(top);
                for (int step = 1; step <= 10; step++)
                {
                    var next = Vector2.Lerp(path[leg - 1], path[leg], step / 10f);
                    Send(EventType.MouseDrag, next, next - mouse);
                    mouse = next;
                    gizmoFound |= ChiselEditableOutline.IsMoveGizmoControl(layoutNearest);
                    Assert.That(GUIUtility.hotControl, Is.EqualTo(held), $"held at leg {leg}, step {step}");
                }
            }
            var lastLegMove = Vector3.Dot(PolygonCenter(top) - lastLegCenter, normal);
            Send(EventType.MouseUp, mouse);

            Assert.That(gizmoFound, Is.False, "the gizmo was hidden while the face was held");
            Assert.That(lastLegMove, Is.GreaterThan(length), "after crossing the gizmo, the face followed the mouse out along its normal");
        }

        [Test]
        public void AHeldFaceTurnedAwayFromTheCamera_IsStillDragged_AndLetGo()
        {
            ChiselEditorSettings.ShowMoveGizmo = false;
            CreateBrush(-Vector3.one, Vector3.one, tilt: 0, pivot: Vector3.up);
            var top    = SelectTop();
            var center = PolygonCenter(top);
            var normal = (Vector3)editable.brushMesh.planes[top].xyz;
            var press  = OnScreen(center + normal * NormalLength(HandleSize(center)) * 0.5f);

            Send(EventType.MouseMove, press);
            Send(EventType.MouseDown, press);
            var held = GUIUtility.hotControl;
            Assert.That(held, Is.EqualTo(ChiselEditableOutline.PolygonControlID(top)), "the face's arrow is held");

            // seen from below, the top faces away from the camera, as a face dragged past the camera's eye height does
            sceneView.LookAtDirect(Vector3.up, Quaternion.LookRotation(new Vector3(-1, 0.6f, -1.4f)), 4);
            var turned = PolygonCenter(top);
            var mouse  = press;
            for (int step = 1; step <= 10; step++)
            {
                var next = mouse + new Vector2(0, 4);
                Send(EventType.MouseDrag, next, next - mouse);
                mouse = next;
            }
            Assert.That(GUIUtility.hotControl, Is.EqualTo(held), "still held");
            Assert.That(Vector3.Distance(PolygonCenter(top), turned), Is.GreaterThan(0.01f), "still dragged");

            Send(EventType.MouseUp, mouse);
            Assert.That(GUIUtility.hotControl, Is.EqualTo(0), "let go");
        }

        [Test]
        public void AHeldVertexFacingAwayFromTheCamera_StaysShown()
        {
            CreateBrush(-Vector3.one, Vector3.one, tilt: 0, pivot: Vector3.up);
            NearestAt(Vector2.zero);
            var hidden = -1;
            for (int v = 0; v < editable.brushMesh.vertices.Length && hidden == -1; v++)
            {
                if (!editable.IsVertexShown(v))
                    hidden = v;
            }
            Assume.That(hidden, Is.Not.EqualTo(-1), "a corner the camera looks away from");

            GUIUtility.hotControl = ChiselEditableOutline.VertexControlID(hidden);
            NearestAt(Vector2.zero);
            Assert.That(editable.IsVertexShown(hidden), Is.True);
        }

        [Test]
        public void AHeldEdgeFacingAwayFromTheCamera_StaysShown()
        {
            CreateBrush(-Vector3.one, Vector3.one, tilt: 0, pivot: Vector3.up);
            NearestAt(Vector2.zero);
            var hidden = -1;
            for (int e = 0; e < editable.brushMesh.halfEdges.Length && hidden == -1; e++)
            {
                if (ChiselEditableOutline.EdgeControlID(e) != 0 && !editable.IsEdgeShown(e))
                    hidden = e;
            }
            Assume.That(hidden, Is.Not.EqualTo(-1), "an edge between two faces the camera looks away from");

            GUIUtility.hotControl = ChiselEditableOutline.EdgeControlID(hidden);
            NearestAt(Vector2.zero);
            Assert.That(editable.IsEdgeShown(hidden), Is.True);
        }

        // a box away from the brush's pivot, so nothing of its outline lies along the brush's gizmo
        void CreateBrushAwayFromItsPivot() => CreateBrush(Vector3.one, Vector3.one * 3, tilt: 0, pivot: Vector3.one);

        // Returns how far along the arrow the mouse went
        float DragTheBrushsXArrow()
        {
            var size = HandleSize(Vector3.zero);
            Drag(OnScreen(new Vector3(size * 0.7f, 0, 0)), OnScreen(new Vector3(size * 1.7f, 0, 0)));
            return size;
        }

        [Test]
        public void WithTheToggleOn_ABrushWithNothingSelected_IsMovedByItsGizmo()
        {
            ChiselEditorSettings.ShowMoveGizmo = true;
            CreateBrushAwayFromItsPivot();
            DragTheBrushsXArrow();
            Assert.That(root.transform.position.x, Is.GreaterThan(0.1f));
            Assert.That(root.transform.position.y, Is.EqualTo(0));
            Assert.That(root.transform.position.z, Is.EqualTo(0));
        }

        // over several steps, each of which moves the brush the gizmo is on
        [Test]
        public void ABrushMovedByItsGizmo_FollowsTheMouse([Values(0, 30)] float turned)
        {
            var pivotRotation = Tools.pivotRotation;
            try
            {
                Tools.pivotRotation = PivotRotation.Local;
                ChiselEditorSettings.ShowMoveGizmo = true;
                CreateBrushAwayFromItsPivot();
                root.transform.rotation = Quaternion.Euler(0, turned, 0);
                var distance = DragTheBrushsXArrow();
                // the handle measures along its line on the screen, without the perspective
                Assert.That(Vector3.Distance(root.transform.position, root.transform.right * distance), Is.LessThan(distance * 0.15f),
                            $"moved to {root.transform.position}, {distance} along {root.transform.right}");
            }
            finally { Tools.pivotRotation = pivotRotation; }
        }

        [Test]
        public void WithTheToggleOff_ABrushHasNoGizmo()
        {
            ChiselEditorSettings.ShowMoveGizmo = false;
            CreateBrushAwayFromItsPivot();
            DragTheBrushsXArrow();
            Assert.That(root.transform.position, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void WithAFaceSelected_TheGizmoIsTheSelections_NotTheBrushs()
        {
            ChiselEditorSettings.ShowMoveGizmo = true;
            CreateBrushAwayFromItsPivot();
            SelectTop();
            DragTheBrushsXArrow();
            Assert.That(root.transform.position, Is.EqualTo(Vector3.zero));
        }
    }
}
