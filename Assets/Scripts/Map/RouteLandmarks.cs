using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed partial class RouteAtlas
    {
        internal const int MaxLandmarks = 12;
        internal const int CostUnit = 2;
        readonly float[] lower = new float[MaxLandmarks];
        ushort[] distances;
        long searchNumber;
        int landmarks;

        void ReadCosts(BinaryReader data)
        {
            landmarks = data.ReadInt32();

            if ((uint)landmarks > MaxLandmarks ||
                data.BaseStream.Length - data.BaseStream.Position != 2L * portals.Count * landmarks)
            {
                throw new InvalidDataException("기준 지점별 통행 비용의 길이가 잘못되었습니다.");
            }

            distances = new ushort[portals.Count * landmarks];

            for (int i = 0; i < distances.Length; i++)
            {
                distances[i] = data.ReadUInt16();
            }
        }

        // Every route from outside the goal sector must use one of its
        // entries. Bound the cost from each landmark to the goal by the
        // cheapest entry plus the straight-line distance still to travel.
        void PrepareBounds(Vector2 finish)
        {
            searchNumber++;

            var goal = owners[arrival.cell];

            for (int i = 0; i < landmarks; i++)
            {
                lower[i] = goal.count > 0 ? float.PositiveInfinity : 0;
            }

            for (int index = goal.first; index < goal.first + goal.count; index++)
            {
                float remaining = Vector2.Distance(portals[index].start, finish);

                for (int i = 0; i < landmarks; i++)
                {
                    int prefix = distances[index * landmarks + i] * CostUnit;

                    lower[i] = Math.Min(lower[i], prefix + remaining);
                }
            }
        }

        float Estimate(int index, Vector2 finish)
        {
            var entry = portals[index];

            if (entry.searched == searchNumber)
            {
                return entry.estimate;
            }

            float best = Vector2.Distance(entry.start, finish);
            int offset = index * landmarks;

            for (int i = 0; i < landmarks; i++)
            {
                ushort units = distances[offset + i];

                if (units == ushort.MaxValue)
                {
                    continue;
                }

                // d(L,goal) - d(L,here) never exceeds d(here,goal).
                // The file rounds down, so subtract the upper end of the
                // bin for "here", including a margin for float rounding.
                float bound = lower[i] - (units + 1) * CostUnit - .125f;

                best = Math.Max(best, bound);
            }

            entry.searched = searchNumber;
            entry.estimate = best;

            return best;
        }
    }
}
