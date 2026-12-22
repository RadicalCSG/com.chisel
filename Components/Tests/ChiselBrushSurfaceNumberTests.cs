using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A brush's faces are numbered with the surface each has. An edit keeps those numbers while it goes on, a face gone
    // keeping its surface for when it comes back; once it is done the surfaces are put in the order of the faces, one each,
    // their paint and displacement going with them.
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselBrushSurfaceNumberTests
    {
        readonly List<GameObject> objects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in objects)
                if (go) Object.DestroyImmediate(go);
            objects.Clear();
        }

        ChiselBrushComponent Brush(BrushMesh outline)
        {
            var go = new GameObject("__ChiselBrushSurfaceNumberTests Brush");
            objects.Add(go);
            var brush = go.AddComponent<ChiselBrushComponent>();
            brush.definition.BrushOutline = outline;
            brush.OnValidate();
            return brush;
        }

        static BrushMesh Box()
        {
            BrushMeshFactory.CreateBox(-Vector3.one, Vector3.one, out var box);
            return box;
        }

        // a 2x2x2 box brush, one surface per face, each with its own uv scale to tell them apart
        ChiselBrushComponent BoxBrush(out ChiselSurface[] surfaces)
        {
            var brush = Brush(Box());
            surfaces  = (ChiselSurface[])brush.SurfaceDefinition.surfaces.Clone();
            Assert.That(surfaces.Length, Is.EqualTo(6), "one surface per face");
            for (int s = 0; s < surfaces.Length; s++)
                surfaces[s].surfaceDetails.UV0 = new UVMatrix(new Vector4(s + 1, 0, 0, 0), new Vector4(0, s + 1, 0, 0));
            return brush;
        }

        static int FaceFacing(BrushMesh mesh, float3 normal)
        {
            for (int p = 0; p < mesh.polygons.Length; p++)
                if (math.dot(mesh.planes[p].xyz, math.normalize(normal)) > 0.9999f) return p;
            Assert.Fail($"no face facing {normal}");
            return -1;
        }

        static ChiselSurface SurfaceOf(ChiselBrushComponent brush, int face) =>
            brush.SurfaceDefinition.GetSurface(brush.definition.BrushOutline.polygons[face].descriptionIndex);

        // the outline with face p numbered number(p)
        static BrushMesh Numbered(BrushMesh outline, System.Func<int, int> number)
        {
            var numbered = new BrushMesh(outline);
            for (int p = 0; p < numbered.polygons.Length; p++)
                numbered.polygons[p].descriptionIndex = number(p);
            return numbered;
        }

        // paint on every surface s, its default value s, and displacement on surface 3
        static void Paint(ChiselBrushComponent brush)
        {
            for (int s = 0; s < 6; s++)
                brush.SetSurfacePaint(Grid(s, s));
            brush.SetSurfaceDisplacement(Grid(3, 0));
        }

        static ChiselSurfacePaint Grid(int surfaceIndex, float value) =>
            ChiselSurfacePaint.Create(surfaceIndex, ChiselPaintAttribute.Color, ChiselPaintComponents.X, new Vector4(value, 0, 0, 0),
                                      Vector3.zero, Vector3.right, Vector3.forward, new Vector2Int(2, 2));

        // which surface, as it was numbered before, the paint on the surface numbered s now came from; -1 for none
        static float PaintFrom(ChiselBrushComponent brush, int s) =>
            brush.GetSurfacePaint(s, ChiselPaintAttribute.Color)?.defaultValue.x ?? -1;

        [Test]
        public void Validated_AFaceKeepsTheSurfaceItIsNumberedWith()
        {
            var brush = BoxBrush(out var surfaces);

            brush.definition.BrushOutline = Numbered(brush.definition.BrushOutline, p => 5 - p);
            brush.OnValidate();

            for (int p = 0; p < 6; p++)
                Assert.That(SurfaceOf(brush, p), Is.SameAs(surfaces[5 - p]), $"face {p}");
        }

        // while an edge is dragged onto another a face can go and come back: its surface is kept
        [Test]
        public void Validated_TheSurfaceOfAFaceThatWent_IsPreserved()
        {
            var brush  = BoxBrush(out var surfaces);
            var before = brush.definition.BrushOutline;
            var right  = before.polygons[FaceFacing(before, new float3(1, 0, 0))].descriptionIndex;
            var top    = before.polygons[FaceFacing(before, new float3(0, 1, 0))].descriptionIndex;
            // the right and the top gone, a slope in their place numbered as the right
            var wedge  = new BrushMesh(before);
            var removed = new List<int>();
            for (int v = 0; v < wedge.vertices.Length; v++)
                if (wedge.vertices[v].x > 0 && wedge.vertices[v].y > 0) removed.Add(v);
            Assert.That(wedge.RemoveVertices(removed, right), Is.True);

            brush.definition.BrushOutline = wedge;
            brush.OnValidate();

            Assert.That(brush.SurfaceDefinition.surfaces.Length, Is.EqualTo(6), "the top's surface is kept");
            Assert.That(brush.SurfaceDefinition.surfaces[top], Is.SameAs(surfaces[top]), "the top's surface");
            Assert.That(SurfaceOf(brush, FaceFacing(wedge, new float3(1, 1, 0))), Is.SameAs(surfaces[right]), "the slope");
            foreach (var normal in new[] { new float3(-1, 0, 0), new float3(0, -1, 0), new float3(0, 0, 1), new float3(0, 0, -1) })
            {
                var face = FaceFacing(before, normal);
                Assert.That(SurfaceOf(brush, FaceFacing(wedge, normal)), Is.SameAs(surfaces[before.polygons[face].descriptionIndex]), $"the face facing {normal}");
            }
        }

        // an outline numbered with surfaces the brush doesn't have, made elsewhere, gets a surface per face
        [Test]
        public void Validated_NumbersThatDontFit_GiveASurfacePerFace()
        {
            var brush = BoxBrush(out _);

            brush.definition.BrushOutline = Numbered(brush.definition.BrushOutline, p => p == 0 ? 99 : p);
            brush.OnValidate();

            var surfaces = brush.SurfaceDefinition.surfaces;
            Assert.That(surfaces.Length, Is.EqualTo(6));
            for (int p = 0; p < 6; p++)
                Assert.That(brush.definition.BrushOutline.polygons[p].descriptionIndex, Is.EqualTo(p), $"face {p}");
            Assert.That(new HashSet<ChiselSurface>(surfaces).Count, Is.EqualTo(6), "each its own");
        }

        [Test]
        public void Numbered_TheSurfacesAreInTheOrderOfTheFaces_PaintGoingWithThem()
        {
            var brush = BoxBrush(out var surfaces);
            Paint(brush);
            var matchSeeds = new uint[6];
            for (int s = 0; s < 6; s++)
                matchSeeds[s] = HotspotSurface.MatchSeed(surfaces[s].surfaceDetails.hotspot.seed, s);
            brush.definition.BrushOutline = Numbered(brush.definition.BrushOutline, p => 5 - p);

            Assert.That(brush.NumberSurfacesByFaces(ChiselSurfaceArray.CreateNewSurface), Is.True);

            Assert.That(brush.SurfaceDefinition.surfaces.Length, Is.EqualTo(6));
            for (int p = 0; p < 6; p++)
            {
                Assert.That(brush.definition.BrushOutline.polygons[p].descriptionIndex, Is.EqualTo(p), $"face {p}'s number");
                Assert.That(brush.SurfaceDefinition.surfaces[p], Is.SameAs(surfaces[5 - p]), $"face {p}'s surface");
                Assert.That(PaintFrom(brush, p), Is.EqualTo(5 - p), $"face {p}'s paint");
                Assert.That(HotspotSurface.MatchSeed(brush.SurfaceDefinition.surfaces[p].surfaceDetails.hotspot.seed, p),
                            Is.EqualTo(matchSeeds[5 - p]), $"face {p}'s hotspot tiles");
            }
            Assert.That(brush.SurfaceDisplacement.Count, Is.EqualTo(1));
            Assert.That(brush.SurfaceDisplacement[0].surfaceIndex, Is.EqualTo(2), "the displacement");
        }

        [Test]
        public void Numbered_AlreadyInOrder_NothingChanges()
        {
            var brush = BoxBrush(out var surfaces);
            Paint(brush);

            Assert.That(brush.NumberSurfacesByFaces(ChiselSurfaceArray.CreateNewSurface), Is.False);

            Assert.That(brush.SurfaceDefinition.surfaces, Is.EqualTo(surfaces));
            for (int s = 0; s < 6; s++)
                Assert.That(PaintFrom(brush, s), Is.EqualTo(s));
        }

        // a face split in two: the second piece gets a copy of the surface, the paint stays with the first
        [Test]
        public void Numbered_AFaceNumberedAsAnEarlierOne_GetsACopyOfItsSurface()
        {
            var brush = BoxBrush(out var surfaces);
            Paint(brush);
            brush.definition.BrushOutline = Numbered(brush.definition.BrushOutline, p => p == 2 ? 1 : p);

            brush.NumberSurfacesByFaces(ChiselSurfaceArray.CreateNewSurface);

            var copy = brush.SurfaceDefinition.surfaces[2];
            Assert.That(copy, Is.Not.SameAs(surfaces[1]), "its own surface");
            Assert.That(copy.RenderMaterial, Is.EqualTo(surfaces[1].RenderMaterial), "the material");
            Assert.That(copy.surfaceDetails.UV0, Is.EqualTo(surfaces[1].surfaceDetails.UV0), "the uvs");
            Assert.That(HotspotSurface.MatchSeed(copy.surfaceDetails.hotspot.seed, 2),
                        Is.EqualTo(HotspotSurface.MatchSeed(surfaces[1].surfaceDetails.hotspot.seed, 1)), "the hotspot tiles");
            Assert.That(PaintFrom(brush, 1), Is.EqualTo(1), "the paint stays with the first");
            Assert.That(PaintFrom(brush, 2), Is.EqualTo(-1), "the copy has none; surface 2's went with it");
        }

        [Test]
        public void Numbered_ANewFace_GetsANewSurface()
        {
            var brush = BoxBrush(out var surfaces);
            Paint(brush);
            var made = ChiselSurfaceArray.CreateNewSurface();
            brush.definition.BrushOutline = Numbered(brush.definition.BrushOutline, p => p == 0 ? 6 : p);

            brush.NumberSurfacesByFaces(() => made);

            Assert.That(brush.SurfaceDefinition.surfaces.Length, Is.EqualTo(6));
            Assert.That(brush.SurfaceDefinition.surfaces[0], Is.SameAs(made));
            Assert.That(PaintFrom(brush, 0), Is.EqualTo(-1), "no face has surface 0 any more: its paint goes");
            for (int p = 1; p < 6; p++)
                Assert.That(brush.SurfaceDefinition.surfaces[p], Is.SameAs(surfaces[p]), $"face {p}");
        }
    }
}
