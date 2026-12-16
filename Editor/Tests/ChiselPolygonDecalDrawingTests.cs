using System.Collections.Generic;
using System.Reflection;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Drawing with the tool in a Scene view, with the mouse events a user's clicks send
    [TestFixture]
    public sealed class ChiselPolygonDecalDrawingTests
    {
        readonly List<Object> created = new();
        System.Type previousContext, previousTool;
        Object[] selection;
        SceneView sceneView;
        EditorWindow focused;
        FieldInfo duringSceneGui;
        System.Action<SceneView> sceneGuiHandlers;
        Vector3                 steps;
        SnapToggles             toggles;
        Matrix4x4               gridToWorld;

        [SetUp]
        public void SetUp()
        {
            selection       = Selection.objects;
            previousContext = ToolManager.activeContextType;
            previousTool    = ToolManager.activeToolType;
            focused         = EditorWindow.focusedWindow;

            // clicks snap onto the square's corners: snapping on, to a grid of 1 at the origin, whatever is set in the editor
            steps             = Snapping.MoveSnappingSteps;
            toggles           = new SnapToggles(all: true);
            gridToWorld       = Grid.DefaultGrid.GridToWorldSpace;
            Snapping.MoveSnappingSteps        = Vector3.one;
            Grid.DefaultGrid.GridToWorldSpace = Matrix4x4.identity;

            // Chisel's rect selection and drag and drop take part in a Layout only while the mouse is over the Scene view,
            // which a test can't move the mouse over: left out, they don't make a press's controls differ from its Layout's
            duringSceneGui   = typeof(SceneView).GetField("duringSceneGui", BindingFlags.Static | BindingFlags.NonPublic);
            sceneGuiHandlers = (System.Action<SceneView>)duringSceneGui.GetValue(null);
            System.Action<SceneView> others = null;
            foreach (var handler in sceneGuiHandlers.GetInvocationList())
            {
                if (handler.Method.DeclaringType != typeof(ChiselUnityEventsManager))
                    others += (System.Action<SceneView>)handler;
                else
                    others += AsWithTheMouseOver;
            }
            duringSceneGui.SetValue(null, others);
        }

        // ChiselUnityEventsManager's Scene view GUI as it runs with the mouse over the Scene view
        static void AsWithTheMouseOver(SceneView view)
        {
            var prevSkin = GUI.skin;
            GUI.skin = ChiselSceneGUIStyle.GetSceneSkin();
            try
            {
                ChiselSceneGUIStyle.Update();
                ChiselGridSettings.GridOnSceneGUI(view);
                ChiselOutlineRenderer.Instance.OnSceneGUI(view);
                ChiselBrushMarquee.OnDuringSceneGUI(view);
                ChiselDragAndDropManager.Instance.OnSceneGUI(view);
                ChiselRectSelectionManager.OnSceneGUI(view);
            }
            finally
            {
                GUI.skin = prevSkin;
            }
        }

        [TearDown]
        public void TearDown()
        {
            duringSceneGui.SetValue(null, sceneGuiHandlers);
            Snapping.MoveSnappingSteps        = steps;
            toggles.Dispose();
            Grid.DefaultGrid.GridToWorldSpace = gridToWorld;
            if (sceneView)
                sceneView.Close();
            Selection.objects = selection;
            if (ToolManager.activeContextType != previousContext)
                ToolManager.SetActiveContext(previousContext);
            if (ToolManager.activeToolType != previousTool && previousTool != null)
                ToolManager.SetActiveTool(previousTool);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            UpdateModels();
            if (focused)
                focused.Focus();
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // a floor from -2 to 2 wide and deep with its top at y = 0 (a box goes from its corner), seen from above, and the
        // tool in use
        ChiselBoxComponent Floor()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var floor = new GameObject("Floor").AddComponent<ChiselBoxComponent>();
            floor.transform.SetParent(model.transform, false);
            floor.transform.localPosition = new Vector3(-2, -1, -2);
            floor.transform.localScale    = new Vector3(4, 1, 4);
            UpdateModels();

            sceneView = EditorWindow.CreateWindow<SceneView>();
            sceneView.position = new Rect(100, 100, 800, 600);
            sceneView.orthographic = false;
            sceneView.LookAt(Vector3.zero, Quaternion.Euler(60, 0, 0), 6, false, true);
            Send(new Event { type = EventType.Layout });
            ToolManager.SetActiveContext<GameObjectToolContext>();
            ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
            Assume.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselPolygonDecalTool)));
            return floor;
        }

        void Send(Event evt) => sceneView.SendEvent(evt);

        // where a world point is for an event sent to the window: the window moves an event's position into the scene's
        // own area, below its toolbar
        Vector2 WindowPointOf(Vector3 world)
        {
            var point  = Vector2.zero;
            var offset = Vector2.zero;
            var found  = false;
            void OnSceneGUI(SceneView view)
            {
                if (view != sceneView || found)
                    return;
                point  = HandleUtility.WorldToGUIPoint(world);
                offset = Event.current.mousePosition;
                found  = true;
            }
            SceneView.duringSceneGui += OnSceneGUI;
            try { Send(new Event { type = EventType.Layout, mousePosition = Vector2.zero }); }
            finally { SceneView.duringSceneGui -= OnSceneGUI; }
            Assume.That(found, Is.True, "the Scene view's GUI didn't run");
            return point - offset;
        }

        // a little off the point, as a hand is: the grid snaps it onto the point
        static readonly Vector3 kHandOffset = new(0.07f, 0, 0.06f);

        void Click(Vector3 world)
        {
            var position = WindowPointOf(world + kHandOffset);
            Send(new Event { type = EventType.MouseMove, mousePosition = position });
            Send(new Event { type = EventType.Layout,    mousePosition = position });
            Send(new Event { type = EventType.MouseDown, mousePosition = position, button = 0, clickCount = 1 });
            Send(new Event { type = EventType.MouseUp,   mousePosition = position, button = 0, clickCount = 1 });
            Send(new Event { type = EventType.MouseMove, mousePosition = position });
        }

        static ChiselPolygonDecalComponent DecalOf(ChiselBoxComponent box) => box.GetComponentInChildren<ChiselPolygonDecalComponent>(true);

        static readonly Vector3[] kSquare =
        {
            new(-1, 0, -1), new(1, 0, -1), new(1, 0, 1), new(-1, 0, 1)
        };

        // the clicks snap to a grid of 1 whatever the editor's grid is, and the editor's grid and snapping are as they were
        // afterwards
        [Test]
        public void TheEditorsGridAndSnapping_AreSetForTheTestAndPutBack()
        {
            var grid = new Matrix4x4(new Vector4(0, 0, 1, 0), new Vector4(0, 1, 0, 0), new Vector4(-1, 0, 0, 0), new Vector4(5, 0, 7, 1));
            Snapping.MoveSnappingSteps        = new Vector3(3, 0.5f, 3);
            Snapping.SnapSettings             = SnapSettings.None;
            Snapping.SnapMask                 = SnapSettings.None;
            EditorSnapSettings.snapEnabled    = false;
            Grid.DefaultGrid.GridToWorldSpace = grid;

            var other = new ChiselPolygonDecalDrawingTests();
            other.SetUp();
            try
            {
                Assert.That(Snapping.MoveSnappingSteps,        Is.EqualTo(Vector3.one));
                Assert.That(Snapping.SnapSettings,             Is.EqualTo(SnapSettings.All));
                Assert.That(Snapping.SnapMask,                 Is.EqualTo(SnapSettings.All));
                Assert.That(EditorSnapSettings.snapEnabled,    Is.True);
                Assert.That(Grid.DefaultGrid.GridToWorldSpace, Is.EqualTo(Matrix4x4.identity));
            }
            finally
            {
                other.TearDown();
            }

            Assert.That(Snapping.MoveSnappingSteps,        Is.EqualTo(new Vector3(3, 0.5f, 3)));
            Assert.That(Snapping.SnapSettings,             Is.EqualTo(SnapSettings.None));
            Assert.That(Snapping.SnapMask,                 Is.EqualTo(SnapSettings.None));
            Assert.That(EditorSnapSettings.snapEnabled,    Is.False);
            Assert.That(Grid.DefaultGrid.GridToWorldSpace, Is.EqualTo(grid));
        }

        // a square clicked on the floor's top, closed on its first corner, is a polygon decal on that surface
        [Test]
        public void ASquareClickedOnABrush_IsAPolygonDecalOnIt()
        {
            var floor = Floor();
            foreach (var corner in kSquare)
                Click(corner);
            Click(kSquare[0]);

            var decal = DecalOf(floor);
            Assert.That(decal, Is.Not.Null, "a decal is made");

            Assert.That(decal.Polygon.Count, Is.EqualTo(kSquare.Length));
        }

        // with snapping off the corners are where they're clicked, and near the first corner is still on it
        [Test]
        public void WithSnappingOff_ASquareIsDrawnWhereItIsClicked_AndCloses()
        {
            EditorSnapSettings.snapEnabled = false;
            var floor = Floor();
            foreach (var corner in kSquare)
                Click(corner);
            Click(kSquare[0] + new Vector3(0.1f, 0, 0));

            var decal = DecalOf(floor);
            Assert.That(decal, Is.Not.Null, "a decal is made");
            Assert.That(decal.Polygon.Count, Is.EqualTo(kSquare.Length));
            var corners = new List<Vector2>();
            ChiselSurfaceShapes.Resolve(decal, out var frame, corners);
            for (int i = 0; i < kSquare.Length; i++)
            {
                var clicked = kSquare[i] + kHandOffset;
                Assert.That(corners.Exists(corner => Vector3.Distance(frame.MultiplyPoint3x4(corner), clicked) < 0.02f), Is.True, $"a corner at {clicked}");
            }
        }

        const string kFolder = "Assets/__ChiselPolygonDecalDrawingTests";

        // drawn with Match Surface off, the decal gets the active material
        [Test]
        public void ADrawnDecal_GetsTheActiveMaterial()
        {
            using var preferences = new TestPreferences();
            var matchSurface = ChiselEditorSettings.MatchSurface;
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            try
            {
                var active = new Material(ChiselProjectSettings.DefaultWallMaterial);
                AssetDatabase.CreateAsset(active, kFolder + "/Active.mat");
                ChiselSurfaceBrowserPrefs.ActiveMaterial = active;
                ChiselEditorSettings.MatchSurface        = false;

                var floor = Floor();
                foreach (var corner in kSquare)
                    Click(corner);
                Click(kSquare[0]);

                var decal = DecalOf(floor);
                Assert.That(decal, Is.Not.Null, "a decal is made");
                Assert.That(decal.Material, Is.EqualTo(active));
            }
            finally
            {
                ChiselEditorSettings.MatchSurface = matchSurface;
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        // the decal tool's overlay is shown while the tool is in use, and only then
        [Test]
        public void TheOverlay_IsShownWithTheTool()
        {
            var overlay = new ChiselPolygonDecalOverlay();
            Selection.activeObject = null;
            ToolManager.SetActiveContext<GameObjectToolContext>();
            ToolManager.SetActiveTool<ChiselMovePivotTool>();
            Assert.That(overlay.visible, Is.False, "another tool");
            ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
            Assert.That(overlay.visible, Is.True, "the decal tool");
        }

        // with another tool, the overlay is shown for a selected polygon decal, not for any other decal
        [Test]
        public void TheOverlay_IsShownForASelectedPolygonDecal()
        {
            var overlay = new ChiselPolygonDecalOverlay();
            var polygon = ChiselPolygonDecalTool.Create(Floor(), 0, null, Vector3.up, new List<Vector3>(kSquare));
            var box     = new GameObject("box decal").AddComponent<ChiselDecalComponent>();
            created.Add(box.gameObject);
            ToolManager.SetActiveTool<ChiselMovePivotTool>();
            Assume.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselMovePivotTool)));

            Selection.activeObject = null;
            Assert.That(overlay.visible, Is.False, "nothing selected");
            Selection.activeGameObject = box.gameObject;
            Assert.That(overlay.visible, Is.False, "a box decal");
            Selection.activeGameObject = polygon.gameObject;
            Assert.That(overlay.visible, Is.True, "a polygon decal");
        }

        // a selected polygon decal's overlay shows its material; decals with different ones show none of them
        [Test]
        public void TheOverlay_ShowsTheSelectedDecalsMaterial()
        {
            var floor = Floor();
            var first  = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, new List<Vector3>(kSquare));
            var second = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, new List<Vector3>(kSquare));
            var material = new Material(Shader.Find("Standard"));
            created.Add(material);
            first.Material = material;
            second.Material = material;

            Selection.objects = new Object[] { first.gameObject };
            Assert.That(ChiselPolygonDecalOverlay.SelectedMaterial(out var mixed), Is.SameAs(material));
            Assert.That(mixed, Is.False);

            Selection.objects = new Object[] { first.gameObject, second.gameObject };
            Assert.That(ChiselPolygonDecalOverlay.SelectedMaterial(out mixed), Is.SameAs(material), "the same material");
            Assert.That(mixed, Is.False);

            second.Material = null;
            ChiselPolygonDecalOverlay.SelectedMaterial(out mixed);
            Assert.That(mixed, Is.True, "different materials");
        }

        // a click beside the brush, on the grid, starts no shape: a shape is only drawn on a surface
        [Test]
        public void AClickInEmptySpace_StartsNoShape()
        {
            var floor = Floor();
            Click(new Vector3(3, 0, -1));
            Assert.That(PointDrawing.IsDrawing, Is.False, "no corner is placed");

            // nor does a shape go on, from empty space, onto the brush
            Click(new Vector3(1, 0, -1));
            Click(new Vector3(1, 0, 1));
            Click(new Vector3(3, 0, -1));
            Assert.That(DecalOf(floor), Is.Null);
        }
    }
}
