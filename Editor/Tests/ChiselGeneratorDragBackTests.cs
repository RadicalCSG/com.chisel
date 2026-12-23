using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using DropdownMenu = UnityEngine.UIElements.DropdownMenu;

namespace Chisel.Editors.Tests
{
    // A generator's handle dragged away and back to where it was, with the mouse in a Scene view: the generator is as it
    // was when the drag began, also the values that had to be corrected on the way
    public sealed class ChiselGeneratorDragBackTests
    {
        const float kEpsilon = 0.001f;

        GameObject                  root;
        SceneView                   sceneView;
        EditorWindow                focused;
        ChiselGeneratorComponent    generator;
        Editor                      editor;
        MethodInfo                  onScene;
        ChiselEditorHandles         handles;
        Action<SceneView>           measure;
        Action<SceneView>[]         others;
        bool                        showMoveGizmo;
        bool                        overlaysEnabled;
        TestActiveTool              activeTool;
        Vector2                     windowOffset;
        int                         layoutNearest;

        [SetUp]
        public void SetUp()
        {
            showMoveGizmo = ChiselEditorSettings.ShowMoveGizmo;
            activeTool    = new TestActiveTool();
            focused       = EditorWindow.focusedWindow;
            ChiselEditorSettings.ShowMoveGizmo = false;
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
            if (editor)
                Object.DestroyImmediate(editor);
            if (sceneView)
            {
                // a next scene view can start out as the last one was
                sceneView.overlayCanvas.overlaysEnabled = overlaysEnabled;
                TestSceneView.Close(sceneView);
            }
            if (focused)
                focused.Focus();
            if (root)
                Object.DestroyImmediate(root);
            activeTool.Dispose();
        }

        T Create<T>(Action<T> set, Vector3 pivot, float viewSize = 5) where T : ChiselGeneratorComponent
        {
            root = new GameObject(typeof(T).Name);
            var component = root.AddComponent<T>();
            component.Reset();
            set(component);
            component.OnValidate();
            generator = component;
            editor    = Editor.CreateEditor(component);
            onScene   = editor.GetType().GetMethod("OnScene", BindingFlags.Instance | BindingFlags.NonPublic);
            handles   = new ChiselEditorHandles();

            sceneView = TestSceneView.Open();
            sceneView.position     = new Rect(100, 100, 800, 600);
            sceneView.orthographic = false;
            // its panels can be over what is pressed on
            overlaysEnabled = sceneView.overlayCanvas.overlaysEnabled;
            sceneView.overlayCanvas.overlaysEnabled = false;
            sceneView.LookAtDirect(pivot, Quaternion.LookRotation(new Vector3(-1, -0.6f, -1.4f)), viewSize);

            // the generator's handles come before what else is subscribed, so they have the same control ids on every event
            var field = typeof(SceneView).GetField("duringSceneGui", BindingFlags.NonPublic | BindingFlags.Static);
            others = (field?.GetValue(null) as Delegate)?.GetInvocationList() is { } list ? Array.ConvertAll(list, d => (Action<SceneView>)d) : Array.Empty<Action<SceneView>>();
            foreach (var other in others)
                SceneView.duringSceneGui -= other;
            SceneView.duringSceneGui += OnSceneGUI;
            foreach (var other in others)
                SceneView.duringSceneGui += other;

            var origin = Vector2.zero;
            Measure(() => origin = Event.current.mousePosition);
            windowOffset = -origin;
            return component;
        }

        // as the generator's editor does it, which only takes the mouse over the window it is over
        void OnSceneGUI(SceneView view)
        {
            if (view != sceneView)
                return;
            if (measure != null)
            {
                measure(view);
                return;
            }
            using (new UnityEditor.Handles.DrawingScope(SceneHandles.HandleColor, root.transform.localToWorldMatrix))
            {
                handles.Start(generator, view);
                EditorGUI.BeginChangeCheck();
                onScene.Invoke(editor, new object[] { handles, generator });
                if (EditorGUI.EndChangeCheck())
                    generator.OnValidate();
                handles.End();
            }
            if (Event.current.type == EventType.Layout)
                layoutNearest = HandleUtility.nearestControl;
        }

        void Measure(Action action)
        {
            measure = _ => action();
            try     { sceneView.SendEvent(new Event { type = EventType.Layout }); }
            finally { measure = null; }
        }

        Vector2 OnScreen(Vector3 localPoint)
        {
            var result = Vector2.zero;
            Measure(() => result = HandleUtility.WorldToGUIPoint(root.transform.TransformPoint(localPoint)));
            return result;
        }

        void Send(EventType type, Vector2 mousePosition, Vector2 delta = default, EventModifiers modifiers = EventModifiers.None)
        {
            var position = mousePosition + windowOffset;
            sceneView.SendEvent(new Event { type = EventType.Layout, mousePosition = position, modifiers = modifiers });
            sceneView.SendEvent(new Event { type = type, button = 0, clickCount = 1, mousePosition = position, delta = delta, modifiers = modifiers });
        }

        void MoveTo(ref Vector2 mouse, Vector2 to, EventModifiers modifiers = EventModifiers.None)
        {
            var from = mouse;
            for (int step = 1; step <= 5; step++)
            {
                var next = Vector2.Lerp(from, to, step / 5f);
                Send(EventType.MouseDrag, next, next - mouse, modifiers);
                mouse = next;
            }
        }

        static readonly Regex s_Number = new(@"-?\d+(\.\d+)?(e[-+]?\d+)?", RegexOptions.IgnoreCase);

        string Saved() => JsonUtility.ToJson(generator.GetType().GetField("definition").GetValue(generator), prettyPrint: true);

        static void AssertSame(string expected, string actual, string message)
        {
            Assert.That(s_Number.Replace(actual, "#"), Is.EqualTo(s_Number.Replace(expected, "#")), message);
            var before = s_Number.Matches(expected);
            var after  = s_Number.Matches(actual);
            for (int i = 0; i < before.Count; i++)
            {
                var difference = double.Parse(before[i].Value, CultureInfo.InvariantCulture) - double.Parse(after[i].Value, CultureInfo.InvariantCulture);
                if (Math.Abs(difference) > kEpsilon)
                    Assert.Fail($"{message}\nbefore: {expected}\nafter: {actual}");
            }
        }

        // Presses on a point of the generator, drags over the others in turn and back, and checks it is as it was before
        void DragThereAndBack(Vector3 press, params Vector3[] over)
        {
            var from  = OnScreen(press);
            var mouse = from;
            Send(EventType.MouseMove, mouse);
            Send(EventType.MouseDown, mouse);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, "a handle is held");
            var start   = Saved();
            var changed = false;
            foreach (var point in over)
            {
                MoveTo(ref mouse, OnScreen(point));
                changed |= Saved() != start;
            }
            Assert.That(changed, Is.True, "the drag changed it");
            MoveTo(ref mouse, from);
            AssertSame(start, Saved(), "dragged back, still held");
            Send(EventType.MouseUp, mouse);
            AssertSame(start, Saved(), "let go of");
        }

        // lowered until its rounded ends don't fit in it, and up again
        [Test]
        public void ACapsule_KeepsItsRoundedEnds()
        {
            Create<ChiselCapsuleComponent>(capsule =>
            {
                ref var settings = ref capsule.definition.settings;
                settings.height = 3; settings.topHeight = 1; settings.bottomHeight = 1;
                settings.diameterX = settings.diameterZ = 2;
            }, pivot: new Vector3(0, 1.5f, 0));
            DragThereAndBack(new Vector3(0, 3, 0), new Vector3(0, 0.5f, 0));
        }

        // made so narrow its top is a point, and wide again
        [Test]
        public void AFrustum_KeepsTheDifferenceBetweenItsEnds()
        {
            var cylinder = Create<ChiselCylinderComponent>(cylinder =>
            {
                ref var settings = ref cylinder.definition.settings;
                settings.type = CylinderShapeType.ConicalFrustum;
                settings.height = 3; settings.bottomDiameterX = settings.bottomDiameterZ = 4; settings.topDiameterX = settings.topDiameterZ = 1;
            }, pivot: new Vector3(0, 1.5f, 0));
            Send(EventType.Repaint, Vector2.zero);

            // the line on its horizon, furthest to the right on screen, at the middle of its height
            var press = Vector3.zero;
            var right = float.NegativeInfinity;
            for (int degrees = 0; degrees < 360; degrees += 5)
            {
                var point = Quaternion.AngleAxis(degrees, Vector3.up) * new Vector3(1.25f, 0, 0) + new Vector3(0, 1.5f, 0);
                var x     = OnScreen(point).x;
                if (x > right) { right = x; press = point; }
            }
            DragThereAndBack(press, new Vector3(press.x * 0.2f, 1.5f, press.z * 0.2f));
            Assert.That(cylinder.definition.settings.topDiameterX, Is.EqualTo(1).Within(kEpsilon));
        }

        // a point of its path dragged onto the next one, which is pushed away from it, and back; a shared path is as the
        // generator's all the way
        [Test]
        public void AnExtrudedShape_KeepsTheOtherPointsOfItsPath([Values] bool sharedPath)
        {
            var extruded = Create<ChiselExtrudedShapeComponent>(extruded =>
            {
                extruded.definition.path = new ChiselPath(new[]
                {
                    new ChiselPathPoint(new Vector3(0, 0, 0)), new ChiselPathPoint(new Vector3(0, 0, 4)), new ChiselPathPoint(new Vector3(2, 0, 4)),
                });
            }, pivot: new Vector3(1, 0, 3));
            var shared = sharedPath ? (ChiselPathComponent)ChiselSharedDataGUI.Path.ShareInScene(extruded) : null;
            try
            {
                DragThereAndBack(new Vector3(0, 0, 4), new Vector3(2, 0, 4), new Vector3(3, 0, 4));
                if (sharedPath)
                {
                    AssertSame(JsonUtility.ToJson(extruded.Path), JsonUtility.ToJson(shared.Path), "the shared path");
                    Assert.That(extruded.SharedPath, Is.SameAs(shared));
                }
            }
            finally
            {
                if (shared)
                    Object.DestroyImmediate(shared.gameObject);
            }
        }

        // pressed and let go of without moving: no drag, so only what a click does. As with a 2D shape's points, that is
        // only done to the point clicked, however many are selected, and not with a modifier key
        [Test]
        public void APathPointClicked_WithOthersSelected_ChangesOnlyItsOwnTangentMode()
        {
            var points = new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 3), new Vector3(2, 0, 4), new Vector3(4, 0, 4) };
            var extruded = Create<ChiselExtrudedShapeComponent>(extruded =>
            {
                extruded.definition.path = new ChiselPath(Array.ConvertAll(points, point => new ChiselPathPoint(point)));
            }, pivot: new Vector3(2, 0, 3));
            ChiselPathTangentMode[] Modes() => Array.ConvertAll(extruded.Path.segments, segment => segment.tangentMode);
            void Click(Vector3 point, EventModifiers modifiers = EventModifiers.None)
            {
                var mouse = OnScreen(point);
                Send(EventType.MouseMove, mouse, modifiers: modifiers);
                Send(EventType.MouseDown, mouse, modifiers: modifiers);
                Assert.That(GUIUtility.hotControl, Is.Not.Zero, "a handle is pressed");
                Send(EventType.MouseUp, mouse, modifiers: modifiers);
            }

            const ChiselPathTangentMode kLinear = ChiselPathTangentMode.Linear;
            Click(points[1], EventModifiers.Shift);
            Click(points[2], EventModifiers.Shift);
            Assert.That(Modes(), Is.EqualTo(new[] { kLinear, kLinear, kLinear, kLinear }), "only selected");
            Click(points[1]);
            Assert.That(Modes(), Is.EqualTo(new[] { kLinear, ChiselPathTangentMode.Mirrored, kLinear, kLinear }));
            Click(points[1]);
            Assert.That(Modes(), Is.EqualTo(new[] { kLinear, ChiselPathTangentMode.Broken, kLinear, kLinear }));
        }

        // The Scene view's context menu as Chisel's tools fill it, with the mouse there
        DropdownMenu ContextMenuAt(Vector2 mouse)
        {
            Send(EventType.MouseMove, mouse);
            var menu    = new DropdownMenu();
            var context = ScriptableObject.CreateInstance<ChiselToolsContext>();
            try     { context.PopulateMenu(menu); }
            finally { Object.DestroyImmediate(context); }
            menu.PrepareForDisplay(null);
            return menu;
        }

        static List<UnityEngine.UIElements.DropdownMenuAction> Actions(DropdownMenu menu)
        {
            var actions = new List<UnityEngine.UIElements.DropdownMenuAction>();
            foreach (var item in menu.MenuItems())
            {
                if (item is UnityEngine.UIElements.DropdownMenuAction action)
                    actions.Add(action);
            }
            return actions;
        }

        static string[] Names(DropdownMenu menu) => Actions(menu).ConvertAll(action => action.name).ToArray();

        static string[] Checked(DropdownMenu menu) =>
            Actions(menu).FindAll(action => (action.status & UnityEngine.UIElements.DropdownMenuAction.Status.Checked) != 0).ConvertAll(action => action.name).ToArray();

        static void Choose(DropdownMenu menu, string name) => Actions(menu).Find(action => action.name == name).Execute();

        // right-clicked, a point of the path has its tangent modes in the context menu, as the inspector has them; the one
        // chosen is set on that point only, as a click's change is. Away from the points the menu has none
        [Test]
        public void APathPointRightClicked_TheContextMenuSetsItsTangentMode()
        {
            var points = new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 3), new Vector3(2, 0, 4), new Vector3(4, 0, 4) };
            var extruded = Create<ChiselExtrudedShapeComponent>(extruded =>
            {
                extruded.definition.path = new ChiselPath(Array.ConvertAll(points, point => new ChiselPathPoint(point)));
            }, pivot: new Vector3(2, 0, 3));
            ChiselPathTangentMode[] Modes() => Array.ConvertAll(extruded.Path.segments, segment => segment.tangentMode);
            const ChiselPathTangentMode kLinear = ChiselPathTangentMode.Linear;

            Assert.That(Names(ContextMenuAt(new Vector2(5, 5))), Is.Empty, "nothing under the mouse");
            var menu = ContextMenuAt(OnScreen(points[1]));
            Assert.That(Names(menu),   Is.EqualTo(new[] { "Linear", "Auto Smooth", "Mirrored", "Continuous", "Broken" }));
            Assert.That(Checked(menu), Is.EqualTo(new[] { "Linear" }));
            Choose(menu, "Continuous");
            Assert.That(Modes(), Is.EqualTo(new[] { kLinear, ChiselPathTangentMode.Continuous, kLinear, kLinear }));
            // what was recorded becomes an undo step at the end of the frame, or now
            Undo.FlushUndoRecordObjects();
            Assert.That(Undo.GetCurrentGroupName(), Is.EqualTo("Change Path Point Type"));
            Assert.That(Checked(ContextMenuAt(OnScreen(points[1]))), Is.EqualTo(new[] { "Continuous" }));
        }

        // right-clicked, a point of a 2D shape has its types in the context menu, as the 2D shape window has them
        [Test]
        public void AShapePointRightClicked_TheContextMenuSetsItsType()
        {
            var revolved = Create<ChiselRevolvedShapeComponent>(revolved =>
            {
                revolved.definition.settings.startAngle = 0;
                revolved.definition.shape = new Curve2D(new CurveControlPoint2D(1, 0), new CurveControlPoint2D(3, 0), new CurveControlPoint2D(3, 2), new CurveControlPoint2D(1, 2));
            }, pivot: new Vector3(2, 1, 0));
            ControlPointConstraint[] Types() => Array.ConvertAll(revolved.definition.shape.controlPoints, point => point.constraint1);
            const ControlPointConstraint kStraight = ControlPointConstraint.Straight;

            var menu = ContextMenuAt(OnScreen(new Vector3(3, 2, 0)));
            Assert.That(Names(menu),   Is.EqualTo(new[] { "Straight", "Smooth", "Broken", "Rounded" }));
            Assert.That(Checked(menu), Is.EqualTo(new[] { "Straight" }));
            Choose(menu, "Rounded");
            Assert.That(Types(), Is.EqualTo(new[] { kStraight, kStraight, ControlPointConstraint.Rounded, kStraight }));
            Assert.That(revolved.definition.shape.controlPoints[2].radius, Is.GreaterThan(0), "rounded off as much as a click does");
        }

        // the edge of a box's bounds moves two sides at once
        [Test]
        public void ABoxesEdge_GoesAllTheWayBack()
        {
            Create<ChiselBoxComponent>(box => box.definition.settings.bounds = new MinMaxAABB { Min = -1, Max = 1 }, pivot: Vector3.zero);
            DragThereAndBack(new Vector3(1, 1, 0.5f), new Vector3(2, 2, 0.5f));
        }

        ChiselLinearStairsComponent CreateLinearStairs()
        {
            return Create<ChiselLinearStairsComponent>(stairs =>
            {
                ref var settings = ref stairs.definition.settings;
                settings.bounds = new MinMaxAABB { Min = new float3(-1, 0, -2), Max = new float3(1, 3, 2) };
                settings.stepHeight = 0.5f; settings.stepDepth = 0.5f; settings.plateauHeight = 0;
            }, pivot: new Vector3(0, 1.5f, 0));
        }

        // a higher base leaves fewer steps, which are then deeper
        [Test]
        public void LinearStairs_KeepTheirStepDepth_WhenTheirBaseIsDragged()
        {
            CreateLinearStairs();
            var size = 0f;
            Measure(() => size = HandleUtility.GetHandleSize(new Vector3(0, 0, 2)));
            // beside the size shown in its middle
            var line = new Vector3(-0.8f, 0, 2 + size * ChiselLinearStairsDefinition.kBaseLineOffset);
            DragThereAndBack(line, line + Vector3.up * 1.2f);
        }

        // their top dragged below their bottom, which isn't taken: they stay as low as they were dragged, and are as high
        // as they were once it is dragged back
        [Test]
        public void ADragThatIsRefused_LeavesTheGeneratorAsItWasDragged()
        {
            var stairs = CreateLinearStairs();
            var start  = Saved();
            var from   = OnScreen(new Vector3(0, 3, 0));
            var mouse  = from;
            Send(EventType.MouseMove, mouse);
            Send(EventType.MouseDown, mouse);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, "a handle is held");
            MoveTo(ref mouse, OnScreen(new Vector3(0, 1, 0)));
            var lowered = stairs.definition.settings.Height;
            Assert.That(lowered, Is.EqualTo(1).Within(0.5f), "lowered");
            MoveTo(ref mouse, OnScreen(new Vector3(0, -2, 0)));
            Assert.That(stairs.definition.settings.Height, Is.GreaterThan(0).And.LessThanOrEqualTo(lowered), "dragged below its bottom");
            MoveTo(ref mouse, from);
            AssertSame(start, Saved(), "dragged back");
        }

        // one drag is one undo, back to before it and forward to after it, whatever its steps changed
        [Test]
        public void ADrag_IsUndoneAtOnce()
        {
            Create<ChiselCapsuleComponent>(capsule =>
            {
                ref var settings = ref capsule.definition.settings;
                settings.height = 3; settings.topHeight = 1; settings.bottomHeight = 1;
            }, pivot: new Vector3(0, 1.5f, 0));
            Undo.IncrementCurrentGroup();
            var start = Saved();
            var mouse = OnScreen(new Vector3(0, 3, 0));
            Send(EventType.MouseMove, mouse);
            Send(EventType.MouseDown, mouse);
            // its ends are made smaller on the way, and fit again where it is let go of
            MoveTo(ref mouse, OnScreen(new Vector3(0, 0.5f, 0)));
            MoveTo(ref mouse, OnScreen(new Vector3(0, 4, 0)));
            Send(EventType.MouseUp, mouse);
            var dragged = Saved();
            Assert.That(((ChiselCapsuleComponent)generator).definition.settings.topHeight, Is.EqualTo(1).Within(kEpsilon));
            Assert.That(((ChiselCapsuleComponent)generator).definition.settings.height,    Is.GreaterThan(3.2f));

            Undo.PerformUndo();
            AssertSame(start, Saved(), "undone");
            Undo.PerformRedo();
            AssertSame(dragged, Saved(), "redone");
        }

        // where its lowest step starts dragged round past where it ends, and back
        [Test]
        public void SpiralStairs_KeepWhereTheyEnd()
        {
            var stairs = Create<ChiselSpiralStairsComponent>(stairs =>
            {
                ref var settings = ref stairs.definition.settings;
                settings.outerDiameter = 4; settings.innerDiameter = 1; settings.height = 2; settings.startAngle = 0; settings.rotation = 60;
            }, pivot: new Vector3(0, 1, 0));
            Vector3 OnRing(float degrees) => Quaternion.AngleAxis(degrees, Vector3.up) * Vector3.forward * RingRadius(stairs.definition.settings.outerDiameter * 0.5f);
            DragThereAndBack(OnRing(0), OnRing(45), OnRing(90), OnRing(150), OnRing(90), OnRing(45));
        }

        // the ring of an angle is drawn around its outline, as far out as its size on screen
        float RingRadius(float radius)
        {
            var size = 0f;
            Measure(() => size = HandleUtility.GetHandleSize(root.transform.position));
            return radius + size * 0.25f;
        }
    }
}
