using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A decal on a side of a 2D shape stays on that side, whatever number points added and taken out give it
    [TestFixture]
    public sealed class ChiselDecalSideTests
    {
        readonly List<Object> created = new();
        ChiselModelComponent         model;
        ChiselExtrudedShapeComponent extruded;
        int                          undoGroup;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            extruded = new GameObject("Extruded").AddComponent<ChiselExtrudedShapeComponent>();
            extruded.transform.SetParent(model.transform, false);
            extruded.Shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4));
            Update();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.RevertAllDownToGroup(undoGroup);
            foreach (var thing in created)
            {
                if (thing) Object.DestroyImmediate(thing);
            }
            created.Clear();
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

        int FirstSide => ((IChiselShapeSides)extruded).FirstSideSurface;

        T On<T>(int side) where T : ChiselDecalBaseComponent
        {
            var material = new Material(Shader.Find("Standard"));
            created.Add(material);
            var decal = new GameObject("Decal").AddComponent<T>();
            decal.transform.SetParent(extruded.transform, false);
            decal.Material = material;
            decal.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = extruded, surfaceIndex = FirstSide + side } });
            Update();
            return decal;
        }

        void PutPointOn(int side, Vector2 place)
        {
            Undo.RecordObject(extruded, "Add Point");
            extruded.Shape = extruded.Shape.WithPointOnSide(side, place, out _);
            Update();
        }

        void TakeOut(params int[] points)
        {
            Undo.RecordObject(extruded, "Remove Points");
            extruded.Shape = extruded.Shape.WithoutPoints(points);
            Update();
        }

        int SideOf(ChiselDecalBaseComponent decal) => decal.Targets[0].surfaceIndex - FirstSide;

        void AssertTheTreeHas(ChiselDecalBaseComponent decal)
        {
            var data = ChiselTreeLookup.Value[model.Node];
            data.lastJobHandle.Complete();
            var id = EntityId.ToULong(decal.GetEntityId());
            for (int i = 0; i < data.decalInstances.Length; i++)
            {
                if (data.decalInstances[i].entityID != id)
                    continue;
                Assert.That(data.decalTargets[data.decalInstances[i].targetStart].surfaceIndex, Is.EqualTo(decal.Targets[0].surfaceIndex), "what the tree limits it to");
                return;
            }
            Assert.Fail("the tree doesn't have the decal");
        }

        [Test]
        public void APointAddedBeforeItsSide_LeavesADecalOnItsSide([Values] bool polygon)
        {
            ChiselDecalBaseComponent decal = polygon ? On<ChiselPolygonDecalComponent>(2) : On<ChiselDecalComponent>(2);
            PutPointOn(0, new Vector2(2, 0));
            Assert.That(SideOf(decal), Is.EqualTo(3));
            AssertTheTreeHas(decal);
            // after it changes nothing
            PutPointOn(3, new Vector2(2, 4));
            Assert.That(SideOf(decal), Is.EqualTo(3));
            AssertTheTreeHas(decal);
        }

        [Test]
        public void APointTakenOut_LeavesADecalOnItsSide_AndUndoToo()
        {
            var decal = On<ChiselPolygonDecalComponent>(2);
            Undo.IncrementCurrentGroup();
            TakeOut(0);
            Assert.That(SideOf(decal), Is.EqualTo(1));
            AssertTheTreeHas(decal);
            Undo.PerformUndo();
            Update();
            Assert.That(SideOf(decal), Is.EqualTo(2));
            AssertTheTreeHas(decal);
        }

        // the side before it reaches to the next point then
        [Test]
        public void ThePointItsSideStartsAtTakenOut_PutsADecalOnTheSideInItsPlace_AndUndoPutsItBack()
        {
            var decal = On<ChiselPolygonDecalComponent>(2);
            Undo.IncrementCurrentGroup();
            TakeOut(2);
            Assert.That(SideOf(decal), Is.EqualTo(1));
            Undo.PerformUndo();
            Update();
            Assert.That(SideOf(decal), Is.EqualTo(2));
            AssertTheTreeHas(decal);
        }

        [Test]
        public void ADecalOnACap_StaysOnIt()
        {
            var decal = On<ChiselPolygonDecalComponent>(-1);
            var cap   = decal.Targets[0].surfaceIndex;
            PutPointOn(0, new Vector2(2, 0));
            Assert.That(decal.Targets[0].surfaceIndex, Is.EqualTo(cap));
        }

        [Test]
        public void ADecalGivenAnotherSide_FollowsThatOne()
        {
            var decal = On<ChiselPolygonDecalComponent>(2);
            decal.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = extruded, surfaceIndex = FirstSide + 1 } });
            PutPointOn(0, new Vector2(2, 0));
            Assert.That(SideOf(decal), Is.EqualTo(2));
        }
    }
}
