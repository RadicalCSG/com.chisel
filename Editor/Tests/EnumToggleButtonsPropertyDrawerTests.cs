using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The buttons of an enum drawn as toggle buttons share the row by how long their names are, so a long name isn't cut
    // off beside a short one
    [TestFixture]
    public sealed class EnumToggleButtonsPropertyDrawerTests
    {
        static readonly string[] kNames = { "Clockwise", "Counterclockwise" };

        // a name's width without the editor's styles, which are there only while a GUI is drawn
        static float TextWidth(string name) => 12 + name.Length * 7;

        [Test]
        public void WhereTheyFit_EveryNameIsShownWhole_AndTheRowIsFilled()
        {
            var available = TextWidth(kNames[0]) + TextWidth(kNames[1]) + 2;
            var widths = new float[kNames.Length];
            EnumToggleButtonsPropertyDrawer.ButtonWidths(kNames, available, widths, TextWidth);
            for (int i = 0; i < kNames.Length; i++)
                Assert.That(widths[i], Is.GreaterThanOrEqualTo(TextWidth(kNames[i])), kNames[i]);
            Assert.That(widths[0] + widths[1], Is.EqualTo(available).Within(1e-3f));
        }

        // the spiral stairs' winding names an icon for each value: its buttons show them; an enum without them shows names
        [Test]
        public void AnEnumWhoseValuesNameIcons_ShowsThem()
        {
            var winding = EnumToggleButtonsPropertyDrawer.IconsOf(typeof(Chisel.Core.SpiralStairsWinding), new[] { "Clockwise", "Counterclockwise" });
            Assert.That(winding, Is.Not.Null);
            foreach (var icons in winding)
            {
                Assert.That(icons[0].image, Is.Not.Null, "inactive");
                Assert.That(icons[1].image, Is.Not.Null, "active");
                Assert.That(icons[0].tooltip, Is.Not.Empty);
            }
            Assert.That(EnumToggleButtonsPropertyDrawer.IconsOf(typeof(Chisel.Core.CSGOperationType), new[] { "Additive" }), Is.Null);
        }

        // in a row too narrow for them, the icons' buttons are narrower instead of cut off at its end
        [Test]
        public void TheIconButtons_StayInTheirRow([Values(100, 160, 300)] float width)
        {
            const int kCount = 5;
            var row  = new Rect(10, 4, width, 20);
            var size = Mathf.Min(width / kCount, ToggleFlagsPropertyDrawer.Styles.kButtonSize);
            for (int i = 0; i < kCount; i++)
            {
                var button = EnumToggleButtonsPropertyDrawer.IconButton(row, i, kCount);
                Assert.That(button.width, Is.EqualTo(size).Within(1e-3f));
                Assert.That(button.xMax,  Is.EqualTo(row.xMax - (kCount - 1 - i) * size).Within(1e-3f), $"button {i}");
            }
        }

        // a choice's name is what its tooltip starts with, up to the colon
        [TestCase("Bottom: it stands on its origin", "Bottom")]
        [TestCase("UV Sphere: rings round it, coming together at its poles", "UV Sphere")]
        [TestCase("no name here", null)]
        [TestCase(": nothing in front", null)]
        [TestCase("", null)]
        [TestCase(null, null)]
        public void AChoicesName_IsTheStartOfItsTooltip(string tooltip, string expected)
        {
            Assert.That(EnumToggleButtonsPropertyDrawer.ChoiceName(tooltip), Is.EqualTo(expected));
        }

        // the choices Chisel shows have names: the winding's are its values' own
        [Test]
        public void TheWindingsChoices_HaveTheirNames()
        {
            var winding = EnumToggleButtonsPropertyDrawer.IconsOf(typeof(Chisel.Core.SpiralStairsWinding), new[] { "Clockwise", "Counterclockwise" });
            Assert.That(EnumToggleButtonsPropertyDrawer.ChoiceName(winding[0][0].tooltip), Is.EqualTo("Clockwise"));
            Assert.That(EnumToggleButtonsPropertyDrawer.ChoiceName(winding[1][0].tooltip), Is.EqualTo("Counterclockwise"));
        }

        // with room for every choice's name next to its icon, the buttons share the row, all the same width
        [Test]
        public void WithRoomForTheirNames_TheButtonsShowThem_AndShareTheRowEqually()
        {
            var row     = new Rect(10, 4, 300, 20);
            var buttons = new Rect[2];
            Assert.That(EnumToggleButtonsPropertyDrawer.TryPlaceNamedButtons(row, new[] { 80f, 120f }, 2, 100, buttons), Is.True);
            Assert.That(buttons[0], Is.EqualTo(new Rect(10, 4, 150, 20)));
            Assert.That(buttons[1], Is.EqualTo(new Rect(160, 4, 150, 20)));

            var three = new Rect[3];
            Assert.That(EnumToggleButtonsPropertyDrawer.TryPlaceNamedButtons(row, new[] { 40f, 60f, 50f }, 3, 100, three), Is.True);
            Assert.That(three[0], Is.EqualTo(new Rect(10, 4, 100, 20)));
            Assert.That(three[2], Is.EqualTo(new Rect(210, 4, 100, 20)));
        }

        // where a share of the row is less than the widest name needs, or than the least width, or when one has no name,
        // none shows its name
        [Test]
        public void WithoutRoomForTheirNames_OrWithoutAName_TheButtonsShowIconsOnly()
        {
            var buttons = new Rect[2];
            Assert.That(EnumToggleButtonsPropertyDrawer.TryPlaceNamedButtons(new Rect(10, 4, 239, 20), new[] { 80f, 120f }, 2, 100, buttons), Is.False);
            Assert.That(EnumToggleButtonsPropertyDrawer.TryPlaceNamedButtons(new Rect(10, 4, 199, 20), new[] { 40f, 60f }, 2, 100, buttons), Is.False);
            Assert.That(EnumToggleButtonsPropertyDrawer.TryPlaceNamedButtons(new Rect(10, 4, 300, 20), new[] { 80f, 0f }, 2, 100, buttons), Is.False);
        }

        [Test]
        public void WithRoomToSpare_TheLongerNameGetsTheWiderButton()
        {
            var widths = new float[kNames.Length];
            EnumToggleButtonsPropertyDrawer.ButtonWidths(kNames, 400, widths, TextWidth);
            Assert.That(widths[1], Is.GreaterThan(widths[0]));
            Assert.That(widths[0] + widths[1], Is.EqualTo(400).Within(1e-3f));
        }
    }
}
