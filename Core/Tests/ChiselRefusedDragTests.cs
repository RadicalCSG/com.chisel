using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A drag that would make a generator flat isn't taken. The handles are told, so it is left as the drag's last step had
    // it, not as it was when the drag began
    [TestFixture]
    public class ChiselRefusedDragTests
    {
        GameObject cameraObject;
        Camera     previousCamera;

        // the cylinder's horizon is where the camera sees it
        [SetUp]
        public void SetUp()
        {
            previousCamera = Camera.current;
            cameraObject   = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = cameraObject.AddComponent<Camera>();
            camera.transform.position = new Vector3(0, 3, -10);
            camera.transform.LookAt(Vector3.zero);
            Camera.SetupCurrent(camera);
        }

        [TearDown]
        public void TearDown()
        {
            Camera.SetupCurrent(previousCamera);
            Object.DestroyImmediate(cameraObject);
        }

        static D Default<D>() where D : IChiselNodeGenerator, new()
        {
            var definition = new D();
            definition.Reset();
            definition.Validate();
            return definition;
        }

        static void AssertRefused<D>(D definition, FakeChiselHandles handles) where D : IChiselNodeGenerator
        {
            var before = JsonUtility.ToJson(definition);
            definition.OnEdit(handles);
            Assert.That(handles.modified,      Is.True, "dragged");
            Assert.That(handles.changeRefused, Is.True, "refused");
            Assert.That(JsonUtility.ToJson(definition), Is.EqualTo(before), "unchanged");
        }

        static void AssertTaken<D>(D definition, FakeChiselHandles handles) where D : IChiselNodeGenerator
        {
            var before = JsonUtility.ToJson(definition);
            definition.OnEdit(handles);
            Assert.That(handles.changeRefused, Is.False, "not refused");
            Assert.That(JsonUtility.ToJson(definition), Is.Not.EqualTo(before), "changed");
        }

        static FakeChiselHandles TopDraggedBy(float amount) =>
            new() { dragAxis = Vector3.up, dragFacing = Vector3.up, dragAmount = amount };

        static void TopDraggedOntoItsBottom<D>(System.Func<D, float> height) where D : IChiselNodeGenerator, new()
        {
            AssertRefused(Default<D>(), TopDraggedBy(-height(Default<D>())));
            AssertTaken(Default<D>(), TopDraggedBy(0.5f));
        }

        [Test] public void Capsule()    { TopDraggedOntoItsBottom<ChiselCapsuleDefinition>(d => d.settings.height); }
        [Test] public void Cylinder()   { TopDraggedOntoItsBottom<ChiselCylinderDefinition>(d => d.settings.height); }
        [Test] public void Sphere()     { TopDraggedOntoItsBottom<ChiselSphereDefinition>(d => d.settings.diameterXYZ.y); }
        [Test] public void Hemisphere() { TopDraggedOntoItsBottom<ChiselHemisphereDefinition>(d => d.settings.diameterXYZ.y); }
        [Test] public void Stadium()    { TopDraggedOntoItsBottom<ChiselStadiumDefinition>(d => d.settings.height); }

        static FakeChiselHandles BoxDraggedTo(Vector3 size) => new() { boundsDraggedTo = new Bounds(size * 0.5f, size) };

        [Test]
        public void Box()
        {
            AssertRefused(Default<ChiselBoxDefinition>(), BoxDraggedTo(new Vector3(2, 0, 2)));
            AssertTaken(Default<ChiselBoxDefinition>(), BoxDraggedTo(new Vector3(2, 3, 4)));
        }

        [Test]
        public void LinearStairs()
        {
            AssertRefused(Default<ChiselLinearStairsDefinition>(), BoxDraggedTo(new Vector3(2, -1, 4)));
            AssertTaken(Default<ChiselLinearStairsDefinition>(), BoxDraggedTo(new Vector3(2, 3, 4)));
        }

        [Test]
        public void AnEllipticalCapsulesBox()
        {
            static ChiselCapsuleDefinition Elliptical()
            {
                var definition = Default<ChiselCapsuleDefinition>();
                definition.settings.isElliptical = true;
                return definition;
            }
            AssertRefused(Elliptical(), BoxDraggedTo(new Vector3(2, 0, 2)));
            AssertTaken(Elliptical(), BoxDraggedTo(new Vector3(2, 3, 4)));
        }
    }
}
