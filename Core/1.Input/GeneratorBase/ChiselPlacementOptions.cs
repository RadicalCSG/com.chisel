using System;
using System.Collections.Generic;
using System.Reflection;

namespace Chisel.Core
{
    /// <summary>The settings of a generator marked [PlacementOption]: the options of the tool that places it</summary>
    public static class ChiselPlacementOptions
    {
        /// <summary>A reset generator, whose settings are their defaults: the options a placement tool starts with</summary>
        public static Definition Defaults<Definition>() where Definition : IChiselNodeGenerator, new()
        {
            var definition = new Definition();
            definition.Reset();
            return definition;
        }

        /// <summary>Where a generator of this type keeps its settings (SerializedBrushGenerator.settings,
        /// SerializedBranchGenerator.settings); null when it has none</summary>
        public static FieldInfo SettingsOf(Type definitionType)
        {
            return definitionType.GetField("settings", BindingFlags.Public | BindingFlags.Instance);
        }

        /// <summary>The settings marked [PlacementOption] of a generator of this type; none when it has no settings</summary>
        public static FieldInfo[] OptionsOf(Type definitionType)
        {
            var settings = SettingsOf(definitionType);
            if (settings == null)
                return Array.Empty<FieldInfo>();
            var options = new List<FieldInfo>();
            foreach (var field in settings.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.IsDefined(typeof(PlacementOptionAttribute), true))
                    options.Add(field);
            }
            return options.ToArray();
        }

        /// <summary>Gives to the options from has, leaving its other settings as they are</summary>
        public static void Copy<Definition>(Definition from, ref Definition to) where Definition : IChiselNodeGenerator
        {
            var options = Fields<Definition>.options;
            if (options.Length == 0 || from == null || to == null)
                return;
            // the settings are a struct: changed in a boxed copy, which is then put back
            var settings = Fields<Definition>.settings;
            var source   = settings.GetValue(from);
            var target   = settings.GetValue(to);
            foreach (var option in options)
                option.SetValue(target, option.GetValue(source));
            object boxed = to;
            settings.SetValue(boxed, target);
            to = (Definition)boxed;
        }

        // found once for each type of generator; they don't change
        static class Fields<Definition>
        {
            public static readonly FieldInfo   settings = SettingsOf(typeof(Definition));
            public static readonly FieldInfo[] options  = OptionsOf(typeof(Definition));
        }
    }
}
