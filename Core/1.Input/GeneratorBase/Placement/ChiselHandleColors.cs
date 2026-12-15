using UnityEngine;

namespace Chisel.Core
{
    // Colors a generator's handles are drawn with, made from the color the handles are given
    public static class ChiselHandleColors
    {
        /// <summary>A line behind something else, drawn dashed: darker, as see through as the color</summary>
        public static Color Hidden(Color color)
        {
            var hidden = Color.Lerp(color, Color.black, 0.45f);
            hidden.a = color.a;
            return hidden;
        }

        /// <summary>A line of an outline between the segments something round is made of: fainter than its edges</summary>
        public static Color Segment(Color color)
        {
            color.a *= 0.6f;
            return color;
        }

        /// <summary>A line of a shape that is drawn another way too, only there to show how it's built</summary>
        public static Color Subtle(Color color)
        {
            color.a *= 0.35f;
            return color;
        }

        /// <summary>A line of an end's outline seen from inside the shape, behind where that outline turns</summary>
        public static Color Behind(Color color)
        {
            color.a *= 0.3f;
            return color;
        }
    }
}
