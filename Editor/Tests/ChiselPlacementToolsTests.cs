using System.Linq;

using Chisel.Components;
using Chisel.Core;
using Chisel.Core.Tests;

using NUnit.Framework;

using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Every generator can be drawn with the create tool
    public sealed class ChiselPlacementToolsTests
    {
        static System.Type ComponentOf(ChiselPlacementToolInstance tool)
        {
            var arguments = tool.GetType().GetGenericArguments();
            return arguments.Length == 3 ? arguments[2] : null;
        }

        [Test]
        public void EveryGenerator_HasAPlacementTool()
        {
            var drawn   = ChiselGeneratorManager.s_GeneratorModes.Select(ComponentOf).ToHashSet();
            var missing = TypeCache.GetTypesDerivedFrom<ChiselGeneratorComponent>()
                                   .Where(type => !type.IsAbstract && type.GetGenericBaseClass(typeof(ChiselNodeGeneratorComponent<>)) != null)
                                   .Where(type => type != typeof(ChiselBrushComponent))     // a brush is made from another generator
                                   .Where(type => !drawn.Contains(type))
                                   .Select(type => type.Name)
                                   .ToArray();
            Assert.That(missing, Is.Empty, "can't be drawn");
        }

        // without an icon a button shows a short name and the full name as its tooltip
        [Test]
        public void WithoutAnIcon_ButtonHasShortNameAndFullTooltip()
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.FirstOrDefault(mode => mode.ToolName == ChiselRevolvedShapeDefinition.kNodeTypeName);
            Assert.That(tool, Is.Not.Null);
            var content = tool.ContentWithoutIcon;
            Assert.That(content.text,    Is.EqualTo("RS"));
            Assert.That(content.tooltip, Does.StartWith(ChiselRevolvedShapeDefinition.kNodeTypeName));
        }

        // its tooltip shows the key it's bound to now, whatever it was rebound to
        [Test]
        public void Tooltip_ShowsCurrentShortcut()
        {
            foreach (var tool in ChiselGeneratorManager.s_GeneratorModes)
            {
                var key = ChiselGeneratorShortcuts.KeyOf(tool.ToolName);
                Assert.That(key, Is.Not.Empty, $"{tool.ToolName} has no key");
                Assert.That(tool.Content.tooltip, Is.EqualTo($"{tool.ToolName} ({key})"));
            }
        }

        [Test]
        public void ShortName_IsInitialsOrFirstLetters()
        {
            Assert.That(ChiselPlacementToolInstance.ShortName("Pathed Stairs"), Is.EqualTo("PS"));
            Assert.That(ChiselPlacementToolInstance.ShortName("Stadium"),       Is.EqualTo("St"));
            Assert.That(ChiselPlacementToolInstance.ShortName("Box"),           Is.EqualTo("Bo"));
        }

        static ChiselModelComponent Model(bool subtractiveWorkflow)
        {
            var model = new GameObject("placement test").AddComponent<ChiselModelComponent>();
            model.renderSettings.subtractiveWorkflow = subtractiveWorkflow;
            return model;
        }

        // pulled out of a surface a shape adds to the model, pushed into it it cuts
        [Test]
        public void DrawnOnASurface_PulledOutAdds_PushedInCuts()
        {
            var model = Model(subtractiveWorkflow: false);
            try
            {
                Assert.That(ChiselPlacementToolInstance.DrawnOperation( 1, model), Is.EqualTo(CSGOperationType.Additive));
                Assert.That(ChiselPlacementToolInstance.DrawnOperation(-1, model), Is.EqualTo(CSGOperationType.Subtractive));
            }
            finally { Object.DestroyImmediate(model.gameObject); }
        }

        // with the subtractive workflow the brushes are the empty space: pulled out of a room's surface a shape cuts (a
        // pillar), pushed into it it adds (a pit)
        [Test]
        public void DrawnOnASubtractiveWorkflowSurface_PulledOutCuts_PushedInAdds()
        {
            var model = Model(subtractiveWorkflow: true);
            try
            {
                Assert.That(ChiselPlacementToolInstance.DrawnOperation( 1, model), Is.EqualTo(CSGOperationType.Subtractive));
                Assert.That(ChiselPlacementToolInstance.DrawnOperation(-1, model), Is.EqualTo(CSGOperationType.Additive));
            }
            finally { Object.DestroyImmediate(model.gameObject); }
        }

        // drawn on the grid, away from any model, a shape adds whichever way it is drawn
        [Test]
        public void DrawnOnTheGrid_Adds()
        {
            Assert.That(ChiselPlacementToolInstance.DrawnOperation( 1, null), Is.EqualTo(CSGOperationType.Additive));
            Assert.That(ChiselPlacementToolInstance.DrawnOperation(-1, null), Is.EqualTo(CSGOperationType.Additive));
        }

        // a box made straight away from where it is placed (the last box placed again) gets the operation it is drawn with:
        // pushed into the surface it cuts, as a box dragged into it does
        [TestCase( 1, CSGOperationType.Additive)]
        [TestCase(-1, CSGOperationType.Subtractive)]
        public void ABoxMadeAtOnce_GetsTheOperationItIsDrawnWith(float height, CSGOperationType expected)
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ChiselBoxPlacementTool, ChiselBoxDefinition, ChiselBoxComponent>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "the box's create tool");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = Model(subtractiveWorkflow: false);
            ChiselNodeGeneratorComponent<ChiselBoxDefinition> box = null;
            try
            {
                var bounds = new Bounds(new Vector3(0, height * 0.5f, 0), new Vector3(2, height, 2));

                box = tool.Create(Matrix4x4.identity, bounds, height, model, PlacementFlags.None);

                Assert.That(box, Is.Not.Null);
                Assert.That(box.Operation, Is.EqualTo(expected));
            }
            finally
            {
                if (box) Object.DestroyImmediate(box.gameObject);
                Object.DestroyImmediate(model.gameObject);
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        // a drawn shape has the operation it is drawn with when it is made, not first when its height is next dragged
        [TestCase( 1, false, CSGOperationType.Additive)]
        [TestCase(-1, false, CSGOperationType.Subtractive)]
        [TestCase( 1, true,  CSGOperationType.Subtractive)]
        [TestCase(-1, true,  CSGOperationType.Additive)]
        public void ADrawnShape_HasTheOperationItIsDrawnWithFromTheStart(float height, bool subtractiveWorkflow, CSGOperationType expected)
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselShapePlacementToolInstance<ChiselExtrudedShapePlacementTool, ChiselExtrudedShapeDefinition, ChiselExtrudedShapeComponent>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "Free Draw");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = Model(subtractiveWorkflow);
            Undo.IncrementCurrentGroup();
            try
            {
                var shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(0, 2), new CurveControlPoint2D(2, 2), new CurveControlPoint2D(2, 0));

                var drawn = tool.Create(Matrix4x4.identity, shape, height, model);

                Assert.That(drawn, Is.Not.Null);
                Assert.That(drawn.Operation, Is.EqualTo(expected));
            }
            finally
            {
                // takes the shape back out of the undo history too, or a later redo makes it again
                tool.StopDrawing();
                Object.DestroyImmediate(model.gameObject);
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        // the outline shown while it's placed is where the generator is that is made, also of one built around its middle,
        // drawn up, pushed down or from its middle
        [Test]
        public void ATorus_IsMadeInTheOutlineShown([Values(3f, -3f)] float height, [Values] bool fromMiddle)
        {
            AssertIsMadeInItsOutline<ChiselTorusPlacementTool, ChiselTorusDefinition, ChiselTorusComponent>(height, fromMiddle);
        }

        [Test]
        public void ASphere_IsMadeInTheOutlineShown([Values(3f, -3f)] float height, [Values] bool fromMiddle)
        {
            AssertIsMadeInItsOutline<ChiselSpherePlacementTool, ChiselSphereDefinition, ChiselSphereComponent>(height, fromMiddle);
        }

        // a cube sphere too, which is drawn from its own lines
        [Test]
        public void ACubeSphere_IsMadeInTheOutlineShown([Values(3f, -3f)] float height, [Values] bool fromMiddle)
        {
            AssertIsMadeInItsOutline<ChiselSpherePlacementTool, ChiselSphereDefinition, ChiselSphereComponent>(height, fromMiddle, tool => tool.options.settings.shape = SphereShape.CubeSphere);
        }

        // options: set on the create tool's options and on the tool painting, and taken back after
        static void AssertIsMadeInItsOutline<ToolDefinition, Definition, Component>(float height, bool fromMiddle, System.Action<ToolDefinition> options = null)
            where ToolDefinition : ChiselBoundsPlacementTool<Definition>
            where Definition     : IChiselNodeGenerator, new()
            where Component      : ChiselNodeGeneratorComponent<Definition>
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ToolDefinition, Definition, Component>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "its create tool");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = Model(subtractiveWorkflow: false);
            var toolDefinition = ScriptableObject.CreateInstance<ToolDefinition>();
            var optionsBefore  = EditorJsonUtility.ToJson(tool.PlacementToolDefinition);
            options?.Invoke(toolDefinition);
            options?.Invoke(tool.PlacementToolDefinition);
            Undo.IncrementCurrentGroup();
            try
            {
                var frame  = Matrix4x4.TRS(new Vector3(5, 2, -3), Quaternion.Euler(30, 40, 0), Vector3.one);
                var bounds = new Bounds(fromMiddle ? Vector3.zero : new Vector3(0, height * 0.5f, 0), new Vector3(8, height, 8));
                var shown  = new Chisel.Core.Tests.FakeChiselHandles { matrix = frame };
                toolDefinition.Paint(shown, bounds);

                var made   = tool.Create(frame, bounds, height, model, fromMiddle ? PlacementFlags.GenerateFromCenterY : PlacementFlags.None);
                var edited = new Chisel.Core.Tests.FakeChiselHandles { matrix = made.transform.localToWorldMatrix };
                made.definition.OnEdit(edited);

                var expected = Around(edited.outlines);
                var outline  = Around(shown.outlines);
                Assert.That(Vector3.Distance(outline.center, expected.center), Is.LessThan(1e-3f), $"{outline} shown, {expected} made");
                Assert.That(Vector3.Distance(outline.size,   expected.size),   Is.LessThan(1e-3f), $"{outline} shown, {expected} made");
            }
            finally
            {
                EditorJsonUtility.FromJsonOverwrite(optionsBefore, tool.PlacementToolDefinition);
                Object.DestroyImmediate(toolDefinition);
                tool.StopDrawing();
                Object.DestroyImmediate(model.gameObject);
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        static Bounds Around(System.Collections.Generic.List<(Vector3 from, Vector3 to)> lines)
        {
            Assert.That(lines, Is.Not.Empty, "an outline");
            var bounds = new Bounds(lines[0].from, Vector3.zero);
            foreach (var (from, to) in lines)
            {
                bounds.Encapsulate(from);
                bounds.Encapsulate(to);
            }
            return bounds;
        }

        static T Tool<T>() where T : ScriptableObject { return ScriptableObject.CreateInstance<T>(); }

        [Test]
        public void Torus_FitsWhatIsDrawn()
        {
            var tool = Tool<ChiselTorusPlacementTool>();
            try
            {
                var definition = new ChiselTorusDefinition();
                definition.Reset();
                tool.OnUpdate(ref definition, new Bounds(new Vector3(0, 0.25f, 0), new Vector3(4, 0.5f, 4)));
                Assert.That(definition.settings.outerDiameter, Is.EqualTo(4));
                Assert.That(definition.settings.tubeHeight,    Is.EqualTo(0.5f));
                Assert.That(definition.settings.tubeWidth,     Is.EqualTo(0.5f));
                Assert.That(definition.settings.isElliptical,  Is.False, "drawn on a square base it is round");
                Assert.That(tool.CenteredOnY, Is.True, "built around its middle, it would sink halfway into what it's drawn on");
            }
            finally { Object.DestroyImmediate(tool); }
        }

        // Drawn on a base that isn't square, a torus is elliptical: as wide and deep as the base
        [Test]
        public void Torus_DrawnOnARectangle_IsElliptical()
        {
            var tool = Tool<ChiselTorusPlacementTool>();
            try
            {
                var definition = new ChiselTorusDefinition();
                definition.Reset();
                tool.OnCreate(ref definition);
                tool.OnUpdate(ref definition, new Bounds(new Vector3(0, 0.25f, 0), new Vector3(4, 0.5f, 2)));
                Assert.That(definition.settings.isElliptical,   Is.True);
                Assert.That(definition.settings.outerDiameter,  Is.EqualTo(4));
                Assert.That(definition.settings.outerDiameterZ, Is.EqualTo(2));
                Assert.That(definition.settings.tubeWidth,      Is.EqualTo(0.5f), "its tube as wide as it is high");
                Assert.That(definition.settings.tubeWidthZ,     Is.EqualTo(0.5f), "both ways");
            }
            finally { Object.DestroyImmediate(tool); }
        }

        // A cylinder is elliptical when its base isn't square, and round when it is
        [TestCase(4, 2, true)]
        [TestCase(3, 3, false)]
        public void Cylinder_IsEllipticalWhenItsBaseIsNotSquare(float width, float depth, bool elliptical)
        {
            var tool = Tool<ChiselCylinderPlacementTool>();
            try
            {
                var definition = new ChiselCylinderDefinition();
                definition.Reset();
                tool.OnCreate(ref definition);
                tool.OnUpdate(ref definition, new Bounds(new Vector3(0, 0.5f, 0), new Vector3(width, 1, depth)));
                Assert.That(definition.settings.isElliptical,    Is.EqualTo(elliptical));
                Assert.That(definition.settings.bottomDiameterX, Is.EqualTo(width));
                Assert.That(definition.settings.bottomDiameterZ, Is.EqualTo(depth));
            }
            finally { Object.DestroyImmediate(tool); }
        }

        static PlacementFlags DefaultFlags<T>() where T : ScriptableObject
        {
            var tool = Tool<T>();
            try { return (PlacementFlags)typeof(T).GetProperty("PlacementFlags").GetValue(tool); }
            finally { Object.DestroyImmediate(tool); }
        }

        // Like the box, their base is drawn as it's dragged, Shift squaring it
        [Test]
        public void RoundGenerators_DrawTheirBaseFree()
        {
            Assert.That(DefaultFlags<ChiselCylinderPlacementTool>()   & PlacementFlags.SameLengthXZ, Is.EqualTo(PlacementFlags.None), "cylinder");
            Assert.That(DefaultFlags<ChiselHemispherePlacementTool>() & PlacementFlags.SameLengthXZ, Is.EqualTo(PlacementFlags.None), "hemisphere");
            Assert.That(DefaultFlags<ChiselSpherePlacementTool>()     & PlacementFlags.SameLengthXZ, Is.EqualTo(PlacementFlags.None), "sphere");
            Assert.That(DefaultFlags<ChiselTorusPlacementTool>()      & PlacementFlags.SameLengthXZ, Is.EqualTo(PlacementFlags.None), "torus");
        }

        // Like the box, a sphere's height is dragged after its base, Shift making it the base's longest side
        [Test]
        public void Sphere_HeightIsDragged()
        {
            Assert.That(DefaultFlags<ChiselSpherePlacementTool>() & (PlacementFlags.HeightEqualsXZ | PlacementFlags.HeightEqualsHalfXZ),
                        Is.EqualTo(PlacementFlags.None));
        }

        // A hemisphere's height is dragged after its base too; Shift makes it round: half its base's longest side
        [Test]
        public void Hemisphere_HeightIsDragged_ShiftMakesItRound()
        {
            Assert.That(DefaultFlags<ChiselHemispherePlacementTool>() & (PlacementFlags.HeightEqualsXZ | PlacementFlags.HeightEqualsHalfXZ),
                        Is.EqualTo(PlacementFlags.None));
            var tool = Tool<ChiselHemispherePlacementTool>();
            try { Assert.That(tool.HeightOfLongestSide, Is.EqualTo(0.5f)); }
            finally { Object.DestroyImmediate(tool); }
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselHemispherePlacementTool>("placement"), Does.EndWith(".v3"),
                        "saved before with its height set by its base, or drawn from its center");
        }

        // Their placement was saved with a square base: it is read under a new name, so the new default is used
        [Test]
        public void RoundGenerators_SavedPlacementFromBefore_IsNotRead()
        {
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselCylinderPlacementTool>("placement"),   Is.Not.EqualTo(typeof(ChiselCylinderPlacementTool).FullName + ".placement"));
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselHemispherePlacementTool>("placement"), Is.Not.EqualTo(typeof(ChiselHemispherePlacementTool).FullName + ".placement"));
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselSpherePlacementTool>("placement"),     Is.Not.EqualTo(typeof(ChiselSpherePlacementTool).FullName + ".placement"));
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselTorusPlacementTool>("placement"),      Is.Not.EqualTo(typeof(ChiselTorusPlacementTool).FullName + ".placement"));
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselBoxPlacementTool>("placement"),        Is.EqualTo(typeof(ChiselBoxPlacementTool).FullName + ".placement"), "the box keeps its own");
        }

        // Like the box, from corner to corner
        [Test]
        public void Stadium_BaseIsDrawnFromCornerToCorner()
        {
            Assert.That(DefaultFlags<ChiselStadiumPlacementTool>(), Is.EqualTo(DefaultFlags<ChiselBoxPlacementTool>()));
        }

        [Test]
        public void Stadium_FitsWhatIsDrawn()
        {
            var tool = Tool<ChiselStadiumPlacementTool>();
            try
            {
                var definition = new ChiselStadiumDefinition();
                definition.Reset();
                tool.OnUpdate(ref definition, new Bounds(new Vector3(0, 1, 0), new Vector3(2, 2, 6)));
                Assert.That(definition.settings.width,        Is.EqualTo(2));
                Assert.That(definition.settings.height,       Is.EqualTo(2));
                Assert.That(definition.settings.length,       Is.EqualTo(6));
                Assert.That(definition.settings.backLength,   Is.EqualTo(1), "its ends are half circles");
                Assert.That(definition.settings.frontLength,  Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(tool); }
        }

        [Test]
        public void RevolvedShape_FitsWhatIsDrawn()
        {
            var shape = ChiselRevolvedShapePlacementTool.FitShape(ChiselRevolvedShapeDefinition.DefaultShape,
                                                                  new Bounds(new Vector3(0, 1.5f, 0), new Vector3(4, 3, 4)));
            var points = shape.controlPoints.Select(point => point.position).ToArray();
            Assert.That(points.Min(p => p.x), Is.EqualTo(-2));
            Assert.That(points.Max(p => p.x), Is.EqualTo(2));
            Assert.That(points.Min(p => p.y), Is.EqualTo(0));
            Assert.That(points.Max(p => p.y), Is.EqualTo(3));
            Assert.That(ChiselRevolvedShapeDefinition.DefaultShape.controlPoints[0].position, Is.EqualTo(new Vector2(-1, -1)), "the default was changed");
        }

        [Test]
        public void PathedStairs_AreAsHighAsDrawn()
        {
            var tool = Tool<ChiselPathedStairsPlacementTool>();
            try
            {
                var definition = new ChiselPathedStairsDefinition();
                definition.Reset();
                var drawn = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4));
                tool.OnCreate(ref definition, drawn);
                tool.OnUpdate(ref definition, 3);
                Assert.That(definition.shape.controlPoints.Length, Is.EqualTo(3));
                Assert.That(definition.settings.stairs.BoundsMin.y, Is.EqualTo(0));
                Assert.That(definition.settings.stairs.BoundsMax.y, Is.EqualTo(3));
            }
            finally { Object.DestroyImmediate(tool); }
        }

        // Drawn over and over at the same place (mouse moves that snap to the same point, repaints), the generator isn't
        // made again; what is drawn, its frame or an option changing, it is. Made again, what is
        // shown and what is made lose the sides marked on them
        [Test]
        public void AGeneratorDrawnAgainUnchanged_IsNotMadeAgain()
        {
            var tool        = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ChiselCylinderPlacementTool, ChiselCylinderDefinition, ChiselCylinderComponent>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "the cylinder's create tool");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = Model(subtractiveWorkflow: false);
            var options     = tool.PlacementToolDefinition.options;
            var sidesBefore = options.settings.sides;
            tool.Reset();
            Undo.IncrementCurrentGroup();
            try
            {
                const int kMarked = 99;
                options.settings.sides = 8;
                var frame  = Matrix4x4.Translate(new Vector3(1, 0, 2));
                var bounds = new Bounds(new Vector3(0, 1, 0), new Vector3(2, 2, 3));
                tool.Draw(frame, bounds, 2, model, PlacementFlags.None);
                Assert.That(tool.DrawnComponent, Is.Not.Null, "made");

                void Mark()
                {
                    tool.DrawnDefinition.settings.sides              = kMarked;
                    tool.DrawnComponent.definition.settings.sides    = kMarked;
                }
                bool MadeAgain()
                {
                    var shown = tool.DrawnDefinition.settings.sides != kMarked;
                    var made  = tool.DrawnComponent.definition.settings.sides != kMarked;
                    Assert.That(made, Is.EqualTo(shown), "what is shown and what is made, alike");
                    return made;
                }

                Mark();
                tool.Draw(frame, bounds, 2, model, PlacementFlags.None);
                tool.Draw(frame, bounds, 2, model, PlacementFlags.None);
                Assert.That(MadeAgain(), Is.False, "unchanged");

                bounds.size = new Vector3(2, 3, 3);
                tool.Draw(frame, bounds, 3, model, PlacementFlags.None);
                Assert.That(MadeAgain(), Is.True, "drawn higher");

                Mark();
                frame = Matrix4x4.Translate(new Vector3(1, 1, 2));
                tool.Draw(frame, bounds, 3, model, PlacementFlags.None);
                Assert.That(MadeAgain(), Is.True, "its frame moved");

                Mark();
                options.settings.sides = 12;
                tool.Draw(frame, bounds, 3, model, PlacementFlags.None);
                Assert.That(MadeAgain(), Is.True, "an option changed");
                Assert.That(tool.DrawnComponent.definition.settings.sides, Is.EqualTo(12));
            }
            finally
            {
                options.settings.sides = sidesBefore;
                tool.StopDrawing();
                Object.DestroyImmediate(model.gameObject);
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        // An option changed while it's drawn changes what is shown and what is made alike: the outline shown is that of
        // the generator made
        [Test]
        public void AnOptionChangedWhileDrawing_ChangesWhatIsShownAndMade()
        {
            var tool        = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ChiselCylinderPlacementTool, ChiselCylinderDefinition, ChiselCylinderComponent>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "the cylinder's create tool");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = Model(subtractiveWorkflow: false);
            var options     = tool.PlacementToolDefinition.options;
            var sidesBefore = options.settings.sides;
            tool.Reset();
            Undo.IncrementCurrentGroup();
            try
            {
                var frame  = Matrix4x4.identity;
                var bounds = new Bounds(new Vector3(0, 1, 0), new Vector3(2, 2, 2));
                options.settings.sides = 8;
                tool.Draw(frame, bounds, 2, model, PlacementFlags.None);
                options.settings.sides = 12;
                tool.Draw(frame, bounds, 2, model, PlacementFlags.None);

                var made  = tool.DrawnComponent;
                var shown = tool.DrawnDefinition;
                Assert.That(made, Is.Not.Null, "made");
                Assert.That(shown, Is.Not.Null, "shown");
                Assert.That(made.definition.settings.sides, Is.EqualTo(12), "made");
                Assert.That(shown.settings.sides, Is.EqualTo(12), "shown");

                var madeLines  = new ChiselOutlineLines();
                var shownLines = new ChiselOutlineLines();
                madeLines.Add(made.definition);
                shownLines.Add(shown);
                Assert.That(shownLines.points, Is.EqualTo(madeLines.points));
            }
            finally
            {
                options.settings.sides = sidesBefore;
                tool.StopDrawing();
                Object.DestroyImmediate(model.gameObject);
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        // the way spiral stairs wind is chosen in the create tool's settings, which show what the tool serializes
        [Test]
        public void SpiralStairs_WindingIsAPlacementSetting()
        {
            var tool = Tool<ChiselSpiralStairsPlacementTool>();
            try
            {
                using var settings = new SerializedObject(tool);
                var winding = settings.FindProperty($"{nameof(ChiselSpiralStairsPlacementTool.options)}.{nameof(ChiselSpiralStairsDefinition.settings)}.{nameof(ChiselSpiralStairs.winding)}");
                Assert.That(winding, Is.Not.Null, "no winding setting");
                Assert.That(winding.propertyType, Is.EqualTo(SerializedPropertyType.Enum));
            }
            finally { Object.DestroyImmediate(tool); }
        }

        // of the generator's settings the create tool's settings show only its options, then the tool's own
        [Test]
        public void ATool_ShowsItsOptionsAndItsOwnSettings()
        {
            var tool = Tool<ChiselCapsulePlacementTool>();
            try
            {
                using var settings = new SerializedObject(tool);
                var shown = new System.Collections.Generic.List<string>();
                ChiselPlacementToolInstance.ForEachShownProperty(settings, ChiselPlacementOptions.OptionsOf(typeof(ChiselCapsuleDefinition)),
                                                                 property => shown.Add(property.propertyPath));
                Assert.That(shown, Is.EqualTo(new[] { "options.settings.sides", "options.settings.topSegments", "options.settings.bottomSegments", "placement" }));
            }
            finally { Object.DestroyImmediate(tool); }
        }

        // every create tool's settings draw, its options among them
        [Test]
        public void ItsSettingsDraw_ForEveryCreateTool()
        {
            foreach (var tool in ChiselGeneratorManager.s_GeneratorModes)
                GUIEventWindow.Run(new Event { type = EventType.Layout }, tool.OnSceneSettingsGUI);
        }

        // an option is saved when its tool is left, under the tool's name and its own, and is back when it's chosen again
        [Test]
        public void AnOption_IsSavedAndLoaded()
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ChiselCapsulePlacementTool, ChiselCapsuleDefinition, ChiselCapsuleComponent>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "the capsule's create tool");
            var key = typeof(ChiselCapsulePlacementTool).FullName + ".sides";
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselCapsulePlacementTool>("sides"),  Is.EqualTo(key));
            Assert.That(ChiselPlacementToolInstance.SettingsNameOf<ChiselCapsulePlacementTool>("height"), Is.Null, "not an option");

            var hadKey      = EditorPrefs.HasKey(key);
            var savedSides  = EditorPrefs.GetInt(key);
            var sidesBefore = tool.PlacementToolDefinition.options.settings.sides;
            try
            {
                tool.PlacementToolDefinition.options.settings.sides = 7;
                tool.OnDeactivate();
                tool.PlacementToolDefinition.options.settings.sides = 3;
                tool.OnActivate();
                Assert.That(tool.PlacementToolDefinition.options.settings.sides, Is.EqualTo(7));
            }
            finally
            {
                tool.PlacementToolDefinition.options.settings.sides = sidesBefore;
                if (hadKey)
                    EditorPrefs.SetInt(key, savedSides);
                else
                    EditorPrefs.DeleteKey(key);
            }
        }
    }
}
