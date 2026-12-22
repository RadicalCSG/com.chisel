using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The rules the round generators' handles share: a drag that would make one flat isn't taken, and of the sizes of the
    // box around one only those typed in change
    [TestFixture]
    public class ChiselRoundHandleRulesTests
    {
        const float kFlat = ChiselGeneratorLimits.kMinSize * 0.5f;

        GameObject cameraObject;
        Camera     previousCamera;

        // its measurements are where the camera sees them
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

        [Test]
        public void AHeight_IsFromBottomToTop([Values(2f, -2f)] float height)
        {
            var handles = new FakeChiselHandles();
            Assert.That(handles.TryGetHeight(1, 1 + height, dragged: true, out var got), Is.True);
            Assert.That(got, Is.EqualTo(height));
            Assert.That(handles.changeRefused, Is.False);
        }

        [Test]
        public void AFlatHeight_IsNotTaken_ItsDragIsRefused([Values(kFlat, -kFlat, 0f)] float height)
        {
            var handles = new FakeChiselHandles();
            Assert.That(handles.TryGetHeight(1, 1 + height, dragged: true, out _), Is.False);
            Assert.That(handles.changeRefused, Is.True);
        }

        // another handle changed it: nothing of the height is refused
        [Test]
        public void AFlatHeight_NotDragged_IsNotRefused()
        {
            var handles = new FakeChiselHandles();
            Assert.That(handles.TryGetHeight(1, 1 + kFlat, dragged: false, out _), Is.False);
            Assert.That(handles.changeRefused, Is.False);
        }

        [Test]
        public void ATypedSize_ChangesThatSizeAlone()
        {
            var size  = new float3(2, 3, 4);
            var shown = new float3(2, 3, 4);
            Assert.That(ChiselGeneratorLimits.TypedSize(size, shown, new float3(5, 3, 4)), Is.EqualTo(new float3(5, 3, 4)));
            Assert.That(ChiselGeneratorLimits.TypedSize(size, shown, new float3(2, 6, 4)), Is.EqualTo(new float3(2, 6, 4)));
            Assert.That(ChiselGeneratorLimits.TypedSize(size, shown, new float3(2, 3, 7)), Is.EqualTo(new float3(2, 3, 7)));
        }

        // its box shows how high it is; built downwards, it stays built downwards
        [Test]
        public void ATypedHeight_KeepsItsSign()
        {
            var size  = new float3(2, -3, 4);
            var shown = new float3(2,  3, 4);
            Assert.That(ChiselGeneratorLimits.TypedSize(size, shown, new float3(2, 5, 4)), Is.EqualTo(new float3(2, -5, 4)));
            Assert.That(ChiselGeneratorLimits.TypedSize(size, shown, new float3(6, 3, 4)), Is.EqualTo(new float3(6, -3, 4)));
        }

        static float3 Typed<D>(float3 diameter, string measurement, float value) where D : IChiselNodeGenerator, new()
        {
            var definition = new D();
            definition.Reset();
            var settings = typeof(D).GetField(nameof(ChiselSphereDefinition.settings));
            var boxed    = settings.GetValue(definition);
            boxed.GetType().GetField(nameof(ChiselSphere.diameterXYZ)).SetValue(boxed, diameter);
            settings.SetValue(definition, boxed);
            definition.Validate();

            var handles = new FakeChiselHandles { measurementToType = (measurement, value) };
            definition.OnEdit(handles);
            Assert.That(handles.modified, Is.True, $"{measurement} typed in");
            boxed = settings.GetValue(definition);
            return (float3)boxed.GetType().GetField(nameof(ChiselSphere.diameterXYZ)).GetValue(boxed);
        }

        [Test]
        public void AHemisphereBuiltDown_TypedHigher_StaysBuiltDown()
        {
            Assert.That(Typed<ChiselHemisphereDefinition>(new float3(1, -0.5f, 1), "Height", 2), Is.EqualTo(new float3(1, -2, 1)));
        }

        [Test]
        public void ASphereBuiltDown_TypedHigher_StaysBuiltDown()
        {
            Assert.That(Typed<ChiselSphereDefinition>(new float3(1, -0.5f, 1), "Height", 2), Is.EqualTo(new float3(1, -2, 1)));
        }

        // a ball's diameter is its height too
        [Test]
        public void ABallBuiltDown_TypedWider_StaysBuiltDown()
        {
            Assert.That(Typed<ChiselSphereDefinition>(new float3(1, -1, 1), "Diameter", 2), Is.EqualTo(new float3(2, -2, 2)));
        }
    }
}
