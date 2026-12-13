using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A round capsule's diameter is measured above it or below it, as a cylinder's is, drawn up or down
    [TestFixture]
    public class ChiselCapsuleMeasurementTests
    {
        [Test]
        public void ItsDiameterIsAboveOrBelowIt([Values] bool down)
        {
            const float kHeight = 4;
            var definition = new ChiselCapsuleDefinition();
            definition.Reset();
            definition.settings.height       = down ? -kHeight : kHeight;
            definition.settings.offsetY      = down ? kHeight : 0;
            definition.settings.diameterX    = definition.settings.diameterZ = 2;
            definition.settings.topHeight    = definition.settings.bottomHeight = 0.5f;
            var corners = GeneratedBrushes.OfBrush(definition.settings);

            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                Camera.SetupCurrent(camera);
                for (int cameraY = -20; cameraY <= 20; cameraY++)
                {
                    camera.transform.position = new Vector3(0, cameraY, -10);
                    camera.transform.LookAt(new Vector3(0, kHeight * 0.5f, 0));
                    var handles = new FakeChiselHandles();
                    definition.OnEdit(handles);
                    var diameters = handles.measurements.FindAll(measured => measured.name == "Diameter");
                    Assert.That(diameters, Has.Count.EqualTo(1));
                    var measured = diameters[0];
                    var line = camera.WorldToViewportPoint((measured.from + measured.to) * 0.5f + measured.offset * 0.1f);
                    float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
                    foreach (var face in corners)
                    {
                        foreach (var corner in face.corners)
                        {
                            var y = camera.WorldToViewportPoint(corner).y;
                            lowest  = Mathf.Min(lowest, y);
                            highest = Mathf.Max(highest, y);
                        }
                    }
                    Assert.That(line.y > highest || line.y < lowest, $"at {line.y}, between {lowest} and {highest}, from a height of {cameraY}");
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
