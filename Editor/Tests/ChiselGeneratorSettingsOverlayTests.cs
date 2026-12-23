using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // The Edit Generator tool's overlay shows the settings that have no handle, and of those only the ones that change
    // the generator as it is now
    [TestFixture]
    public sealed class ChiselGeneratorSettingsOverlayTests
    {
        readonly List<Object> created = new();
        Object[]             selection;
        TestActiveTool       activeTool;
        int                  undoGroup;
        ChiselModelComponent model;

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            selection = Selection.objects;
            activeTool = new TestActiveTool();
            Selection.objects = Array.Empty<Object>();
            model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = selection;
            activeTool.Dispose();
            Undo.RevertAllDownToGroup(undoGroup);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                // only destroyed, a window leaves its frame open, which goes on drawing
                if (created[i] is EditorWindow window && window) window.Close();
                else if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            Update();
        }

        static void Update()
        {
            for (int i = 0; i < 2; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        T Add<T>(Action<T> setUp = null) where T : ChiselGeneratorComponent
        {
            var generator = new GameObject(typeof(T).Name).AddComponent<T>();
            generator.transform.SetParent(model.transform, false);
            setUp?.Invoke(generator);
            generator.OnValidate();
            Update();
            return generator;
        }

        // what its brushes are: their meshes, by a hash of what is in them, how they are put together and where they are
        static string BrushesOf(ChiselGeneratorComponent generator)
        {
            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(generator, brushes);
            var text = new StringBuilder();
            foreach (var brush in brushes)
                text.Append(CompactHierarchyManager.GetBrushMeshID(brush.NodeID)).Append(' ').Append(brush.Operation).Append(' ')
                    .Append(((float4x4)brush.LocalTransformation).GetHashCode()).Append('\n');
            return text.ToString();
        }

        static readonly Curve2D kSquare = new(new CurveControlPoint2D(1, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(2, 1), new CurveControlPoint2D(1, 1));

        static Curve2D RoundedSquare()
        {
            var shape = new Curve2D(kSquare);
            shape.controlPoints[2].constraint1 = shape.controlPoints[2].constraint2 = ControlPointConstraint.Rounded;
            shape.controlPoints[2].radius = 0.4f;
            return shape;
        }

        static ChiselPath StraightPath() => new(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 0, 3)) });

        static ChiselPath CurvedPath()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(3, 1, 5)) });
            path.segments[0].SetTangent(1, new Vector3(0, 0, 2));
            path.segments[1].SetTangent(0, new Vector3(-2, 0, 0));
            return path;
        }

        static ChiselPath RolledPath()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 0, 1)) });
            path.segments[1].roll = 120;
            path.curveSegments = 8;
            path.stepDegrees   = 20;
            return path;
        }

        static ChiselPath RolledCurvedPath()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0.5f, 0, 1)) });
            path.segments[0].SetTangent(1, new Vector3(0, 0, 0.5f));
            path.segments[1].roll = 170;
            path.curveSegments = 12;
            path.stepDegrees   = 30;
            return path;
        }

        static ChiselLinearStairs WithTopFloor(StairsSideType side, StairsTopSideType top = StairsTopSideType.Full, StairsRiserType riser = StairsRiserType.ThinRiser)
        {
            var stairs = ChiselLinearStairs.DefaultSettings;
            stairs.SetTopDepth(1.5f);
            stairs.leftSide      = side;
            stairs.topSide       = top;
            stairs.topSideLength = 0.5f;
            stairs.riserType     = riser;
            return stairs;
        }

        static readonly (string name, Func<ChiselGeneratorSettingsOverlayTests, ChiselGeneratorComponent> add)[] kGenerators =
        {
            ("box",                         t => t.Add<ChiselBoxComponent>()),
            ("cylinder",                    t => t.Add<ChiselCylinderComponent>(c => c.definition.settings.sides = 7)),
            ("cone",                        t => t.Add<ChiselCylinderComponent>(c => { c.definition.settings.type = CylinderShapeType.Cone; c.definition.settings.sides = 7; })),
            ("frustum",                     t => t.Add<ChiselCylinderComponent>(c => { c.definition.settings.type = CylinderShapeType.ConicalFrustum; c.definition.settings.sides = 7; })),
            ("capsule",                     t => t.Add<ChiselCapsuleComponent>()),
            ("capsule, flat top",           t => t.Add<ChiselCapsuleComponent>(c => c.definition.settings.topHeight = 0)),
            ("capsule, flat bottom",        t => t.Add<ChiselCapsuleComponent>(c => c.definition.settings.bottomHeight = 0)),
            ("uv sphere",                   t => t.Add<ChiselSphereComponent>()),
            ("cube sphere",                 t => t.Add<ChiselSphereComponent>(s => s.definition.settings.shape = SphereShape.CubeSphere)),
            ("sphere, texture its size",    t => t.Add<ChiselSphereComponent>(s => s.definition.settings.fitTexture = false)),
            ("uv dome",                     t => t.Add<ChiselHemisphereComponent>()),
            ("uv dome from above",          t => t.Add<ChiselHemisphereComponent>(h => h.definition.settings.textureLayout = DomeLayout.FromAbove)),
            ("cube dome",                   t => t.Add<ChiselHemisphereComponent>(h => h.definition.settings.shape = SphereShape.CubeSphere)),
            ("stadium",                     t => t.Add<ChiselStadiumComponent>()),
            ("stadium, flat front",         t => t.Add<ChiselStadiumComponent>(s => s.definition.settings.frontLength = 0)),
            ("stadium, flat back",          t => t.Add<ChiselStadiumComponent>(s => s.definition.settings.backLength = 0)),
            ("torus",                       t => t.Add<ChiselTorusComponent>()),
            ("revolved, straight",          t => t.Add<ChiselRevolvedShapeComponent>(r => r.definition.shape = new Curve2D(kSquare))),
            ("revolved, rounded",           t => t.Add<ChiselRevolvedShapeComponent>(r => r.definition.shape = RoundedSquare())),
            ("extruded, straight",          t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = StraightPath(); })),
            ("extruded, rounded",           t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = RoundedSquare(); e.definition.path = StraightPath(); })),
            ("extruded, curved",            t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = CurvedPath(); })),
            ("extruded, smoothly curved",   t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = CurvedPath(); e.definition.path.smoothCurves = true; e.definition.path.curveSegments = 5; e.definition.path.stepDegrees = 25; })),
            ("extruded, rolled",            t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = RolledPath(); })),
            ("extruded, curved and rolled", t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = RolledCurvedPath(); })),
            ("extruded, faceted",           t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = RolledCurvedPath(); e.definition.settings.facetedCurves = true; })),
            ("extruded, three points",      t => t.Add<ChiselExtrudedShapeComponent>(e => { e.definition.shape = new Curve2D(kSquare); e.definition.path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 0, 9)), new ChiselPathPoint(new Vector3(9, 0, 9)) }); })),
            ("linear stairs",               t => t.Add<ChiselLinearStairsComponent>()),
            ("linear stairs, no treads",    t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings.treadHeight = 0)),
            ("linear stairs, to the floor", t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings.riserType = StairsRiserType.FillDown)),
            ("linear stairs, left above",   t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings.leftSide = StairsSideType.Up)),
            ("linear stairs, both above",   t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings.leftSide = s.definition.settings.rightSide = StairsSideType.Up)),
            ("linear stairs, right below",  t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings.rightSide = StairsSideType.Down)),
            ("linear stairs, top floor, above",           t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings = WithTopFloor(StairsSideType.Up))),
            ("linear stairs, top floor, above, length",   t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings = WithTopFloor(StairsSideType.Up, StairsTopSideType.Length))),
            ("linear stairs, top floor, above, to the floor", t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings = WithTopFloor(StairsSideType.Up, riser: StairsRiserType.FillDown))),
            ("linear stairs, top floor, below",           t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings = WithTopFloor(StairsSideType.Down))),
            ("linear stairs, top floor, both",            t => t.Add<ChiselLinearStairsComponent>(s => s.definition.settings = WithTopFloor(StairsSideType.DownAndUp))),
            ("spiral stairs",               t => t.Add<ChiselSpiralStairsComponent>()),
            ("spiral stairs, no middle",    t => t.Add<ChiselSpiralStairsComponent>(s => { s.definition.settings.innerDiameter = 0; s.definition.settings.innerSide = StairsSideType.Up; })),
            ("spiral stairs, no overhang",  t => t.Add<ChiselSpiralStairsComponent>(s => s.definition.settings.nosingDepth = 0)),
            ("spiral stairs, no treads",    t => t.Add<ChiselSpiralStairsComponent>(s => s.definition.settings.treadHeight = 0)),
            ("spiral stairs, thin risers",  t => t.Add<ChiselSpiralStairsComponent>(s => s.definition.settings.riserType = StairsRiserType.ThinRiser)),
            ("spiral stairs, sloped",       t => t.Add<ChiselSpiralStairsComponent>(s => s.definition.settings.riserType = StairsRiserType.Smooth)),
            ("spiral stairs, hollow column", t => t.Add<ChiselSpiralStairsComponent>(s => { s.definition.settings.innerDiameter = 0.8f; s.definition.settings.centerType = SpiralStairsCenterType.Hollow; })),
            ("spiral stairs, outer above",  t => t.Add<ChiselSpiralStairsComponent>(s => s.definition.settings.outerSide = StairsSideType.Up)),
            ("spiral stairs, outer below",  t => t.Add<ChiselSpiralStairsComponent>(s => s.definition.settings.outerSide = StairsSideType.Down)),
            ("spiral stairs, below and to the floor", t => t.Add<ChiselSpiralStairsComponent>(s => { s.definition.settings.outerSide = StairsSideType.Down; s.definition.settings.riserType = StairsRiserType.FillDown; })),
            ("pathed stairs, closed",       t => t.Add<ChiselPathedStairsComponent>()),
            ("pathed stairs, open",         t => t.Add<ChiselPathedStairsComponent>(p => p.definition.shape = OpenPath())),
            ("pathed stairs, open, start above", t => t.Add<ChiselPathedStairsComponent>(p => { p.definition.shape = OpenPath(); p.definition.settings.stairs.leftSide = StairsSideType.Up; })),
            ("pathed stairs, open, top floor",   t => t.Add<ChiselPathedStairsComponent>(p => { p.definition.shape = OpenPath(); p.definition.settings.stairs = WithTopFloor(StairsSideType.Up); })),
            ("pathed stairs, closed, top floor", t => t.Add<ChiselPathedStairsComponent>(p => { p.definition.settings.stairs = WithTopFloor(StairsSideType.None); p.definition.settings.cornerSide = StairsSideType.Up; p.definition.settings.cornerTopSide = StairsTopSideType.Length; p.definition.settings.cornerTopSideLength = 0.5f; })),
            ("pathed stairs, closed, corners both", t => t.Add<ChiselPathedStairsComponent>(p => { p.definition.settings.cornerSide = StairsSideType.DownAndUp; p.definition.settings.cornerTopSide = StairsTopSideType.Length; p.definition.settings.cornerTopSideLength = 0.1f; })),
        };

        static Curve2D OpenPath() => new(false, new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4));

        public static IEnumerable<string> Generators()
        {
            foreach (var (name, _) in kGenerators)
                yield return name;
        }

        // Every setting is given other values, to see whether any of them changes its brushes
        [Test]
        public void TheSettingsShown_AreTheOnesThatChangeIt([ValueSource(nameof(Generators))] string name)
        {
            var generator = Array.Find(kGenerators, g => g.name == name).add(this);
            var editor    = (ChiselNodeEditorBase)Editor.CreateEditor(generator);
            created.Add(editor);
            var before = BrushesOf(generator);
            Assert.That(before, Is.Not.Empty, "its brushes");

            var wrong = new List<string>();
            foreach (var (setting, path) in SettingsOf(editor.serializedObject))
            {
                if (HasHandle(editor, setting))
                    continue;
                editor.serializedObject.Update();
                var shown   = IsShown(editor, setting, path);
                var changes = AnyValueChanges(generator, path, before);
                // nothing changes yet when it is set: its diameters can then be set apart
                if (setting == nameof(ChiselCylinder.isElliptical))
                    changes = true;
                if (shown != changes)
                    wrong.Add($"{setting}: {(shown ? "shown, though nothing changes with it" : "not shown, though it changes the generator")}");
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // a setting marked [SceneHandle] where it's declared is changed in the scene view, so it isn't shown beside it
        [Test]
        public void ASettingWithAHandle_IsNotShown([ValueSource(nameof(Generators))] string name)
        {
            var generator = Array.Find(kGenerators, g => g.name == name).add(this);
            var editor    = (ChiselNodeEditorBase)Editor.CreateEditor(generator);
            created.Add(editor);
            var definitionType = generator.GetType().GetField("definition").FieldType;
            var settingsType   = definitionType.GetField(nameof(ChiselBoxDefinition.settings)).FieldType;

            var shown = new List<string>();
            foreach (var (setting, _) in SettingsOf(editor.serializedObject))
            {
                if (SceneHandleAttribute.IsDefined(settingsType, setting) && editor.ShowsInScene(setting))
                    shown.Add(setting);
            }
            Assert.That(shown, Is.Empty, "shown, though a handle changes them");
        }

        // each setting as the editors name it, and the path of its property
        static List<(string setting, string path)> SettingsOf(SerializedObject serializedObject)
        {
            const string kSettings = "definition.settings";
            var settings = new List<(string, string)>();
            void AddChildren(string parent, string prefix)
            {
                var iterator = serializedObject.FindProperty(parent);
                var end      = iterator.GetEndProperty();
                iterator.NextVisible(true);
                while (!SerializedProperty.EqualContents(iterator, end))
                {
                    if (iterator.name == nameof(ChiselPathedStairs.stairs)) AddChildren(iterator.propertyPath, iterator.name + ".");
                    else                                                    settings.Add((prefix + iterator.name, iterator.propertyPath));
                    if (!iterator.NextVisible(false))
                        break;
                }
            }
            AddChildren(kSettings, "");
            if (serializedObject.targetObject is ChiselPathedStairsComponent)
                settings.Add(("shape.closed", "definition.shape.closed"));
            if (serializedObject.FindProperty("definition.path") != null)
            {
                foreach (var name in new[] { nameof(ChiselPath.closed), nameof(ChiselPath.curveSegments), nameof(ChiselPath.smoothCurves), nameof(ChiselPath.stepDegrees) })
                    settings.Add(("path." + name, "definition.path." + name));
            }
            return settings;
        }

        T Shared<T>() where T : ScriptableObject
        {
            var shared = ScriptableObject.CreateInstance<T>();
            created.Add(shared);
            return shared;
        }

        // what a generator takes from a shared path or shape isn't changed on the generator
        [Test]
        public void WhatASharedOneHas_IsNotShown([Values] bool path)
        {
            ChiselGeneratorComponent generator = path ? Add<ChiselExtrudedShapeComponent>(e => e.definition.path = ThreePointPath())
                                                      : Add<ChiselPathedStairsComponent>(p => p.definition.shape = OpenPath());
            var editor   = (ChiselNodeEditorBase)Editor.CreateEditor(generator);
            created.Add(editor);
            var settings = path ? new[] { "path.closed", "path.curveSegments", "path.smoothCurves", "path.stepDegrees" } : new[] { "shape.closed" };
            foreach (var setting in settings)
                Assert.That(editor.ShowsInScene(setting), Is.True, $"{setting}, its own");

            if (path)
            {
                var shared = Shared<ChiselPathAsset>();
                shared.Path = ThreePointPath();
                ((IChiselUsesPath)generator).SharedPath = shared;
            } else
            {
                var shared = Shared<ChiselShapeAsset>();
                shared.Shape = OpenPath();
                ((IChiselUsesShape)generator).SharedShape = shared;
            }
            foreach (var setting in settings)
                Assert.That(editor.ShowsInScene(setting), Is.False, $"{setting}, shared");
            Assert.That(editor.ShowsInScene(path ? nameof(ChiselExtrudedShape.twistedSidePieces) : "stairs.stepHeight"), Is.True, "a setting that isn't in it");
        }

        // it has all there is to set of a path: a way round, a curve and a straight part that rolls
        static ChiselPath ThreePointPath()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0.5f, 0, 1)), new ChiselPathPoint(new Vector3(0.5f, 0, 4)) });
            path.segments[0].SetTangent(1, new Vector3(0, 0, 0.5f));
            path.segments[2].roll = 120;
            path.curveSegments = 12;
            path.stepDegrees   = 30;
            return path;
        }

        static bool HasHandle(ChiselNodeEditorBase editor, string setting) => editor.HasHandle(setting);

        // not left out by the editor, nor by the attributes of the setting itself. The pathed stairs' guard rails are drawn
        // without those, as they are declared for linear stairs
        static bool IsShown(ChiselNodeEditorBase editor, string setting, string path)
        {
            if (!editor.ShowsInScene(setting))
                return false;
            return editor is ChiselPathedStairsEditor || EditorGUI.GetPropertyHeight(editor.serializedObject.FindProperty(path), true) > 0;
        }

        static bool AnyValueChanges(ChiselGeneratorComponent generator, string path, string before)
        {
            var start = EditorJsonUtility.ToJson(generator);
            using var serializedObject = new SerializedObject(generator);
            var property = serializedObject.FindProperty(path);
            var values   = property.propertyType switch
            {
                SerializedPropertyType.Enum    => property.enumNames.Length,
                SerializedPropertyType.Boolean => 2,
                _                              => 4
            };
            var number  = property.propertyType == SerializedPropertyType.Integer ? property.intValue : 0;
            var value   = property.propertyType == SerializedPropertyType.Float ? property.floatValue : 0;
            var changed = false;
            for (int i = 0; i < values && !changed; i++)
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Enum:    property.enumValueIndex = i; break;
                    case SerializedPropertyType.Boolean: property.boolValue = i == 1; break;
                    case SerializedPropertyType.Integer: property.intValue = number + new[] { 1, 2, -1, 1 - number }[i]; break;
                    case SerializedPropertyType.Float:   property.floatValue = value + new[] { 0.03f, 7, -0.01f, 0.5f }[i]; break;
                    default: Assert.Fail($"{path} is a {property.propertyType}"); break;
                }
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
                generator.OnValidate();
                Update();
                changed = BrushesOf(generator) != before;
            }
            EditorJsonUtility.FromJsonOverwrite(start, generator);
            generator.OnValidate();
            Update();
            Assert.That(BrushesOf(generator), Is.EqualTo(before), $"as it was, after changing {path}");
            return changed;
        }

        [Test]
        public void ItIsShown_WhileAGeneratorIsEdited()
        {
            var overlay  = new ChiselGeneratorSettingsOverlay();
            var cylinder = Add<ChiselCylinderComponent>();
            ToolManager.SetActiveTool<ChiselEditGeneratorTool>();
            Assert.That(overlay.visible, Is.False, "nothing selected");

            Selection.activeGameObject = cylinder.gameObject;
            ActiveEditorTracker.sharedTracker.ForceRebuild();
            Assert.That(overlay.visible, Is.True, "a generator selected");
            Assert.That(ChiselGeneratorSettingsOverlay.EditorInUse().target, Is.EqualTo(cylinder));

            ToolManager.SetActiveTool<ChiselPlacementTool>();
            Assert.That(overlay.visible, Is.False, "with another tool");
            ToolManager.SetActiveTool<ChiselEditGeneratorTool>();

            Selection.activeGameObject = model.gameObject;
            ActiveEditorTracker.sharedTracker.ForceRebuild();
            Assert.That(overlay.visible, Is.False, "a model selected");
        }

        sealed class SettingsWindow : EditorWindow
        {
            public Action draw;
            const float kLabelWidth = 135;
            void OnGUI()
            {
                EditorGUIUtility.labelWidth = kLabelWidth;
                draw?.Invoke();
            }

            const float kTop = 2, kRow = 20;

            // in the row of icons above the settings, which these numbers of buttons fill from its left to its right end: on
            // one of the buttons of one of the settings
            public void ClickIcon(int[] buttons, int setting, int button)
            {
                const float kMargin = 3, kSize = ToggleFlagsPropertyDrawer.Styles.kButtonSize;
                var gap = (position.width - 2 * kMargin - buttons.Sum() * kSize) / (buttons.Length - 1);
                var x   = kMargin + setting * gap + (buttons.Take(setting).Sum() + button + 0.5f) * kSize;
                ClickAt(new Vector2(x, kTop + 0.5f * kRow));
            }

            // the row with the convert button is the last one, under that many others; the button is at the start of the
            // row's field, after its Operation label
            public void ClickConvert(int rowsAbove)
            {
                const float kMargin = 3, kHalfButton = 0.5f * ToggleFlagsPropertyDrawer.Styles.kButtonSize;
                ClickAt(new Vector2(kMargin + kLabelWidth + kHalfButton, kTop + rowsAbove * kRow + 14));
            }

            // the one at the left end of the row of icons
            public void ClickFirstIcon() { ClickAt(new Vector2(20, kTop + 0.5f * kRow)); }

            void ClickAt(Vector2 at)
            {
                SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = at });
                SendEvent(new Event { type = EventType.MouseUp,   button = 0, clickCount = 1, mousePosition = at });
            }
        }

        SettingsWindow Show(ChiselGeneratorComponent generator)
        {
            var editor = (ChiselNodeEditorBase)Editor.CreateEditor(generator);
            created.Add(editor);
            return Show(() => { if (editor) editor.SceneSettingsGUI(); });
        }

        SettingsWindow Show(Action draw)
        {
            var window = ScriptableObject.CreateInstance<SettingsWindow>();
            created.Add(window);
            window.draw     = draw;
            window.position = new Rect(100, 100, 300, 200);
            window.ShowUtility();
            Undo.IncrementCurrentGroup();
            return window;
        }

        // of a cylinder's type, its outline, whether it fits to its bounds, and its smoothing
        static readonly int[] kCylinderIcons = { 3, 2, 1, 2 };

        // The buttons of its type and its outline change the cylinder in the scene, and that can be undone
        [Test]
        public void AClickOnAButton_ChangesTheGenerator()
        {
            var cylinder = Add<ChiselCylinderComponent>();
            var before   = BrushesOf(cylinder);
            var window   = Show(cylinder);

            // its type, its outline and its smoothing
            window.ClickIcon(kCylinderIcons, setting: 0, button: 1);
            Update();
            Assert.That(cylinder.definition.settings.type, Is.EqualTo(CylinderShapeType.Cone));
            Assert.That(BrushesOf(cylinder), Is.Not.EqualTo(before), "its brushes");
            Undo.PerformUndo();
            Update();
            Assert.That(cylinder.definition.settings.type, Is.EqualTo(CylinderShapeType.Cylinder), "undone");
            Assert.That(BrushesOf(cylinder), Is.EqualTo(before), "its brushes, undone");

            window.ClickIcon(kCylinderIcons, setting: 1, button: 1);
            Assert.That(cylinder.definition.settings.isElliptical, Is.True, "elliptical");
            window.ClickIcon(kCylinderIcons, setting: 1, button: 0);
            Assert.That(cylinder.definition.settings.isElliptical, Is.False, "round");

            window.ClickIcon(kCylinderIcons, setting: 2, button: 0);
            Assert.That(cylinder.definition.settings.fitToBounds, Is.False, "not fitted");
            window.ClickIcon(kCylinderIcons, setting: 2, button: 0);
            Assert.That(cylinder.definition.settings.fitToBounds, Is.True, "fitted");
        }

        [Test]
        public void AClickOnASmoothingButton_ChangesHowTheFacesAreShaded()
        {
            var cylinder = Add<ChiselCylinderComponent>();
            var window   = Show(cylinder);
            Assert.That(cylinder.Smoothing, Is.EqualTo(Smoothing.Smoothed));

            // the last ones
            window.ClickIcon(kCylinderIcons, setting: 3, button: 1);
            Assert.That(cylinder.Smoothing, Is.EqualTo(Smoothing.Unsmoothed), "the right one");
            window.ClickIcon(kCylinderIcons, setting: 3, button: 0);
            Assert.That(cylinder.Smoothing, Is.EqualTo(Smoothing.Smoothed), "the left one");
            Undo.PerformUndo();
            Assert.That(cylinder.Smoothing, Is.EqualTo(Smoothing.Unsmoothed), "undone");
        }

        // A setting only some shapes have is shown with the other icons, and leaves no empty row where it would be
        [Test]
        public void AConditionalSettingWithIcons_IsWithTheOthers()
        {
            var hemisphere = Add<ChiselHemisphereComponent>();
            var window     = Show(hemisphere);

            // its shape, its texture layout and its smoothing
            var icons = new[] { 2, 2, 2 };
            window.ClickIcon(icons, setting: 2, button: 1);
            Assert.That(hemisphere.Smoothing, Is.EqualTo(Smoothing.Unsmoothed));
            window.ClickIcon(icons, setting: 1, button: 1);
            Assert.That(hemisphere.definition.settings.textureLayout, Is.EqualTo(DomeLayout.FromAbove));
            // the icons, its segments, whether its texture fits, and the contents
            window.ClickConvert(rowsAbove: 5);
            Assert.That(hemisphere == null, Is.True, "converted");
        }

        // the uvs of everything drawn of the model
        List<Vector2> UVsDrawn()
        {
            var all = new List<Vector2>();
            var uvs = new List<Vector2>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh || !filter.TryGetComponent<MeshRenderer>(out _))
                    continue;
                filter.sharedMesh.GetUVs(0, uvs);
                all.AddRange(uvs);
            }
            return all;
        }

        // How the texture fits on a sphere is not in its brushes, it is seen in the meshes that are drawn
        [Test]
        public void FitTexture_ChangesTheMeshesDrawn([Values] bool dome, [Values] SphereShape shape)
        {
            ChiselGeneratorComponent generator = dome ? Add<ChiselHemisphereComponent>(h => h.definition.settings.shape = shape)
                                                      : Add<ChiselSphereComponent>(s => s.definition.settings.shape = shape);
            var before = UVsDrawn();
            Assert.That(before, Is.Not.Empty);

            using var serializedObject = new SerializedObject(generator);
            var property = serializedObject.FindProperty("definition.settings.fitTexture");
            property.boolValue = false;
            serializedObject.ApplyModifiedProperties();
            Update();
            Assert.That(UVsDrawn(), Is.Not.EqualTo(before));
        }

        [Test]
        public void TheConvertButton_TurnsTheGeneratorIntoABrush()
        {
            var cylinder   = Add<ChiselCylinderComponent>();
            var gameObject = cylinder.gameObject;
            // the row of icons, its sides and the contents
            Show(cylinder).ClickConvert(rowsAbove: 3);
            Assert.That(cylinder == null, Is.True, "the generator");
            Assert.That(gameObject.GetComponent<ChiselBrushComponent>(), Is.Not.Null);
        }

        // A box's placement options have one button for it, left of the others, that turns it on and off again
        [Test]
        public void TheCreateAsBrushButton_TurnsItOnAndOff()
        {
            var tool = ScriptableObject.CreateInstance<ChiselBoxPlacementTool>();
            created.Add(tool);
            using var settings = new SerializedObject(tool);
            var window = Show(() =>
            {
                settings.Update();
                ChiselIconRows.Group(() =>
                {
                    ChiselIconRows.PropertyField(settings.FindProperty("createAsBrush"));
                    ChiselIconRows.PropertyField(settings.FindProperty(nameof(ChiselBoxPlacementTool.placement)));
                });
                settings.ApplyModifiedPropertiesWithoutUndo();
            });

            window.ClickFirstIcon();
            Assert.That(tool.CreateAsBrush, Is.True, "on");
            window.ClickFirstIcon();
            Assert.That(tool.CreateAsBrush, Is.False, "off");
        }

        // Every generator's settings are drawn
        [Test]
        public void ItDraws_ForEveryGenerator([ValueSource(nameof(Generators))] string name)
        {
            var editor = (ChiselNodeEditorBase)Editor.CreateEditor(Array.Find(kGenerators, g => g.name == name).add(this));
            created.Add(editor);
            GUIEventWindow.Run(new Event { type = EventType.Layout }, editor.SceneSettingsGUI);
        }
    }
}
