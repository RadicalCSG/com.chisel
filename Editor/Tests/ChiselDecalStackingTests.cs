using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Which decals a decal overlaps, and putting it under or over them
    [TestFixture]
    public sealed class ChiselDecalStackingTests
    {
        readonly List<Object> created = new();
        ChiselModelComponent model;
        Material             material;

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            material = new Material(Shader.Find("Hidden/InternalErrorShader")) { hideFlags = HideFlags.DontSave };
            created.Add(material);
            model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // 1 wide and high, 0.2 deep, facing down on the floor
        ChiselDecalComponent Decal(string name, Transform parent, float x, float turn = 0, float y = 0)
        {
            var decal = new GameObject(name).AddComponent<ChiselDecalComponent>();
            created.Add(decal.gameObject);
            decal.transform.SetParent(parent, false);
            decal.transform.SetPositionAndRotation(new Vector3(x, y, 0), Quaternion.AngleAxis(turn, Vector3.up) * Quaternion.LookRotation(Vector3.down, Vector3.forward));
            decal.Material = material;
            decal.Size     = new Vector3(1, 1, 0.2f);
            return decal;
        }

        ChiselBoxComponent Box(string name)
        {
            var box = new GameObject(name).AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            return box;
        }

        static List<ChiselDecalBaseComponent> Overlapping(ChiselDecalBaseComponent decal)
        {
            UpdateModels();
            var found = new List<ChiselDecalBaseComponent>();
            ChiselDecalManager.FindOverlapping(decal, found);
            return found;
        }

        static string Reason(ChiselDecalBaseComponent decal, bool up)
        {
            Assert.That(ChiselDecalStacking.SiblingToPass(decal, Overlapping(decal), up, out var reason), Is.Null);
            return reason;
        }

        [Test]
        public void OnlyOverlappingDecals_AreFound_LowestFirst()
        {
            var first   = Decal("First", model.transform, 0);
            var beside  = Decal("Beside", model.transform, 1);
            var away    = Decal("Away", model.transform, 5);
            var above   = Decal("Above", model.transform, 0, y: 1);
            var second  = Decal("Second", model.transform, 0.5f);
            Assert.That(Overlapping(first), Is.EqualTo(new[] { first, second }), "beside it only touches");
            Assert.That(Overlapping(second), Is.EqualTo(new[] { first, beside, second }));
            Assert.That(Overlapping(away), Is.EqualTo(new[] { away }));
            Assert.That(Overlapping(above), Is.EqualTo(new[] { above }));
            first.gameObject.SetActive(false);
            Assert.That(Overlapping(second), Is.EqualTo(new[] { beside, second }), "one that isn't drawn covers nothing");
        }

        // turned, the corner of the second reaches past where its side was, or not
        [TestCase(1.1f, 0, false)]
        [TestCase(1.1f, 45, true)]
        [TestCase(1.25f, 45, false)]
        public void TurnedDecals_OverlapWhereTheirBoxesDo(float x, float turn, bool overlap)
        {
            var first = Decal("First", model.transform, 0);
            Decal("Second", model.transform, x, turn);
            Assert.That(Overlapping(first).Count, Is.EqualTo(overlap ? 2 : 1));
        }

        // a decal in a model only draws on that model, one outside any model on all of them
        [Test]
        public void DecalsInDifferentModels_DontOverlap()
        {
            var otherModel = new GameObject("Other Model").AddComponent<ChiselModelComponent>();
            created.Add(otherModel.gameObject);
            var first   = Decal("First", model.transform, 0);
            var other   = Decal("Other", otherModel.transform, 0);
            var outside = Decal("Outside", null, 0);
            Assert.That(Overlapping(first), Is.EquivalentTo(new[] { first, outside }));
            Assert.That(Overlapping(outside), Is.EquivalentTo(new[] { first, other, outside }));
        }

        [Test]
        public void APolygonDecal_OverlapsABoxDecal()
        {
            var box     = Decal("Box", model.transform, 0);
            var polygon = new GameObject("Polygon").AddComponent<ChiselPolygonDecalComponent>();
            created.Add(polygon.gameObject);
            polygon.transform.SetParent(model.transform, false);
            polygon.transform.SetPositionAndRotation(new Vector3(0.9f, 0, 0), Quaternion.LookRotation(Vector3.down, Vector3.forward));
            polygon.Material = material;
            polygon.SetPolygon(new[] { new Vector2(-0.6f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.6f, 0.5f) });
            Assert.That(Overlapping(box), Is.EqualTo(new ChiselDecalBaseComponent[] { box, polygon }));
        }

        [Test]
        public void Raised_ADecalGoesOverTheNextOne_AndLoweredUnderIt_EachOneUndoStep()
        {
            var first  = Decal("First", model.transform, 0);
            var brush  = Box("Brush");
            var away   = Decal("Away", model.transform, 5);
            var second = Decal("Second", model.transform, 0.25f);
            var third  = Decal("Third", model.transform, -0.25f);
            UpdateModels();
            Undo.IncrementCurrentGroup();
            Assert.That(ChiselDecalStacking.Move(first, up: true), Is.True);
            Assert.That(Overlapping(first), Is.EqualTo(new[] { second, first, third }), "over the next one only");
            Assert.That(brush.transform.GetSiblingIndex(), Is.LessThan(away.transform.GetSiblingIndex()), "the others keep their order");
            Undo.PerformUndo();
            Assert.That(Overlapping(first), Is.EqualTo(new[] { first, second, third }), "undone");

            Undo.IncrementCurrentGroup();
            Assert.That(ChiselDecalStacking.Move(third, up: false), Is.True);
            Assert.That(Overlapping(first), Is.EqualTo(new[] { first, third, second }));
            Assert.That(ChiselDecalStacking.Move(second, up: true), Is.False, "already on top");
            Assert.That(ChiselDecalStacking.Move(first, up: false), Is.False, "already under them");
        }

        // only the decal moves: the order of brushes changes the geometry
        [Test]
        public void ADecalUnderAnotherBrush_IsPassedOnlyFromTheirSharedParent()
        {
            var brushA = Box("A");
            var brushB = Box("B");
            var onA    = Decal("OnA", brushA.transform, 0);
            var onB    = Decal("OnB", brushB.transform, 0.25f);
            Assert.That(Reason(onA, up: true), Does.Contain("OnB"));
            Assert.That(ChiselDecalStacking.Move(onA, up: true), Is.False);

            var onModel = Decal("OnModel", model.transform, 0.1f);
            Assert.That(Overlapping(onModel), Is.EqualTo(new[] { onA, onB, onModel }));
            Assert.That(ChiselDecalStacking.Move(onModel, up: false), Is.True);
            Assert.That(Overlapping(onModel), Is.EqualTo(new[] { onA, onModel, onB }), "between the two brushes");
            Assert.That(brushA.transform.GetSiblingIndex(), Is.LessThan(brushB.transform.GetSiblingIndex()));
        }

        [Test]
        public void DecalsOutsideAModel_AreMovedToo()
        {
            var first  = Decal("First", null, 0);
            var second = Decal("Second", null, 0.25f);
            UpdateModels();
            Undo.IncrementCurrentGroup();
            Assert.That(ChiselDecalStacking.Move(first, up: true), Is.True);
            Assert.That(Overlapping(first), Is.EqualTo(new[] { second, first }));
            Undo.PerformUndo();
            Assert.That(Overlapping(first), Is.EqualTo(new[] { first, second }), "undone");
        }

        // a prefab's own decals keep their order in its instances; one added to an instance, or an instance itself, doesn't
        [Test]
        public void APrefabsOwnDecals_AreOnlyReorderedInThePrefab()
        {
            const string kFolder = "Assets/ChiselDecalStackingTestsTemp";
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            try
            {
                var holder = new GameObject("Holder");
                created.Add(holder);
                holder.transform.SetParent(model.transform, false);
                var own   = Decal("Own", holder.transform, 0);
                var other = Decal("Other", holder.transform, 0.25f);
                PrefabUtility.SaveAsPrefabAssetAndConnect(holder, kFolder + "/Holder.prefab", InteractionMode.AutomatedAction);
                Assert.That(Reason(own, up: true), Does.Contain("prefab"));
                Assert.That(ChiselDecalStacking.Move(own, up: true), Is.False);

                var added = Decal("Added", holder.transform, 0.1f);
                Assert.That(Overlapping(added), Is.EqualTo(new[] { own, other, added }));
                Assert.That(ChiselDecalStacking.Move(added, up: false), Is.True);
            }
            finally
            {
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        [TestCase(0, 1, "Overlaps no other decal")]
        [TestCase(-1, 0, "Overlaps no other decal")]
        [TestCase(2, 3, "On top of 2")]
        [TestCase(0, 3, "Under 2")]
        [TestCase(1, 3, "On top of 1, under 1")]
        public void TheInspector_SaysWhereADecalIs(int place, int count, string expected)
        {
            Assert.That(ChiselDecalStacking.Describe(place, count), Is.EqualTo(expected));
        }
    }
}
