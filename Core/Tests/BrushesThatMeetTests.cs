using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Which brushes the CSG looks at together: those that meet, unless all they share is a corner or a whole edge that is
    // one of both, which changes nothing about either's faces
    [TestFixture]
    public class BrushesThatMeetTests
    {
        static float3[] Box(float3 min, float3 max)
        {
            var points = new float3[8];
            for (int i = 0; i < 8; i++)
                points[i] = math.select(min, max, new bool3((i & 1) != 0, (i & 2) != 0, (i & 4) != 0));
            return points;
        }

        static float3[] Points(params float3[] points) { return points; }

        static IEnumerable<TestCaseData> Pairs()
        {
            TestCaseData Pair(string name, bool meet, float3[] other) => new TestCaseData(other, meet).SetName("Box and " + name);

            yield return Pair("one it overlaps",                 true,  Box(0.5f, 1.5f));
            yield return Pair("one inside it",                   true,  Box(0.25f, 0.75f));
            yield return Pair("one apart from it",               false, Box(2, 3));
            yield return Pair("one against its face",            true,  Box(new float3(1, 0, 0), new float3(2, 1, 1)));
            yield return Pair("one with the same corner",        false, Box(1, 2));
            yield return Pair("one with the same edge",          false, Box(new float3(1, 1, 0), new float3(2, 2, 1)));
            yield return Pair("one with a part of its edge",     true,  Box(new float3(1, 1, 0.25f), new float3(2, 2, 0.75f)));
            yield return Pair("one with half of its edge",       true,  Box(new float3(1, 1, 0), new float3(2, 2, 0.5f)));
            yield return Pair("one whose edge goes past its",    true,  Box(new float3(1, 1, 0), new float3(2, 2, 2)));
            yield return Pair("one whose edge starts past its",  true,  Box(new float3(1, 1, 0.5f), new float3(2, 2, 2)));
            yield return Pair("one with a corner on its edge",   true,  Points(new float3(1, 1, 0.5f), new float3(2, 1.5f, 0), new float3(2, 1.5f, 1), new float3(1.5f, 2, 0.5f)));
            yield return Pair("one with a corner in its face",   true,  Points(new float3(1, 0.5f, 0.5f), new float3(2, 0, 0), new float3(2, 1, 0), new float3(2, 0.5f, 1)));
            yield return Pair("one with its corner in an edge",  true,  Points(new float3(1, 1, 0), new float3(1, 1, 2), new float3(2, 1, 1), new float3(2, 2, 1)));
            yield return Pair("one with its corner in a face",   true,  Points(new float3(2, 0, 1), new float3(0, 2, 1), new float3(1, 1, 3), new float3(2, 2, 2)));
            yield return Pair("one with an edge across its face", true, Points(new float3(1, 0, 0), new float3(1, 1, 1), new float3(2, 0.25f, 0.75f), new float3(2, 0.75f, 0.25f)));
            yield return Pair("a pyramid with the same corner",  false, Points(new float3(1, 1, 1), new float3(2, 1.25f, 1), new float3(1.5f, 2, 1.25f), new float3(1.75f, 1.5f, 2)));
            yield return Pair("a pyramid with the same edge",    false, Points(new float3(1, 1, 0), new float3(1, 1, 1), new float3(2, 1.25f, 0.25f), new float3(1.5f, 2, 0.75f)));
        }

        [TestCaseSource(nameof(Pairs))]
        public void AreLookedAtTogether(float3[] other, bool meet)
        {
            var expected = meet ? IntersectionType.Intersection : IntersectionType.NoIntersection;
            using var box   = Build(Box(0, 1));
            using var brush = Build(other);
            Assert.That(IntersectionUtility.FindIntersectionExact(box, brush), Is.EqualTo(expected));
            Assert.That(IntersectionUtility.FindIntersectionExact(brush, box), Is.EqualTo(expected), "the other way round");
        }

        static BlobAssetReference<ExactBrush> Build(float3[] points)
        {
            var vectors = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++)
                vectors[i] = points[i];
            var surfaces = new ChiselSurfaceArray();
            BrushMeshFactory.CreateFromPoints(vectors, ref surfaces, out var mesh);
            using var blob = BrushMeshManager.ConvertToBrushMeshBlob(mesh, in surfaces);
            Assert.That(blob.IsCreated, "a brush");
            var builder = ExactFaceBuilder.Create();
            var corners = new ExactList<ExactVertex>(32);
            try
            {
                var brush = ExactBrushes.Build(blob, float4x4.identity, ref builder, ref corners, out var failure);
                Assert.That(failure, Is.EqualTo(ExactCSGStat.Count));
                Assert.That(brush.Value.cornerCount, Is.EqualTo(points.Length), "its corners");
                return brush;
            }
            finally
            {
                builder.Dispose();
                corners.Dispose();
            }
        }
    }
}
