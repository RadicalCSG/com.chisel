using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Chisel.Editors.Tests
{
    // Chisel's buttons show their icons in their middle, so icons next to and under each other line up
    [TestFixture]
    public sealed class ChiselIconButtonTests
    {
        const float kMaxOffCenter = 0.5f;
        const string kIconClass = "unity-editor-toolbar-element__icon";

        EditorWindow window;

        [TearDown]
        public void TearDown()
        {
            if (window != null)
                window.Close();
            window = null;
        }

        static List<Type> ChiselsToolbarElements()
        {
            return TypeCache.GetTypesWithAttribute<EditorToolbarElementAttribute>()
                            .Where(type => !type.IsAbstract && type.Assembly.GetName().Name.StartsWith("com.chisel", StringComparison.Ordinal)
                                                            && !type.Assembly.GetName().Name.Contains("tests"))
                            .OrderBy(type => type.Name)
                            .ToList();
        }

        // Every button and toggle in a toolbar, in a row as a toolbar shows them
        [UnityTest]
        public IEnumerator EveryToolbarElementsIcon_IsCenteredInItsSlot()
        {
            var types = ChiselsToolbarElements();
            Assert.That(types, Is.Not.Empty, "no toolbar elements found");

            window = ScriptableObject.CreateInstance<EditorWindow>();
            window.position = new Rect(100, 100, 40 * types.Count + 40, 60);
            window.ShowUtility();

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            window.rootVisualElement.Add(row);
            var elements = new List<(Type type, VisualElement element)>();
            foreach (var type in types)
            {
                var element = (VisualElement)Activator.CreateInstance(type, nonPublic: true);
                row.Add(element);
                elements.Add((type, element));
            }

            // wait for the layout
            for (int frame = 0; frame < 10 && float.IsNaN(row.layout.width); frame++)
                yield return null;
            yield return null;

            var wrong = new List<string>();
            foreach (var (type, element) in elements)
            {
                var icon = element.Q<Image>(className: kIconClass);
                if (icon == null || icon.resolvedStyle.display == DisplayStyle.None)
                {
                    wrong.Add($"{type.Name}: no icon shown");
                    continue;
                }
                var slot = element.worldBound;
                var offCenter = icon.worldBound.center.x - slot.center.x;
                if (float.IsNaN(offCenter) || slot.width <= 0)
                    wrong.Add($"{type.Name}: not laid out");
                else if (Mathf.Abs(offCenter) > kMaxOffCenter)
                    wrong.Add($"{type.Name}: icon {offCenter:+0.0;-0.0}px off center in a {slot.width}px slot");
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // The placement toggle flags are buttons of one line, as the operation choices are: their icons, drawn at
        // Styles.kIconSize, fit whole in the middle of each button
        [Test]
        public void EveryToggleFlagStyle_ShowsItsIconWholeInItsMiddle()
        {
            var styles = new ToggleFlagsPropertyDrawer.Styles();
            var button = new Rect(0, 0, ToggleFlagsPropertyDrawer.Styles.kButtonSize, EditorGUIUtility.singleLineHeight);
            var icon   = ToggleFlagsPropertyDrawer.Styles.kIconSize;
            foreach (var (name, style) in new[] { (nameof(styles.toggleStyleLeft),  styles.toggleStyleLeft),
                                                  (nameof(styles.toggleStyleMid),   styles.toggleStyleMid),
                                                  (nameof(styles.toggleStyleRight), styles.toggleStyleRight) })
            {
                var content = style.padding.Remove(button);
                Assert.That(content.width,  Is.GreaterThanOrEqualTo(icon.x), name);
                Assert.That(content.height, Is.GreaterThanOrEqualTo(icon.y), name);
                Assert.That(content.center.x, Is.EqualTo(button.center.x).Within(0.5f), name);
            }
        }
    }
}
