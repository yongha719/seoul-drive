using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // A fixed feature is entered into every cell from which the feature may
    // matter. The narrow test stays with the caller and preserves source order.
    internal sealed class FacilityIndex<T>
    {
        readonly Dictionary<Vector2Int, List<T>> cells = new Dictionary<Vector2Int, List<T>>();
        readonly List<T> empty = new List<T>(0);
        readonly float size;

        internal FacilityIndex(float size)
        {
            this.size = size;
        }

        internal void Add(T value, Vector2 a, Vector2 b, float margin)
        {
            Vector2 border = Vector2.one * margin;
            var from = Vector2Int.FloorToInt((Vector2.Min(a, b) - border) / size);
            var to = Vector2Int.FloorToInt((Vector2.Max(a, b) + border) / size);

            for (int z = from.y; z <= to.y; z++)
            {
                for (int x = from.x; x <= to.x; x++)
                {
                    var cell = new Vector2Int(x, z);

                    if (!cells.TryGetValue(cell, out var items))
                    {
                        items = new List<T>();
                        cells.Add(cell, items);
                    }

                    items.Add(value);
                }
            }
        }

        internal List<T> At(Vector2 position)
        {
            var key = Vector2Int.FloorToInt(position / size);

            return cells.TryGetValue(key, out var nearby) ? nearby : empty;
        }
    }
}
