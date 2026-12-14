using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Subtractive and intersecting brushes can't be seen on their own: shown, their outlines are drawn whether they're
    // selected or not, each in its own color, and a selected one is drawn as selected
    [TestFixture]
    public sealed class ChiselCarvingOutlinesTests
    {
        readonly List<Object> created = new();
        int undoGroup;
        bool showedSubtractive, showedIntersecting;
        TestPreferences preferences;
        Object[] selection;
        System.Type previousContext, previousTool;

        ChiselModelComponent model;
        ChiselBoxComponent   additive, subtractive, intersecting, inSubtractiveComposite;

        // the test runner reverts a run's undo steps when the run ends: a test's own are reverted before what it made goes
        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            showedSubtractive    = ChiselEditorSettings.ShowSubtractiveOutlines;
            showedIntersecting   = ChiselEditorSettings.ShowIntersectingOutlines;
            preferences          = new TestPreferences();
            selection            = Selection.objects;
            Selection.objects    = new Object[0];
            previousContext      = ToolManager.activeContextType;
            previousTool         = ToolManager.activeToolType;

            ChiselColors.SubtractiveOutline.Value  = new Color(0.9f, 0.1f, 0.1f, 1);
            ChiselColors.IntersectingOutline.Value = new Color(0.1f, 0.9f, 0.1f, 1);

            model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            // each cuts some of the additive box, which is left in part, so none has a problem, which would be drawn
            // in its own color
            additive     = Box("Additive",     model.transform, CSGOperationType.Additive,     Vector3.zero,                  Vector3.one * 4);
            subtractive  = Box("Subtractive",  model.transform, CSGOperationType.Subtractive,  new Vector3(0.5f, 3.5f, 0.5f), Vector3.one);
            intersecting = Box("Intersecting", model.transform, CSGOperationType.Intersecting, new Vector3(-1, -1, -1),       new Vector3(4.5f, 6, 6));
            var composite = new GameObject("Subtractive Composite").AddComponent<ChiselCompositeComponent>();
            composite.transform.SetParent(model.transform, false);
            composite.Operation = CSGOperationType.Subtractive;
            inSubtractiveComposite = Box("In Subtractive Composite", composite.transform, CSGOperationType.Additive, new Vector3(2, 3.5f, 0.5f), Vector3.one);
            Update();
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = selection;
            if (ToolManager.activeContextType != previousContext)
                ToolManager.SetActiveContext(previousContext);
            if (ToolManager.activeToolType != previousTool && previousTool != null)
                ToolManager.SetActiveTool(previousTool);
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

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static ChiselBoxComponent Box(string name, Transform parent, CSGOperationType operation, Vector3 position, Vector3 size)
        {
            var box = new GameObject(name).AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale    = size;
            box.Operation = operation;
            return box;
        }

        static List<CSGTreeBrush> BrushesOf(ChiselGeneratorComponent generator)
        {
            var brushes = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            Assert.That(brushes, Is.Not.Empty, generator.name);
            return new List<CSGTreeBrush>(brushes);
        }

        static void Show(bool subtractive, bool intersecting)
        {
            ChiselCarvingOutlines.Show(CSGOperationType.Subtractive,  subtractive);
            ChiselCarvingOutlines.Show(CSGOperationType.Intersecting, intersecting);
            ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow();
        }

        static void AssertDrawn(ChiselGeneratorComponent generator, Color expected)
        {
            var renderer = ChiselOutlineRenderer.Instance;
            foreach (var brush in BrushesOf(generator))
            {
                Assert.That(renderer.HasOutline(brush), Is.True, generator.name + ": an outline");
                Assert.That(renderer.TryGetOutlineColor(brush, out var color, out _), Is.True, generator.name);
                Assert.That((Vector4)color, Is.EqualTo((Vector4)expected), generator.name + ": its color");
            }
        }

        static void AssertNotDrawn(ChiselGeneratorComponent generator)
        {
            var renderer = ChiselOutlineRenderer.Instance;
            foreach (var brush in BrushesOf(generator))
            {
                Assert.That(renderer.HasOutline(brush), Is.False, generator.name + ": an outline");
                Assert.That(renderer.TryGetOutlineColor(brush, out _, out _), Is.False, generator.name);
            }
        }

        [Test]
        public void Shown_SubtractiveAndIntersectingBrushes_AreDrawnInTheirColors()
        {
            Show(true, true);

            AssertDrawn(subtractive,            ColorManager.SubtractiveOutlineColor);
            AssertDrawn(inSubtractiveComposite, ColorManager.SubtractiveOutlineColor);
            AssertDrawn(intersecting,           ColorManager.IntersectingOutlineColor);
            AssertNotDrawn(additive);
        }

        [Test]
        public void NotShown_NothingIsDrawnForThem()
        {
            Show(false, false);

            AssertNotDrawn(subtractive);
            AssertNotDrawn(inSubtractiveComposite);
            AssertNotDrawn(intersecting);
        }

        [Test]
        public void EachKind_IsShownOnItsOwn()
        {
            Show(true, false);
            AssertDrawn(subtractive, ColorManager.SubtractiveOutlineColor);
            AssertNotDrawn(intersecting);

            Show(false, true);
            AssertNotDrawn(subtractive);
            AssertDrawn(intersecting, ColorManager.IntersectingOutlineColor);
        }

        // outside the UV tools, which draw a selected brush in the selected color
        [Test]
        public void ASelectedSubtractiveBrush_IsDrawnAsSelected()
        {
            ToolManager.SetActiveContext<GameObjectToolContext>();
            Tools.current = Tool.Move;
            Show(true, true);
            Selection.objects = new Object[] { subtractive.gameObject };
            ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow();

            AssertDrawn(subtractive, ColorManager.UnselectedOutlineColor);
            AssertDrawn(intersecting, ColorManager.IntersectingOutlineColor);
        }

        [Test]
        public void ABrushMadeSubtractive_IsShownOnceTheModelIsUpdated()
        {
            // after the additive box, so made subtractive it cuts it
            var later = Box("Later", model.transform, CSGOperationType.Additive, new Vector3(3, 3.5f, 0.5f), Vector3.one);
            Update();
            Show(true, true);
            AssertNotDrawn(later);

            later.Operation = CSGOperationType.Subtractive;
            Update();
            // as the scene view would, after the models were updated
            ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow(all: false);

            AssertDrawn(later, ColorManager.SubtractiveOutlineColor);
        }

        [Test]
        public void WhatIsShown_IsKept()
        {
            Show(true, false);
            ChiselEditorSettings.Load();

            Assert.That(ChiselCarvingOutlines.Shows(CSGOperationType.Subtractive),  Is.True);
            Assert.That(ChiselCarvingOutlines.Shows(CSGOperationType.Intersecting), Is.False);
        }
    }
}
