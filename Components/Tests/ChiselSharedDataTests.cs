using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // Generators that take their 2D shape or path from a shared asset or component: changing it changes them all,
    // changing it through one of them too, and each keeps the surfaces of its sides
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselSharedDataTests
    {
        readonly List<Object> created = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
                if (item) Object.DestroyImmediate(item);
            created.Clear();
            SceneLeftClean.Restore(remembered);
        }

        T Keep<T>(T item) where T : Object { created.Add(item); return item; }

        T Make<T>() where T : Component => Keep(new GameObject("__ChiselSharedDataTests " + typeof(T).Name)).AddComponent<T>();

        Object SharedShape(bool asset) => asset ? Keep(ScriptableObject.CreateInstance<ChiselShapeAsset>()) : Make<ChiselShapeComponent>();

        Object SharedPath(bool asset) => asset ? Keep(ScriptableObject.CreateInstance<ChiselPathAsset>()) : Make<ChiselPathComponent>();

        static Curve2D Triangle() => new(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(3, 0), new CurveControlPoint2D(0, 3));

        static Curve2D TriangleWithAPoint(Curve2D triangle) => triangle.WithPointOnSide(0, new Vector2(1, -1), out _);

        // the inspector's help button opens the documentation, as it does for Chisel's generators
        [TestCase(typeof(ChiselShapeAsset),     "2D Shape")]
        [TestCase(typeof(ChiselShapeComponent), "2D Shape")]
        [TestCase(typeof(ChiselPathAsset),      "Path")]
        [TestCase(typeof(ChiselPathComponent),  "Path")]
        public void ASharedType_LinksToItsDocumentation(System.Type type, string page)
        {
            var help = (HelpURLAttribute)System.Attribute.GetCustomAttribute(type, typeof(HelpURLAttribute));
            Assert.That(help?.URL, Is.EqualTo(ChiselNodeComponent.kDocumentationBaseURL + page + ChiselNodeComponent.kDocumentationExtension));
        }

        static readonly System.Type[] s_ShapeUsers = { typeof(ChiselExtrudedShapeComponent), typeof(ChiselRevolvedShapeComponent), typeof(ChiselPathedStairsComponent) };

        static IEnumerable<TestCaseData> ShapeUsers()
        {
            foreach (var type in s_ShapeUsers)
                foreach (var asset in new[] { true, false })
                    yield return new TestCaseData(type, asset).SetName($"{{m}}({type.Name}, {(asset ? "asset" : "component")})");
        }

        ChiselGeneratorComponent User(System.Type type, Object shared)
        {
            var generator = (ChiselGeneratorComponent)Keep(new GameObject("__ChiselSharedDataTests " + type.Name)).AddComponent(type);
            ((IChiselUsesShape)generator).SharedShape = shared;
            return generator;
        }

        static Vector2[] Positions(Curve2D shape) => System.Array.ConvertAll(shape.controlPoints, point => point.position);

        static Curve2D ShapeOf(Object generator) => ((IChiselUsesShape)generator).Shape;

        [TestCaseSource(nameof(ShapeUsers))]
        public void ASharedShape_IsTheShapeOfEveryGeneratorUsingIt(System.Type type, bool asset)
        {
            var shared = SharedShape(asset);
            ((IChiselSharedShape)shared).Shape = Triangle();
            var first  = User(type, shared);
            var second = User(type, shared);
            var other  = User(type, null);
            var before = other.GetDefinitionInputHash();

            Assert.That(Positions(ShapeOf(first)), Is.EqualTo(Positions(Triangle())), "taken when it is set");

            var firstHash = first.GetDefinitionInputHash();
            ((IChiselSharedShape)shared).Shape = TriangleWithAPoint(Triangle());

            Assert.That(Positions(ShapeOf(first)),  Is.EqualTo(Positions(TriangleWithAPoint(Triangle()))), "the first");
            Assert.That(Positions(ShapeOf(second)), Is.EqualTo(Positions(TriangleWithAPoint(Triangle()))), "the second");
            Assert.That(first.GetDefinitionInputHash(), Is.Not.EqualTo(firstHash), "built again");
            Assert.That(other.GetDefinitionInputHash(), Is.EqualTo(before), "a generator with its own shape is left alone");
        }

        [TestCaseSource(nameof(ShapeUsers))]
        public void ChangedThroughAGenerator_TheSharedShapeAndItsOtherUsersChange(System.Type type, bool asset)
        {
            var shared = SharedShape(asset);
            ((IChiselSharedShape)shared).Shape = Triangle();
            var first  = User(type, shared);
            var second = User(type, shared);

            ((IChiselUsesShape)first).Shape = TriangleWithAPoint(ShapeOf(first));

            var expected = Positions(TriangleWithAPoint(Triangle()));
            Assert.That(Positions(((IChiselSharedShape)shared).Shape), Is.EqualTo(expected), "the shared shape");
            Assert.That(Positions(ShapeOf(first)),  Is.EqualTo(expected), "the generator it was changed through");
            Assert.That(Positions(ShapeOf(second)), Is.EqualTo(expected), "the other one");
        }

        // a generator closes the shape it takes: an open one stays open for the others
        [Test]
        public void AnOpenSharedShape_ChangedThroughAGeneratorThatClosesIt_StaysOpen()
        {
            var shared = SharedShape(asset: true);
            ((IChiselSharedShape)shared).Shape = new Curve2D(false, Triangle().controlPoints);
            var extruded = User(typeof(ChiselExtrudedShapeComponent), shared);
            var stairs   = User(typeof(ChiselPathedStairsComponent), shared);
            Assert.That(ShapeOf(extruded).closed, Is.True);

            ((IChiselUsesShape)extruded).Shape = TriangleWithAPoint(ShapeOf(extruded));

            Assert.That(((IChiselSharedShape)shared).Shape.closed, Is.False);
            Assert.That(ShapeOf(stairs).closed, Is.False);
        }

        [Test]
        public void GeneratorsUsingASharedShape_DoNotShareItsMemory()
        {
            var shared = SharedShape(asset: true);
            var first  = User(typeof(ChiselExtrudedShapeComponent), shared);
            var second = User(typeof(ChiselExtrudedShapeComponent), shared);
            var shape  = ((IChiselSharedShape)shared).Shape;
            Assert.That(ShapeOf(first), Is.Not.SameAs(shape));
            Assert.That(ShapeOf(first).controlPoints, Is.Not.SameAs(shape.controlPoints));
            Assert.That(ShapeOf(first).controlPoints, Is.Not.SameAs(ShapeOf(second).controlPoints));
        }

        Material[] MaterialPerSurface(ChiselGeneratorComponent generator)
        {
            var surfaces  = generator.SurfaceDefinition.surfaces;
            var materials = new Material[surfaces.Length];
            for (int s = 0; s < surfaces.Length; s++)
                surfaces[s].SetMaterial(materials[s] = Keep(new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "surface " + s }));
            return materials;
        }

        static Material[] MaterialsOf(ChiselGeneratorComponent generator) =>
            System.Array.ConvertAll(generator.SurfaceDefinition.surfaces, surface => surface.RenderMaterial);

        [Test]
        public void APointTakenOutOfASharedShape_EveryUserKeepsItsOwnMaterialsOnTheSidesLeft([Values] bool asset)
        {
            var shared = SharedShape(asset);
            var square = ((IChiselSharedShape)shared).Shape;
            var users  = new[] { User(typeof(ChiselExtrudedShapeComponent), shared), User(typeof(ChiselRevolvedShapeComponent), shared) };
            var before = System.Array.ConvertAll(users, MaterialPerSurface);

            ((IChiselSharedShape)shared).Shape = square.WithoutPoints(new[] { 1 });

            for (int u = 0; u < users.Length; u++)
                Assert.That(MaterialsOf(users[u]), Is.EqualTo(new[] { before[u][0], before[u][1], before[u][2], before[u][4], before[u][5] }), users[u].name);
        }

        // as when the scene it is in wasn't open when the shape was changed
        [Test]
        public void ChangedWhileAGeneratorIsDisabled_ItHasTheShapeAndItsMaterialsWhenEnabled([Values] bool asset)
        {
            var shared    = SharedShape(asset);
            var square    = ((IChiselSharedShape)shared).Shape;
            var generator = User(typeof(ChiselExtrudedShapeComponent), shared);
            var before    = MaterialPerSurface(generator);

            generator.gameObject.SetActive(false);
            ((IChiselSharedShape)shared).Shape = square.WithoutPoints(new[] { 1 });
            Assert.That(ShapeOf(generator).controlPoints.Length, Is.EqualTo(4), "left as it is while disabled");
            generator.gameObject.SetActive(true);
            ChiselNodeHierarchyManager.Update();

            Assert.That(ShapeOf(generator).controlPoints.Length, Is.EqualTo(3));
            Assert.That(MaterialsOf(generator), Is.EqualTo(new[] { before[0], before[1], before[2], before[4], before[5] }));
        }

        [Test]
        public void WhenTheSharedShapeIsGone_TheGeneratorKeepsTheShape([Values] bool asset)
        {
            var shared = SharedShape(asset);
            ((IChiselSharedShape)shared).Shape = Triangle();
            var generator = User(typeof(ChiselExtrudedShapeComponent), shared);

            Object.DestroyImmediate(shared is Component component ? component.gameObject : shared);
            generator.OnValidate();

            Assert.That(Positions(ShapeOf(generator)), Is.EqualTo(Positions(Triangle())));
        }

        [Test]
        public void NoLongerShared_TheGeneratorKeepsTheShapeAndIsOnItsOwn([Values] bool asset)
        {
            var shared = SharedShape(asset);
            ((IChiselSharedShape)shared).Shape = Triangle();
            var generator = User(typeof(ChiselExtrudedShapeComponent), shared);

            ((IChiselUsesShape)generator).SharedShape = null;
            Assert.That(Positions(ShapeOf(generator)), Is.EqualTo(Positions(Triangle())), "kept");

            ((IChiselUsesShape)generator).Shape = TriangleWithAPoint(Triangle());
            Assert.That(((IChiselSharedShape)shared).Shape.controlPoints.Length, Is.EqualTo(3), "the shared one is left alone");
            ((IChiselSharedShape)shared).Shape = Triangle();
            Assert.That(ShapeOf(generator).controlPoints.Length, Is.EqualTo(4), "and leaves it alone");
        }

        [Test]
        public void SomethingThatIsNoShape_IsNotTakenAsOne()
        {
            var generator = User(typeof(ChiselExtrudedShapeComponent), SharedPath(asset: true));
            Assert.That(((IChiselUsesShape)generator).SharedShape, Is.Null);
        }

        [Test]
        public void ASharedPath_IsThePathOfEveryGeneratorUsingIt_AndIsChangedThroughThem([Values] bool asset)
        {
            var shared = SharedPath(asset);
            var first  = Make<ChiselExtrudedShapeComponent>();
            var second = Make<ChiselExtrudedShapeComponent>();
            first.SharedPath  = shared;
            second.SharedPath = shared;

            var path = new ChiselPath(ChiselPath.Default);
            path.segments[1].position = new Vector3(0, 5, 2);
            ((IChiselSharedPath)shared).Path = path;
            Assert.That(first.Path.segments[1].position,  Is.EqualTo(new Vector3(0, 5, 2)), "the first");
            Assert.That(second.Path.segments[1].position, Is.EqualTo(new Vector3(0, 5, 2)), "the second");

            path = new ChiselPath(first.Path);
            path.segments[1].position = new Vector3(0, 7, 0);
            first.Path = path;
            Assert.That(((IChiselSharedPath)shared).Path.segments[1].position, Is.EqualTo(new Vector3(0, 7, 0)), "the shared path");
            Assert.That(second.Path.segments[1].position, Is.EqualTo(new Vector3(0, 7, 0)), "the second, changed through the first");
            Assert.That(second.Path.segments, Is.Not.SameAs(first.Path.segments));
        }

#if UNITY_EDITOR
        // a side's surface goes with its point: undo has to bring it back on every generator, whichever of the objects
        // Unity takes back first
        [Test]
        public void APointTakenOutThroughAGenerator_Undone_EveryUserHasItsMaterialsBack([Values] bool asset, [Values] bool throughTheLast)
        {
            var shared = SharedShape(asset);
            var square = ((IChiselSharedShape)shared).Shape;
            var users  = new[] { User(typeof(ChiselExtrudedShapeComponent), shared), User(typeof(ChiselRevolvedShapeComponent), shared), User(typeof(ChiselExtrudedShapeComponent), shared) };
            var before = System.Array.ConvertAll(users, MaterialPerSurface);
            var edited = users[throughTheLast ? users.Length - 1 : 0];

            UnityEditor.Undo.IncrementCurrentGroup();
            Assert.That(ChiselSharedData.TryRecord(shared, edited, "Removed a point"), Is.True);
            ((IChiselUsesShape)edited).Shape = ShapeOf(edited).WithoutPoints(new[] { 1 });
            UnityEditor.Undo.FlushUndoRecordObjects();
            foreach (var user in users)
                Assert.That(user.SurfaceDefinition.surfaces.Length, Is.EqualTo(5), "taken out");

            UnityEditor.Undo.PerformUndo();
            try
            {
                Assert.That(Positions(((IChiselSharedShape)shared).Shape), Is.EqualTo(Positions(square)), "the shared shape");
                for (int u = 0; u < users.Length; u++)
                {
                    Assert.That(Positions(ShapeOf(users[u])), Is.EqualTo(Positions(square)), $"user {u}'s shape");
                    Assert.That(MaterialsOf(users[u]), Is.EqualTo(before[u]), $"user {u}'s materials");
                }
            }
            finally
            {
                foreach (var user in users)
                    UnityEditor.Undo.ClearUndo(user);
                UnityEditor.Undo.ClearUndo(shared);
            }
        }
#endif
    }
}
