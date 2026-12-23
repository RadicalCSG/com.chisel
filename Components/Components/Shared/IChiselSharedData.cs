using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    // Where a shared shape or path can be changed
    public enum ChiselEditableFrom
    {
        [InspectorName("Anywhere")]  Anywhere,   // also by the handles of every generator using it
        [InspectorName("Only Here")] OnlyHere,   // only on the shared object itself, and in the window opened from it
    }

    // A shape or path kept by an asset or a component, for any number of generators to use. Each places it by its own
    // transform; where the component is doesn't matter to them
    public interface IChiselSharedData
    {
        ChiselEditableFrom EditableFrom { get; set; }
    }

    // Anything with a 2D shape
    public interface IChiselHasShape
    {
        // Not changed where it is: a changed shape is set. A shared shape every generator using it has then
        Curve2D Shape { get; set; }
    }

    public interface IChiselSharedShape : IChiselSharedData, IChiselHasShape
    {
    }

    public interface IChiselSharedPath : IChiselSharedData
    {
        // Not changed where it is: a changed path is set, and then every generator using it has it
        ChiselPath Path { get; set; }
    }

    // A generator with a 2D shape, its own or a shared one. Set, a shared shape is changed for every generator using it
    public interface IChiselUsesShape : IChiselHasShape
    {
        // the IChiselSharedShape it takes its shape from; null (or destroyed) when the shape is its own
        Object SharedShape { get; set; }

        // where it keeps its shape: the last one taken from the shared one, so it has a shape when that is gone
        ref Curve2D ShapeStorage { get; }
    }

    // A generator with a path, its own or a shared one
    public interface IChiselUsesPath
    {
        // set, a shared path is changed for every generator using it
        ChiselPath Path { get; set; }

        // the IChiselSharedPath it takes its path from; null (or destroyed) when the path is its own
        Object SharedPath { get; set; }

        // where it keeps its path: the last one taken from the shared one, so it has a path when that is gone
        ref ChiselPath PathStorage { get; }
    }
}
