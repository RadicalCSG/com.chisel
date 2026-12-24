using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Chisel.Editors.Tests
{
    // Chisel's toolbar buttons and toggles listen to the editor's events only while they are shown: the events are
    // static, so an element still listening once its toolbar is gone stays alive, and is called, for the whole session
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    // its statics are tables, filled once and never changed
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselToolbarElementTests
    {
        // The editor events the toolbar elements listen to
        static readonly (Type type, string name)[] kEvents =
        {
            (typeof(ChiselSelectionManager), nameof(ChiselSelectionManager.GeneratorSelectionUpdated)),
            (typeof(ChiselSelectionManager), nameof(ChiselSelectionManager.OperationNodesSelectionUpdated)),
            (typeof(ChiselSelectionManager), nameof(ChiselSelectionManager.NodeOperationUpdated)),
            (typeof(ChiselEditToolBase),     nameof(ChiselEditToolBase.SnapSettingChanged)),
            (typeof(ToolManager),            nameof(ToolManager.activeToolChanged)),
            (typeof(ChiselViewOptions),      nameof(ChiselViewOptions.Changed)),
        };

        EditorWindow window;

        [TearDown]
        public void TearDown()
        {
            if (window != null)
                window.Close();
            window = null;
        }

        // How many listen to each event
        static Dictionary<string, int> Listeners()
        {
            var listeners = new Dictionary<string, int>();
            foreach (var (type, name) in kEvents)
            {
                var field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(field, Is.Not.Null, $"{type.Name}.{name} is no longer kept in a field by that name");
                listeners[$"{type.Name}.{name}"] = (field.GetValue(null) as Delegate)?.GetInvocationList().Length ?? 0;
            }
            return listeners;
        }

        static string Show(Dictionary<string, int> listeners)
        {
            return string.Join(", ", listeners.Select(listener => $"{listener.Key}={listener.Value}"));
        }

        static IEnumerable<Type> ChiselsToolbarElements()
        {
            return TypeCache.GetTypesWithAttribute<EditorToolbarElementAttribute>()
                            .Where(type => !type.IsAbstract && type.Assembly == typeof(ChiselEditorResources).Assembly)
                            .OrderBy(type => type.Name);
        }

        [UnityTest]
        public IEnumerator EveryToolbarElement_ListensOnlyWhileShown()
        {
            var types = ChiselsToolbarElements().ToList();
            Assert.That(types, Is.Not.Empty, "no toolbar elements found");

            var before = Listeners();
            var elements = types.Select(type => (VisualElement)Activator.CreateInstance(type, nonPublic: true)).ToList();
            Assert.That(Show(Listeners()), Is.EqualTo(Show(before)), "made but not shown");

            window = ScriptableObject.CreateInstance<EditorWindow>();
            window.ShowUtility();
            foreach (var element in elements)
                window.rootVisualElement.Add(element);
            yield return null;

            var shown = Listeners();
            foreach (var (type, name) in kEvents)
            {
                var key = $"{type.Name}.{name}";
                Assert.That(shown[key], Is.GreaterThan(before[key]), $"shown, nothing listens to {key}");
            }

            foreach (var element in elements)
                element.RemoveFromHierarchy();
            Assert.That(Show(Listeners()), Is.EqualTo(Show(before)), "no longer shown");
        }
    }
}
