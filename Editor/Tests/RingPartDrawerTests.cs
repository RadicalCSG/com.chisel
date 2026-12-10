using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Where a torus starts, shown as a percentage of the way round it, for each selected torus by its own pieces
    [TestFixture]
    public class RingPartDrawerTests
    {
        const float kEpsilon = 1e-4f;

        sealed class Holder : ScriptableObject
        {
            public float start;
            public float straightLengthX;
            public float straightLengthZ;
            public float other;
        }

        static readonly RingPartAttribute kRing = new(nameof(Holder.straightLengthX), nameof(Holder.straightLengthZ));

        // round, and with straight sides along x: a quarter of the way round is at 90 degrees on the one, and halfway along
        // its side at 90 degrees on the other; each shows a quarter
        [Test]
        public void APercentage_IsSetOnEachByItsOwnPieces()
        {
            var round    = ScriptableObject.CreateInstance<Holder>();
            var straight = ScriptableObject.CreateInstance<Holder>();
            straight.straightLengthX = 2;
            try
            {
                using var serializedObject = new SerializedObject(new Object[] { round, straight });
                var property = serializedObject.FindProperty(nameof(Holder.start));
                RingPartDrawer.SetPercentage(property, kRing, 25);

                Assert.That(RingOutline.Angle(round.start), Is.EqualTo(90).Within(kEpsilon), "round");
                Assert.That(straight.start, Is.EqualTo(2.5f).Within(kEpsilon), "halfway along the side at 90 degrees");
                Assert.That(RingPartDrawer.Percentage(property, kRing), Is.EqualTo(25).Within(kEpsilon), "both a quarter");

                straight.start = 2;
                serializedObject.Update();
                Assert.That(RingPartDrawer.Percentage(property, kRing), Is.Null, "different");
            }
            finally
            {
                Object.DestroyImmediate(round);
                Object.DestroyImmediate(straight);
            }
        }

        // dragged on past 100% it goes on round from 0%, and back past 0% from 100%
        [TestCase(125,  25)]
        [TestCase(-10,  90)]
        [TestCase(100,  0)]
        [TestCase(-250, 50)]
        public void APercentage_WrapsRound(float percent, float wrapped)
        {
            Assert.That(RingPartDrawer.Wrapped(percent), Is.EqualTo(wrapped).Within(kEpsilon));
            var holder = ScriptableObject.CreateInstance<Holder>();
            try
            {
                using var serializedObject = new SerializedObject(holder);
                var property = serializedObject.FindProperty(nameof(Holder.start));
                RingPartDrawer.SetPercentage(property, kRing, percent);
                Assert.That(RingPartDrawer.Percentage(property, kRing), Is.EqualTo(wrapped).Within(kEpsilon));
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        // what was changed before it in the inspector is kept
        [Test]
        public void SettingAPercentage_KeepsWhatWasChangedBefore()
        {
            var holder = ScriptableObject.CreateInstance<Holder>();
            try
            {
                using var serializedObject = new SerializedObject(holder);
                serializedObject.FindProperty(nameof(Holder.other)).floatValue = 3;
                RingPartDrawer.SetPercentage(serializedObject.FindProperty(nameof(Holder.start)), kRing, 50);
                Assert.That(holder.other, Is.EqualTo(3));
                Assert.That(serializedObject.FindProperty(nameof(Holder.other)).floatValue, Is.EqualTo(3));
                Assert.That(RingOutline.Angle(holder.start), Is.EqualTo(180).Within(kEpsilon));
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }
    }
}
