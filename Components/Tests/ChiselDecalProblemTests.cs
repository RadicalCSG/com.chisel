using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A decal set so that it draws nothing is warned about, and found by its outline (DecalsDrawingNothing)
    [TestFixture]
    public sealed class ChiselDecalProblemTests
    {
        readonly List<Object> created = new();
        Material material;

        [SetUp]
        public void SetUp()
        {
            material = new Material(Shader.Find("Standard")) { name = "DecalProblemMaterial" };
            created.Add(material);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            ChiselDecalManager.Update();
        }

        static readonly Vector2[] kSquare   = { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        static readonly Vector2[] kBowTie   = { new(0, 0), new(1, 1), new(1, 0), new(0, 1) };
        static readonly Vector2[] kOnALine  = { new(0, 0), new(1, 0), new(3, 0), new(2, 0) };
        static readonly Vector2[] kConcave  = { new(0, 0), new(2, 0), new(2, 2), new(1, 0.5f), new(0, 2) };
        // a corner on another edge
        static readonly Vector2[] kTouching = { new(0, 0), new(2, 0), new(1, 2), new(1, 0), new(0, 2) };
        // the same, from another corner: the edge with the touching corner comes before the edge it touches
        static readonly Vector2[] kTouchingTurned = { new(1, 0), new(0, 2), new(0, 0), new(2, 0), new(1, 2) };

        static Curve2D ShapeOf(Vector2[] corners) => new(System.Array.ConvertAll(corners, corner => new CurveControlPoint2D(corner)));

        static ChiselPolygonShape Check(Vector2[] corners) => ChiselPolygonShapes.Check(ShapeOf(corners), 8, out _);

        [Test]
        public void AShape_IsCheckedForCoveringAnything()
        {
            Assert.That(Check(kSquare),         Is.EqualTo(ChiselPolygonShape.Valid));
            Assert.That(Check(kConcave),        Is.EqualTo(ChiselPolygonShape.Valid));
            Assert.That(Check(kTouching),       Is.EqualTo(ChiselPolygonShape.Valid), "touching itself");
            Assert.That(Check(kTouchingTurned), Is.EqualTo(ChiselPolygonShape.Valid), "touching itself, turned");
            Assert.That(Check(kBowTie),         Is.EqualTo(ChiselPolygonShape.Valid), "crossing itself, it covers both loops");
            Assert.That(Check(new[] { new Vector2(0, 0), new Vector2(1, 0) }), Is.EqualTo(ChiselPolygonShape.TooFewCorners));
            Assert.That(Check(kOnALine),        Is.EqualTo(ChiselPolygonShape.NoArea));
            var cutAway = ShapeOf(kSquare).WithOutline(ShapeOf(kSquare).controlPoints, ShapeOperation.Subtractive);
            Assert.That(ChiselPolygonShapes.Check(cutAway, 8, out _), Is.EqualTo(ChiselPolygonShape.NoArea), "all of it cut away");
        }

        // its box is round its curves too, not only its points
        [Test]
        public void AShapesBounds_AreRoundWhatItCovers()
        {
            var shape = ShapeOf(kSquare).WithOutline(ShapeOf(new Vector2[] { new(3, 1), new(4, 1), new(4, 3) }).controlPoints, ShapeOperation.Additive, ShapeSymmetry.Horizontal);
            ChiselPolygonShapes.Check(shape, 8, out var bounds);
            Assert.That(bounds, Is.EqualTo(Rect.MinMaxRect(-4, 0, 4, 3)));
        }

        sealed class Warnings : IChiselMessageHandler
        {
            public readonly List<string> messages = new();
            public MessageDestination Destination => MessageDestination.Hierarchy;
            public void SetTitle(string name, Object reference) { }
            public void Warning(string message, System.Action buttonAction, string buttonText) { messages.Add(message); }
            public void Warning(string message) { messages.Add(message); }
        }

        static List<string> WarningsOf(ChiselDecalBaseComponent decal)
        {
            var warnings = new Warnings();
            decal.GetMessages(warnings);
            return warnings.messages;
        }

        T Decal<T>(string name) where T : ChiselDecalBaseComponent
        {
            var gameObject = new GameObject(name);
            created.Add(gameObject);
            var decal = gameObject.AddComponent<T>();
            decal.Material = material;
            return decal;
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            ChiselDecalManager.Update();
        }

        static void AssertDrawsNothing(ChiselDecalBaseComponent decal, bool expected, string because)
        {
            Update();
            Assert.That(decal.DrawsNothing, Is.EqualTo(expected), because);
            Assert.That(ChiselDecalManager.DecalsDrawingNothing, expected ? Has.Member(decal) : Has.No.Member(decal), because);
        }

        [Test]
        public void ADecalWithoutAMaterial_DrawsNothing()
        {
            var decal = Decal<ChiselDecalComponent>("Decal");
            AssertDrawsNothing(decal, false, "with a material");
            Assert.That(WarningsOf(decal), Is.Empty);

            decal.Material = null;
            AssertDrawsNothing(decal, true, "without");
            Assert.That(WarningsOf(decal), Is.EqualTo(new[] { ChiselDecalBaseComponent.kNoMaterialMessage }));
        }

        // as the CSG decides it (DecalVolume): every side, its depth too, larger than its smallest, either way
        [Test]
        public void ADecalWithASideTooSmall_DrawsNothing()
        {
            var decal = Decal<ChiselDecalComponent>("Decal");
            decal.Size = new Vector3(1, 0, 1);
            AssertDrawsNothing(decal, true, "no height");
            Assert.That(WarningsOf(decal), Is.EqualTo(new[] { ChiselDecalBaseComponent.kNoSizeMessage }));

            decal.Size = new Vector3(0, 1, 1);
            AssertDrawsNothing(decal, true, "no width");
            decal.Size = new Vector3(1, 1, 0);
            AssertDrawsNothing(decal, true, "no depth");
            decal.Size = new Vector3(1, 1, 1e-5f);
            AssertDrawsNothing(decal, true, "too little depth");
            decal.Size = new Vector3(1, 1, float.NaN);
            AssertDrawsNothing(decal, true, "not a number");
            decal.Size = new Vector3(-1, 1, 1);
            AssertDrawsNothing(decal, false, "turned round");

            // its other sides too, though it lays its image on every surface it reaches
            decal.Projection = ChiselDecalProjection.Omni;
            decal.Size = new Vector3(0, 0, 1);
            AssertDrawsNothing(decal, true, "omni");
        }

        [Test]
        public void APolygonDecalWithoutDepthOrTooSmall_DrawsNothing()
        {
            var brush = new GameObject("Brush").AddComponent<ChiselBoxComponent>();
            created.Add(brush.gameObject);
            var decal = Decal<ChiselPolygonDecalComponent>("Polygon Decal");
            decal.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = brush, surfaceIndex = 0 } });
            decal.SetPolygon(kSquare);
            AssertDrawsNothing(decal, false, "a square");

            decal.Size = new Vector3(1, 1, 0);
            AssertDrawsNothing(decal, true, "no depth");
            Assert.That(WarningsOf(decal), Is.EqualTo(new[] { ChiselDecalBaseComponent.kNoSizeMessage }));

            // its box is its outline's, whatever its size says
            decal.Size = new Vector3(0, 0, 0.04f);
            AssertDrawsNothing(decal, false, "its outline's size");
            decal.SetPolygon(new[] { new Vector2(0, 0), new Vector2(1e-5f, 0), new Vector2(1e-5f, 1e-5f) });
            AssertDrawsNothing(decal, true, "a tiny outline");
            Assert.That(WarningsOf(decal), Is.EqualTo(new[] { ChiselDecalBaseComponent.kNoSizeMessage }));
        }

        [Test]
        public void APolygonDecalWithABadShape_DrawsNothing()
        {
            var brush = new GameObject("Brush").AddComponent<ChiselBoxComponent>();
            created.Add(brush.gameObject);
            var decal = Decal<ChiselPolygonDecalComponent>("Polygon Decal");
            decal.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = brush, surfaceIndex = 0 } });

            decal.SetPolygon(kSquare);
            AssertDrawsNothing(decal, false, "a square");
            Assert.That(WarningsOf(decal), Is.Empty);

            decal.SetPolygon(kBowTie);
            AssertDrawsNothing(decal, false, "a bow tie");
            Assert.That(WarningsOf(decal), Is.Empty);

            decal.SetPolygon(kOnALine);
            AssertDrawsNothing(decal, true, "on a line");
            Assert.That(WarningsOf(decal), Is.EqualTo(new[] { ChiselPolygonDecalComponent.kNoAreaMessage }));

            decal.SetPolygon(new[] { Vector2.zero });
            AssertDrawsNothing(decal, true, "one corner");
            Assert.That(WarningsOf(decal), Is.EqualTo(new[] { ChiselPolygonDecalComponent.kNoPolygonMessage }));

            decal.SetPolygon(kSquare);
            decal.SetTargets(null);
            AssertDrawsNothing(decal, true, "on no surface");
        }

        // a brush deleted changes the hierarchy, but not the decal
        [Test]
        public void APolygonDecalWhoseBrushIsDeleted_DrawsNothing()
        {
            var brush = new GameObject("Brush").AddComponent<ChiselBoxComponent>();
            created.Add(brush.gameObject);
            var decal = Decal<ChiselPolygonDecalComponent>("Polygon Decal");
            decal.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = brush, surfaceIndex = 0 } });
            decal.SetPolygon(kSquare);
            AssertDrawsNothing(decal, false, "on its brush");

            Object.DestroyImmediate(brush.gameObject);
            ChiselDecalManager.HierarchyChanged();
            AssertDrawsNothing(decal, true, "its brush deleted");
        }

        ChiselModelComponent Model()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            return model;
        }

        static ChiselBoxComponent Box(ChiselModelComponent model, Vector3 min, Vector3 max)
        {
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.Max = Vector3.one * 1e4f;
            box.Min = min;
            box.Max = max;
            return box;
        }

        // its surface whose outward normal is this one
        static ChiselDecalSurfaceTarget SurfaceFacing(ChiselBoxComponent box, Vector3 normal)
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

        // a wall standing on a floor: the trim on the floor's top and the wall's side, where they meet
        ChiselDecalComponent TrimWhereAWallStands(out ChiselBoxComponent wall)
        {
            var model = Model();
            var floor = Box(model, new Vector3(-2, -1, -2), new Vector3(2, 0, 2));
            wall = Box(model, new Vector3(1, 0, -2), new Vector3(2, 2, 2));
            var trim = Decal<ChiselDecalComponent>("Trim");
            trim.transform.SetParent(model.transform, false);
            trim.Shape = ChiselDecalShape.Trim;
            trim.Size  = new Vector3(1, 0.5f, 1);
            trim.SetTargets(new[] { SurfaceFacing(floor, Vector3.up), SurfaceFacing(wall, Vector3.left) });
            return trim;
        }

        // its surfaces move, which nothing tells the decal
        [Test]
        public void ATrimWhoseSurfacesStopMeeting_DrawsNothing()
        {
            var trim = TrimWhereAWallStands(out var wall);
            AssertDrawsNothing(trim, false, "the wall on the floor");
            Assert.That(WarningsOf(trim), Is.Empty);

            wall.Max = new Vector3(2, 3, 2);
            wall.Min = new Vector3(1, 1, -2);
            AssertDrawsNothing(trim, true, "the wall lifted off the floor");
            Assert.That(WarningsOf(trim), Is.EqualTo(new[] { ChiselDecalComponent.kTrimNoEdgeMessage }));

            // without a material it isn't looked at: what was found isn't kept
            var material = trim.Material;
            trim.Material = null;
            Update();
            Assert.That(WarningsOf(trim), Is.EqualTo(new[] { ChiselDecalBaseComponent.kNoMaterialMessage }), "without a material");
            trim.Material = material;

            wall.Min = new Vector3(1, 0, -2);
            wall.Max = new Vector3(2, 2, 2);
            AssertDrawsNothing(trim, false, "put back");
        }

        [Test]
        public void ATrimWithoutTwoSurfaces_DrawsNothing()
        {
            var trim = Decal<ChiselDecalComponent>("Trim");
            trim.Shape = ChiselDecalShape.Trim;
            AssertDrawsNothing(trim, true, "on no surfaces");
            Assert.That(WarningsOf(trim), Is.EqualTo(new[] { ChiselDecalComponent.kTrimNeedsTwoMessage }));
        }

        // a trim's depth comes from its height
        [Test]
        public void ATrimWithoutLengthOrHeight_DrawsNothing()
        {
            var trim = TrimWhereAWallStands(out _);
            trim.Size = new Vector3(1, 0.5f, 0);
            AssertDrawsNothing(trim, false, "no depth");

            trim.Size = new Vector3(1, 0, 1);
            AssertDrawsNothing(trim, true, "no height");
            Assert.That(WarningsOf(trim), Is.EqualTo(new[] { ChiselDecalBaseComponent.kNoSizeMessage }), "only that: its surfaces meet");
            trim.Size = new Vector3(0, 0.5f, 1);
            AssertDrawsNothing(trim, true, "no length");
        }

        // the shape changed in the inspector or by an undo, which goes through OnValidate, is checked again
        [Test]
        public void APolygonChangedInPlace_IsCheckedAgain()
        {
            var decal = Decal<ChiselPolygonDecalComponent>("Polygon Decal");
            decal.SetPolygon(kSquare);
            Assert.That(decal.Validity, Is.EqualTo(ChiselPolygonShape.Valid));

            using (var serialized = new UnityEditor.SerializedObject(decal))
            {
                var points = serialized.FindProperty(ChiselPolygonDecalComponent.kShapeName).FindPropertyRelative(nameof(Curve2D.controlPoints));
                for (int i = 0; i < kOnALine.Length; i++)
                    points.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(CurveControlPoint2D.position)).vector2Value = kOnALine[i];
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            Assert.That(decal.Validity, Is.EqualTo(ChiselPolygonShape.NoArea));
        }
    }
}
