using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Drawn down, a cylinder's top is below its bottom: its diameters are measured as on the same one drawn up
    [TestFixture]
    public class ChiselCylinderMeasurementTests
    {
        static (string name, Vector3 from, Vector3 to, Vector3 offset)[] Measured(CylinderShapeType type, bool down, float cameraY, System.Action<Camera, (string name, Vector3 from, Vector3 to, Vector3 offset)> seen = null)
        {
            const float kHeight = 4;
            var definition = new ChiselCylinderDefinition();
            definition.Reset();
            definition.settings.type            = type;
            definition.settings.isElliptical    = false;
            // the same shape either way: the wider circle is the lower one
            definition.settings.topDiameterX    = definition.settings.topDiameterZ    = down ? 3 : 2;
            definition.settings.bottomDiameterX = definition.settings.bottomDiameterZ = type == CylinderShapeType.Cylinder ? 2 : down ? 2 : 3;
            definition.settings.height          = down ? -kHeight : kHeight;
            definition.settings.bottomOffset    = down ? kHeight : 0;

            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(0, cameraY, -10);
                camera.transform.LookAt(new Vector3(0, kHeight * 0.5f, 0));
                Camera.SetupCurrent(camera);
                var handles = new FakeChiselHandles();
                definition.OnEdit(handles);
                var diameters = handles.measurements.FindAll(measured => measured.name == "Diameter");
                // the lower one first
                diameters.Sort((a, b) => a.from.y.CompareTo(b.from.y));
                seen?.Invoke(camera, diameters[0]);
                return diameters.ToArray();
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
        }

        // from above, from in between its ends, and from below
        [Test]
        public void DrawnDown_ItsDiametersAreWhereTheyAreDrawnUp([Values(CylinderShapeType.Cylinder, CylinderShapeType.ConicalFrustum)] CylinderShapeType type, [Values(9, 2, -5)] float cameraY)
        {
            var up   = Measured(type, down: false, cameraY);
            var down = Measured(type, down: true,  cameraY);
            Assert.That(up, Has.Length.EqualTo(type == CylinderShapeType.Cylinder ? 1 : 2));
            Assert.That(down, Has.Length.EqualTo(up.Length));
            for (int i = 0; i < up.Length; i++)
            {
                Assert.That(Vector3.Distance(down[i].from,   up[i].from),   Is.LessThan(1e-4f), "from");
                Assert.That(Vector3.Distance(down[i].to,     up[i].to),     Is.LessThan(1e-4f), "to");
                Assert.That(Vector3.Distance(down[i].offset, up[i].offset), Is.LessThan(1e-4f), "the side of it");
            }
        }

        // seen from any height, it's above the cylinder or below it, not in front of it or behind it
        [Test]
        public void ItsDiameterIsAboveOrBelowIt([Values] bool down)
        {
            for (int cameraY = -20; cameraY <= 20; cameraY++)
            {
                float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
                var line = Vector3.zero;
                Measured(CylinderShapeType.Cylinder, down, cameraY, (camera, measured) =>
                {
                    line = camera.WorldToViewportPoint((measured.from + measured.to) * 0.5f + measured.offset * 0.1f);
                    for (int i = 0; i < 72; i++)
                    {
                        var around = Quaternion.AngleAxis(i * 5, Vector3.up) * Vector3.right;
                        for (int end = 0; end <= 4; end += 4)
                        {
                            var y = camera.WorldToViewportPoint(around + Vector3.up * end).y;
                            lowest  = Mathf.Min(lowest, y);
                            highest = Mathf.Max(highest, y);
                        }
                    }
                });
                Assert.That(line.y > highest || line.y < lowest, $"at {line.y}, between {lowest} and {highest}, from a height of {cameraY}");
            }
        }

        // its height dragged, it is only measured where it can be typed in: along a round one's outline, on an elliptical
        // one's box
        [Test]
        public void ItsHeightDragged_IsMeasuredOnce([Values] bool elliptical)
        {
            var definition = new ChiselCylinderDefinition();
            definition.Reset();
            definition.settings.isElliptical = elliptical;
            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(0, 5, -10);
                camera.transform.LookAt(Vector3.zero);
                Camera.SetupCurrent(camera);
                var handles = new FakeChiselHandles { focused = true };
                definition.OnEdit(handles);
                Assert.That(handles.renderedMeasurements, Has.No.Member("Height"));
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
