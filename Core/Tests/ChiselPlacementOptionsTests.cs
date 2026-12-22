using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A placement tool's options are its generator's settings marked [PlacementOption]: the tool keeps no copies of its
    // own, starts with the settings' defaults, and gives them, and only them, to every generator it makes
    [TestFixture]
    public class ChiselPlacementOptionsTests
    {
        // every tool placed in a box, with the options it has
        static readonly (Type tool, string[] options)[] kTools =
        {
            (typeof(ChiselBoxPlacementTool),           new string[0]),
            (typeof(ChiselCapsulePlacementTool),       new[] { "sides", "topSegments", "bottomSegments" }),
            (typeof(ChiselCylinderPlacementTool),      new[] { "type", "sides" }),
            (typeof(ChiselHemispherePlacementTool),    new[] { "shape", "horizontalSegments", "verticalSegments", "cubeSegments" }),
            (typeof(ChiselSpherePlacementTool),        new[] { "shape", "horizontalSegments", "verticalSegments", "cubeSegments" }),
            (typeof(ChiselSpiralStairsPlacementTool),  new[] { "stepHeight", "winding", "outerSegments" }),
            (typeof(ChiselStadiumPlacementTool),       new[] { "frontSides", "backSides" }),
            (typeof(ChiselTorusPlacementTool),         new[] { "verticalSegments", "horizontalSegments" }),
            (typeof(ChiselRevolvedShapePlacementTool), new[] { "revolveSegments" }),
            (typeof(ChiselLinearStairsPlacementTool),  new string[0]),
        };

        static Type[] Tools => kTools.Select(tool => tool.tool).ToArray();

        static Type DefinitionOf(Type tool) => tool.BaseType.GetGenericArguments()[0];

        static FieldInfo OptionsField(Type tool) => tool.GetField(nameof(ChiselBoxPlacementTool.options));

        static object SettingsOf(object definition) => ChiselPlacementOptions.SettingsOf(definition.GetType()).GetValue(definition);

        static object Reset(Type definitionType)
        {
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(definitionType);
            definition.Reset();
            return definition;
        }

        // the generator the tool makes in a box
        static object Placed(ScriptableObject tool)
        {
            var arguments = new object[] { Activator.CreateInstance(DefinitionOf(tool.GetType())), new Bounds(new Vector3(0, 1, 0), new Vector3(2, 2, 3)) };
            tool.GetType().GetMethod(nameof(ChiselBoxPlacementTool.Place)).Invoke(tool, arguments);
            return arguments[0];
        }

        // another value than this one, of its type
        static object Other(object value)
        {
            switch (value)
            {
                case int   i: return i + 2;
                case float f: return f * 2 + 0.125f;
                case bool  b: return !b;
                case Enum  e:
                {
                    var values = Enum.GetValues(e.GetType());
                    return values.GetValue((Array.IndexOf(values, e) + 1) % values.Length);
                }
            }
            throw new NotSupportedException(value.GetType().Name);
        }

        static void SetOption(ScriptableObject tool, FieldInfo option, object value)
        {
            var definition    = OptionsField(tool.GetType()).GetValue(tool);
            var settingsField = ChiselPlacementOptions.SettingsOf(definition.GetType());
            var settings      = settingsField.GetValue(definition);
            option.SetValue(settings, value);
            settingsField.SetValue(definition, settings);
        }

        [Test]
        public void EveryToolPlacedInABox_IsChecked()
        {
            var tools = typeof(ChiselBoxPlacementTool).Assembly.GetTypes()
                .Where(type => !type.IsAbstract && type.BaseType != null && type.BaseType.IsGenericType &&
                               type.BaseType.GetGenericTypeDefinition() == typeof(ChiselBoundsPlacementTool<>));
            Assert.That(tools, Is.EquivalentTo(Tools));
        }

        [Test]
        public void ATool_HasTheOptionsMarkedOnItsSettings([ValueSource(nameof(Tools))] Type tool)
        {
            var options = ChiselPlacementOptions.OptionsOf(DefinitionOf(tool)).Select(option => option.Name);
            Assert.That(options, Is.EquivalentTo(kTools.First(entry => entry.tool == tool).options));
        }

        // its own fields are how it places what it makes, nothing that is a setting of what it makes
        [Test]
        public void ATool_KeepsNoCopiesOfSettings([ValueSource(nameof(Tools))] Type tool)
        {
            var settingNames = ChiselPlacementOptions.SettingsOf(DefinitionOf(tool)).FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(field => field.Name).ToArray();
            foreach (var field in tool.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (field.IsDefined(typeof(NonSerializedAttribute), false) || (!field.IsPublic && !field.IsDefined(typeof(SerializeField), true)))
                    continue;
                Assert.That(settingNames, Does.Not.Contain(field.Name), field.Name);
                Assert.That(field.FieldType, Is.EqualTo(typeof(PlacementFlags)).Or.EqualTo(typeof(bool)), $"{field.Name}: an option is marked on the settings");
            }
        }

        [Test]
        public void ATool_StartsWithTheSettingsDefaults([ValueSource(nameof(Tools))] Type tool)
        {
            var instance = ScriptableObject.CreateInstance(tool);
            try
            {
                var options  = SettingsOf(OptionsField(tool).GetValue(instance));
                var defaults = SettingsOf(Reset(DefinitionOf(tool)));
                foreach (var option in ChiselPlacementOptions.OptionsOf(DefinitionOf(tool)))
                    Assert.That(option.GetValue(options), Is.EqualTo(option.GetValue(defaults)), option.Name);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        // changed, an option is what is made
        [Test]
        public void AnOption_IsAppliedToWhatIsMade([ValueSource(nameof(Tools))] Type tool)
        {
            foreach (var option in ChiselPlacementOptions.OptionsOf(DefinitionOf(tool)))
            {
                var instance = ScriptableObject.CreateInstance(tool);
                try
                {
                    var changed = Other(option.GetValue(SettingsOf(Placed(instance))));
                    SetOption(instance, option, changed);
                    Assert.That(option.GetValue(SettingsOf(Placed(instance))), Is.EqualTo(changed), option.Name);
                }
                finally { UnityEngine.Object.DestroyImmediate(instance); }
            }
        }

        // given the options of a generator whose settings all differ, a generator gets those and keeps its other settings
        [Test]
        public void Copied_OnlyTheOptionsChange([ValueSource(nameof(Tools))] Type tool)
        {
            var definitionType = DefinitionOf(tool);
            var settingsField  = ChiselPlacementOptions.SettingsOf(definitionType);
            var options        = ChiselPlacementOptions.OptionsOf(definitionType);

            var from     = Reset(definitionType);
            var settings = settingsField.GetValue(from);
            foreach (var field in settingsField.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var value = field.GetValue(settings);
                if (value is int || value is float || value is bool || value is Enum)
                    field.SetValue(settings, Other(value));
            }
            settingsField.SetValue(from, settings);

            var to     = Reset(definitionType);
            var before = SettingsOf(to);
            typeof(ChiselPlacementOptions).GetMethod(nameof(ChiselPlacementOptions.Copy)).MakeGenericMethod(definitionType).Invoke(null, new[] { from, to });
            var after  = SettingsOf(to);
            foreach (var field in settingsField.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var expected = Array.IndexOf(options, field) >= 0 ? field.GetValue(settings) : field.GetValue(before);
                Assert.That(field.GetValue(after), Is.EqualTo(expected), field.Name);
            }
        }
    }
}
