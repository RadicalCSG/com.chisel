using System;

namespace Chisel.Core
{
    // A generator setting that is also an option of its placement tool: the tool shows and saves it, starting from the
    // setting's own default, and every generator the tool makes gets it (ChiselBoundsPlacementTool.Place)
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class PlacementOptionAttribute : Attribute
    {
    }
}
