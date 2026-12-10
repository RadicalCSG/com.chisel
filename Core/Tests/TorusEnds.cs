namespace Chisel.Core.Tests
{
    // Where a torus starts and ends, given as an angle it starts at and how far round it goes from there, and where on a
    // straight side at either of those angles. Going round a whole turn from where it starts, it ends there
    static class TorusEnds
    {
        public static void Set(ref ChiselTorus settings, float startAngle, float totalAngle, float startStraight = 0, float endStraight = 0)
        {
            var outline = BrushMeshFactory.TorusRing.Outline(in settings);
            settings.start = outline.Position(startAngle, startStraight);
            settings.end   = outline.Position(startAngle + totalAngle, endStraight);
            settings.start -= RingOutline.kTurn * Unity.Mathematics.math.floor(settings.start / RingOutline.kTurn);
            settings.end   -= RingOutline.kTurn * Unity.Mathematics.math.floor(settings.end   / RingOutline.kTurn);
        }
    }
}
