using UnityEngine;

namespace Chisel.Core
{
    // A position on a RingOutline, shown as a part of the way round it: the outline's straight side lengths are the
    // settings named, next to it
    public class RingPartAttribute : PropertyAttribute
    {
        public RingPartAttribute(string straightLengthX, string straightLengthZ)
        {
            StraightLengthX = straightLengthX;
            StraightLengthZ = straightLengthZ;
        }
        public readonly string StraightLengthX;
        public readonly string StraightLengthZ;
    }
}
