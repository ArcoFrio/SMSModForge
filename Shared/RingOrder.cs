using System;
using System.Collections.Generic;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The order of a World Map ring's buttons once a pack gives some of them places of their own (2.0.0, R4). The
    /// game lays a ring's children out in their order, evenly round it, the first at the right. Shared: the editor's
    /// preview shows a ring in the order the plugin puts it in.
    /// </summary>
    public static class RingOrder
    {
        /// <summary>
        /// Each button with a place (1 the first) at it, the rest in their own order in the places left over. Two
        /// wanting one place stand beside each other, in their own order; a place past the end is the end.
        /// </summary>
        public static List<T> Of<T>(IList<T> buttons, Func<T, int?> placeOf)
        {
            var order = new List<T>();
            var placed = new List<KeyValuePair<int, T>>();
            foreach (var b in buttons)
            {
                int? place = placeOf(b);
                if (place == null) { order.Add(b); continue; }
                int at = placed.Count;
                while (at > 0 && placed[at - 1].Key > place.Value) at--;
                placed.Insert(at, new KeyValuePair<int, T>(place.Value, b));
            }
            int last = -1;
            foreach (var p in placed)
            {
                int at = Math.Min(Math.Max(Math.Max(p.Key - 1, 0), last + 1), order.Count);
                order.Insert(at, p.Value);
                last = at;
            }
            return order;
        }
    }
}
