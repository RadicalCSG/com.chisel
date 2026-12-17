using UnityEngine;

namespace Chisel.Core
{
    // An on/off setting shown with icons instead of as a checkbox: one that chooses between two looks as a button for each,
    // off first; one that is only on or off as a single button, pressed and with the on icon while it is on
    public sealed class BoolToggleIconsAttribute : PropertyAttribute
    {
        public BoolToggleIconsAttribute(string label, string offIcon, string offDescription, string onIcon, string onDescription, bool singleButton = false)
        {
            Label          = label;
            OffIcon        = offIcon;
            OffDescription = offDescription;
            OnIcon         = onIcon;
            OnDescription  = onDescription;
            SingleButton   = singleButton;
        }

        public readonly bool   SingleButton;
        // what is chosen, in place of the field's own name, which says what on means
        public readonly string Label;
        public readonly string OffIcon;
        public readonly string OffDescription;
        public readonly string OnIcon;
        public readonly string OnDescription;
    }
}
