using System.Collections.Generic;
using Chisel.Components;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A hierarchy row's warning comes from its node's messages (GetMessages), which change only with the hierarchy, a
    // model update or a reset: the poll asks for them again only after one of those
    [TestFixture]
    public sealed class ChiselHierarchyDecoratorTests
    {
        readonly List<Object> created = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
        }

        static void Update()
        {
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
        }

        // A row's warning badge is Unity's own warning icon, the one its Console shows
        [Test]
        public void ARowsWarningBadge_IsUnitysWarningIcon()
        {
            var unitys = UnityEditor.EditorGUIUtility.IconContent("console.warnicon.sml").image;
            Assert.That(unitys, Is.Not.Null);
            Assert.That(ChiselHierarchyDecorator.WarningIcon, Is.SameAs(unitys));
        }

        // A decal's row shows its own icon and says why it draws nothing, as a node's row does
        [Test]
        public void ADecalsRow_ShowsItsIconAndWarning()
        {
            var decal = new GameObject("Decal").AddComponent<ChiselDecalComponent>();
            created.Add(decal.gameObject);

            var row = new ChiselHierarchyDecorator.RowState { node = decal };
            ChiselHierarchyDecorator.Evaluate(row, checkMessages: true);
            Assert.That(row.icon, Is.Not.Null);
            Assert.That(row.icon.name, Does.Contain("decal"));
            Assert.That(row.hasWarning, Is.True, "without a material it draws nothing");
            Assert.That(ChiselNodeDetailsManager.HierarchyWarning(decal), Does.Contain("material"));

            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            created.Add(material);
            decal.Material = material;
            ChiselHierarchyDecorator.Evaluate(row, checkMessages: true);
            Assert.That(row.hasWarning, Is.False);
        }

        // Each reason a decal with a material still draws nothing is said
        [Test]
        public void ADecalThatDrawsNothing_SaysWhy()
        {
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            created.Add(material);

            var polygon = new GameObject("Polygon Decal").AddComponent<ChiselPolygonDecalComponent>();
            created.Add(polygon.gameObject);
            polygon.Material = material;
            var warning = ChiselNodeDetailsManager.HierarchyWarning(polygon);
            Assert.That(warning, Does.Contain(ChiselPolygonDecalComponent.kNoSurfaceMessage));
            Assert.That(warning, Does.Contain(ChiselPolygonDecalComponent.kNoPolygonMessage));

            var trim = new GameObject("Trim Decal").AddComponent<ChiselDecalComponent>();
            created.Add(trim.gameObject);
            trim.Material = material;
            Assert.That(ChiselNodeDetailsManager.HierarchyWarning(trim), Is.Empty, "a box decal on every surface it reaches");
            trim.Shape = Chisel.Core.ChiselDecalShape.Trim;
            Assert.That(ChiselNodeDetailsManager.HierarchyWarning(trim), Is.EqualTo(ChiselDecalComponent.kTrimNeedsTwoMessage));
        }

        [Test]
        public void ARowsWarning_IsCheckedAgainOnlyAfterAChange()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var composite = new GameObject("Composite").AddComponent<ChiselCompositeComponent>();
            composite.transform.SetParent(model.transform, false);
            created.Add(composite.gameObject);
            Update();

            var row = new ChiselHierarchyDecorator.RowState { node = composite };
            ChiselHierarchyDecorator.Evaluate(row, checkMessages: true);
            Assert.That(row.hasWarning, Is.True, "a composite without children has no effect");

            ChiselHierarchyDecorator.MessagesMayHaveChanged = false;
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(composite.transform, false);
            created.Add(box.gameObject);
            Update();
            Assert.That(ChiselHierarchyDecorator.MessagesMayHaveChanged, Is.True, "a box put in the composite changes the hierarchy");

            ChiselHierarchyDecorator.Evaluate(row, checkMessages: false);
            Assert.That(row.hasWarning, Is.True, "a poll that doesn't check the messages keeps what was found");
            ChiselHierarchyDecorator.Evaluate(row, checkMessages: true);
            Assert.That(row.hasWarning, Is.False, "the composite has a child now");
        }

        [Test]
        public void APollWithoutAChange_DoesNotCheckTheMessages()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            created.Add(box.gameObject);
            Update();

            ChiselHierarchyDecorator.MessagesMayHaveChanged = false;
            Update();
            Assert.That(ChiselHierarchyDecorator.MessagesMayHaveChanged, Is.False, "nothing changed");
            Assert.That(ChiselHierarchyDecorator.TakeMessagesMayHaveChanged(), Is.False);

            box.transform.position += Vector3.right;
            ChiselNodeHierarchyManager.UpdateTreeNodeTransformation(box);
            Update();
            Assert.That(ChiselHierarchyDecorator.TakeMessagesMayHaveChanged(), Is.True, "moving a node can change what it is made of");
            Assert.That(ChiselHierarchyDecorator.MessagesMayHaveChanged, Is.False, "taken");
        }

        // Nodes of one type and operation share their icon: one's warning must not become the others' tooltip
        [Test]
        public void ANodesWarning_IsNotPutOnTheIconItShares()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var empty = new GameObject("Empty").AddComponent<ChiselCompositeComponent>();
            empty.transform.SetParent(model.transform, false);
            created.Add(empty.gameObject);
            var full = new GameObject("Full").AddComponent<ChiselCompositeComponent>();
            full.transform.SetParent(model.transform, false);
            created.Add(full.gameObject);
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(full.transform, false);
            created.Add(box.gameObject);
            Update();

            Assert.That(ChiselNodeDetailsManager.GetHierarchyIcon(full), Is.SameAs(ChiselNodeDetailsManager.GetHierarchyIcon(empty)), "the icon is shared");
            var warning = ChiselNodeDetailsManager.HierarchyWarning(empty);
            Assert.That(warning, Is.Not.Empty, "a composite without children has no effect");
            Assert.That(ChiselNodeDetailsManager.GetHierarchyIcon(full).tooltip, Does.Not.Contain(warning));
            Assert.That(ChiselNodeDetailsManager.HierarchyWarning(full), Is.Empty);
        }

        [Test]
        public void AWarningWithAButton_IsShownInTheHierarchy_WithoutTheButton()
        {
            var messages = new ChiselNodeDetailsManager.HierarchyMessageHandler();
            messages.Warning("needs fixing", () => { }, "Fix");
            Assert.That(messages.ToString(), Is.EqualTo("needs fixing"));
        }

        [Test]
        public void ARowOfANodeChiselMayNotChange_IsShownLocked_UntilItIsNotLocked()
        {
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            created.Add(box.gameObject);
            Update();
            var row = new ChiselHierarchyDecorator.RowState { node = box };

            ChiselHierarchyDecorator.Evaluate(row, checkMessages: true);
            Assert.That(row.isLocked, Is.False);

            box.gameObject.hideFlags = HideFlags.NotEditable;
            Assert.That(ChiselHierarchyDecorator.Evaluate(row, checkMessages: false), Is.True, "the row changed");
            Assert.That(row.isLocked, Is.True);

            box.gameObject.hideFlags = HideFlags.None;
            ChiselHierarchyDecorator.Evaluate(row, checkMessages: false);
            Assert.That(row.isLocked, Is.False);
        }
    }
}
