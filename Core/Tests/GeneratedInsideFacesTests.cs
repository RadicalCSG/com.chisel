using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // The faces a generator's brushes have against each other are never output
    [TestFixture]
    public class GeneratedInsideFacesTests
    {
        // 1 m boxes
        static NativeList<GeneratedNode> Boxes(Unity.Entities.BlobAssetReference<InternalChiselSurfaceArray> surfaces, params float3[] mins)
        {
            var nodes = new NativeList<GeneratedNode>(mins.Length, Allocator.Temp);
            foreach (var min in mins)
            {
                Assert.That(BrushMeshFactory.CreateBox(min, min + 1, in surfaces, out var brushMesh, Allocator.Temp), Is.True);
                nodes.Add(GeneratedNode.GenerateBrush(brushMesh));
            }
            return nodes;
        }

        // The directions each brush's hidden faces face
        static List<List<float3>> Hidden(NativeList<GeneratedNode> nodes)
        {
            var hidden = new List<List<float3>>();
            foreach (var node in nodes)
            {
                ref var mesh = ref node.brushMesh.Value;
                var of = new List<float3>();
                for (int p = 0; p < mesh.polygons.Length; p++)
                {
                    var hiddenBy = mesh.polygons[p].surface.hiddenBy;
                    if (hiddenBy == 0)
                        continue;
                    Assert.That(hidden.Count + hiddenBy, Is.InRange(0, nodes.Length - 1), "by another brush");
                    of.Add(math.round(mesh.localPlanes[p].xyz));
                }
                hidden.Add(of);
            }
            return hidden;
        }

        static readonly float3 kRight = new(1, 0, 0), kLeft = new(-1, 0, 0);

        static List<List<float3>> HiddenOf(System.Action<NativeList<GeneratedNode>> change, params float3[] mins)
        {
            var surfaces = GeneratedBrushes.Surfaces(6);
            var nodes    = Boxes(surfaces, mins);
            try
            {
                change?.Invoke(nodes);
                GeneratedInsideFaces.Hide(nodes.AsArray());
                return Hidden(nodes);
            }
            finally
            {
                foreach (var node in nodes)
                    node.brushMesh.Dispose();
                nodes.Dispose();
                surfaces.Dispose();
            }
        }

        [Test]
        public void TheFacesBetweenTwoBrushes_AreHidden()
        {
            var hidden = HiddenOf(null, 0, kRight);
            Assert.That(hidden[0], Is.EqualTo(new[] { kRight }));
            Assert.That(hidden[1], Is.EqualTo(new[] { kLeft }));
        }

        [Test]
        public void AFaceOnlyPartlyAgainstAnother_IsShown()
        {
            var hidden = HiddenOf(null, 0, new float3(1, 0.5f, 0));
            Assert.That(hidden[0], Is.Empty);
            Assert.That(hidden[1], Is.Empty);
        }

        // the steps of a staircase: each one's back is against a bigger face of the next, which isn't all against it
        [Test]
        public void AFaceAgainstABiggerOne_IsHidden_AndTheBiggerOneIsShown()
        {
            var surfaces = GeneratedBrushes.Surfaces(6);
            var nodes    = new NativeList<GeneratedNode>(2, Allocator.Temp);
            try
            {
                foreach (var max in new[] { new float3(1, 1, 1), new float3(2, 2, 1) })
                {
                    BrushMeshFactory.CreateBox(new float3(max.x - 1, 0, 0), max, in surfaces, out var brushMesh, Allocator.Temp);
                    nodes.Add(GeneratedNode.GenerateBrush(brushMesh));
                }
                GeneratedInsideFaces.Hide(nodes.AsArray());
                var hidden = Hidden(nodes);
                Assert.That(hidden[0], Is.EqualTo(new[] { kRight }));
                Assert.That(hidden[1], Is.Empty);
            }
            finally
            {
                foreach (var node in nodes)
                    node.brushMesh.Dispose();
                nodes.Dispose();
                surfaces.Dispose();
            }
        }

        // a face just off another's, as floats round, isn't all against it
        [Test]
        public void AFaceNextToAnother_IsShown([Values(1e-6f, -1e-6f)] float apart)
        {
            var hidden = HiddenOf(null, 0, new float3(1, apart, 0));
            Assert.That(hidden[0], Is.Empty);
            Assert.That(hidden[1], Is.Empty);
        }

        // the part of one that is inside the other
        [Test]
        public void AFaceInsideAnotherBrush_IsHidden()
        {
            var surfaces = GeneratedBrushes.Surfaces(6);
            var nodes    = new NativeList<GeneratedNode>(2, Allocator.Temp);
            try
            {
                BrushMeshFactory.CreateBox(float3.zero, new float3(2, 2, 2), in surfaces, out var big, Allocator.Temp);
                BrushMeshFactory.CreateBox(new float3(0.5f, 0.5f, 0.5f), new float3(3, 1, 1), in surfaces, out var bar, Allocator.Temp);
                nodes.Add(GeneratedNode.GenerateBrush(big));
                nodes.Add(GeneratedNode.GenerateBrush(bar));
                GeneratedInsideFaces.Hide(nodes.AsArray());
                var hidden = Hidden(nodes);
                Assert.That(hidden[0], Is.Empty);
                Assert.That(hidden[1], Is.EqualTo(new[] { kLeft }));
            }
            finally
            {
                foreach (var node in nodes)
                    node.brushMesh.Dispose();
                nodes.Dispose();
                surfaces.Dispose();
            }
        }

        // two brushes in the same place: the second one's faces are what is drawn
        [Test]
        public void FacesOnEachOtherFacingTheSameWay_AreShown()
        {
            var hidden = HiddenOf(null, 0, 0);
            Assert.That(hidden[0], Is.Empty);
            Assert.That(hidden[1], Is.Empty);
        }

        // the first is cut away before the second is added, so the second's face is drawn there
        [Test]
        public void ABrushThatCutsInBetweenThem_KeepsTheirFaces([Values(CSGOperationType.Subtractive, CSGOperationType.Intersecting)] CSGOperationType operation)
        {
            var hidden = HiddenOf(nodes => { var node = nodes[1]; node.operation = operation; nodes[1] = node; }, 0, 0, kRight);
            foreach (var of in hidden)
                Assert.That(of, Is.Empty);
        }

        [Test]
        public void ABrushThatCutsAfterThem_HidesTheirFaces([Values(CSGOperationType.Subtractive, CSGOperationType.Intersecting)] CSGOperationType operation)
        {
            var hidden = HiddenOf(nodes => { var node = nodes[2]; node.operation = operation; nodes[2] = node; }, 0, kRight, kRight);
            Assert.That(hidden[0], Is.EqualTo(new[] { kRight }));
            Assert.That(hidden[1], Is.EqualTo(new[] { kLeft }));
            Assert.That(hidden[2], Is.Empty);
        }

        [Test]
        public void BrushesMovedApart_AreShown()
        {
            var hidden = HiddenOf(nodes => { var node = nodes[1]; node.transformation = float4x4.Translate(new float3(0, 0, 2)); nodes[1] = node; }, 0, kRight);
            Assert.That(hidden[0], Is.Empty);
            Assert.That(hidden[1], Is.Empty);
        }

        // a ring of pieces: every one's two ends are against another's
        [Test]
        public void ATorus_HidesTheEndsOfItsPieces()
        {
            var settings = new ChiselTorus();
            settings.Reset();
            Assert.That(settings.Validate(), Is.True);
            var surfaces = GeneratedBrushes.Surfaces(settings.RequiredSurfaceCount);
            var count    = settings.PrepareAndCountRequiredBrushMeshes();
            var nodes    = new NativeList<GeneratedNode>(count, Allocator.Temp);
            try
            {
                nodes.Resize(count, NativeArrayOptions.ClearMemory);
                Assert.That(settings.GenerateNodes(surfaces, nodes, Allocator.Temp), Is.True);
                GeneratedInsideFaces.Hide(nodes.AsArray());
                var hidden = Hidden(nodes);
                Assert.That(count, Is.GreaterThan(3));
                for (int i = 0; i < count; i++)
                    Assert.That(hidden[i].Count, Is.EqualTo(2), $"piece {i} of {count}");
            }
            finally
            {
                foreach (var node in nodes)
                    node.brushMesh.Dispose();
                nodes.Dispose();
                surfaces.Dispose();
                settings.Dispose();
            }
        }
    }
}
