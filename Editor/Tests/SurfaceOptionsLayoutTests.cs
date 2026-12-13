using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The Surface Options overlay's material block, and the hotspot diagnostics drawn only where their overlay is
    [TestFixture]
    public class SurfaceOptionsLayoutTests
    {
        // However wide the overlay, the surface flags fit between the material and the physics material: in a narrow one
        // they go one to a row, and the block grows for them
        [Test]
        public void TheSurfaceFlags_FitTheirRoom_AtEveryWidth()
        {
            for (float width = 150; width <= 700; width += 10)
            {
                var position = new Rect(0, 0, width, ChiselUVToolCommon.MaterialPropHeight(width));
                var flags = ChiselUVToolCommon.FlagsRect(position);
                Assert.That(SurfaceDestinationFlagsPropertyDrawer.UsedHeight(flags), Is.LessThanOrEqualTo(flags.height + 0.01f), $"at {width} wide");
            }
        }

        // The same in the inspector: a surface's material block makes room for its flags at the width its field has
        [Test]
        public void TheSurfaceFlagsInTheInspector_FitTheirRoom_AtEveryWidth()
        {
            for (float width = 100; width <= 700; width += 10)
            {
                var position = new Rect(0, 0, width, ChiselMaterialPropertyDrawer.HeightFor(width));
                var flags = ChiselUVToolCommon.FlagsRect(position);
                Assert.That(SurfaceDestinationFlagsPropertyDrawer.UsedHeight(flags), Is.LessThanOrEqualTo(flags.height + 0.01f), $"at {width} wide");
            }
        }

        // The helper surfaces and the hotspot diagnostics share one overlay, Chisel Diagnostics
        [Test]
        public void HelperSurfacesAndHotspotDiagnostics_ShareTheDiagnosticsOverlay()
        {
            var titles = TypeCache.GetTypesWithAttribute<UnityEditor.Overlays.OverlayAttribute>()
                                  .Where(type => type.Namespace != null && type.Namespace.StartsWith("Chisel", System.StringComparison.Ordinal))
                                  .Select(type => ((UnityEditor.Overlays.OverlayAttribute)System.Attribute.GetCustomAttribute(type, typeof(UnityEditor.Overlays.OverlayAttribute))).displayName)
                                  .ToList();
            Assert.That(titles, Has.Exactly(1).EqualTo("Chisel Diagnostics"));
            Assert.That(titles, Has.None.EqualTo("Chisel Helper Surfaces"));
            Assert.That(titles, Has.None.EqualTo("Chisel Hotspot Diagnostics"));
        }

        // A view mode left on doesn't colour the scene where its overlay (with the controls to turn it off) isn't shown
        [Test]
        public void HotspotDiagnostics_AreOnlyDrawnWhereTheirOverlayIs()
        {
            var mode = ChiselHotspotDiagnosticsView.Mode;
            var sceneView = EditorWindow.CreateWindow<SceneView>();
            try
            {
                ChiselHotspotDiagnosticsView.Mode = HotspotDiagnosticMode.Distortion;
                Assume.That(sceneView.TryGetOverlay("chisel-diagnostics", out var overlay), Is.True);
                overlay.displayed = false;
                Assert.That(ChiselHotspotDiagnosticsView.DrawsIn(sceneView), Is.False);
                overlay.displayed = true;
                Assert.That(ChiselHotspotDiagnosticsView.DrawsIn(sceneView), Is.True);
            }
            finally
            {
                ChiselHotspotDiagnosticsView.Mode = mode;
                sceneView.Close();
            }
        }
    }
}
