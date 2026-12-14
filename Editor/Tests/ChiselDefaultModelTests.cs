using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Nodes outside any model are shown by the default model. It is never the active model, so new shapes aren't put in it
    // and nodes aren't offered to be moved to it
    [TestFixture]
    public sealed class ChiselDefaultModelTests
    {
        GameObject ownObject, defaultObject, made;
        ChiselModelComponent own, defaultModel, previousActiveModel;

        [SetUp]
        public void SetUp()
        {
            previousActiveModel = ChiselModelManager.Instance.ActiveModel;
            ownObject     = new GameObject("Model");
            own           = ownObject.AddComponent<ChiselModelComponent>();
            // the last one in the scene, which is the first place a model is looked for
            defaultObject = new GameObject(ChiselModelManager.kGeneratedDefaultModelName);
            defaultModel  = defaultObject.AddComponent<ChiselModelComponent>();
            Assume.That(defaultModel.IsDefaultModel, Is.True);
            ChiselModelManager.Instance.ActiveModel = own;
        }

        [TearDown]
        public void TearDown()
        {
            if (made) Object.DestroyImmediate(made);
            Object.DestroyImmediate(defaultObject);
            Object.DestroyImmediate(ownObject);
            if (previousActiveModel)
                ChiselModelManager.Instance.ActiveModel = previousActiveModel;
        }

        [Test]
        public void MadeActive_TheModelBeforeItStaysActive()
        {
            ChiselModelManager.Instance.ActiveModel = defaultModel;
            Assert.That(ChiselModelManager.Instance.ActiveModel, Is.SameAs(own));
        }

        [Test]
        public void IsNotFoundAsTheModelOfAScene()
        {
            Assert.That(ChiselModelManager.Instance.FindModelInScene(defaultObject.scene), Is.SameAs(own));
        }

        // A composite made from the GameObject menu on an object outside any model gets a model of its own, as a generator does
        [Test]
        public void ACompositeMadeFromTheMenuOutsideAnyModel_GetsAModelOfItsOwn()
        {
            made = new GameObject("outside any model");
            var composite = ChiselNodeEditorBase.MenuCreateComposite(new UnityEditor.MenuCommand(made), CSGOperationType.Subtractive);
            Assert.That(composite, Is.Not.Null);
            Assert.That(composite.Operation, Is.EqualTo(CSGOperationType.Subtractive));
            var model = composite.transform.parent ? composite.transform.parent.GetComponent<ChiselModelComponent>() : null;
            Assert.That(model, Is.Not.Null, "not under a model of its own");
            Assert.That(model.IsDefaultModel, Is.False);
            Assert.That(model.transform.parent, Is.SameAs(made.transform), "made where the menu was used");
            Assert.That(ChiselModelManager.Instance.ActiveModel, Is.SameAs(model));
        }

        // nothing can be added to the default model itself; beside the shape it is drawn on, it can cut into it
        [Test]
        public void AShapeDrawnOnOneOutsideAnyModel_IsMadeOutsideAnyModelToo()
        {
            defaultObject.hideFlags = defaultObject.transform.hideFlags = HideFlags.NotEditable;
            Assert.That(Draw(defaultModel).parent == null, Is.True);
        }

        [Test]
        public void AShapeDrawnOnTheGrid_GoesIntoTheActiveModel()
        {
            ChiselModelManager.Instance.ActiveModel = defaultModel;
            Assert.That(Draw(null).parent, Is.SameAs(own.transform));
        }

        Transform Draw(ChiselModelComponent modelBeneathCursor)
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ChiselBoxPlacementTool, ChiselBoxDefinition, ChiselBoxComponent>>().First();
            var box  = tool.Create(Matrix4x4.identity, new Bounds(Vector3.up, Vector3.one * 2), 2, modelBeneathCursor, PlacementFlags.None);
            Assert.That(box, Is.Not.Null, "it is made");
            made = box.gameObject;
            return made.transform;
        }

        // only the editor's tools put a shape in a model
        [Test]
        public void AShapeMadeByAScript_StaysOutsideAnyModel()
        {
            var models = ModelCount();
            made = ChiselComponentFactory.Create<ChiselBoxComponent>("Box").gameObject;
            Assert.That(made.transform.parent == null, Is.True);
            Assert.That(ModelCount(), Is.EqualTo(models));
        }

        static int ModelCount()
        {
            return UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                              .Sum(root => root.GetComponentsInChildren<ChiselModelComponent>(includeInactive: true).Length);
        }
    }
}
