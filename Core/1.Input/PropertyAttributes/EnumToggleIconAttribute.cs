using System;

namespace Chisel.Core
{
    // The icon a value of an enum drawn with EnumToggleButtonsAttribute shows on its button, and the button's tooltip.
    // When every value has one the buttons show icons, else their names
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class EnumToggleIconAttribute : Attribute
    {
        public EnumToggleIconAttribute(string icon, string description)
        {
            Icon        = icon;
            Description = description;
        }

        public readonly string Icon;
        public readonly string Description;
    }
}
