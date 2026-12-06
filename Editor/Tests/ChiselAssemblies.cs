using System.Reflection;

namespace Chisel.Editors.Tests
{
    // Chisel's own assemblies, its tests included, for tests that look over all of its types
    static class ChiselAssemblies
    {
        public static Assembly[] All() => new[]
        {
            typeof(Chisel.Core.BrushMesh).Assembly,
            typeof(Chisel.BoundsExtensions).Assembly,
            typeof(Chisel.Components.ChiselBrushComponent).Assembly,
            typeof(ChiselEditableOutline).Assembly,
            typeof(Chisel.Bootstrap.ChiselBootstrap).Assembly,
            typeof(Chisel.Core.Tests.BoundsExtensionsTests).Assembly,
            typeof(Chisel.Components.Tests.ChiselActiveModelHistoryTests).Assembly,
            typeof(ChiselAssemblies).Assembly,
        };
    }
}
