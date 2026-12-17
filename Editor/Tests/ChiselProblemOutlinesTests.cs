using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A generator with a problem is drawn always, so it can be found: one that does nothing in the problem color, one of
    // which nothing is left in the removed color, one that makes no shape as its settings describe it
    [TestFixture]
    public sealed class ChiselProblemOutlinesTests
    {
        readonly List<Object> created = new();
        int undoGroup;
        bool showedSubtractive, showedIntersecting;
        TestPreferences preferences;
        Object[] selection;
        ChiselModelComponent model;

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup          = Undo.GetCurrentGroup();
            showedSubtractive  = ChiselEditorSettings.ShowSubtractiveOutlines;
            showedIntersecting = ChiselEditorSettings.ShowIntersectingOutlines;
            preferences        = new TestPreferences();
            selection          = Selection.objects;
            Selection.objects  = new Object[0];
            ChiselCarvingOutlines.Show(CSGOperationType.Subtractive,  false);
            ChiselCarvingOutlines.Show(CSGOperationType.Intersecting, false);
            ChiselColors.ProblemOutline.Value = new Color(0.9f, 0.1f, 0.2f, 1);
            ChiselColors.RemovedOutline.Value = new Color(0.9f, 0.5f, 0.1f, 1);

            model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = selection;
            Undo.RevertAllDownToGroup(undoGroup);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            Update();
            ChiselCarvingOutlines.Show(CSGOperationType.Subtractive,  showedSubtractive);
            ChiselCarvingOutlines.Show(CSGOperationType.Intersecting, showedIntersecting);
            preferences?.Dispose();
            ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow();
        }

        void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            if (model && ChiselTreeLookup.Value.HasTree(model.Node))
                ChiselTreeLookup.Value[model.Node].lastJobHandle.Complete();
        }

        T Generator<T>(string name, Transform parent, Vector3 position) where T : ChiselGeneratorComponent
        {
            var generator = new GameObject(name).AddComponent<T>();
            generator.transform.SetParent(parent, false);
            generator.transform.localPosition = position;
            return generator;
        }

        ChiselBoxComponent Box(string name, Vector3 position, CSGOperationType operation, float size = 1)
        {
            var box = Generator<ChiselBoxComponent>(name, model.transform, position);
            box.transform.localScale = Vector3.one * size;
            box.Operation = operation;
            return box;
        }

        void Refresh()
        {
            Update();
            ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow();
        }

        // only what Chisel itself notices, as in a scene view
        void RefreshWhatChanged()
        {
            Update();
            ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow(all: false);
        }

        static void AssertDrawn(ChiselGeneratorComponent generator, Color expected)
        {
            var renderer = ChiselOutlineRenderer.Instance;
            var brushes  = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            Assert.That(brushes, Is.Not.Empty, generator.name);
            foreach (var brush in brushes)
            {
                Assert.That(renderer.TryGetOutlineColor(brush, out var color, out _), Is.True, generator.name);
                Assert.That((Vector4)color, Is.EqualTo((Vector4)expected), generator.name + ": its color");
            }
        }

        static void AssertNoProblemDrawn(ChiselGeneratorComponent generator)
        {
            var renderer = ChiselOutlineRenderer.Instance;
            var brushes  = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            foreach (var brush in brushes)
                Assert.That(renderer.HasOutline(brush), Is.False, generator.name + ": an outline");
        }

        [Test]
        public void ACuttingGeneratorThatTouchesNothing_IsDrawnInTheProblemColor([Values(CSGOperationType.Subtractive, CSGOperationType.Intersecting)] CSGOperationType operation)
        {
            var solid   = Box("Solid",   Vector3.zero, CSGOperationType.Additive);
            var cutting = Box("Cutting", new Vector3(10, 0, 0), operation);
            Refresh();

            AssertDrawn(cutting, ColorManager.ProblemOutlineColor);
            // an intersecting generator that touches nothing removes all before it
            if (operation == CSGOperationType.Intersecting)
                AssertDrawn(solid, ColorManager.RemovedOutlineColor);
            else
                AssertNoProblemDrawn(solid);

            cutting.transform.localPosition = new Vector3(0.5f, 0, 0);
            ChiselNodeHierarchyManager.NotifyTransformationChanged(new HashSet<ChiselNodeComponent> { cutting });
            Refresh();
            AssertNoProblemDrawn(cutting);
            AssertNoProblemDrawn(solid);
        }

        // as a subtractive generator, a generator in a subtractive composite cuts what is before it
        [Test]
        public void AGeneratorInASubtractiveCompositeThatTouchesNothing_IsDrawnInTheProblemColor()
        {
            Box("Solid", Vector3.zero, CSGOperationType.Additive);
            var composite = new GameObject("Subtractive Composite").AddComponent<ChiselCompositeComponent>();
            composite.transform.SetParent(model.transform, false);
            composite.Operation = CSGOperationType.Subtractive;
            var inComposite = Generator<ChiselBoxComponent>("In Composite", composite.transform, new Vector3(10, 0, 0));
            Refresh();

            Assert.That(inComposite.Problem, Is.EqualTo(ChiselShapeProblem.CutsNothing));
            AssertDrawn(inComposite, ColorManager.ProblemOutlineColor);
        }

        [Test]
        public void AGeneratorOfWhichNothingIsLeft_IsDrawnInTheRemovedColor()
        {
            var covered  = Box("Covered",  Vector3.zero, CSGOperationType.Additive);
            var covering = Box("Covering", new Vector3(-0.5f, -0.5f, -0.5f), CSGOperationType.Additive, 2);
            Refresh();

            AssertDrawn(covered, ColorManager.RemovedOutlineColor);
            AssertNoProblemDrawn(covering);
        }

        // whether it is selected or not, so a selected one is still seen to have a problem
        [Test]
        public void ASelectedGeneratorWithAProblem_IsDrawnInTheProblemColor()
        {
            Box("Solid", Vector3.zero, CSGOperationType.Additive);
            var cutting = Box("Cutting", new Vector3(10, 0, 0), CSGOperationType.Subtractive);
            Selection.objects = new Object[] { cutting.gameObject };
            Refresh();

            AssertDrawn(cutting, ColorManager.ProblemOutlineColor);
        }

        // the lines a generator without a shape is drawn with, as a box around them in the world
        static Bounds DrawnShapeless(ChiselGeneratorComponent generator)
        {
            var lines = new List<Vector3>();
            Assert.That(ChiselOutlineRenderer.Instance.TryGetShapelessLines(generator, lines), Is.True, generator.name + " isn't drawn");
            Assert.That(lines, Is.Not.Empty, generator.name);
            var bounds = new Bounds(lines[0], Vector3.zero);
            foreach (var point in lines)
                bounds.Encapsulate(point);
            return bounds;
        }

        [Test]
        public void AGeneratorThatMakesNoShape_IsDrawnAsItsSettingsDescribeIt()
        {
            var shape = Generator<ChiselExtrudedShapeComponent>("Shape", model.transform, Vector3.zero);
            Refresh();
            Assert.That(ChiselOutlineRenderer.Instance.TryGetShapelessLines(shape, null), Is.False, "it has a shape");

            // selected or not, and whatever shape it had before
            Selection.objects = new Object[] { shape.gameObject };
            Refresh();
            MakeFlat(shape, length: 2);
            Refresh();
            Assert.That(DrawnShapeless(shape).size.x, Is.EqualTo(2).Within(0.001f));

            Selection.objects = new Object[0];
            Refresh();
            MakeFlat(shape, length: 5);
            RefreshWhatChanged();
            Assert.That(DrawnShapeless(shape).size.x, Is.EqualTo(5).Within(0.001f), "as it was before its settings changed");

            shape.definition.Reset();
            shape.OnValidate();
            Refresh();
            Assert.That(ChiselOutlineRenderer.Instance.TryGetShapelessLines(shape, null), Is.False, "it has a shape again");
        }

        [Test]
        public void AGeneratorThatMakesNoShape_IsDrawnWhereItsShapeWouldBe()
        {
            var parent = new GameObject("Parent");
            parent.transform.SetParent(model.transform, false);
            parent.transform.localPosition = new Vector3(0, 10, 0);
            var shape = Generator<ChiselExtrudedShapeComponent>("Flat", parent.transform, new Vector3(100, 0, 0));
            shape.transform.localScale = new Vector3(2, 1, 1);
            MakeFlat(shape, length: 3);
            shape.PivotOffset = new Vector3(1, 0, 0);
            Refresh();
            var bounds = DrawnShapeless(shape);
            Assert.That(bounds.min.x, Is.EqualTo(102).Within(0.001f));
            Assert.That(bounds.max.x, Is.EqualTo(108).Within(0.001f));
            Assert.That(bounds.center.y, Is.EqualTo(10).Within(5.0f));
        }

        [Test]
        public void GeneratorsThatMakeNoShape_EachHaveTheirOwnLines()
        {
            var first  = Generator<ChiselExtrudedShapeComponent>("First",  model.transform, Vector3.zero);
            var second = Generator<ChiselExtrudedShapeComponent>("Second", model.transform, Vector3.zero);
            MakeFlat(first,  length: 2);
            MakeFlat(second, length: 4);
            Refresh();
            Assert.That(DrawnShapeless(first).size.x,  Is.EqualTo(2).Within(0.001f));
            Assert.That(DrawnShapeless(second).size.x, Is.EqualTo(4).Within(0.001f));
        }

        // it can still be found then
        [Test]
        public void AGeneratorWhoseSettingsDescribeNothing_IsDrawnAsABox()
        {
            var shape = Generator<ChiselExtrudedShapeComponent>("Nothing", model.transform, Vector3.zero);
            shape.definition.shape = new Curve2D(new CurveControlPoint2D[0]);
            shape.OnValidate();
            Refresh();
            var bounds = DrawnShapeless(shape);
            Assert.That(bounds.min, Is.EqualTo(Vector3.zero));
            Assert.That(bounds.max, Is.EqualTo(Vector3.one));
        }

        ChiselBoxComponent MinMaxBox(string name, Vector3 min, Vector3 max)
        {
            var box = Generator<ChiselBoxComponent>(name, model.transform, Vector3.zero);
            box.Max = Vector3.one * 1e4f;
            box.Min = min;
            box.Max = max;
            return box;
        }

        ChiselDecalSurfaceTarget SurfaceFacing(ChiselBoxComponent box, Vector3 normal)
        {
            Update();
            var brush = (CSGTreeBrush)box.TopTreeNode;
            ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (Vector3.Dot(((Vector3)mesh.localPlanes[p].xyz).normalized, normal) > 0.999f)
                    return new ChiselDecalSurfaceTarget { brush = box, surfaceIndex = mesh.polygons[p].descriptionIndex };
            }
            Assert.Fail($"the box has no surface facing {normal}");
            return default;
        }

        // what it still has: its halves without a material, its edge without a size, its surfaces when they don't meet,
        // where it is when it isn't on two
        [Test]
        public void ATrimThatDrawsNothing_IsOutlinedByWhatItStillHas()
        {
            var floor = MinMaxBox("Floor", new Vector3(-2, -1, -2), new Vector3(2, 0, 2));
            var wall  = MinMaxBox("Wall",  new Vector3(1, 0, -2),  new Vector3(2, 2, 2));
            var trim  = new GameObject("Trim").AddComponent<ChiselDecalComponent>();
            trim.transform.SetParent(model.transform, false);
            trim.Shape = ChiselDecalShape.Trim;
            trim.Size  = new Vector3(1, 0.5f, 1);
            trim.SetTargets(new[] { SurfaceFacing(floor, Vector3.up), SurfaceFacing(wall, Vector3.left) });
            Refresh();
            ChiselDecalManager.Update();

            Assert.That(ChiselDecalManager.DecalsDrawingNothing, Has.Member(trim), "without a material");
            Assert.That(ChiselDecalGizmos.TrimProblemOutlineOf(trim), Is.EqualTo(ChiselDecalGizmos.TrimProblemOutline.Halves));

            trim.Size = new Vector3(1, 0, 1);
            Assert.That(ChiselDecalGizmos.TrimProblemOutlineOf(trim), Is.EqualTo(ChiselDecalGizmos.TrimProblemOutline.Edge));

            wall.Max = new Vector3(2, 3, 2);
            wall.Min = new Vector3(1, 1, -2);
            Refresh();
            Assert.That(ChiselDecalGizmos.TrimProblemOutlineOf(trim), Is.EqualTo(ChiselDecalGizmos.TrimProblemOutline.Surfaces));

            trim.SetTargets(null);
            Assert.That(ChiselDecalGizmos.TrimProblemOutlineOf(trim), Is.EqualTo(ChiselDecalGizmos.TrimProblemOutline.Marker));
        }

        static void MakeFlat(ChiselExtrudedShapeComponent shape, float length)
        {
            shape.definition.shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(1, 0), new CurveControlPoint2D(length, 0));
            shape.OnValidate();
        }
    }
}
