using System;
using System.Buffers;
using System.Collections.Generic;

namespace SeoulDrive
{
    // The index owns a per-session pool. One long queue should not reserve
    // its peak capacity in every cell it passes on the way across town.
    internal class TrafficList
    {
        readonly ArrayPool<TrafficCar> pool;
        TrafficCar[] slots = Array.Empty<TrafficCar>();

        public int Count { get; private set; }
        public TrafficCar this[int index] => slots[index];
        internal int Capacity => slots.Length;
        internal TrafficCar[] Items => slots;
        internal ReadOnlySpan<TrafficCar> View => new ReadOnlySpan<TrafficCar>(slots, 0, Count);

        internal TrafficList(ArrayPool<TrafficCar> pool)
        {
            this.pool = pool;
        }

        public ReadOnlySpan<TrafficCar>.Enumerator GetEnumerator()
        {
            return View.GetEnumerator();
        }

        internal bool Contains(TrafficCar car)
        {
            return Array.IndexOf(slots, car, 0, Count) >= 0;
        }

        internal void Prepare(int size)
        {
            // Hysteresis keeps ordinary arrivals and departures in place.
            if (size == 0 || size > slots.Length || slots.Length > Math.Max(32, size * 4))
            {
                if (slots.Length > 0)
                {
                    pool.Return(slots, clearArray: true);
                }

                slots = size > 0 ? pool.Rent(size + 2) : Array.Empty<TrafficCar>();
            }
            else if (size < Count)
            {
                Array.Clear(slots, size, Count - size);
            }

            Count = 0;
        }

        internal void AddRange(List<TrafficCar> cars)
        {
            cars.CopyTo(slots, Count);
            Count += cars.Count;
        }

        // A new arrival can enter between two regular rebuilds.
        internal void Add(TrafficCar car)
        {
            if (Count == slots.Length)
            {
                var larger = pool.Rent(Count + 2);

                if (Count > 0)
                {
                    Array.Copy(slots, larger, Count);
                    pool.Return(slots, clearArray: true);
                }

                slots = larger;
            }

            slots[Count++] = car;
        }
    }

    internal sealed class TrafficWindow : TrafficList
    {
        // Predict cross traffic up to 38 m ahead plus half a bus and the
        // other vehicle's half width. The other driver can be at most that
        // far from the same crossing. Both distances plus motion between
        // observations fit within two 48 m cells.
        internal readonly TrafficList Crossings;

        internal TrafficWindow(ArrayPool<TrafficCar> pool) : base(pool)
        {
            Crossings = new TrafficList(pool);
        }
    }
}
