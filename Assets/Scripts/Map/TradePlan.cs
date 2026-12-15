using System;

namespace SeoulDrive
{
    [Serializable]
    public sealed class ShopUse
    {
        public string sign;
        public int style;
        public int floor;
    }

    // A point describes a building, not an individual door. Share a tenant
    // across adjacent bays, keeping a separate entrance for the upper floors.
    internal readonly struct TradePlan
    {
        readonly ShopUse[] trades;
        readonly int capacity;

        public readonly int Lobby;
        public readonly int GroundCount;

        internal TradePlan(Building building, int bays)
        {
            trades = building.trades ?? Array.Empty<ShopUse>();
            GroundCount = 0;

            while (GroundCount < trades.Length && trades[GroundCount].floor == 1)
            {
                GroundCount++;
            }

            bool entrance = bays > 1 &&
                (building.area > 670 || building.use == "hotel" ||
                    building.use == "office" && bays > GroundCount);

            Lobby = entrance ? bays / 2 : -1;
            capacity = bays - (entrance ? 1 : 0);
        }

        internal ShopUse ForBay(int bay, out bool label)
        {
            label = false;

            if (bay == Lobby || GroundCount == 0 || capacity == 0)
            {
                return null;
            }

            int number = Lobby >= 0 && bay > Lobby ? bay - 1 : bay;
            int used = Math.Min(capacity, GroundCount);
            int index = number * used / capacity;

            label = number == 0 || (number - 1) * used / capacity != index;

            return trades[index];
        }
    }
}
