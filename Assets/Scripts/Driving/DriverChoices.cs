using UnityEngine;

namespace SeoulDrive
{
    // A decision consumes no draws from another car. Passing, itinerary
    // choices and return intervals also have separate counters. Keep them
    // inline, including when a driver leaves the scene and joins a queue.
    internal struct DriverChoices
    {
        internal readonly ulong Id;
        uint turns;
        uint changes;
        uint arrivals;
        uint visits;

        internal DriverChoices(int seed, TrafficPath lane, int ordinal)
        {
            ulong key = Fold(14695981039346656037UL, (uint)seed);

            if (!string.IsNullOrEmpty(lane.name))
            {
                // The runtime's string.GetHashCode is not a save-file key.
                foreach (char letter in lane.name)
                {
                    key = Fold(key, letter);
                }
            }
            else
            {
                key = Fold(key, (uint)Mathf.RoundToInt(lane.origin.x * 100));
                key = Fold(key, (uint)Mathf.RoundToInt(lane.origin.y * 100));
                key = Fold(key, (uint)Mathf.RoundToInt(lane.length * 100));
            }

            Id = Fold(key, (uint)ordinal);
            turns = 0;
            changes = 0;
            arrivals = 0;
            visits = 0;
        }

        static ulong Fold(ulong key, uint word) => unchecked((key ^ word) * 1099511628211UL);

        // SplitMix64 finalizer. The counter and the decision type occupy
        // disjoint bits. Convert the high 53 bits to a sample in [0, 1).
        static double Draw(ulong id, uint counter, int type)
        {
            unchecked
            {
                ulong index = ((ulong)counter << 2) | (uint)type;
                ulong value = id + index * 0x9e3779b97f4a7c15UL;

                value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
                value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
                value ^= value >> 31;

                return (value >> 11) * (1.0 / 9007199254740992.0);
            }
        }

        // Turn, change and return use channels 1..3. Visit starts at
        // counter one, leaving this key stable before and after a trip.
        internal double FleetSample => Draw(Id, 0, 0);

        internal float Visit() => (float)Draw(Id, ++visits, 0);

        internal double Turn() => Draw(Id, turns++, 1);

        internal double Change() => Draw(Id, changes++, 2);

        internal int ReturnDelay(int choices) => (int)(Draw(Id, arrivals++, 3) * choices);
    }
}
