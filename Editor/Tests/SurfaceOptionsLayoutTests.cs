using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The Surface Options overlay's material block, and the hotspot diagnostics drawn only where their overlay is
    [TestFixture]
    public class SurfaceOptionsLayoutTests
    {
        // The labels are measured with the editor's styles, which only exist once a window was drawn
        [OneTimeSetUp]
        public void LoadStyles() => GUIEventWindow.Run(new Event { type = EventType.Layout }, () => { });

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

        // As wide as the overlay always is, the flags take two rows, beside a preview as high as the block
        [Test]
        public void TheSurfaceFlags_TakeTwoRows_InTheOverlay()
        {
            var width = ChiselSurfaceOverlay.MinWidth;
            var position = new Rect(0, 0, width, ChiselUVToolCommon.MaterialPropHeight(width));
            var flags = ChiselUVToolCommon.FlagsRect(position);
            Assert.That(flags.x, Is.GreaterThan(0), "beside the preview");
            Assert.That(SurfaceDestinationFlagsPropertyDrawer.UsedHeight(flags), Is.EqualTo(SurfaceDestinationFlagsPropertyDrawer.HeightFor(1000)).Within(0.01f));
        }

        // The same in the inspector: a surface's material block makes room for its flags at the width its field has
        [Test]
        public void TheSurfaceFlagsInTheInspector_FitTheirRoom_AtEveryWidth()
        {
            for (float width = 100; width <= 700; width += 10)
            {
                var position = new Rect(0, 0, width, ChiselUVToolCommon.FixedMaterialPropHeight);
                var flags = ChiselUVToolCommon.FlagsRect(position);
                Assert.That(SurfaceDestinationFlagsPropertyDrawer.UsedHeight(flags), Is.LessThanOrEqualTo(flags.height + 0.01f), $"at {width} wide");
            }
        }

        // A height that follows the width goes back and forth with the inspector's scrollbar, which takes some of the width
        // when the surfaces are too high for it
        [Test]
        public void TheMaterialBlockInTheInspector_IsAsHigh_AtEveryWidth()
        {
            var gameObject = new GameObject("Surface layout test");
            try
            {
                using var serializedObject = new SerializedObject(gameObject.AddComponent<ChiselBoxComponent>());
                var property = MaterialOf(serializedObject, 0);
                var label    = new GUIContent("Material");
                var drawer   = new ChiselMaterialPropertyDrawer();
                var heights  = new System.Collections.Generic.List<float>();
                GUIEventWindow.Run(new Event { type = EventType.Repaint }, () =>
                {
                    for (float width = 100; width <= 700; width += 50)
                    {
                        drawer.OnGUI(new Rect(0, 0, EditorGUIUtility.labelWidth + width, drawer.GetPropertyHeight(property, label)), property, label);
                        heights.Add(drawer.GetPropertyHeight(property, label));
                    }
                });
                Assert.That(heights.Distinct().Count(), Is.EqualTo(1), string.Join(", ", heights));
            }
            finally { Object.DestroyImmediate(gameObject); }
        }

        // The button that adds metadata is one line high under the material, and shows all of its text beside the preview
        [Test]
        public void TheAddMetadataButton_FitsItsText_AtEveryWidth()
        {
            var textWidth = 0f;
            GUIEventWindow.Run(new Event { type = EventType.Layout }, () => textWidth = GUI.skin.button.CalcSize(ChiselUVToolCommon.kAddMaterialMetadataContent).x);
            for (float width = 150; width <= 700; width++)
            {
                var position = new Rect(0, 0, width, ChiselUVToolCommon.FixedMaterialPropHeight);
                var button   = ChiselUVToolCommon.AddMetadataRect(position);
                Assert.That(button.width, Is.GreaterThanOrEqualTo(textWidth), $"at {width} wide");
                Assert.That(button.height, Is.EqualTo(EditorGUIUtility.singleLineHeight));
                Assert.That(button.y, Is.GreaterThanOrEqualTo(EditorGUIUtility.singleLineHeight), "under the material");
            }
        }

        // Turning one surface's preview leaves the other surfaces' as they are, also on another object
        [Test]
        public void TurningAPreview_LeavesTheOthers()
        {
            var first  = new GameObject("Surface layout test");
            var second = new GameObject("Surface layout test");
            try
            {
                using var firstObject  = new SerializedObject(first.AddComponent<ChiselBoxComponent>());
                using var secondObject = new SerializedObject(second.AddComponent<ChiselBoxComponent>());
                var turned   = ChiselUVToolCommon.PreviewDirectionKey(MaterialOf(firstObject, 0));
                var others   = new[] { ChiselUVToolCommon.PreviewDirectionKey(MaterialOf(firstObject, 1)), ChiselUVToolCommon.PreviewDirectionKey(MaterialOf(secondObject, 0)) };
                var before   = ChiselUVToolCommon.GetPreviewDirection(turned);
                try
                {
                    ChiselUVToolCommon.SetPreviewDirection(turned, new Vector2(10, 40));
                    Assert.That(ChiselUVToolCommon.GetPreviewDirection(turned), Is.EqualTo(new Vector2(10, 40)));
                    foreach (var other in others)
                        Assert.That(ChiselUVToolCommon.GetPreviewDirection(other), Is.EqualTo(before));
                }
                finally { SessionState.EraseVector3(turned); }
            }
            finally
            {
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
            }
        }

        // One of the selected objects can have no material on the surface
        [Test]
        public void AddingMetadata_SkipsASurfaceWithoutAMaterial()
        {
            var gameObject = new GameObject("Surface layout test");
            try
            {
                var box = gameObject.AddComponent<ChiselBoxComponent>();
                using var serializedObject = new SerializedObject(box);
                var material = MaterialOf(serializedObject, 0).FindPropertyRelative(ChiselMaterial.kMaterialFieldName);
                material.objectReferenceValue = null;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
                Assert.DoesNotThrow(() => ChiselUVToolCommon.AddMaterialMetadata(material));
            }
            finally { Object.DestroyImmediate(gameObject); }
        }

        static SerializedProperty MaterialOf(SerializedObject serializedObject, int surface)
        {
            var surfaces = serializedObject.FindProperty(nameof(ChiselBoxComponent.surfaceArray) + "." + nameof(ChiselSurfaceArray.surfaces));
            return surfaces.GetArrayElementAtIndex(surface).FindPropertyRelative(ChiselSurface.kChiselMaterialName);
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

        // A view mode left on doesn't color the scene where its overlay (with the controls to turn it off) isn't shown
        [Test]
        public void HotspotDiagnostics_AreOnlyDrawnWhereTheirOverlayIs()
        {
            var mode = ChiselHotspotDiagnosticsView.Mode;
            var sceneView = TestSceneView.Open();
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
                TestSceneView.Close(sceneView);
            }
        }
    }
}
