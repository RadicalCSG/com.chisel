using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;

namespace Chisel.Editors.Tests
{
    // A Chisel edit tool sets itself up when it becomes the active tool and takes all of it down again when any other
    // tool, Chisel's or Unity's, takes its place: its event handlers, its snap mask and the generator mode
    public sealed class ChiselEditToolSwitchTests
    {
        static readonly Type[] kEditTools =
        {
            typeof(ChiselPlacementTool),
            typeof(ChiselEditGeneratorTool),
            typeof(ChiselClipTool),
            typeof(ChiselUVTool),
            typeof(ChiselMovePivotTool)
        };

        // tools that aren't ChiselEditToolBase; null is Unity's Move tool
        static readonly Type[] kOtherTools =
        {
            typeof(ChiselSurfaceShapeTool),
            typeof(ChiselPaintTool),
            typeof(ChiselExtrudeTool),
            null
        };

        const BindingFlags kStatic   = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags kInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // the static events the edit tools subscribe to while they are active
        static readonly (Type owner, string name)[] kToolEvents =
        {
            (typeof(Selection),                     nameof(Selection.selectionChanged)),
            (typeof(Undo),                          nameof(Undo.undoRedoPerformed)),
            (typeof(EditorWindow),                  nameof(EditorWindow.windowFocusChanged)),
            (typeof(EditorApplication),             nameof(EditorApplication.focusChanged)),
            (typeof(ChiselSurfaceSelectionManager), nameof(ChiselSurfaceSelectionManager.SelectionChanged))
        };

        Type previousContext;
        Type previousTool;

        [SetUp]
        public void SetUp()
        {
            previousContext = ToolManager.activeContextType;
            previousTool    = ToolManager.activeToolType;
        }

        [TearDown]
        public void TearDown()
        {
            if (ToolManager.activeContextType != previousContext)
                ToolManager.SetActiveContext(previousContext);
            if (ToolManager.activeToolType != previousTool && previousTool != null)
                ToolManager.SetActiveTool(previousTool);
        }

        static void Activate(Type tool)
        {
            if (tool == null)
                Tools.current = Tool.Move;
            else
                ToolManager.SetActiveTool(tool);
        }

        static string Name(Type tool) { return tool == null ? "Move" : tool.Name; }

        // The handlers on the tool events that belong to the given types, named by event and method
        static List<string> HandlersOf(params Type[] types)
        {
            var found = new List<string>();
            foreach (var (owner, name) in kToolEvents)
            {
                var field = owner.GetField(name, kStatic);
                Assert.That(field, Is.Not.Null, $"{owner.Name}.{name} is no longer a static field or field-like event");
                if (field.GetValue(null) is not Delegate handlers)
                    continue;
                foreach (var handler in handlers.GetInvocationList())
                {
                    if (types.Contains(handler.Method.DeclaringType))
                        found.Add($"{owner.Name}.{name}: {handler.Method.DeclaringType.Name}.{handler.Method.Name}");
                }
            }
            return found;
        }

        // the types whose handlers the tool subscribes while active
        static Type[] HandlerTypesOf(Type tool)
        {
            return tool == typeof(ChiselUVTool) ? new[] { tool, typeof(ChiselUVToolCommon) } : new[] { tool };
        }

        static SnapSettings SnapModesOf(Type tool)
        {
            var instance = (ChiselEditToolBase)UnityEngine.Resources.FindObjectsOfTypeAll(tool).Single();
            return instance.ToolUsedSnappingModes;
        }

        static PropertyInfo IsGeneratingProperty =>
            typeof(ChiselPlacementToolInstance).GetProperty(nameof(ChiselPlacementToolInstance.IsGenerating), kInstance);

        [Test]
        public void SwitchingFromAnEditTool_TakesItDown([ValueSource(nameof(kEditTools))] Type from,
                                                        [ValueSource(nameof(kOtherTools))] Type to,
                                                        [Values(false, true)] bool inChiselContext)
        {
            if (inChiselContext)
                ToolManager.SetActiveContext<ChiselToolsContext>();
            else
                ToolManager.SetActiveContext<GameObjectToolContext>();
            Activate(null);
            Activate(from);
            Assert.That(ToolManager.activeToolType, Is.EqualTo(from));

            Assert.That(Snapping.SnapMask, Is.EqualTo(SnapModesOf(from)), $"{from.Name} didn't set its snap mask when it became active");
            var handlersWhileActive = HandlersOf(HandlerTypesOf(from));
            if (from == typeof(ChiselPlacementTool) || from == typeof(ChiselClipTool) || from == typeof(ChiselUVTool))
                Assert.That(handlersWhileActive, Is.Not.Empty, $"{from.Name} didn't subscribe its handlers when it became active");

            var generatorMode = ChiselGeneratorManager.GeneratorMode;
            if (from == typeof(ChiselPlacementTool))
            {
                Assert.That(generatorMode, Is.Not.Null);
                IsGeneratingProperty.SetValue(generatorMode, true);
            }

            Activate(to);
            if (to == null)
                Assert.That(Tools.current, Is.EqualTo(Tool.Move));
            else
                Assert.That(ToolManager.activeToolType, Is.EqualTo(to));

            var leftOver = HandlersOf(HandlerTypesOf(from));
            if (Snapping.SnapMask != SnapSettings.All)
                leftOver.Add($"snap mask {Snapping.SnapMask}");
            if (from == typeof(ChiselPlacementTool) && generatorMode.IsGenerating)
                leftOver.Add("generator mode still generating");
            Assert.That(leftOver, Is.Empty, $"{from.Name} left these behind after switching to {Name(to)}");
        }
    }
}
