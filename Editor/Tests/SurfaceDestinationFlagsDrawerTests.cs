using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class SurfaceDestinationFlagsDrawerTests
    {
        // The labels are measured with the editor's styles, which only exist once a window was drawn
        [OneTimeSetUp]
        public void LoadStyles() => GUIEventWindow.Run(new Event { type = EventType.Layout }, () => { });

        // The narrower the field, the fewer toggles go to a row, which takes more height: two rows, three, then one each
        [Test]
        public void TheNarrowerTheField_TheMoreRows()
        {
            var columns = new[] { 3, 2, 1 };
            var rows    = new[] { 2, 3, 5 };
            var widths  = new[] { SurfaceDestinationFlagsPropertyDrawer.WidthFor(3), SurfaceDestinationFlagsPropertyDrawer.WidthFor(2), 60 };
            Assert.That(widths[0], Is.GreaterThan(widths[1]));
            var line = SurfaceDestinationFlagsPropertyDrawer.HeightFor(60) / 5;
            for (int i = 0; i < columns.Length; i++)
            {
                Assert.That(SurfaceDestinationFlagsPropertyDrawer.ColumnsFor(widths[i]), Is.EqualTo(columns[i]), $"{widths[i]} wide");
                Assert.That(SurfaceDestinationFlagsPropertyDrawer.HeightFor(widths[i]), Is.EqualTo(rows[i] * line).Within(0.001f), $"{widths[i]} wide");
                if (i > 0)
                    Assert.That(SurfaceDestinationFlagsPropertyDrawer.ColumnsFor(widths[i - 1] - 1), Is.EqualTo(columns[i]), "a little too narrow");
            }
        }
    }
}
