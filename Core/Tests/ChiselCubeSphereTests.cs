using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A sphere and a hemisphere made as a cube: each of the cube's sides is a surface with all of a texture on it
    [TestFixture]
    public class ChiselCubeSphereTests
    {
        static readonly float3[] kDiameters = { new(1), new(3, 1, 2), new(2, -1, 2), new(40, 30, 40) };

        static ChiselSphere Sphere(float3 diameter, int segments)
        {
            var settings = ChiselSphere.DefaultSettings;
            settings.shape        = SphereShape.CubeSphere;
            settings.diameterXYZ  = diameter;
            settings.cubeSegments = segments;
            return settings;
        }

        static ChiselHemisphere Hemisphere(float3 diameter, int segments)
        {
            var settings = ChiselHemisphere.DefaultSettings;
            settings.shape        = SphereShape.CubeSphere;
            settings.diameterXYZ  = diameter;
            settings.cubeSegments = segments;
            return settings;
        }

        static List<Face> Faces(bool dome, float3 diameter, int segments) => dome ? OfBrush(Hemisphere(diameter, segments)) : OfBrush(Sphere(diameter, segments));

        [Test]
        public void ItIsConvexAndClosed([Values] bool dome, [ValueSource(nameof(kDiameters))] float3 diameter, [Values(1, 2, 3, 4, 8)] int segments)
        {
            var faces = Faces(dome, diameter, segments);
            AssertConvexAndPlanar(new List<List<Face>> { faces });
            var edges = new HashSet<(float3, float3)>();
            foreach (var face in faces)
            {
                for (int i = 0; i < face.corners.Length; i++)
                    Assert.That(edges.Add((face.corners[i], face.corners[(i + 1) % face.corners.Length])), Is.True, "an edge twice");
            }
            foreach (var (from, to) in edges)
                Assert.That(edges.Contains((to, from)), Is.True, $"nothing at the other side of the edge from {from} to {to}");
        }

        [Test]
        public void ItFillsItsBox([Values] bool dome, [ValueSource(nameof(kDiameters))] float3 diameter)
        {
            var (min, max) = Extents(new List<List<Face>> { Faces(dome, diameter, 4) });
            var size = math.abs(diameter);
            var down = diameter.y < 0;
            Assert.That(math.distance(min, new float3(-size.x * 0.5f, down ? -size.y : 0, -size.z * 0.5f)), Is.LessThan(1e-3f));
            Assert.That(math.distance(max, new float3( size.x * 0.5f, down ? 0 : size.y,  size.z * 0.5f)), Is.LessThan(1e-3f));
        }

        // its surfaces face the way a box's of the same name do
        [Test]
        public void ItsSides_AreNamedAsABoxs([Values] bool dome)
        {
            var box      = new ChiselBox { bounds = new MinMaxAABB { Min = new float3(-1), Max = new float3(1) } };
            var boxFaces = OfBrush(box);
            var settings = Sphere(new float3(2), 4);
            foreach (var face in Faces(dome, new float3(2), 4))
            {
                if (dome && face.surface == CubeSphere.kBottom)
                    continue;
                var boxFace = boxFaces.Find(other => box.GetSurfaceName(other.surface) == settings.GetSurfaceName(face.surface));
                Assert.That(boxFace.corners, Is.Not.Null);
                Assert.That(math.dot(boxFace.plane.xyz, face.plane.xyz), Is.GreaterThan(0.2f), settings.GetSurfaceName(face.surface));
            }
        }

        // all of the texture on each side; a dome's sides, half as high, have the half of it a sphere's have there
        [Test]
        public void EachSide_HasItsPartOfTheTexture([Values] bool dome, [Values(1, 3)] int across, [Values(1, 2)] int up, [Values(2, -2)] float height)
        {
            var sphere     = Sphere(new float3(2, height, 2), 4);
            var hemisphere = Hemisphere(new float3(2, height, 2), 4);
            sphere.repeatsAcross = hemisphere.repeatsAcross = across;
            sphere.repeatsUp     = hemisphere.repeatsUp     = up;
            var faces = dome ? OfBrush(hemisphere) : OfBrush(sphere);
            for (int side = dome ? CubeSphere.kTop : CubeSphere.kBottom; side < CubeSphere.kSides; side++)
            {
                var min = new float2(float.MaxValue);
                var max = new float2(float.MinValue);
                foreach (var face in faces)
                {
                    if (face.surface != side)
                        continue;
                    foreach (var uv in face.cornerUVs)
                    {
                        min = math.min(min, uv);
                        max = math.max(max, uv);
                    }
                }
                var half = dome && side > CubeSphere.kTop;
                var from = new float2(0,      half && height > 0 ? up * 0.5f : 0);
                var to   = new float2(across, half && height < 0 ? up * 0.5f : up);
                Assert.That(math.distance(min, from), Is.LessThan(1e-4f), $"side {side} from {min}");
                Assert.That(math.distance(max, to),   Is.LessThan(1e-4f), $"side {side} to {max}");
            }
        }

        [Test]
        public void ItsTexture_GoesOnOverASide_AndIsntMirrored([Values] bool dome, [Values] bool fit, [Values(2, -2)] float height)
        {
            var sphere     = Sphere(new float3(3, height, 2), 4);
            var hemisphere = Hemisphere(new float3(3, height, 2), 4);
            sphere.fitTexture = hemisphere.fitTexture = fit;
            var faces = dome ? OfBrush(hemisphere) : OfBrush(sphere);
            for (int a = 0; a < faces.Count; a++)
            {
                var face = faces[a];
                var area = 0.0f;
                for (int i = 1; i + 1 < face.corners.Length; i++)
                {
                    var u = face.cornerUVs[i]     - face.cornerUVs[0];
                    var v = face.cornerUVs[i + 1] - face.cornerUVs[0];
                    area += u.x * v.y - u.y * v.x;
                }
                // as a face with its surface's own mapping has
                Assert.That(area, Is.LessThan(0), $"mirrored on side {face.surface}");
                for (int b = a + 1; b < faces.Count; b++)
                {
                    if (faces[b].surface != face.surface)
                        continue;
                    for (int i = 0; i < face.corners.Length; i++)
                    for (int j = 0; j < faces[b].corners.Length; j++)
                    {
                        if (math.distance(face.corners[i], faces[b].corners[j]) < kEpsilon)
                            Assert.That(math.distance(face.cornerUVs[i], faces[b].cornerUVs[j]), Is.LessThan(1e-4f), $"the texture jumps at {face.corners[i]}");
                    }
                }
            }
        }

        // going round it, where one side's texture ends the next one's starts
        [Test]
        public void ItsSides_GoOnFromOneToTheNext([Values] bool dome)
        {
            var faces = Faces(dome, new float3(2), 4);
            var met   = 0;
            foreach (var a in faces)
            foreach (var b in faces)
            {
                if (a.surface <= CubeSphere.kTop || b.surface <= CubeSphere.kTop || a.surface >= b.surface)
                    continue;
                for (int i = 0; i < a.corners.Length; i++)
                for (int j = 0; j < b.corners.Length; j++)
                {
                    if (math.distance(a.corners[i], b.corners[j]) > kEpsilon)
                        continue;
                    met++;
                    var jump = a.cornerUVs[i] - b.cornerUVs[j];
                    Assert.That(math.distance(jump, math.round(jump)), Is.LessThan(1e-4f));
                    Assert.That(jump.y, Is.EqualTo(0).Within(1e-4f));
                }
            }
            Assert.That(met, Is.GreaterThan(0));
        }

        [Test]
        public void ItsSegments_AreKeptInRange()
        {
            var sphere = Sphere(new float3(1), 0);
            sphere.Validate();
            Assert.That(sphere.cubeSegments, Is.EqualTo(1));
            sphere.cubeSegments = 1000;
            sphere.Validate();
            Assert.That(sphere.cubeSegments, Is.EqualTo(CubeSphere.kMaxSegments));
            var hemisphere = Hemisphere(new float3(1), 3);
            hemisphere.Validate();
            Assert.That(hemisphere.cubeSegments, Is.EqualTo(4), "its rim is on the grid");
        }

        // the handles' lines are the edges of its squares, each once
        [Test]
        public void ItsLines_AreItsSquaresEdges([Values] bool dome, [Values(2, 4)] int segments)
        {
            var settings = Hemisphere(new float3(2), segments);
            var sphere   = Sphere(new float3(2), segments);
            var lines = new List<Vector3>();
            if (dome) BrushMeshFactory.GetCubeSphereLines(settings.Cube, 0, settings.CubeRadius, lines);
            else      BrushMeshFactory.GetCubeSphereLines(sphere.Cube, sphere.CubeCentre, sphere.CubeRadius, lines);
            var faces = dome ? OfBrush(settings) : OfBrush(sphere);
            var edges = new List<(float3, float3)>();
            foreach (var face in faces)
                for (int i = 0; i < face.corners.Length; i++)
                    edges.Add((face.corners[i], face.corners[(i + 1) % face.corners.Length]));
            var seen = new List<(float3 from, float3 to)>();
            for (int i = 0; i < lines.Count; i += 2)
            {
                float3 from = lines[i], to = lines[i + 1];
                Assert.That(edges.Exists(edge => math.distance(edge.Item1, from) < kEpsilon && math.distance(edge.Item2, to) < kEpsilon), Is.True, $"{from} to {to}");
                Assert.That(seen.Exists(line => (math.distance(line.from, from) < kEpsilon && math.distance(line.to, to) < kEpsilon) ||
                                                (math.distance(line.from, to) < kEpsilon && math.distance(line.to, from) < kEpsilon)), Is.False, "a line twice");
                seen.Add((from, to));
            }
            // the top's grid, and on each side its rows but the top's and its columns but the right's
            var domeLines = 2 * segments * (segments + 1) + 4 * 2 * segments * (segments / 2);
            Assert.That(seen.Count, Is.EqualTo(dome ? domeLines : 12 * segments * segments));
        }
    }
}
