using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The rotation row of a surface's texture placement: steps of 15, 45 and 90 degrees each way beside its field
    [TestFixture]
    public class RotationFieldTests
    {
        [Test]
        public void TheSteps_AreFifteenFortyFiveAndNinetyEachWay()
        {
            var labels = new string[HotspotTransformGUI.kTurns.Length];
            for (int i = 0; i < labels.Length; i++)
                labels[i] = HotspotTransformGUI.kTurnContents[i].text;
            Assert.That(labels, Is.EqualTo(new[] { "-90", "-45", "-15", "+15", "+45", "+90" }));
            Assert.That(HotspotTransformGUI.kTurns, Is.EqualTo(new[] { -90f, -45f, -15f, 15f, 45f, 90f }));
        }

        [TestCase(0, -15, 345)]
        [TestCase(350, 15, 5)]
        [TestCase(30, 45, 75)]
        [TestCase(-0f, 90, 90)]
        public void AStep_KeepsTheAngleWithinAFullTurn(float rotation, float turn, float expected)
        {
            Assert.That(HotspotTransformGUI.Turned(rotation, turn), Is.EqualTo(expected).Within(1e-4f));
        }

        // What was typed stays as it was typed, and an angle the rotate tool leaves (0 to 360) is shown the short way round
        [TestCase(30.1f), TestCase(-30.1f), TestCase(270), TestCase(180), TestCase(0)]
        public void ATypedAngle_IsShownAsTyped(float typed)
        {
            Assert.That(HotspotTransformGUI.ShownRotation(HotspotTransformGUI.StoredRotation(typed)), Is.EqualTo(typed));
        }

        [TestCase(345, 15)]
        [TestCase(15, -15)]
        [TestCase(0, 0)]
        public void ATurnLeftByTheRotateTool_IsShownTheShortWayRound(float stored, float shown)
        {
            Assert.That(HotspotTransformGUI.ShownRotation(stored), Is.EqualTo(shown).Within(1e-4f));
        }

        static string[] Shown(float width)
        {
            var shown = HotspotTransformGUI.TurnsShown(new Rect(0, 0, width, 18));
            var labels = new string[shown.Length];
            for (int i = 0; i < shown.Length; i++)
                labels[i] = HotspotTransformGUI.kTurnContents[shown[i]].text;
            return labels;
        }

        // With room for all the steps at their width they're all shown; with less, the 45 degree ones are left out, then
        // the 90 degree ones, and without room for the 15 degree ones there's only the field
        [Test]
        public void ANarrowRow_LeavesOutTheFortyFiveDegreeSteps_ThenTheNinetyDegreeOnes_ThenAll()
        {
            Assert.That(Shown(400), Is.EqualTo(new[] { "-90", "-45", "-15", "+15", "+45", "+90" }));
            Assert.That(Shown(180), Is.EqualTo(new[] { "-90", "-15", "+15", "+90" }));
            Assert.That(Shown(120), Is.EqualTo(new[] { "-15", "+15" }));
            Assert.That(Shown(60),  Is.Empty);
            var row = new Rect(10, 0, 60, 18);
            Assert.That(HotspotTransformGUI.RotationFieldRect(row), Is.EqualTo(row));
        }

        // However narrow the row, the buttons stay inside it and leave the field room to type in
        [Test]
        public void TheButtons_FitTheRow_AtEveryWidth()
        {
            for (float width = 60; width <= 600; width += 5)
            {
                var row = new Rect(10, 0, width, 18);
                var field = HotspotTransformGUI.RotationFieldRect(row);
                Assert.That(field.width, Is.GreaterThanOrEqualTo(Mathf.Min(HotspotTransformGUI.kMinRotationFieldWidth, width) - 0.01f), $"at {width} wide");
                var previous = field.xMax;
                var shown = HotspotTransformGUI.TurnsShown(row);
                for (int i = 0; i < shown.Length; i++)
                {
                    var button = HotspotTransformGUI.TurnButtonRect(row, i);
                    Assert.That(button.xMin, Is.EqualTo(previous).Within(0.01f), $"button {i} at {width} wide");
                    Assert.That(button.width, Is.GreaterThanOrEqualTo(0), $"button {i} at {width} wide");
                    previous = button.xMax;
                }
                Assert.That(previous, Is.EqualTo(row.xMax).Within(0.01f), $"at {width} wide");
            }
        }
    }
}
