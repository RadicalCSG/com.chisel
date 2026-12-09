using System;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    [TestFixture]
    public class StagedInputHashTests
    {
        GameObject root;
        ChiselModelComponent model;
        ChiselBoxComponent box;
        Material material;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();

            root  = new GameObject("Model");
            model = root.AddComponent<ChiselModelComponent>();
            box   = AddBox("Box", Vector3.zero);
            material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            Update();
        }

        [TearDown]
        public void TearDown()
        {
            if (root)
                UnityEngine.Object.DestroyImmediate(root);
            if (material)
                UnityEngine.Object.DestroyImmediate(material);
            root = null;
            model = null;
            box = null;
            material = null;
            Update();
        }

        ChiselBoxComponent AddBox(string name, Vector3 localPosition)
        {
            var boxObject = new GameObject(name);
            boxObject.transform.SetParent(root.transform, false);
            boxObject.transform.localPosition = localPosition;
            var added = boxObject.AddComponent<ChiselBoxComponent>();
            added.OnValidate();
            return added;
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // What the model's meshes are built from, hashed from the tree that was built
        Hash128 Built() { return ChiselModelManager.GetInputHash(model); }

        // The same question asked of the components instead
        Hash128 FromComponents() { return ChiselStagedInputHashes.GetCSGInputHash(model, ChiselModelManager.SurfaceParameterIdentityMethod); }

        void PushToTree()
        {
            if (!root)
                return;
            foreach (var generator in root.GetComponentsInChildren<ChiselGeneratorComponent>(true))
            {
                ChiselNodeHierarchyManager.UpdateTreeNodeTransformation(generator);
                if (!generator.isActiveAndEnabled)
                    continue;
                generator.ClearHashes();
                generator.UpdateGeneratorNodes();
            }
        }

        /// <summary>Makes the change and requires both hashes to agree whether it changed the input (and, with <paramref name="mustChange"/>, that it did)</summary>
        void AssertBothAgree(string what, Action change, bool mustChange = true)
        {
            var builtBefore      = Built();
            var componentsBefore = FromComponents();
            Assert.That(builtBefore.isValid, Is.True, "the model has nothing built to hash");
            Assert.That(componentsBefore.isValid, Is.True, "the components hashed to nothing");

            change();
            PushToTree();
            Update();

            var builtChanged      = Built() != builtBefore;
            var componentsChanged = FromComponents() != componentsBefore;
            if (builtChanged != componentsChanged)
            {
                Assert.Fail(builtChanged
                    ? $"{what} changed what is built, but the hash taken from the components stayed the same: it misses this input"
                    : $"{what} changed the hash taken from the components, but not what is built: it hashes something that isn't input");
            }
            if (mustChange)
                Assert.That(builtChanged, Is.True, $"{what} is a change of input, but nothing noticed");
        }

        static System.Collections.Generic.IEnumerable<Type> Generators()
        {
            foreach (var type in UnityEditor.TypeCache.GetTypesDerivedFrom<ChiselGeneratorComponent>())
            {
                if (!type.IsAbstract && !type.ContainsGenericParameters && type.Assembly == typeof(ChiselGeneratorComponent).Assembly)
                    yield return type;
            }
        }

        // What a generator builds with, made while it is built, isn't input: a copy as it is loaded, not built yet, hashes
        // the same. Otherwise a saved model never keeps its meshes, and a prefab is stored again at every import
        [TestCaseSource(nameof(Generators))]
        public void AGenerator_HashesTheSame_BuiltAndAsLoaded(Type type)
        {
            var generatorObject = new GameObject(type.Name);
            generatorObject.transform.SetParent(root.transform, false);
            var built = (ChiselGeneratorComponent)generatorObject.AddComponent(type);
            Update();
            Assert.That(built.TopTreeNode.Valid, Is.True, "built");

            var loaded = UnityEngine.Object.Instantiate(generatorObject, root.transform).GetComponent<ChiselGeneratorComponent>();
            Assert.That(loaded.TopTreeNode.Valid, Is.False, "the copy isn't built yet");
            Assert.That(loaded.GetDefinitionInputHash(), Is.EqualTo(built.GetDefinitionInputHash()));
        }

        // The shape and the path a generator is made of are kept outside its settings, and are input all the same
        [Test]
        public void MovingAPointOfTheShape_IsAChange([Values(typeof(ChiselExtrudedShapeComponent), typeof(ChiselRevolvedShapeComponent), typeof(ChiselPathedStairsComponent))] Type type)
        {
            var generator = (ChiselGeneratorComponent)new GameObject(type.Name).AddComponent(type);
            generator.transform.SetParent(root.transform, false);
            var before = generator.GetDefinitionInputHash();
            var shape  = (Curve2D)generator.GetType().GetProperty("Shape").GetValue(generator);
            shape.controlPoints[0].position += new Vector2(0.25f, 0);
            Assert.That(generator.GetDefinitionInputHash(), Is.Not.EqualTo(before));
        }

        // Each generator has a shape of its own: a point of one moved where it is, as the curve handles move it, moves no
        // point of another, nor of the default shape new ones start with
        [Test]
        public void MovingAPointOfTheShape_LeavesOtherGeneratorsShapes([Values(typeof(ChiselExtrudedShapeComponent), typeof(ChiselRevolvedShapeComponent), typeof(ChiselPathedStairsComponent))] Type type)
        {
            Curve2D ShapeOf(ChiselGeneratorComponent generator) => (Curve2D)generator.GetType().GetProperty("Shape").GetValue(generator);
            ChiselGeneratorComponent Add()
            {
                var added = (ChiselGeneratorComponent)new GameObject(type.Name).AddComponent(type);
                added.transform.SetParent(root.transform, false);
                return added;
            }

            var other  = Add();
            var before = ShapeOf(other).controlPoints[0].position;
            var moved  = Add();
            ShapeOf(moved).controlPoints[0].position += new Vector2(0.25f, 0);

            Assert.That(ShapeOf(other).controlPoints[0].position, Is.EqualTo(before), "the other generator's shape");
            Assert.That(ShapeOf(Add()).controlPoints[0].position, Is.EqualTo(before), "a new generator's shape");
        }

        [Test]
        public void MovingAPointOfThePath_IsAChange()
        {
            var generator = new GameObject("Extruded").AddComponent<ChiselExtrudedShapeComponent>();
            generator.transform.SetParent(root.transform, false);
            var before = generator.GetDefinitionInputHash();
            generator.Path.segments[1].position += new Vector3(0.25f, 0, 0);
            Assert.That(generator.GetDefinitionInputHash(), Is.Not.EqualTo(before));
        }

        [Test]
        public void AMovedBrush_IsAChange()
        {
            AssertBothAgree("moving a brush", () => box.transform.localPosition = new Vector3(0.25f, 0, 0));
        }

        // Baking lightmaps lets a chunk split for its lightmap (PrepareSubSections.LightmapSplit)
        [Test]
        public void BakingLightmaps_IsAChange()
        {
            AssertBothAgree("baking the model's lightmaps", () =>
            {
                UnityEditor.GameObjectUtility.SetStaticEditorFlags(model.gameObject, UnityEditor.StaticEditorFlags.ContributeGI);
                model.RenderSettings.receiveGI = ReceiveGI.Lightmaps;
                model.SyncModelSettingsStore();
            });
        }

        [Test]
        public void ARotatedBrush_IsAChange()
        {
            AssertBothAgree("rotating a brush", () => box.transform.localRotation = Quaternion.Euler(0, 30, 0));
        }

        [Test]
        public void AResizedBrush_IsAChange()
        {
            AssertBothAgree("resizing a brush", () =>
            {
                box.definition.settings.Size += new Unity.Mathematics.float3(0.5f, 0, 0);
                box.OnValidate();
            });
        }

        [Test]
        public void ADifferentOperation_IsAChange()
        {
            AssertBothAgree("changing a brush's operation", () => box.Operation = CSGOperationType.Subtractive);
        }

        [Test]
        public void ADifferentPivot_IsAChange()
        {
            AssertBothAgree("moving a brush's pivot", () => box.PivotOffset = new Vector3(0, 0.5f, 0));
        }

        [Test]
        public void ADifferentMaterial_IsAChange()
        {
            AssertBothAgree("giving a surface another material", () => box.SurfaceDefinition.surfaces[0].SetMaterial(material));
        }

        [Test]
        public void ADifferentSurfaceUV_IsAChange()
        {
            AssertBothAgree("moving a surface's UVs", () =>
            {
                var uv0 = box.GetSurfaceUV0(0);
                uv0.U.w += 0.5f;
                box.SetSurfaceUV0(0, uv0);
            });
        }

        [Test]
        public void AnAddedBrush_IsAChange()
        {
            AssertBothAgree("adding a brush", () => AddBox("Second", new Vector3(2, 0, 0)));
        }

        [Test]
        public void ARemovedBrush_IsAChange()
        {
            var second = AddBox("Second", new Vector3(2, 0, 0));
            Update();
            AssertBothAgree("removing a brush", () => UnityEngine.Object.DestroyImmediate(second.gameObject));
        }

        [Test]
        public void ADeactivatedBrush_IsAChange()
        {
            AssertBothAgree("deactivating a brush", () => box.gameObject.SetActive(false));
        }

        [Test]
        public void AReorderedBrush_IsAChange()
        {
            var second = AddBox("Second", new Vector3(2, 0, 0));
            Update();
            AssertBothAgree("reordering two brushes", () => second.transform.SetSiblingIndex(0));
        }

        [Test]
        public void AnAddedDecal_IsAChange()
        {
            AssertBothAgree("adding a decal", () =>
            {
                var decalObject = new GameObject("Decal");
                decalObject.transform.SetParent(root.transform, false);
                decalObject.transform.localPosition = new Vector3(0.5f, 1.0f, 0.5f);
                decalObject.transform.localRotation = Quaternion.Euler(90, 0, 0);
                var decal = decalObject.AddComponent<ChiselDecalComponent>();
                decal.Material = material;
                decal.Size = new Vector3(0.5f, 0.5f, 0.5f);
            });
        }

        [Test]
        public void ADifferentModelSetting_IsAChange()
        {
            AssertBothAgree("changing the model's smoothing angle", () =>
            {
                model.renderSettings.normalSmoothingAngle = 30.0f;
                model.SyncModelSettingsStore();
            });
        }

        [Test]
        public void TheSubtractiveWorkflow_IsAChange()
        {
            AssertBothAgree("turning on the model's subtractive workflow", () =>
            {
                model.renderSettings.subtractiveWorkflow = true;
                model.SyncModelSettingsStore();
            });
        }

        // What a brush is made of is an index into the contents list, and a project may only have the one it starts
        // with, so this only requires the two hashes to agree
        [Test]
        public void DifferentContents_AreNoticedByBoth()
        {
            AssertBothAgree("changing what a brush is made of", () => box.Contents = 0, mustChange: false);
        }

        [Test]
        public void ARenamedObject_IsNotAChange()
        {
            AssertBothAgree("renaming a brush", () => box.gameObject.name = "Renamed", mustChange: false);
            Assert.That(Built(), Is.EqualTo(Built()), "the built hash isn't stable");
        }

        [Test]
        public void AMovedModel_IsNotAChange()
        {
            var before = FromComponents();
            AssertBothAgree("moving the model", () => root.transform.position = new Vector3(10, 20, 30), mustChange: false);
            Assert.That(FromComponents(), Is.EqualTo(before), "moving a model changed what it is built from");
        }

        // The same components hash the same way twice, or nothing above means anything
        [Test]
        public void TheSameComponents_HashTheSame()
        {
            var first = FromComponents();
            Update();
            Assert.That(FromComponents(), Is.EqualTo(first));
            Assert.That(first.isValid, Is.True);
        }
    }
}
