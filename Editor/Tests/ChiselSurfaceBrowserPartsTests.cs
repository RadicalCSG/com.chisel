using System.Collections.Generic;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselSurfaceBrowserPartsTests
    {
        readonly List<Object> created = new();

        TestPreferences preferences;

        [SetUp]
        public void SetUp() { preferences = new TestPreferences(); }

        [TearDown]
        public void TearDown()
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] is EditorWindow window) window.Close();
                else if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            if (savedSurfaces != null)
            {
                Selection.objects = savedSelection;
                ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, savedSurfaces);
                savedSurfaces = null;
            }
            preferences?.Dispose();
        }

        ChiselLinearStairsComponent Stairs()
        {
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            created.Add(stairs.gameObject);
            return stairs;
        }

        Material NewMaterial()
        {
            var material = new Material(Shader.Find("Standard"));
            created.Add(material);
            return material;
        }

        // A generator's parts are its used surfaces by name; a material dropped on one goes on that surface, undoably
        [Test]
        public void APart_TakesTheMaterial_AndCanBeUndone()
        {
            var stairs = Stairs();
            var parts = ChiselSurfaceBrowserWindow.PartsOf(new[] { stairs });
            Assert.That(parts, Is.Not.Empty);
            var tread = parts.Find(part => part.index == (int)Chisel.Core.StairsSurface.TreadTop);
            Assert.That(tread.name, Is.EqualTo("Tread Top"), "stairs name their parts");

            var before   = stairs.SurfaceDefinition.surfaces[tread.index].RenderMaterial;
            var material = NewMaterial();
            Undo.IncrementCurrentGroup();
            ChiselSurfaceBrowserWindow.ApplyToPart(new[] { stairs }, tread.index, material);
            Assert.That(stairs.SurfaceDefinition.surfaces[tread.index].RenderMaterial, Is.SameAs(material));
            Assert.That(ChiselSurfaceBrowserWindow.PartsOf(new[] { stairs }).Find(part => part.index == tread.index).material, Is.SameAs(material));

            Undo.PerformUndo();
            Assert.That(stairs.SurfaceDefinition.surfaces[tread.index].RenderMaterial, Is.EqualTo(before));
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static bool Draws(ChiselModelComponent model, Material material)
        {
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null || renderable.sharedMesh.vertexCount == 0)
                    continue;
                if (System.Array.IndexOf(renderable.meshRenderer.sharedMaterials, material) >= 0)
                    return true;
            }
            return false;
        }

        // A material put on a part shows in the scene: the generator is rebuilt with it
        [Test]
        public void APartsMaterial_ShowsInTheScene()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            UpdateModels();

            var material = NewMaterial();
            Assert.That(Draws(model, material), Is.False);
            ChiselSurfaceBrowserWindow.ApplyToPart(new[] { stairs }, (int)Chisel.Core.StairsSurface.TreadTop, material);
            UpdateModels();
            Assert.That(Draws(model, material), Is.True);
        }

        // Selecting a part selects all its surfaces: every brush's surface made from it, and nothing else
        [Test]
        public void APartsSurfaces_AreAllOfItsBrushes()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            UpdateModels();

            var part = (int)Chisel.Core.StairsSurface.TreadTop;
            var surfaces = ChiselSurfaceBrowserWindow.SurfacesOfPart(new[] { stairs }, part);
            Assert.That(surfaces.Count, Is.GreaterThan(1), "a tread on every step");
            foreach (var surface in surfaces)
                Assert.That(surface.descriptionIndex, Is.EqualTo(part));
            var brushes = new HashSet<Chisel.Core.CSGTreeBrush>();
            foreach (var surface in surfaces)
                brushes.Add(surface.brush);
            Assert.That(brushes.Count, Is.GreaterThan(1), "of more than one brush");
        }

        // The parts the selected surfaces are of, for the generators shown; surfaces of other generators don't count
        [Test]
        public void SelectedSurfaces_MarkTheirParts()
        {
            var stairs = Stairs();
            var other  = Stairs();
            var surfaces = new[]
            {
                // a part is the generator's surface (the description), whichever polygon of whichever brush
                new SurfaceReference(stairs, (int)Chisel.Core.StairsSurface.RiserFront, default, 7),
                new SurfaceReference(other,  (int)Chisel.Core.StairsSurface.TreadTop,   default, 0),
            };
            var parts = ChiselSurfaceBrowserWindow.PartsOfSurfaces(new[] { stairs }, surfaces);
            Assert.That(parts, Is.EquivalentTo(new[] { (int)Chisel.Core.StairsSurface.RiserFront }));
        }

        // Above the parts: All, while no surfaces are selected or all of the generators' are (selecting a generator
        // selects all its surfaces); Selected surfaces once only some are
        [Test]
        public void TheTopRow_IsAll_UntilOnlySomeSurfacesAreSelected()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            UpdateModels();

            var generators = new[] { stairs };
            var all = new List<SurfaceReference>();
            Assert.That(ChiselSurfaceSelectionManager.GetAllSurfaceReferences(stairs, all), Is.True);
            var tread = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.TreadTop);

            Assert.That(ChiselSurfaceBrowserWindow.SelectsAll(generators, new HashSet<SurfaceReference>()), Is.True, "nothing selected");
            Assert.That(ChiselSurfaceBrowserWindow.SelectsAll(generators, new HashSet<SurfaceReference>(all)), Is.True, "all its surfaces");
            Assert.That(ChiselSurfaceBrowserWindow.SelectsAll(generators, tread), Is.False, "the treads only");
            Assert.That(ChiselSurfaceBrowserWindow.TopRowName(true), Is.EqualTo("All"));
            Assert.That(ChiselSurfaceBrowserWindow.TopRowName(false), Is.EqualTo("Selected surfaces"));
        }

        // A part clicked selects its surfaces for the tools to show; that's not a selection of surfaces of one's own, so
        // the row above the parts stays All, and back on that row, the surfaces selected before are selected again
        [Test]
        public void APartClicked_LeavesTheTopRowAsItWas()
        {
            var window = PartsWindowWithStairs(out var generators);
            var tread = ChiselSurfaceBrowserWindow.PartsOf(generators).Find(part => part.index == (int)Chisel.Core.StairsSurface.TreadTop);

            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference>());
            Assert.That(window.TopRowIsAll(generators), Is.True, "nothing selected");
            window.SelectPart(generators, tread);
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, tread.index)), "the part's surfaces show");
            Assert.That(window.TopRowIsAll(generators), Is.True, "still nothing selected of one's own");
            window.SelectTopRow(generators, null);
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.Empty, "as before the part was clicked");
            Assert.That(window.TopRowIsAll(generators), Is.True);
        }

        [Test]
        public void APartClicked_KeepsTheSurfacesSelectedBefore()
        {
            var window = PartsWindowWithStairs(out var generators);
            var tread = ChiselSurfaceBrowserWindow.PartsOf(generators).Find(part => part.index == (int)Chisel.Core.StairsSurface.TreadTop);
            var risers = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.RiserFront);
            Assume.That(risers, Is.Not.Empty);

            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, risers);
            Assert.That(window.TopRowIsAll(generators), Is.False, "the risers selected");
            window.SelectPart(generators, tread);
            Assert.That(window.TopRowIsAll(generators), Is.False, "the row above still stands for the risers");
            window.SelectTopRow(generators, null);
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(risers));
        }

        // A part under the mouse has its surfaces highlighted in the scene; another part instead, none takes it away.
        // Hovering selects nothing, and the surface tools' own hover is left as it is
        [Test]
        public void AHoveredPart_IsHighlightedInTheScene()
        {
            var window = PartsWindowWithStairs(out var generators);
            var treads = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.TreadTop);
            var risers = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.RiserFront);
            Assume.That(treads, Is.Not.Empty);
            Assume.That(risers, Is.Not.Empty);
            var selected = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            var hovered  = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Hovered);

            window.HoverPart(generators, (int)Chisel.Core.StairsSurface.TreadTop);
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(GeneratorSurfacesOf(treads)));
            window.HoverPart(generators, (int)Chisel.Core.StairsSurface.RiserFront);
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(GeneratorSurfacesOf(risers)), "the other part instead");
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(selected), "nothing selected");
            Assert.That(ChiselSurfaceSelectionManager.Hovered, Is.EquivalentTo(hovered), "the tools' hover untouched");
            window.HoverPart(generators, -1);
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.Empty);
        }

        // The surface tools replace their hover as the mouse moves over the scene; that leaves the highlight alone
        [Test]
        public void TheToolsHover_LeavesTheHighlightAlone()
        {
            var window = PartsWindowWithStairs(out var generators);
            var treads = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.TreadTop);
            var risers = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.RiserFront);
            var hovered = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Hovered);
            try
            {
                window.HoverPart(generators, (int)Chisel.Core.StairsSurface.TreadTop);
                ChiselSurfaceSelectionManager.SetHovering(SelectionType.Replace, risers);
                ChiselSurfaceSelectionManager.UnhoverAll();
                Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(GeneratorSurfacesOf(treads)));
            }
            finally
            {
                ChiselSurfaceSelectionManager.SetHovering(SelectionType.Replace, hovered);
            }
        }

        // The mouse over a part's row highlights it, and it goes when the mouse leaves the window or the window closes
        [Test]
        public void TheMouseOverAPartsRow_HighlightsIt()
        {
            var window = PartsWindowWithStairs(out var generators);
            var parts = ChiselSurfaceBrowserWindow.PartsOf(generators);
            // an event sent to the window is placed below its tab; aimed at the middle of a row, the tab's exact height
            // doesn't matter
            const float kTab = 24;
            var x = ChiselSurfaceBrowserWindow.kMinSidebarWidth / 2;
            var row      = new Vector2(x, kTab + ChiselSurfaceBrowserWindow.FirstPartRowY + ChiselSurfaceBrowserWindow.kPartRowHeight * 1.5f);
            var rowAbove = new Vector2(x, kTab + ChiselSurfaceBrowserWindow.FirstPartRowY - ChiselSurfaceBrowserWindow.kPartRowHeight * 0.5f);
            window.SendEvent(new Event { type = EventType.Layout });
            window.SendEvent(new Event { type = EventType.MouseMove, mousePosition = row });
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(GeneratorSurfacesOf(ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, parts[1].index))), "the second part");

            window.SendEvent(new Event { type = EventType.MouseMove, mousePosition = rowAbove });
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(AllSurfacesOf(generators)), "the row above the parts: All");

            window.SendEvent(new Event { type = EventType.MouseMove, mousePosition = row });
            window.SendEvent(new Event { type = EventType.MouseLeaveWindow, mousePosition = new Vector2(-10, -10) });
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.Empty, "the mouse left");

            window.SendEvent(new Event { type = EventType.MouseMove, mousePosition = row });
            Assume.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.Not.Empty);
            window.Close();
            created.Remove(window);
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.Empty, "the window closed");
        }

        // The row above the parts stands for the surfaces selected on their own when there are some: those are highlighted
        [Test]
        public void TheRowAboveTheParts_HighlightsTheSurfacesSelected()
        {
            var window = PartsWindowWithStairs(out var generators);
            var risers = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.RiserFront);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, risers);
            Assume.That(window.TopRowIsAll(generators), Is.False, "Selected surfaces");

            window.HoverPart(generators, ChiselSurfaceBrowserWindow.kTopRow);
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(GeneratorSurfacesOf(risers)));
            window.HoverPart(generators, -1);
        }

        // A surface is outlined by its border: where its faces on several brushes meet there is no line (a tread's top
        // and the step's top beside it), so its border is shorter than its faces' outlines together
        [Test]
        public void ASurfaceOnSeveralBrushes_IsOutlinedByItsBorder()
        {
            PartsWindowWithStairs(out var generators);
            var treads = ChiselSurfaceBrowserWindow.SurfacesOfPart(generators, (int)Chisel.Core.StairsSurface.TreadTop);
            Assume.That(treads.Count, Is.GreaterThan(2), "on each step");
            double faces = 0;
            foreach (var face in treads)
                faces += LengthOf(Chisel.Core.ChiselWireframe.CreateWireframe(face.brush, face.surfaceIndex));
            var border = ChiselOutlineRenderer.SurfaceBorderOf(new GeneratorSurface(generators[0], (int)Chisel.Core.StairsSurface.TreadTop));
            Assert.That(LengthOf(border), Is.LessThan(faces - 1e-3), "no lines where the faces meet");
        }

        static double LengthOf(Chisel.Core.ChiselWireframe wireframe)
        {
            Assert.That(wireframe, Is.Not.Null);
            double length = 0;
            var vertices = wireframe.Vertices;
            var lines    = wireframe.VisibleOuterLines;
            for (int i = 0; i < lines.Length; i += 2)
                length += Unity.Mathematics.math.distance(vertices[lines[i]], vertices[lines[i + 1]]);
            return length;
        }

        static HashSet<GeneratorSurface> GeneratorSurfacesOf(IEnumerable<SurfaceReference> faces)
        {
            var surfaces = new HashSet<GeneratorSurface>();
            foreach (var face in faces)
                surfaces.Add(face.GeneratorSurface);
            return surfaces;
        }

        static HashSet<GeneratorSurface> AllSurfacesOf(IEnumerable<ChiselGeneratorComponent> generators)
        {
            var faces = new List<SurfaceReference>();
            foreach (var generator in generators)
                ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, faces);
            return GeneratorSurfacesOf(faces);
        }

        // Outside the surface tools, surfaces are drawn only while asked for: the selected ones for a part picked in the
        // browser, the highlighted ones whenever there are some
        [Test]
        public void SurfacesAreDrawnOutsideTheSurfaceTools_OnlyWhileAsked()
        {
            Assert.That(ChiselOutlineRenderer.DrawsSurfaces(surfaceTool: true,  showSelected: false, selected: 0, highlighted: 0), Is.True);
            Assert.That(ChiselOutlineRenderer.DrawsSurfaces(surfaceTool: false, showSelected: false, selected: 3, highlighted: 0), Is.False);
            Assert.That(ChiselOutlineRenderer.DrawsSurfaces(surfaceTool: false, showSelected: true,  selected: 3, highlighted: 0), Is.True);
            Assert.That(ChiselOutlineRenderer.DrawsSurfaces(surfaceTool: false, showSelected: true,  selected: 0, highlighted: 0), Is.False);
            Assert.That(ChiselOutlineRenderer.DrawsSurfaces(surfaceTool: false, showSelected: false, selected: 0, highlighted: 2), Is.True);
        }

        ChiselSurfaceBrowserWindow PartsWindowWithStairs(out ChiselGeneratorComponent[] generators)
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            UpdateModels();
            generators = new ChiselGeneratorComponent[] { stairs };
            savedSelection = Selection.objects;
            savedSurfaces  = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            Selection.activeGameObject = stairs.gameObject;
            var window = EditorWindow.CreateWindow<ChiselSurfaceBrowserWindow>();
            created.Add(window);
            return window;
        }

        Object[] savedSelection;
        HashSet<SurfaceReference> savedSurfaces;

        // A row's name isn't cut off while there's room: it gets the width it needs, the material's name what's left
        [Test]
        public void ARowsName_GetsTheWidthItNeeds()
        {
            var name = new Rect(30, 0, 0, 20);
            var material = ChiselSurfaceBrowserWindow.NameAndMaterialRects(ref name, 230, 110);
            Assert.That(name.width, Is.EqualTo(110), "more than half the row");
            Assert.That(material.x, Is.GreaterThan(name.xMax), "the material's name after it");
            Assert.That(material.xMax, Is.EqualTo(230));

            name = new Rect(30, 0, 0, 20);
            material = ChiselSurfaceBrowserWindow.NameAndMaterialRects(ref name, 100, 110);
            Assert.That(name.xMax, Is.EqualTo(100), "no wider than the row");
            Assert.That(material.width, Is.Zero);
        }

        // The parts' section is as tall as it is sized, leaving the filters below it their smallest, and no taller than
        // all of its rows
        [Test]
        public void ThePartsSection_IsAsTallAsItIsSized()
        {
            const float sidebar = 600;
            var row     = ChiselSurfaceBrowserWindow.kPartRowHeight;
            var few     = ChiselSurfaceBrowserWindow.PartsContentHeight(4, true);
            var many    = ChiselSurfaceBrowserWindow.PartsContentHeight(50, true);
            Assert.That(many - few, Is.EqualTo(46 * row), "a row each");
            Assert.That(ChiselSurfaceBrowserWindow.PartsContentHeight(4, false), Is.LessThan(few), "without the preset button");

            Assert.That(ChiselSurfaceBrowserWindow.PartsSectionHeight(400, few, sidebar), Is.EqualTo(few), "all of a short list");
            Assert.That(ChiselSurfaceBrowserWindow.PartsSectionHeight(250, many, sidebar), Is.EqualTo(250), "as sized");
            Assert.That(ChiselSurfaceBrowserWindow.PartsSectionHeight(10, many, sidebar), Is.EqualTo(ChiselSurfaceBrowserWindow.kMinPartsHeight), "its smallest");
            var tallest = ChiselSurfaceBrowserWindow.PartsSectionHeight(5000, many, sidebar);
            Assert.That(sidebar - tallest, Is.GreaterThanOrEqualTo(ChiselSurfaceBrowserWindow.kMinFiltersHeight), "the filters keep their smallest");
        }

        // A part selected with the arrow keys is scrolled into view, and a part in view stays where it is
        [Test]
        public void APartSelected_IsScrolledIntoView()
        {
            var row = ChiselSurfaceBrowserWindow.kPartRowHeight;
            var view = 10 * row;
            Assert.That(ChiselSurfaceBrowserWindow.ScrolledTo(0, 20, view), Is.EqualTo(20 * row - view + row), "below the view: at its bottom");
            Assert.That(ChiselSurfaceBrowserWindow.ScrolledTo(15 * row, 3, view), Is.EqualTo(3 * row), "above the view: at its top");
            Assert.That(ChiselSurfaceBrowserWindow.ScrolledTo(5 * row, 8, view), Is.EqualTo(5 * row), "in view: left as it is");
        }

        // All puts a material on every side of every generator, in one undo step
        [Test]
        public void All_PutsTheMaterialOnEverySide_AndCanBeUndone()
        {
            var a = Stairs();
            var b = Stairs();
            b.SurfaceDefinition.surfaces[(int)Chisel.Core.StairsSurface.TreadTop].RenderMaterial = NewMaterial();
            var before = new List<Material>();
            foreach (var surface in b.SurfaceDefinition.surfaces)
                before.Add(surface.RenderMaterial);

            var material = NewMaterial();
            Undo.IncrementCurrentGroup();
            ChiselSurfaceBrowserWindow.ApplyToAllParts(new[] { a, b }, material);
            foreach (var stairs in new[] { a, b })
            {
                foreach (var surface in stairs.SurfaceDefinition.surfaces)
                    Assert.That(surface.RenderMaterial, Is.SameAs(material), stairs.name);
            }

            Undo.PerformUndo();
            for (int i = 0; i < before.Count; i++)
                Assert.That(b.SurfaceDefinition.surfaces[i].RenderMaterial, Is.EqualTo(before[i]), i.ToString());
        }

        // With several generators, a part whose materials differ is mixed; applying sets it on all of them
        [Test]
        public void SeveralGenerators_ShowMixed_AndAllTakeTheMaterial()
        {
            var a = Stairs();
            var b = Stairs();
            var tread = ChiselSurfaceBrowserWindow.PartsOf(new[] { a }).Find(part => part.index == (int)Chisel.Core.StairsSurface.TreadTop);
            b.SurfaceDefinition.surfaces[tread.index].RenderMaterial = NewMaterial();

            var both = new[] { a, b };
            var mixed = ChiselSurfaceBrowserWindow.PartsOf(both).Find(part => part.index == tread.index);
            Assert.That(mixed.mixed, Is.True);
            Assert.That(mixed.material, Is.Null);

            var material = NewMaterial();
            ChiselSurfaceBrowserWindow.ApplyToPart(both, tread.index, material);
            var same = ChiselSurfaceBrowserWindow.PartsOf(both).Find(part => part.index == tread.index);
            Assert.That(same.mixed, Is.False);
            Assert.That(same.material, Is.SameAs(material));
        }
    }
}
