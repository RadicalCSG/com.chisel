using Chisel.Core;

namespace Chisel.Components
{
    // A generator with a side for each side of its 2D shape, side i drawn with surface FirstSideSurface + i
    public interface IChiselShapeSides
    {
        Curve2D Shape { get; set; }
        int FirstSideSurface { get; }
    }
}
