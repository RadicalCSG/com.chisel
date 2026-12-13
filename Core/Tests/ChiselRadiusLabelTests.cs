using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A generator that shows its diameter or its width while one of its sizes is dragged doesn't also show a radius
    [TestFixture]
    public class ChiselRadiusLabelTests
    {
        static FakeChiselHandles Hovered(IChiselNodeGenerator definition)
        {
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
                return handles;
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void ACylinder_ShowsNoRadius([Values] bool elliptical)
        {
            var definition = new ChiselCylinderDefinition();
            definition.Reset();
            definition.settings.isElliptical = elliptical;
            Assert.That(Hovered(definition).renderedMeasurements, Has.No.Member("Radius"));
        }

        [Test]
        public void ASphere_ShowsNoRadius()
        {
            var definition = new ChiselSphereDefinition();
            definition.Reset();
            Assert.That(Hovered(definition).renderedMeasurements, Has.No.Member("Radius"));
        }

        [Test]
        public void AHemisphere_ShowsNoRadius()
        {
            var definition = new ChiselHemisphereDefinition();
            definition.Reset();
            Assert.That(Hovered(definition).renderedMeasurements, Has.No.Member("Radius"));
        }

        // the lines on the horizon of a round cylinder or capsule show nothing, those of spiral stairs, which hide their
        // diameters while one is dragged, show what they were given
        [Test]
        public void AHorizonLine_ShowsARadiusOnlyWhenNamed()
        {
            var handles = new FakeChiselHandles { focused = true };
            handles.DoHorizonLineHandle(new Vector3(1, 0, 0), new Vector3(1, 2, 0), Vector3.zero);
            Assert.That(handles.renderedMeasurements, Is.Empty);
            handles.DoHorizonLineHandle(new Vector3(1, 0, 0), new Vector3(1, 2, 0), Vector3.zero, "Outer Radius");
            Assert.That(handles.renderedMeasurements, Is.EqualTo(new[] { "Outer Radius" }));
        }
    }
}
