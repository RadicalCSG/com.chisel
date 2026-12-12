using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The UV tool's modes, and selecting surfaces with a rectangle in its Select mode
    public sealed class ChiselUVModesTests
    {
        // away from whatever is in the open scene
        static readonly Vector3 kAway = new(0, 5000, 0);
        const int kID = 5679;

        readonly List<GameObject> made = new();
        ChiselUVMode previousMode;
        RenderTexture target;
        Camera currentCamera;
        HashSet<SurfaceReference> selectedBefore;
        Object[] objectsBefore;

        [SetUp]
        public void SetUp()
        {
            previousMode = ChiselUVTool.Mode;
            selectedBefore = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            objectsBefore  = Selection.objects;
            // surfaces drawn with another camera than the current one don't show up when that's a Scene view's
            currentCamera = Camera.current;
            Camera.SetupCurrent(null);
            GUIUtility.hotControl = 0;
        }

        [TearDown]
        public void TearDown()
        {
            ChiselUVSelectTool.Cancel();
            GUIUtility.hotControl = 0;
            ChiselSurfaceSelectionManager.DeselectAll();
            ChiselSurfaceSelectionManager.Select(selectedBefore);
            Selection.objects = objectsBefore;
            ChiselUVTool.Mode = previousMode;
            if (currentCamera)
                Camera.SetupCurrent(currentCamera);
            foreach (var go in made)
                if (go) Object.DestroyImmediate(go);
            made.Clear();
            if (target)
                Object.DestroyImmediate(target);
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselBoxComponent Box(Transform model, Vector3 position)
        {
            var go = new GameObject("Box");
            made.Add(go);
            var box = go.AddComponent<ChiselBoxComponent>();
            go.transform.SetParent(model, false);
            go.transform.localPosition = position;
            return box;
        }

        Transform Model()
        {
            var model = new GameObject("Model");
            made.Add(model);
            model.AddComponent<ChiselModelComponent>();
            model.transform.position = kAway;
            return model.transform;
        }

        // at -10 along z, looking along z; taller than wide, so a view flipped or stretched is noticed
        Camera CameraInFront()
        {
            var go = new GameObject("Camera");
            made.Add(go);
            go.transform.position = kAway + new Vector3(0, 0.5f, -10);
            var camera = go.AddComponent<Camera>();
            camera.enabled       = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane  = 50;
            camera.fieldOfView   = 60;
            target = new RenderTexture(200, 300, 24);
            camera.targetTexture = target;
            return camera;
        }

        static readonly Rect kAll = new(0, 0, 1, 1);

        static HashSet<SurfaceReference> Visible(Camera camera, Rect viewport)
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(UnityEngine.Rendering.GraphicsDeviceType.Null), "surfaces can be drawn");
            var found = new HashSet<SurfaceReference>();
            ChiselVisibleSurfaces.Find(camera, viewport, found);
            return found;
        }

        // what's shown while moving: a drag along u moves only the texture's u
        [Test]
        public void AMovementsUAndV_AreTheTexturesOwn()
        {
            var model = Model();
            // far away the numbers are too rough to compare
            model.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(20, 30, 40));
            var box = Box(model, Vector3.zero);
            UpdateModels();
            var faces = new List<SurfaceReference>();
            ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, faces);

            foreach (var face in faces)
            {
                // turned, skewed and stretched
                var before = new Chisel.Core.UVMatrix(new Unity.Mathematics.float4(1.5f, 0.8f, 0, 0.25f), new Unity.Mathematics.float4(-0.3f, 0.6f, 0, 0.5f));
                face.UV0 = before;
                var normal   = face.WorldPlane.Value.normal;
                var movement = Vector3.ProjectOnPlane(new Vector3(0.3f, 0.7f, -0.5f), normal);

                Assert.That(ChiselUVToolCommon.TryGetMovement(face, default, normal, movement, out var alongU, out var alongV), Is.True);

                Assert.That(Vector3.Distance(alongU + alongV, movement), Is.LessThan(1e-4f));
                face.WorldSpaceTransformUV(Matrix4x4.Translate(-alongU), before);
                Assert.That(face.UV0.V.w, Is.EqualTo(before.V.w).Within(1e-4f), "moved along u, v stays");
                Assert.That(Mathf.Abs(face.UV0.U.w - before.U.w), Is.GreaterThan(0.01f));
                face.WorldSpaceTransformUV(Matrix4x4.Translate(-alongV), before);
                Assert.That(face.UV0.U.w, Is.EqualTo(before.U.w).Within(1e-4f), "moved along v, u stays");
            }
        }

        [TestCase(EventType.MouseUp)]
        [TestCase(EventType.Repaint)]
        public void AfterAScaleDrag_ItsLinesAreGone(EventType eventType)
        {
            var before = ChiselUVScaleTool.s_HaveScaleStartLength;
            try
            {
                ChiselUVScaleTool.s_HaveScaleStartLength = true;

                // no control is hot: nothing is being dragged
                ChiselPositionHandleTests.RunInSceneView(new Event { type = eventType, button = 0 }, () => ChiselUVScaleTool.OnSceneGUI(new Rect(0, 0, 100, 100)));

                Assert.That(ChiselUVScaleTool.s_HaveScaleStartLength, Is.False);
            }
            finally { ChiselUVScaleTool.s_HaveScaleStartLength = before; }
        }

        // Which of the box's sides: their normals
        static List<Vector3> SidesOf(IEnumerable<SurfaceReference> surfaces, ChiselBoxComponent box)
        {
            return surfaces.Where(s => s.node == box).Select(s => Vector3Int.RoundToInt(s.WorldPlane.Value.normal)).Select(n => (Vector3)n).ToList();
        }

        [Test]
        public void ARectangle_FindsOnlyTheSideThatCanBeSeen()
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();

            Assert.That(SidesOf(Visible(CameraInFront(), kAll), box), Is.EquivalentTo(new[] { Vector3.back }));
        }

        [Test]
        public void ASurfaceBehindAnother_IsntFound()
        {
            var model  = Model();
            var front  = Box(model, Vector3.zero);
            var behind = Box(model, new Vector3(0, 0, 5));
            UpdateModels();

            var found = Visible(CameraInFront(), kAll);

            Assert.That(SidesOf(found, front), Is.Not.Empty);
            Assert.That(SidesOf(found, behind), Is.Empty);
        }

        [Test]
        public void ASurfacePartlyBehindAnother_IsFound()
        {
            var model  = Model();
            Box(model, Vector3.zero);
            var behind = Box(model, new Vector3(1, 0, 5));
            UpdateModels();

            Assert.That(SidesOf(Visible(CameraInFront(), kAll), behind), Does.Contain(Vector3.back));
        }

        //                          viewport                left,  right, up
        [TestCase(0.0f, 0.0f, 0.5f, 1.0f,   true,  false, false, TestName = "ARectangleOnTheLeft_FindsWhatIsLeft")]
        [TestCase(0.5f, 0.0f, 0.5f, 0.6f,   false, true,  false, TestName = "ARectangleOnTheRight_FindsWhatIsRight")]
        [TestCase(0.4f, 0.6f, 0.2f, 0.4f,   false, false, true,  TestName = "ARectangleAtTheTop_FindsWhatIsUp")]
        [TestCase(0.0f, 0.0f, 1.0f, 0.1f,   false, false, false, TestName = "ARectangleOnNothing_FindsNothing")]
        public void ARectangle_FindsWhatIsInIt(float x, float y, float width, float height, bool expectLeft, bool expectRight, bool expectUp)
        {
            var model = Model();
            var left  = Box(model, new Vector3(-2, 0, 0));
            var right = Box(model, new Vector3( 2, 0, 0));
            var up    = Box(model, new Vector3( 0, 3, 0));
            UpdateModels();

            var found = Visible(CameraInFront(), new Rect(x, y, width, height));

            Assert.That(SidesOf(found, left).Count  > 0, Is.EqualTo(expectLeft),  "left");
            Assert.That(SidesOf(found, right).Count > 0, Is.EqualTo(expectRight), "right");
            Assert.That(SidesOf(found, up).Count    > 0, Is.EqualTo(expectUp),    "up");
        }

        [Test]
        public void ASurfaceOnlyTouchedByTheRectangle_IsFound()
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();

            Assert.That(SidesOf(Visible(CameraInFront(), new Rect(0.49f, 0.49f, 0.02f, 0.02f)), box), Is.EquivalentTo(new[] { Vector3.back }));
        }

        // inside a Scene view's GUI, as when a rectangle is let go
        [TestCase(0.00f, 0.40f, 0.50f, 0.20f, true,  false, TestName = "InASceneView_ARectangleOnTheLeft_FindsWhatIsLeft")]
        [TestCase(0.50f, 0.40f, 0.50f, 0.20f, false, true,  TestName = "InASceneView_ARectangleOnTheRight_FindsWhatIsRight")]
        public void InASceneView_ARectangle_FindsWhatIsInIt(float x, float y, float width, float height, bool expectLeft, bool expectRight)
        {
            var model = Model();
            var left  = Box(model, new Vector3(-2, 0, 0));
            var right = Box(model, new Vector3( 1, 0, 0));
            UpdateModels();
            var front = CameraInFront();

            HashSet<SurfaceReference> found = null;
            Camera sceneCamera = null;
            ChiselPositionHandleTests.RunInSceneView(new Event { type = EventType.MouseUp, button = 0 }, () =>
            {
                sceneCamera = Camera.current;
                sceneCamera.worldToCameraMatrix = front.worldToCameraMatrix;
                sceneCamera.projectionMatrix    = front.projectionMatrix;
                found = Visible(sceneCamera, new Rect(x, y, width, height));
            });

            Assert.That(SidesOf(found, left),  expectLeft  ? Does.Contain(Vector3.back) : Is.Empty, "left");
            Assert.That(SidesOf(found, right), expectRight ? Does.Contain(Vector3.back) : Is.Empty, "right");
        }

        static HashSet<SurfaceReference> Inside(Camera camera, Rect viewport)
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(UnityEngine.Rendering.GraphicsDeviceType.Null), "surfaces can be drawn");
            var found = new HashSet<SurfaceReference>();
            ChiselVisibleSurfaces.FindInside(camera, viewport, found);
            return found;
        }

        // the side seen is from 0.500 to 0.630 across, and 0.457 to 0.543 up
        [TestCase(0.45f, 0.40f, 0.68f, 0.60f, true,  TestName = "ASurfaceCompletelyInside_IsSelected")]
        [TestCase(0.52f, 0.40f, 0.68f, 0.60f, false, TestName = "ASurfaceStickingOutOnTheLeft_IsntSelected")]
        [TestCase(0.45f, 0.40f, 0.60f, 0.60f, false, TestName = "ASurfaceStickingOutOnTheRight_IsntSelected")]
        [TestCase(0.45f, 0.47f, 0.68f, 0.60f, false, TestName = "ASurfaceStickingOutBelow_IsntSelected")]
        [TestCase(0.45f, 0.40f, 0.68f, 0.53f, false, TestName = "ASurfaceStickingOutAbove_IsntSelected")]
        public void OnlyASurfaceCompletelyInside_IsSelected(float xMin, float yMin, float xMax, float yMax, bool expected)
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();

            var found = Inside(CameraInFront(), Rect.MinMaxRect(xMin, yMin, xMax, yMax));

            Assert.That(SidesOf(found, box), expected ? Is.EquivalentTo(new[] { Vector3.back }) : Is.Empty);
        }

        // its side is from 0.587 to 0.695 across, hidden up to 0.630
        [TestCase(0.57f, true)]
        [TestCase(0.61f, false)]
        public void WhatIsHiddenOfASurface_HasToBeInsideToo(float from, bool expected)
        {
            var model  = Model();
            Box(model, Vector3.zero);
            var behind = Box(model, new Vector3(0.8f, 0, 2));
            UpdateModels();

            var found = Inside(CameraInFront(), Rect.MinMaxRect(from, 0.4f, 0.7f, 0.6f));

            Assert.That(SidesOf(found, behind).Contains(Vector3.back), Is.EqualTo(expected));
        }

        [Test]
        public void ASurfaceOutsideTheView_IsntSelected()
        {
            var box = Box(Model(), Vector3.zero);
            // the side is wider than the view
            box.transform.localScale = new Vector3(20, 1, 1);
            UpdateModels();
            var camera = CameraInFront();

            Assert.That(SidesOf(Visible(camera, kAll), box), Does.Contain(Vector3.back));
            Assert.That(SidesOf(Inside(camera, kAll), box), Is.Empty);
        }

        // a surface of a staircase is all its treads
        [Test]
        public void ASurfaceOfSeveralFaces_IsOnlySelectedWithAllOfThemInside()
        {
            var go = new GameObject("Stairs");
            made.Add(go);
            var stairs = go.AddComponent<ChiselLinearStairsComponent>();
            go.transform.SetParent(Model(), false);
            UpdateModels();
            var camera = CameraInFront();
            camera.transform.position += Vector3.up * 8;
            camera.transform.LookAt(go.transform);

            var all = new List<SurfaceReference>();
            ChiselSurfaceSelectionManager.GetAllSurfaceReferences(stairs, all);
            bool IsTread(SurfaceReference face) => face.node == stairs && face.WorldPlane.Value.normal.y > 0.99f && ChiselSceneQuery.IsDrawn(face);
            var treads = all.Where(IsTread).ToList();
            Assume.That(treads.Select(face => face.GeneratorSurface).Distinct().Count(), Is.LessThan(treads.Count), "treads share a surface");
            Assert.That(Inside(camera, kAll).Any(IsTread), Is.True);

            // around one tread
            var vertices = new List<Vector3>();
            ChiselSceneQuery.GetDrawnVertices(treads[0], vertices);
            var min = Vector2.one; var max = Vector2.zero;
            foreach (var vertex in vertices)
            {
                var at = (Vector2)camera.WorldToViewportPoint(vertex);
                min = Vector2.Min(min, at);
                max = Vector2.Max(max, at);
            }
            var around = Rect.MinMaxRect(min.x - 0.005f, min.y - 0.005f, max.x + 0.005f, max.y + 0.005f);
            Assert.That(Visible(camera, around).Any(IsTread), Is.True);
            Assert.That(Inside(camera, around).Any(IsTread), Is.False);
        }

        // a click on nothing, or a rectangle with nothing in it
        [TestCase(SelectionType.Replace,     true)]
        [TestCase(SelectionType.Additive,    false)]
        [TestCase(SelectionType.Subtractive, false)]
        public void SelectingNothing_Deselects_UnlessAddingOrRemoving(SelectionType selectionType, bool expectDeselected)
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();
            var faces = new List<SurfaceReference>();
            ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, faces);
            var selectedBefore = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            var objectsBefore  = Selection.objects;
            try
            {
                ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { faces[0] });
                var objects = Selection.objects;

                ChiselUVSelectTool.SelectSurfaces(selectionType, new HashSet<SurfaceReference>());

                Assert.That(ChiselSurfaceSelectionManager.HaveSelection, Is.EqualTo(!expectDeselected));
                Assert.That(Selection.objects, Is.EqualTo(objects));
            }
            finally
            {
                ChiselSurfaceSelectionManager.DeselectAll();
                ChiselSurfaceSelectionManager.Select(selectedBefore);
                Selection.objects = objectsBefore;
            }
        }

        [Test]
        public void AnObjectThatCantBePicked_IsntFound()
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();
            SceneVisibilityManager.instance.DisablePicking(box.gameObject, false);
            try
            {
                Assert.That(SidesOf(Visible(CameraInFront(), kAll), box), Is.Empty);
            }
            finally
            {
                SceneVisibilityManager.instance.EnablePicking(box.gameObject, false);
            }
        }

        static Event Mouse(EventType type, Vector2 position, EventModifiers modifiers = EventModifiers.None) => new() { type = type, button = 0, mousePosition = position, modifiers = modifiers };

        static ChiselUVSelectTool.Step Send(Event evt, bool canStart = true) => ChiselUVSelectTool.HandleEvent(evt, kID, canStart);

        [Test]
        public void Dragging_IsARectangle()
        {
            Assert.That(Send(Mouse(EventType.MouseDown, new Vector2(40, 30))), Is.EqualTo(ChiselUVSelectTool.Step.Pressed));
            Assert.That(GUIUtility.hotControl, Is.EqualTo(kID));
            Assert.That(Send(Mouse(EventType.MouseDrag, new Vector2(43, 30))), Is.EqualTo(ChiselUVSelectTool.Step.None), "within the threshold");
            Assert.That(Send(Mouse(EventType.MouseDrag, new Vector2(10, 50))), Is.EqualTo(ChiselUVSelectTool.Step.Dragged));
            Assert.That(ChiselUVSelectTool.Dragging, Is.True);
            Assert.That(Send(Mouse(EventType.MouseUp, new Vector2(10, 60))), Is.EqualTo(ChiselUVSelectTool.Step.Released));
            Assert.That(ChiselUVSelectTool.Rect, Is.EqualTo(Rect.MinMaxRect(10, 30, 40, 60)));
            Assert.That(GUIUtility.hotControl, Is.EqualTo(0));
        }

        [Test]
        public void ReleasingWithoutDragging_IsAClick()
        {
            Send(Mouse(EventType.MouseDown, new Vector2(40, 30)));
            Assert.That(Send(Mouse(EventType.MouseUp, new Vector2(42, 30))), Is.EqualTo(ChiselUVSelectTool.Step.Clicked));
        }

        [TestCase(EventModifiers.None,  SelectionType.Replace)]
        [TestCase(EventModifiers.Shift, SelectionType.Additive)]
        public void TheKeysHeldAtThePress_DecideHowItSelects(EventModifiers modifiers, SelectionType expected)
        {
            Send(Mouse(EventType.MouseDown, new Vector2(40, 30), modifiers));
            Send(Mouse(EventType.MouseDrag, new Vector2(80, 90)));
            Send(Mouse(EventType.MouseUp, new Vector2(80, 90)));
            Assert.That(ChiselUVSelectTool.PressType, Is.EqualTo(expected));
        }

        [Test]
        public void Escape_CancelsTheRectangle_AndDoesNothingElse()
        {
            Send(Mouse(EventType.MouseDown, new Vector2(10, 10)));
            Send(Mouse(EventType.MouseDrag, new Vector2(50, 50)));

            Assert.That(Send(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }), Is.EqualTo(ChiselUVSelectTool.Step.Cancelled));
            var release = new Event { type = EventType.KeyUp, keyCode = KeyCode.Escape };
            Send(release);

            Assert.That(release.type, Is.EqualTo(EventType.Used), "or it would deselect");
            Assert.That(GUIUtility.hotControl, Is.EqualTo(0));
            Assert.That(Send(Mouse(EventType.MouseUp, new Vector2(50, 50))), Is.EqualTo(ChiselUVSelectTool.Step.None));
        }

        [Test]
        public void APressOnSomethingElse_DoesntStartARectangle()
        {
            Assert.That(Send(Mouse(EventType.MouseDown, new Vector2(10, 10)), canStart: false), Is.EqualTo(ChiselUVSelectTool.Step.None));
            Assert.That(GUIUtility.hotControl, Is.EqualTo(0));
        }

        // the rectangle drawn in the Scene view is the one looked in
        [Test]
        public void ARectangleOfTheSceneView_IsThatPartOfItsCamera()
        {
            ChiselPositionHandleTests.RunInSceneView(new Event { type = EventType.MouseDrag }, () =>
            {
                var camera  = Camera.current;
                var lowLeft = HandleUtility.WorldToGUIPoint(camera.ViewportToWorldPoint(new Vector3(0.25f, 0.1f, 10)));
                var upRight = HandleUtility.WorldToGUIPoint(camera.ViewportToWorldPoint(new Vector3(0.75f, 0.6f, 10)));
                var rect    = ChiselVisibleSurfaces.ViewportRect(camera, Rect.MinMaxRect(lowLeft.x, upRight.y, upRight.x, lowLeft.y));
                Assert.That(rect.xMin, Is.EqualTo(0.25f).Within(0.02f));
                Assert.That(rect.xMax, Is.EqualTo(0.75f).Within(0.02f));
                Assert.That(rect.yMin, Is.EqualTo(0.1f).Within(0.02f));
                Assert.That(rect.yMax, Is.EqualTo(0.6f).Within(0.02f));
            });
        }

        // Pressing and releasing the mouse on one of two surfaces, in Move, Rotate or Scale
        [TestCase(true,  EventModifiers.None,    true)]
        [TestCase(true,  EventModifiers.Shift,   true)]
        [TestCase(true,  EventModifiers.Control, true)]
        [TestCase(false, EventModifiers.None,    false)]
        [TestCase(false, EventModifiers.Shift,   false)]
        public void OnlyASelectedSurface_CanBeDragged_AndTheSelectionStays(bool onSelected, EventModifiers modifiers, bool expectDrag)
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();
            var faces = new List<SurfaceReference>();
            ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, faces);
            var selectedBefore = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            var objectsBefore  = Selection.objects;
            var hover = ChiselUVToolCommon.HoverSurfaces;
            try
            {
                ChiselSurfaceSelectionManager.DeselectAll();
                ChiselSurfaceSelectionManager.Select(new HashSet<SurfaceReference> { faces[0] });
                var selected = ChiselSurfaceSelectionManager.SelectedSurfaces.ToArray();
                hover.Clear();
                hover.Add(faces[onSelected ? 0 : 1]);

                var dragged = false;
                var area    = new Rect(0, 0, 1000, 1000);
                GUIEventWindow.Run(Mouse(EventType.MouseDown, new Vector2(50, 50), modifiers), () =>
                {
                    GUIUtility.hotControl = 0;
                    HandleUtility.AddControl(kID, 0);
                    ChiselUVToolCommon.SurfaceToolBase(kID, area);
                    dragged = GUIUtility.hotControl == kID;
                    Event.current = Mouse(EventType.MouseUp, new Vector2(50, 50), modifiers);
                    ChiselUVToolCommon.SurfaceToolBase(kID, area);
                });

                Assert.That(dragged, Is.EqualTo(expectDrag));
                Assert.That(ChiselSurfaceSelectionManager.SelectedSurfaces, Is.EquivalentTo(selected));
            }
            finally
            {
                hover.Clear();
                ChiselUVToolCommon.MouseIsDown = false;
                ChiselSurfaceSelectionManager.DeselectAll();
                ChiselSurfaceSelectionManager.Select(selectedBefore);
                Selection.objects = objectsBefore;
            }
        }

        // Control, when something snaps: nothing does. When nothing does: everything
        [TestCase(SnapSettings.AllUV,          false, SnapSettings.AllUV,          SnapSettings.None)]
        [TestCase(SnapSettings.UVGeometryGrid, false, SnapSettings.UVGeometryGrid, SnapSettings.None)]
        [TestCase(SnapSettings.None,           false, SnapSettings.None,           SnapSettings.AllUV)]
        [TestCase(SnapSettings.None,           true,  SnapSettings.None,           SnapSettings.None)]
        public void Control_SwitchesSnapping(SnapSettings settings, bool snapsAngles, SnapSettings normal, SnapSettings toggled)
        {
            Assert.That(ChiselUVToolCommon.SnapSettingsWith(false, settings, snapsAngles), Is.EqualTo(normal));
            Assert.That(ChiselUVToolCommon.SnapSettingsWith(true,  settings, snapsAngles), Is.EqualTo(toggled));
        }

        [TestCase(SnapSettings.None,  true,  false)]
        [TestCase(SnapSettings.None,  false, true)]
        [TestCase(SnapSettings.AllUV, false, false)]
        public void Control_SwitchesSnappingOfAngles(SnapSettings settings, bool snapsAngles, bool toggled)
        {
            Assert.That(ChiselUVToolCommon.SnapsAnglesWith(false, settings, snapsAngles), Is.EqualTo(snapsAngles));
            Assert.That(ChiselUVToolCommon.SnapsAnglesWith(true,  settings, snapsAngles), Is.EqualTo(toggled));
        }

        ChiselBoxComponent SelectASurface()
        {
            var box = Box(Model(), Vector3.zero);
            UpdateModels();
            var faces = new List<SurfaceReference>();
            ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, faces);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { faces[0] });
            return box;
        }

        [TestCase(nameof(ChiselUVMode.Select), nameof(ChiselUVMode.Select))]
        [TestCase(nameof(ChiselUVMode.Move), nameof(ChiselUVMode.Select))]
        [TestCase(nameof(ChiselUVMode.Rotate), nameof(ChiselUVMode.Select))]
        [TestCase(nameof(ChiselUVMode.Scale), nameof(ChiselUVMode.Select))]
        [TestCase(nameof(ChiselUVMode.Connect), nameof(ChiselUVMode.Select))]
        public void WithNothingSelected_TheModeIsSelect(string modeName, string expectedName)
        {
            var mode     = System.Enum.Parse<ChiselUVMode>(modeName);
            var expected = System.Enum.Parse<ChiselUVMode>(expectedName);
            SelectASurface();
            ChiselUVTool.Mode = mode;
            ChiselUVTool.SelectWhenNothingIsSelected();
            Assert.That(ChiselUVTool.Mode, Is.EqualTo(mode), "with a surface selected");

            ChiselSurfaceSelectionManager.DeselectAll();
            ChiselUVTool.SelectWhenNothingIsSelected();
            Assert.That(ChiselUVTool.Mode, Is.EqualTo(expected), "deselected");

            ChiselUVTool.Mode = mode;
            Assert.That(ChiselUVTool.Mode, Is.EqualTo(expected), "chosen with nothing selected");

            SelectASurface();
            Assert.That(ChiselUVTool.Mode, Is.EqualTo(expected), "selecting a surface doesn't bring the mode back");
        }

        [Test]
        public void EveryMode_HasAnIconAndATooltip([Values(nameof(ChiselUVMode.Select), nameof(ChiselUVMode.Move), nameof(ChiselUVMode.Rotate), nameof(ChiselUVMode.Scale), nameof(ChiselUVMode.Connect))] string mode, [Values] bool on)
        {
            var content = ChiselUVTool.ModeContent(System.Enum.Parse<ChiselUVMode>(mode), on);
            Assert.That(content.image, Is.Not.Null);
            Assert.That(content.tooltip, Does.StartWith(mode));
        }

        [Test]
        public void EveryModesButton_IsTheSizeOfItsIcon()
        {
            GUIEventWindow.Run(new Event { type = EventType.Layout }, () =>
            {
                for (int i = 0; i < ChiselUVTool.kModes.Length; i++)
                {
                    var content       = ChiselUVTool.ModeContent((ChiselUVMode)i, false);
                    var (style, size) = ChiselUVTool.ModeButton(content);
                    var drawn         = style.padding.Remove(new Rect(Vector2.zero, size)).size;
                    // an icon for a screen scaled by 2 is twice the size
                    var iconSize      = new Vector2(content.image.width, content.image.height) / ChiselEditorResources.ImageScale;
                    Assert.That(drawn, Is.EqualTo(iconSize), content.tooltip);
                }
            });
        }

        [Test]
        public void TheModesTooltips_NameTheirKeys()
        {
            Assert.That(ChiselUVTool.ModeContent(ChiselUVMode.Move, false).tooltip, Does.StartWith("Move (" + ShortcutManager.instance.GetShortcutBinding(ChiselUVShortcuts.kMoveId) + ")"));
            var icons = ChiselUVTool.kModes.Select(m => m.icon).Distinct().Count();
            Assert.That(icons, Is.EqualTo(ChiselUVTool.kModes.Length), "each its own icon");
        }

        [Test]
        public void TheMode_IsRemembered()
        {
            SelectASurface();
            ChiselUVTool.Mode = ChiselUVMode.Scale;
            Assert.That(ChiselUVTool.Mode, Is.EqualTo(ChiselUVMode.Scale));
            ChiselUVTool.Mode = ChiselUVMode.Select;
            Assert.That(ChiselUVTool.Mode, Is.EqualTo(ChiselUVMode.Select));
        }

        [TestCase(ChiselUVTool.kShortcutId,     KeyCode.F3)]
        [TestCase(ChiselUVShortcuts.kSelectId,  KeyCode.Q)]
        [TestCase(ChiselUVShortcuts.kMoveId,    KeyCode.W)]
        [TestCase(ChiselUVShortcuts.kRotateId,  KeyCode.E)]
        [TestCase(ChiselUVShortcuts.kScaleId,   KeyCode.R)]
        public void TheKeysOfTheModes(string id, KeyCode key)
        {
            Assert.That(ShortcutManager.instance.GetShortcutBinding(id), Is.EqualTo(new ShortcutBinding(new KeyCombination(key))));
        }

        [Test]
        public void TheTool_HasAnIcon()
        {
            var tool = ScriptableObject.CreateInstance<ChiselUVTool>();
            try
            {
                Assert.That(tool.toolbarIcon.image, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }
    }
}
