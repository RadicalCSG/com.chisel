using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public class ChiselSurfaceDetailsDrawerTests
    {
        sealed class Holder : ScriptableObject
        {
            public int contents;
        }

        // A surface's smoothing groups say what they do, wherever they are shown, and so does each group's toggle
        [Test]
        public void SmoothingGroups_HaveATooltip()
        {
            var field   = typeof(Chisel.Core.SurfaceDetails).GetField(nameof(Chisel.Core.SurfaceDetails.smoothingGroup));
            var tooltip = (TooltipAttribute)System.Attribute.GetCustomAttribute(field, typeof(TooltipAttribute));
            Assert.That(tooltip, Is.Not.Null, "on the field");
            Assert.That(tooltip.tooltip, Is.EqualTo(Chisel.Core.SurfaceDetails.kSmoothingGroupTooltip));
            Assert.That(tooltip.tooltip, Does.Contain("smoothed together"));
            Assert.That(SurfaceDetailsPropertyDrawer.kSmoothingGroupContents.tooltip, Is.EqualTo(tooltip.tooltip), "on its label");
            for (int i = 0; i < 32; i++)
                Assert.That(SmoothingGroupPropertyDrawer.BitContent(i).tooltip, Does.Contain($"group {i + 1}"), $"group {i + 1}");
        }

        // The inspector draws the contents before the surfaces, and applies what changed after both: the surfaces'
        // drawer reading the object again must not lose the contents chosen just before
        [Test]
        public void ReadingTheObjectAgain_KeepsWhatWasChangedBefore()
        {
            var holder = ScriptableObject.CreateInstance<Holder>();
            try
            {
                using var serializedObject = new SerializedObject(holder);
                serializedObject.FindProperty(nameof(Holder.contents)).intValue = 2;
                SurfaceDetailsPropertyDrawer.Refresh(serializedObject);
                Assert.That(serializedObject.FindProperty(nameof(Holder.contents)).intValue, Is.EqualTo(2));
                Assert.That(holder.contents, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }
    }
}
