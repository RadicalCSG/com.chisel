using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.EditorTools;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public class ChiselToolsContextTests
    {
        // The tools that name the Chisel Tools context in their [EditorTool], in the order the editor shows them
        internal static List<Type> ToolsOfTheContext()
        {
            return TypeCache.GetTypesWithAttribute<EditorToolAttribute>()
                            .Select(type => (type, attribute: type.GetCustomAttribute<EditorToolAttribute>(inherit: false)))
                            .Where(tool => tool.attribute != null && tool.attribute.targetContext == typeof(ChiselToolsContext))
                            .OrderBy(tool => tool.attribute.toolPriority)
                            .Select(tool => tool.type)
                            .ToList();
        }

        // The scene view's tools overlay shows the context's tools: that is where the surface tools are picked
        [Test]
        public void SurfaceTools_AreInTheSceneViewsTools()
        {
            var tools = ToolsOfTheContext();
            Assert.That(tools, Does.Contain(typeof(ChiselPaintTool)));
            Assert.That(tools, Does.Contain(typeof(ChiselUVTool)));
            Assert.That(tools, Does.Contain(typeof(ChiselPolygonDecalTool)));
        }

        // The editor orders a context's tools by their priorities, and tools of equal priority by hash codes that differ
        // each time it starts; so each tool has its own priority
        [Test]
        public void ChiselTools_KeepTheirOrder()
        {
            var getMetaData = typeof(EditorToolContext).Assembly.GetType("UnityEditor.EditorTools.EditorToolUtility")?
                                  .GetMethod("GetMetaData", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Type) }, null);
            Assert.That(getMetaData, Is.Not.Null, "the editor no longer has EditorToolUtility.GetMetaData(Type)");
            var tools = ToolsOfTheContext();
            Assert.That(tools, Is.EqualTo(new[]
            {
                typeof(ChiselPlacementTool),
                typeof(ChiselEditGeneratorTool),
                typeof(ChiselExtrudeTool),
                typeof(ChiselClipTool),
                typeof(ChiselUVTool),
                typeof(ChiselPaintTool),
                typeof(ChiselPolygonDecalTool),
                typeof(ChiselMovePivotTool)
            }));
            var priorities = tools.Select(tool =>
            {
                var metaData = getMetaData.Invoke(null, new object[] { tool });
                return (int)metaData.GetType().GetProperty("priority", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(metaData);
            }).ToList();
            Assert.That(priorities, Is.Unique, "the editor reads equal priorities");
        }

        // A tool the context lists itself as well would be shown twice: the editor adds both
        [Test]
        public void ChiselTools_AreShownOnce()
        {
            var context = ScriptableObject.CreateInstance<ChiselToolsContext>();
            try
            {
                Assert.That(context.GetAdditionalToolTypes().Intersect(ToolsOfTheContext()), Is.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(context);
            }
        }

        // Each tool's options overlay is shown while that tool is in use, and goes away with whichever tool comes next,
        // also one that isn't built on ChiselEditToolBase
        [Test]
        public void AToolsOverlay_IsShownOnlyWhileItIsInUse()
        {
            var previousContext = ToolManager.activeContextType;
            var previousTool    = ToolManager.activeToolType;
            var placement = new ChiselPlacementOptionsOverlay();
            var surface   = new ChiselSurfaceOverlay();
            var decal     = new ChiselPolygonDecalOverlay();
            var selection = Selection.objects;
            try
            {
                Selection.activeObject = null;     // a selected polygon decal shows its overlay with any tool
                ToolManager.SetActiveContext<ChiselToolsContext>();
                ToolManager.SetActiveTool<ChiselPlacementTool>();
                Assume.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselPlacementTool)));
                Assert.That((placement.visible, surface.visible), Is.EqualTo((true, false)), "placing");

                ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
                Assert.That((placement.visible, surface.visible, decal.visible), Is.EqualTo((false, false, true)), "drawing a polygon decal after placing");

                ToolManager.SetActiveTool<ChiselUVTool>();
                Assert.That((placement.visible, surface.visible, decal.visible), Is.EqualTo((false, true, false)), "editing UVs");

                ToolManager.SetActiveTool<ChiselPaintTool>();
                Assert.That((placement.visible, surface.visible), Is.EqualTo((false, false)), "painting after editing UVs");
            }
            finally
            {
                Selection.objects = selection;
                if (previousContext != null && ToolManager.activeContextType != previousContext)
                    ToolManager.SetActiveContext(previousContext);
                if (previousTool != null && ToolManager.activeToolType != previousTool)
                    ToolManager.SetActiveTool(previousTool);
            }
        }

        // The polygon decal tool has its own icon, not the free draw generator's
        [Test]
        public void PolygonDecalTool_HasItsOwnIcon()
        {
            var tool = ScriptableObject.CreateInstance<ChiselPolygonDecalTool>();
            try
            {
                Assert.That(tool.toolbarIcon.image, Is.Not.Null);
                Assert.That(System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(tool.toolbarIcon.image)), Does.EndWith("polygon_decal").Or.EndWith("polygon_decal@2x"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tool);
            }
        }
    }
}
