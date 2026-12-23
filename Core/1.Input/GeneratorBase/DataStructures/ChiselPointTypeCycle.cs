using System;
using System.Collections.Generic;

namespace Chisel.Core
{
    // How a point's type changes when it is clicked, the same for a 2D shape's points and a path's
    public static class ChiselPointTypeCycle
    {
        /// <summary>The type a clicked point goes on to: the next in order, after the last the first. One not in order goes
        /// on to broken. An end of an open line, with a side on one side only, goes from the first (straight) to broken and
        /// from anything else back to the first</summary>
        public static T Next<T>(T current, bool isEnd, T broken, T[] order) where T : struct, Enum
        {
            if (order == null || order.Length == 0)
                throw new ArgumentException("There is no type to go on to", nameof(order));
            var comparer = EqualityComparer<T>.Default;
            if (isEnd)
                return comparer.Equals(current, order[0]) ? broken : order[0];
            var index = Array.IndexOf(order, current);
            return index < 0 ? broken : order[(index + 1) % order.Length];
        }
    }
}
