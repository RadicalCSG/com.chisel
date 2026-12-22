using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A button in the space next to the operation choices: with its name when that fits, else its icon alone
    [TestFixture]
    public class ChiselCompositeGUITests
    {
        [Test]
        public void AButtonWithRoomForItsName_ShowsItsName_AsWideAsItNeeds()
        {
            var space = new Rect(100, 20, 200, 18);
            Assert.That(ChiselCompositeGUI.TryFitButton(space, 120, out var button, out var withName), Is.True);
            Assert.That(withName, Is.True);
            Assert.That(button, Is.EqualTo(new Rect(100, 20, 120, 18)));
        }

        [Test]
        public void AButtonWithoutRoomForItsName_ShowsItsIconAlone()
        {
            var space = new Rect(100, 20, 60, 18);
            Assert.That(ChiselCompositeGUI.TryFitButton(space, 120, out var button, out var withName), Is.True);
            Assert.That(withName, Is.False);
            Assert.That(button.x, Is.EqualTo(100));
            Assert.That(button.width, Is.LessThanOrEqualTo(60));
            Assert.That(button.width, Is.GreaterThan(0));
        }

        [Test]
        public void AButtonWithoutRoomForItsIcon_IsNotShown()
        {
            var space = new Rect(100, 20, 10, 18);
            Assert.That(ChiselCompositeGUI.TryFitButton(space, 120, out _, out _), Is.False);
        }
    }
}
