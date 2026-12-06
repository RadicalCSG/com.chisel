using UnityEngine;

namespace Chisel.Core
{
    // An enum shown as a row of buttons, one per value, so a value is chosen with a single click. Unity's own
    // EnumButtonsAttribute is drawn with UI Toolkit only, and the inspectors here are drawn with IMGUI
    public sealed class EnumToggleButtonsAttribute : PropertyAttribute
    {
    }
}
