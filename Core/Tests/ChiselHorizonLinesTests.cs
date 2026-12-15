using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The lines up the sides of a cylinder, cone or frustum are where its outline is as seen from the camera, whatever
    // its ends' width and depth are
    [TestFixture]
    public class ChiselHorizonLinesTests
    {
        public readonly struct Shape
        {
            public Shape(string name, float bottomX, float bottomZ, float topX, float topZ, float height = 4)
            {
                this.name = name; bottom = new float2(bottomX, bottomZ); top = new float2(topX, topZ); this.height = height;
            }
            readonly string        name;
            public readonly float2 bottom, top;
            public readonly float  height;
            public override string ToString() { return name; }
        }

        static readonly Shape[] Shapes =
        {
            new("round",                    1, 1, 1, 1),
            new("elliptical",               3, 1, 3, 1),
            new("very elliptical",          0.2f, 5, 0.2f, 5),
            new("drawn down",               3, 1, 3, 1, -4),
            new("cone",                     3, 1, 0, 0),
            new("cone drawn down",          3, 1, 0, 0, -4),
            new("frustum",                  3, 1, 1.5f, 0.5f),
            new("frustum, ends crossing",   3, 1, 1, 3),
        };

        static readonly Vector3[] Cameras =
        {
            new(0, 2, -20), new(12, 9, -14), new(-18, -7, 3), new(4, 25, 2), new(1, -30, 0.5f), new(0.5f, 40, 0), new(6, 0, 6),
        };

        static readonly Vector3 kBottom = new(0, 0.5f, 0);

        // the points all round both ends, as seen from the camera
        static List<(Vector2 point, bool top)> Seen(Shape shape, Vector3 camera, bool orthographic)
        {
            var middle  = kBottom + Vector3.up * (shape.height * 0.5f);
            var view    = Quaternion.Inverse(Quaternion.LookRotation(middle - camera, Vector3.right));
            var points  = new List<(Vector2, bool)>();
            for (int end = 0; end < 2; end++)
            {
                var radii = end == 1 ? shape.top : shape.bottom;
                for (int i = 0; i < 2000; i++)
                {
                    math.sincos(i * (2 * math.PI / 2000), out var sin, out var cos);
                    var point = view * (kBottom + new Vector3(cos * radii.x, end * shape.height, sin * radii.y) - camera);
                    points.Add((orthographic ? new Vector2(point.x, point.y) : new Vector2(point.x, point.y) / point.z, end == 1));
                }
            }
            return points;
        }

        // how often the outline round everything goes from one end to the other
        static int CountLines(List<(Vector2 point, bool top)> points)
        {
            points.Sort((a, b) => a.point.x != b.point.x ? a.point.x.CompareTo(b.point.x) : a.point.y.CompareTo(b.point.y));
            static double Turn(Vector2 a, Vector2 b, Vector2 c) { return ((double)b.x - a.x) * ((double)c.y - a.y) - ((double)b.y - a.y) * ((double)c.x - a.x); }
            var count = 0;
            for (int half = 0; half < 2; half++)
            {
                var hull = new List<(Vector2 point, bool top)>();
                foreach (var point in points)
                {
                    while (hull.Count > 1 && Turn(hull[^2].point, hull[^1].point, point.point) <= 0)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(point);
                }
                for (int i = 1; i < hull.Count; i++)
                {
                    if (hull[i - 1].top != hull[i].top)
                        count++;
                }
                points.Reverse();
            }
            return count;
        }

        static int Find(Shape shape, Vector3 camera, bool orthographic, out Vector3[] from, out Vector3[] to)
        {
            from = new Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
            to   = new Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
            var top  = kBottom + Vector3.up * shape.height;
            var view = orthographic ? (kBottom + top) * 0.5f - camera : camera;
            return IChiselHandleRendererExtensions.HorizonLines(kBottom, shape.bottom, top, shape.top, view, orthographic, from, to);
        }

        [Test]
        public void ItsLinesAreItsOutline([ValueSource(nameof(Shapes))] Shape shape, [ValueSource(nameof(Cameras))] Vector3 camera, [Values] bool orthographic)
        {
            var count = Find(shape, camera, orthographic, out var from, out var to);
            Assert.That(count, Is.EqualTo(CountLines(Seen(shape, camera, orthographic))), "as many as its outline has");

            for (int i = 0; i < count; i++)
            {
                AssertOnEnd(from[i], kBottom,                              shape.bottom);
                AssertOnEnd(to[i],   kBottom + Vector3.up * shape.height,  shape.top);

                // the plane through the camera and the line has the whole shape on one side
                var direction = orthographic ? kBottom + Vector3.up * (shape.height * 0.5f) - camera : from[i] - camera;
                var normal    = Vector3.Cross(to[i] - from[i], direction).normalized;
                float lowest = 0, highest = 0;
                for (int end = 0; end < 2; end++)
                {
                    var radii = end == 1 ? shape.top : shape.bottom;
                    for (int p = 0; p < 360; p++)
                    {
                        math.sincos(math.radians(p), out var sin, out var cos);
                        var distance = Vector3.Dot(kBottom + new Vector3(cos * radii.x, end * shape.height, sin * radii.y) - from[i], normal);
                        lowest  = Mathf.Min(lowest, distance);
                        highest = Mathf.Max(highest, distance);
                    }
                }
                Assert.That(Mathf.Min(-lowest, highest), Is.LessThan(1e-3f), $"line {i} goes across it");
            }
        }

        static void AssertOnEnd(Vector3 point, Vector3 center, float2 radii)
        {
            Assert.That(point.y, Is.EqualTo(center.y).Within(1e-5f));
            if (radii.x == 0)
                Assert.That(Vector3.Distance(point, center), Is.LessThan(1e-5f), "the tip");
            else
                Assert.That(math.length(new float2(point.x - center.x, point.z - center.z) / radii), Is.EqualTo(1).Within(1e-3f), "on the ellipse");
        }

        [Test]
        public void ItsEndsSeenCrossing_ItHasFour([Values] bool orthographic)
        {
            Assert.That(Find(new Shape("", 3, 1, 1, 3), new Vector3(0, 40, 0), orthographic, out _, out _), Is.EqualTo(4));
        }

        [Test]
        public void FromInside_ItHasNone()
        {
            Assert.That(Find(new Shape("", 3, 1, 3, 1), new Vector3(0.5f, 2, 0.2f), orthographic: false, out _, out _), Is.Zero);
        }

        [Test]
        public void StraightFromAbove_ItHasNone()
        {
            Assert.That(Find(new Shape("", 3, 1, 3, 1), new Vector3(0, 20, 0), orthographic: false, out _, out _), Is.Zero, "perspective");
            Assert.That(Find(new Shape("", 3, 1, 1, 0.5f), new Vector3(0, 20, 0), orthographic: true, out _, out _), Is.Zero, "orthographic");
        }

        [Test]
        public void WithoutAHeight_ItHasNone()
        {
            Assert.That(Find(new Shape("", 3, 1, 3, 1, 0), new Vector3(0, 5, 20), orthographic: false, out _, out _), Is.Zero);
        }

        // The cylinder generator draws them from the first time it's edited, at the size it has then
        [Test]
        public void ACylindersLinesAreOnItsEnds([Values(CylinderShapeType.Cylinder, CylinderShapeType.ConicalFrustum, CylinderShapeType.Cone)] CylinderShapeType type, [Values] bool orthographic)
        {
            var definition = new ChiselCylinderDefinition();
            definition.Reset();
            definition.settings.type            = type;
            definition.settings.isElliptical    = true;
            definition.settings.bottomDiameterX = 6;
            definition.settings.bottomDiameterZ = 2;
            definition.settings.topDiameterX    = 3;
            definition.settings.topDiameterZ    = 1.5f;
            definition.settings.height          = 4;
            definition.settings.bottomOffset    = 0;

            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.orthographic = orthographic;
                camera.transform.position = new Vector3(8, 6, -11);
                camera.transform.LookAt(new Vector3(0, 2, 0));
                Camera.SetupCurrent(camera);
                var handles = new FakeChiselHandles();
                definition.OnEdit(handles);

                var lines = handles.renderedHandles.ConvertAll(handle => (IChiselLineHandle)handle);
                Assert.That(lines, Has.Count.EqualTo(2));
                var bottom = new float2(3, 1);
                var top    = type switch { CylinderShapeType.Cylinder => bottom, CylinderShapeType.Cone => float2.zero, _ => new float2(1.5f, 0.75f) };
                var view   = orthographic ? camera.transform.forward : camera.transform.position;
                var from   = new Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
                var to     = new Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
                Assert.That(IChiselHandleRendererExtensions.HorizonLines(Vector3.zero, bottom, Vector3.up * 4, top, view, orthographic, from, to), Is.EqualTo(2));
                for (int i = 0; i < 2; i++)
                {
                    AssertOnEnd(lines[i].From, Vector3.zero,   bottom);
                    AssertOnEnd(lines[i].To,   Vector3.up * 4, top);
                    Assert.That(Vector3.Distance(lines[i].From, from[i]), Is.LessThan(1e-4f));
                    Assert.That(Vector3.Distance(lines[i].To,   to[i]),   Is.LessThan(1e-4f));
                }
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
