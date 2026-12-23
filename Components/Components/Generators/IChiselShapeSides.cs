namespace Chisel.Components
{
    // A generator with a side for each side of its 2D shape, side i drawn with surface FirstSideSurface + i
    public interface IChiselShapeSides : IChiselUsesShape
    {
        int FirstSideSurface { get; }
        // the ids of the points the side surfaces belong to, in order, saved with them (ChiselGeneratorComponent.KeepSurfacesOfSides)
        int[] SideIDs { get; set; }
    }
}
