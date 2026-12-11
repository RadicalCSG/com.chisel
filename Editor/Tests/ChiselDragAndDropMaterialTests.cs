using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Components.Tests;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // What a material dropped on a surface goes on
    [TestFixture]
    public class ChiselDragAndDropTargetsTests
    {
        GameObject go;
        SurfaceReference a, b, c, other;
        List<SurfaceReference> wholeObject;

        [SetUp]
        public void SetUp()
        {
            go = new GameObject("targets test");
            var node = go.AddComponent<ChiselBoxComponent>();
            a = new SurfaceReference(node, 0, default, 0);
            b = new SurfaceReference(node, 1, default, 1);
            c = new SurfaceReference(node, 2, default, 2);
            other = new SurfaceReference(node, 3, default, 3);
            wholeObject = new List<SurfaceReference> { a, b, c, other };
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(go);

        SurfaceReference[] Targets(SurfaceReference hovered, bool shift, bool inverted, params SurfaceReference[] selected)
        {
            return ChiselDragAndDropMaterial.Targets(wholeObject, hovered, shift, inverted, new HashSet<SurfaceReference>(selected));
        }

        [Test]
        public void OnAnUnselectedSurface_OnlyThatSurface_InvertedAllTheOthers()
        {
            Assert.That(Targets(other, false, false, a, b), Is.EquivalentTo(new[] { other }));
            Assert.That(Targets(other, false, true,  a, b), Is.EquivalentTo(new[] { a, b, c }));
            Assert.That(Targets(a,     false, true),        Is.EquivalentTo(new[] { b, c, other }), "nothing selected");
        }

        [Test]
        public void OnASelectedSurface_AllTheSelectedSurfaces_InvertedAllTheOthers()
        {
            Assert.That(Targets(a, false, false, a, b), Is.EquivalentTo(new[] { a, b }));
            Assert.That(Targets(a, false, true,  a, b), Is.EquivalentTo(new[] { c, other }));
        }

        // a brush selected in a surface tool has all its surfaces selected: all of them, inverted none
        [Test]
        public void OnAWholeObjectSelected_AllOfIt_InvertedNothing()
        {
            Assert.That(Targets(a, false, false, a, b, c, other), Is.EquivalentTo(wholeObject));
            Assert.That(Targets(a, false, true,  a, b, c, other), Is.Empty);
        }

        [Test]
        public void WithShift_EverySurfaceOfTheObject_WhateverIsSelected()
        {
            Assert.That(Targets(a, true, false), Is.EquivalentTo(wholeObject));
            Assert.That(Targets(a, true, false, a, b), Is.EquivalentTo(wholeObject));
            Assert.That(Targets(a, true, true,  a, b), Is.EquivalentTo(wholeObject));
        }

        // a material is kept per surface of the generator, so inverted the other faces of the surface hovered are left
        // out too: putting it on them would put it on the surface hovered
        [Test]
        public void Inverted_LeavesOutEveryFaceOfTheSurfaceHovered()
        {
            var otherFaceOfA = new SurfaceReference(a.node, a.descriptionIndex, default, 6);
            var faces = new List<SurfaceReference>(wholeObject) { otherFaceOfA };
            var targets = ChiselDragAndDropMaterial.Targets(faces, a, false, true, new HashSet<SurfaceReference>());
            Assert.That(targets, Is.EquivalentTo(new[] { b, c, other }));
        }

        [Test]
        public void OverNothing_Nothing()
        {
            Assert.That(ChiselDragAndDropMaterial.Targets(new List<SurfaceReference>(), null, false, true, new HashSet<SurfaceReference> { a }), Is.Empty);
        }
    }

    // Dragging a material over surfaces shows it there, and puts the old materials back when the drag moves on or is
    // cancelled
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselDragAndDropMaterialTests
    {
        readonly List<Object> created = new();

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in created)
            {
                if (obj)
                    Object.DestroyImmediate(obj);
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

        static readonly System.Type[] kGenerators =
        {
            typeof(ChiselBoxComponent), typeof(ChiselBrushComponent), typeof(ChiselCapsuleComponent), typeof(ChiselCylinderComponent),
            typeof(ChiselExtrudedShapeComponent), typeof(ChiselHemisphereComponent), typeof(ChiselLinearStairsComponent),
            typeof(ChiselPathedStairsComponent), typeof(ChiselRevolvedShapeComponent), typeof(ChiselSphereComponent),
            typeof(ChiselSpiralStairsComponent), typeof(ChiselStadiumComponent), typeof(ChiselTorusComponent)
        };

        // Every surface of every brush the generator makes, several of them often made from one surface of its definition
        List<SurfaceReference> AllSurfaces(System.Type type, out ChiselGeneratorComponent generator)
        {
            var root = new GameObject("drag material test");
            created.Add(root);
            root.AddComponent<ChiselModelComponent>();
            var go = new GameObject(type.Name);
            go.transform.SetParent(root.transform, false);
            generator = (ChiselGeneratorComponent)go.AddComponent(type);
            Update();

            var surfaces = new List<SurfaceReference>();
            AddSurfaces(generator, generator.TopTreeNode, surfaces);
            Assert.That(surfaces, Is.Not.Empty, $"{type.Name} made no surfaces");
            return surfaces;
        }

        static void AddSurfaces(ChiselGeneratorComponent generator, CSGTreeNode node, List<SurfaceReference> surfaces)
        {
            if (node.Type == CSGNodeType.Brush)
            {
                var brush = (CSGTreeBrush)node;
                var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh.BrushMeshID);
                for (int p = 0; p < blob.Value.polygons.Length; p++)
                    surfaces.Add(new SurfaceReference(generator, blob.Value.polygons[p].descriptionIndex, brush, p));
                return;
            }
            var branch = (CSGTreeBranch)node;
            for (int i = 0; i < branch.Count; i++)
                AddSurfaces(generator, branch[i], surfaces);
        }

        [Test]
        public void TheStairs_ShareSurfacesOfTheirDefinition()
        {
            var surfaces = AllSurfaces(typeof(ChiselLinearStairsComponent), out _);
            Assert.That(surfaces.Select(s => s.descriptionIndex).Distinct().Count(), Is.LessThan(surfaces.Count),
                        "the test below needs surfaces that share one");
        }

        // Dragging with shift held takes every surface of the generator, of all the brushes it makes; it took only those
        // of the brush under the cursor, one step of the stairs
        [Test]
        public void DraggingWithShift_TakesEverySurfaceOfTheGenerator()
        {
            var surfaces = AllSurfaces(typeof(ChiselLinearStairsComponent), out var generator);
            var found = new List<SurfaceReference>();
            Assert.That(ChiselClickSelectionManager.GetAllSurfaces(generator, found), Is.True);
            Assert.That(found.Select(s => s.brush).Distinct().Count(), Is.EqualTo(surfaces.Select(s => s.brush).Distinct().Count()), "brushes");
            Assert.That(found.Count, Is.EqualTo(surfaces.Count), "surfaces");
        }

        [TestCaseSource(nameof(kGenerators))]
        public void DraggingOverEverySurfaceAndAway_PutsTheirMaterialsBack(System.Type type)
        {
            var surfaces = AllSurfaces(type, out _);
            var originals = surfaces.Select(s => s.RenderMaterial).ToArray();
            var dragged  = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "dragged" };
            created.Add(dragged);

            var drag = new ChiselDragAndDropMaterial(dragged);
            drag.ApplyMaterialToSurface(surfaces.ToArray());
            foreach (var surface in surfaces.Where(s => s.Surface != null))
                Assert.That(surface.RenderMaterial, Is.SameAs(dragged), "the dragged material is shown");

            drag.UndoPrevSurfaceReference();
            for (int i = 0; i < surfaces.Count; i++)
                Assert.That(surfaces[i].RenderMaterial, Is.SameAs(originals[i]), $"the material surface {i} had");
        }
    }
}
