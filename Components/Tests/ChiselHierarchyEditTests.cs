using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    [TestFixture]
    public class ChiselHierarchyEditTests
    {
        // A box of the default size that touches nothing draws two triangles per face
        const int kLoneBox = 12;

        readonly List<GameObject> roots = new();

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
            {
                if (root)
                    Object.DestroyImmediate(root);
            }
            roots.Clear();
            Update();
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselModelComponent Model(string name)
        {
            var root = new GameObject(name);
            roots.Add(root);
            return root.AddComponent<ChiselModelComponent>();
        }

        static GameObject Child(string name, Transform parent, Vector3 localPosition)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.SetParent(parent, false);
            gameObject.transform.localPosition = localPosition;
            return gameObject;
        }

        static GameObject Box(string name, Transform parent, Vector3 localPosition)
        {
            var gameObject = Child(name, parent, localPosition);
            gameObject.AddComponent<ChiselBoxComponent>();
            return gameObject;
        }

        static int RenderedTriangles(ChiselModelComponent model)
        {
            var count = 0;
            if (model.generated == null || model.generated.renderables == null)
                return count;
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null)
                    continue;
                for (int s = 0; s < renderable.sharedMesh.subMeshCount; s++)
                    count += (int)renderable.sharedMesh.GetIndexCount(s) / 3;
            }
            return count;
        }

        // The names of the Chisel children of a GameObject, in scene order
        static string SceneOrder(Transform parent)
        {
            var names = new StringBuilder();
            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (!child.TryGetComponent<ChiselNodeComponent>(out var node) || !node.isActiveAndEnabled)
                    continue;
                names.Append(names.Length > 0 ? "," : "").Append(child.name);
            }
            return names.ToString();
        }

        // The names of the components behind the model's top-level tree nodes, in tree order
        static string TreeOrder(ChiselModelComponent model)
        {
            var names = new StringBuilder();
            var components = model.GetComponentsInChildren<ChiselNodeComponent>(true);
            for (int i = 0; i < model.Node.Count; i++)
            {
                var node = model.Node[i];
                var name = "?";
                foreach (var component in components)
                {
                    if (component != model && component.TopTreeNode == node)
                    {
                        name = component.name;
                        break;
                    }
                }
                names.Append(names.Length > 0 ? "," : "").Append(name);
            }
            return names.ToString();
        }

        class Messages : Chisel.Core.IChiselMessageHandler
        {
            public readonly List<string> warnings = new();
            public Chisel.Core.MessageDestination Destination => Chisel.Core.MessageDestination.Inspector;
            public void SetTitle(string name, Object reference) { }
            public void Warning(string message, System.Action buttonAction, string buttonText) { warnings.Add(message); }
            public void Warning(string message) { warnings.Add(message); }
        }

        [Test]
        public void ANewEmptyModel_HasItsTree_AndSaysItHasNoChildren()
        {
            var model = Model("empty");
            Update();
            Assert.That(model.Node.Valid, Is.True);
            var messages = new Messages();
            model.GetMessages(messages);
            Assert.That(messages.warnings, Has.Count.EqualTo(1));
            Assert.That(messages.warnings[0], Does.Contain("has no children"));

            var box = Box("box", model.transform, Vector3.zero);
            Update();
            messages.warnings.Clear();
            model.GetMessages(messages);
            Assert.That(messages.warnings, Is.Empty);

            Object.DestroyImmediate(box);
            Update();
            model.GetMessages(messages);
            Assert.That(messages.warnings, Has.Count.EqualTo(1), "its brush deleted");
            Assert.That(messages.warnings[0], Does.Contain("has no children"));
        }

        // Generators made of one brush and of several give the same warnings: the ones every generator can have too
        [Test]
        public void EveryKindOfGenerator_SaysWhenItIsInTheDefaultModel([Values(typeof(ChiselBoxComponent), typeof(ChiselSphereComponent), typeof(ChiselCylinderComponent))] System.Type type)
        {
            var root = new GameObject("outside any model");
            roots.Add(root);
            var generator = (ChiselGeneratorComponent)root.AddComponent(type);
            Update();
            var defaultModel = generator.hierarchyItem.Model;
            Assert.That(defaultModel, Is.Not.Null);
            roots.Add(defaultModel.gameObject);
            Assert.That(ChiselModelManager.Instance.IsDefaultModel(defaultModel), Is.True);

            var messages = new Messages();
            generator.GetMessages(messages);
            Assert.That(messages.warnings, Has.Some.Contains("default model"));
        }

        [Test]
        public void DeletingABrush_RebuildsTheBrushItTouched()
        {
            var model = Model("deletion");
            Box("wall", model.transform, Vector3.zero);
            var step = Box("step", model.transform, new Vector3(0.5f, 0.5f, 0.5f));
            Update();
            Assert.That(RenderedTriangles(model), Is.GreaterThan(kLoneBox), "the two boxes draw their union");

            Object.DestroyImmediate(step);
            Update();
            Assert.That(RenderedTriangles(model), Is.EqualTo(kLoneBox));
        }

        // The editor doesn't set the children of a composite that has none left, so after this delete no brush that
        // remains is flagged, and only the update itself can notice the removal
        [Test]
        public void DeletingTheOnlyBrushOfAComposite_RemovesIt()
        {
            var model = Model("composite deletion");
            Box("wall", model.transform, Vector3.zero);
            var steps = Child("steps", model.transform, Vector3.zero);
            steps.AddComponent<ChiselCompositeComponent>();
            var step = Box("step", steps.transform, new Vector3(0.5f, 0.5f, 0.5f));
            Update();
            Assert.That(RenderedTriangles(model), Is.GreaterThan(kLoneBox), "the two boxes draw their union");

            Object.DestroyImmediate(step);
            Update();
            Assert.That(RenderedTriangles(model), Is.EqualTo(kLoneBox));
        }

        // A Chisel parent refreshes its children's sibling indices when they change; a plain GameObject doesn't, so
        // there the tree order relies on the refresh the update does after an insert
        [Test]
        public void InsertingIntoAPlainGroup_KeepsTheSceneOrder()
        {
            var model = Model("plain group");
            var group = Child("group", model.transform, Vector3.zero);
            var p = Box("p", group.transform, Vector3.zero);
            Box("q", group.transform, new Vector3(3, 0, 0));
            Update();
            Assert.That(TreeOrder(model), Is.EqualTo(SceneOrder(group.transform)));

            var r = Box("r", group.transform, new Vector3(6, 0, 0));
            r.transform.SetSiblingIndex(1);
            Update();
            Assert.That(TreeOrder(model), Is.EqualTo(SceneOrder(group.transform)), "a brush inserted in the middle");

            // What Duplicate does: a copy right after the original
            var p2 = Object.Instantiate(p, group.transform);
            p2.name = "p2";
            p2.transform.SetSiblingIndex(1);
            Update();
            Assert.That(TreeOrder(model), Is.EqualTo(SceneOrder(group.transform)), "a duplicated brush");
        }

        // What listens to the hierarchy (the Hierarchy window's rows, the scene's material counts) isn't told of every
        // frame of a drag: a node that only moved is a transformation change
        [Test]
        public void MovingANode_IsATransformationChange_NotAHierarchyChange()
        {
            var model = Model("moved");
            var a = Box("a", model.transform, Vector3.zero);
            var group = Child("group", model.transform, new Vector3(6, 0, 0));
            Update();

            int hierarchy = 0, transformation = 0;
            System.Action onHierarchy = () => hierarchy++, onTransformation = () => transformation++;
            ChiselNodeHierarchyManager.NodeHierarchyModified += onHierarchy;
            ChiselNodeHierarchyManager.TransformationChanged += onTransformation;
            try
            {
                a.transform.position += new Vector3(0, 0, 0.5f);
                ChiselNodeHierarchyManager.UpdateTreeNodeTransformation(a.GetComponent<ChiselNodeComponent>());
                Update();
                Assert.That(transformation, Is.EqualTo(1), "the move is told");
                Assert.That(hierarchy, Is.EqualTo(0), "a move doesn't change the hierarchy");

                Box("b", model.transform, new Vector3(3, 0, 0));
                Update();
                Assert.That(hierarchy, Is.EqualTo(1), "a node added");

                a.transform.SetParent(group.transform, true);
                Update();
                Assert.That(hierarchy, Is.EqualTo(2), "a node given another parent");
            }
            finally
            {
                ChiselNodeHierarchyManager.NodeHierarchyModified -= onHierarchy;
                ChiselNodeHierarchyManager.TransformationChanged -= onTransformation;
            }
        }

        [Test]
        public void ReorderingUnderAModel_KeepsTheSceneOrder()
        {
            var model = Model("reorder");
            Box("a", model.transform, Vector3.zero);
            var b = Box("b", model.transform, new Vector3(3, 0, 0));
            Box("c", model.transform, new Vector3(6, 0, 0));
            Update();

            b.transform.SetSiblingIndex(0);
            Update();
            Assert.That(TreeOrder(model), Is.EqualTo(SceneOrder(model.transform)));
        }

        public enum Edit { OtherPlace, OtherParent, OtherModel, TheObjectBeforeItDeleted, ItsParentMoved }

        // A generator's nodes are made again when its place in the hierarchy changes: the brushes it had go, also when it
        // is made of several. What is in a composite that moves stays
        [Test]
        public void AGeneratorThatMoved_LeavesNoBrushesBehind([Values] Edit edit)
        {
            var model = Model("moved");
            var other = Model("other");
            Box("first", model.transform, new Vector3(9, 0, 0));
            var group = Child("group", model.transform, Vector3.zero);
            group.AddComponent<ChiselCompositeComponent>();
            Box("in the group", group.transform, new Vector3(-9, 0, 0));
            var stairs = Child("stairs", edit == Edit.ItsParentMoved ? group.transform : model.transform, Vector3.zero).AddComponent<ChiselLinearStairsComponent>();
            Update();
            var count = stairs.TopTreeNode.Count;
            Assert.That(count, Is.GreaterThan(1), "stairs of several brushes");
            var references = RegisteredMeshes.References();

            for (int i = 0; i < 2; i++)
            {
                switch (edit)
                {
                    case Edit.OtherPlace:     stairs.transform.SetAsFirstSibling(); break;
                    case Edit.OtherParent:    stairs.transform.SetParent(group.transform, false); break;
                    case Edit.OtherModel:     stairs.transform.SetParent(other.transform, false); break;
                    case Edit.ItsParentMoved: group.transform.SetAsFirstSibling(); break;
                    case Edit.TheObjectBeforeItDeleted:
                        Object.DestroyImmediate(model.transform.Find("first").gameObject);
                        references--;
                        break;
                }
                Update();
                Assert.That(stairs.TopTreeNode.Count, Is.EqualTo(count), "the stairs have their brushes");
                Assert.That(RegisteredMeshes.References(), Is.EqualTo(references), "brushes that still have a mesh");
                if (edit == Edit.TheObjectBeforeItDeleted)
                    break;
                stairs.transform.SetParent(edit == Edit.ItsParentMoved ? group.transform : model.transform, false);
                stairs.transform.SetAsLastSibling();
                group.transform.SetAsLastSibling();
                Update();
                Assert.That(RegisteredMeshes.References(), Is.EqualTo(references), "brushes that still have a mesh, moved back");
            }
        }
    }
}
