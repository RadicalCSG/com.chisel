namespace Chisel.Core
{
    // Whether the faces of a sphere or a dome are smoothed where they meet, from and into its surfaces' smoothing groups
    static class SphereSmoothing
    {
        public const uint kSmoothingGroup = 1;

        static SurfaceGrid One(int surface) => new() { first = surface, countA = 1, countB = 1, bit = kSmoothingGroup };

        // Of the surfaces from one up: each one's own faces, and those of two that meet
        public static Smoothing Read(ChiselSurface[] surfaces, int first, int count, SphereShape shape)
        {
            if (surfaces == null || surfaces.Length < count)
                return Smoothing.Mixed;
            var smoothing = SurfaceSmoothing.AlongA(surfaces, One(first));
            for (int i = first; i < count; i++)
            {
                smoothing = SurfaceSmoothing.Combine(smoothing, SurfaceSmoothing.AlongA(surfaces, One(i)));
                for (int j = i + 1; j < count; j++)
                {
                    // a cube's sides are numbered with the opposite one, which they don't meet, next to them
                    if (shape == SphereShape.CubeSphere && (i ^ 1) == j)
                        continue;
                    uint a = surfaces[i].surfaceDetails.smoothingGroup, b = surfaces[j].surfaceDetails.smoothingGroup;
                    smoothing = SurfaceSmoothing.Combine(smoothing, (a & b) != 0 ? Smoothing.Smoothed : Smoothing.Unsmoothed);
                }
            }
            return smoothing;
        }

        public static void Write(ChiselSurface[] surfaces, int first, int count, Smoothing value)
        {
            var smoothed = SurfaceSmoothing.IsSmoothed(value);
            for (int i = first; i < count; i++)
                SurfaceSmoothing.Write(surfaces, One(i), smoothed, smoothed);
        }

        // New surfaces, from one up, start smoothed
        public static void Start(ref ChiselSurfaceArray surfaceDefinition, int first)
        {
            var surfaces = surfaceDefinition.surfaces;
            for (int i = first; i < surfaces.Length; i++)
            {
                if (!surfaces[i].HasMaterial)
                    surfaces[i].surfaceDetails.smoothingGroup = kSmoothingGroup;
            }
        }
    }
}
