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

        static float TextWidth(string name) => EditorStyles.miniButtonMid.CalcSize(new GUIContent(name)).x;

        [Test]
        public void WhereTheyFit_EveryNameIsShownWhole_AndTheRowIsFilled()
        {
            var available = TextWidth(kNames[0]) + TextWidth(kNames[1]) + 2;
            var widths = new float[kNames.Length];
            EnumToggleButtonsPropertyDrawer.ButtonWidths(kNames, available, widths);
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
            Assert.That(EnumToggleButtonsPropertyDrawer.IconsOf(typeof(Chisel.Core.SpiralStairsCenterType), new[] { "Open", "Solid", "Hollow" }), Is.Null);
        }

        [Test]
        public void WithRoomToSpare_TheLongerNameGetsTheWiderButton()
        {
            var widths = new float[kNames.Length];
            EnumToggleButtonsPropertyDrawer.ButtonWidths(kNames, 400, widths);
            Assert.That(widths[1], Is.GreaterThan(widths[0]));
            Assert.That(widths[0] + widths[1], Is.EqualTo(400).Within(1e-3f));
        }
    }
}
