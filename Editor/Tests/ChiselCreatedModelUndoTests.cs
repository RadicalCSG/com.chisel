using System.Collections.Generic;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Undoing the creation of a model takes its generated objects with it, which Unity only does without a warning
    // when their creation is part of the same undo step
    [TestFixture]
    public sealed class ChiselCreatedModelUndoTests
    {
        const string kDanglingWarning = "was not registered into undo system";

        readonly List<string> warnings = new();
        readonly List<Object> made = new();
        ChiselModelComponent previousActiveModel;

        [SetUp]
        public void SetUp()
        {
            previousActiveModel = ChiselModelManager.Instance.ActiveModel;
            warnings.Clear();
            Application.logMessageReceived += Logged;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Logged;
            foreach (var obj in made)
            {
                if (obj) Object.DestroyImmediate(obj);
            }
            made.Clear();
            if (previousActiveModel)
                ChiselModelManager.Instance.ActiveModel = previousActiveModel;
        }

        void Logged(string message, string stackTrace, LogType type)
        {
            if (message.Contains(kDanglingWarning))
                warnings.Add(message);
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        [Test]
        public void ANewModel_Undone_LeavesNothingAndWarnsNothing()
        {
            Undo.IncrementCurrentGroup();
            var model = ChiselModelManager.Instance.CreateNewModel();
            made.Add(model.gameObject);
            Assume.That(model.generated?.generatedDataContainer, Is.Not.Null);
            var container = model.generated.generatedDataContainer;

            Undo.PerformUndo();

            Assert.That(model == null, Is.True, "the model is undone");
            Assert.That(container == null, Is.True, "its generated objects go with it");
            Assert.That(warnings, Is.Empty);
        }

        // the meshes are made by later updates, in undo steps of their own
        [Test]
        public void ANewModelWithABrush_UndoneAfterItsMeshesAreMade_WarnsNothing()
        {
            Undo.IncrementCurrentGroup();
            var model = ChiselModelManager.Instance.CreateNewModel();
            made.Add(model.gameObject);
            ChiselComponentFactory.Create<ChiselBoxComponent>("Box", model.transform, Matrix4x4.identity);
            Undo.IncrementCurrentGroup();
            UpdateModels();
            Assume.That(model.generated.meshRenderers.Length, Is.GreaterThan(0), "its meshes are made");

            Undo.PerformUndo();

            Assert.That(model == null, Is.True, "the model is undone");
            Assert.That(warnings, Is.Empty);
        }
    }
}
