using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed partial class KerbPlan
    {
        internal readonly struct BikeRow
        {
            internal readonly Streetscape.Rental station;
            internal readonly Vector2 first;
            internal readonly Vector2 forward;
            internal readonly Vector2 step;
            internal readonly int count;
            internal readonly bool diagonal;

            internal BikeRow(Streetscape.Rental station, Vector2 first, Vector2 forward, int count, bool diagonal)
            {
                this.station = station;
                this.first = first;
                this.forward = forward;
                this.count = count;
                this.diagonal = diagonal;
                step = forward * (diagonal ? 1.06f : .79f);
            }

            internal Vector2 Across => Plan.Right(forward);
            internal Vector2 Axis => diagonal ? (Across + forward) * .70710678f : Across;
            internal Vector2 At(int index) => first + step * index;
        }

        internal readonly List<BikeRow> bikeRows = new List<BikeRow>();

        // The inventory gives a station pin and an installed capacity, but
        // no individual dock positions. Keep a single contiguous row near
        // the pin. Omit any excess capacity when the footway is too narrow.
        void PlaceRentals(Streetscape.Rental[] survey)
        {
            foreach (var station in survey)
            {
                var pin = new Vector2(station.x, station.z);

                if (!Edge(pin, out var curb, out var forward, 24) &&
                    !ground.Streets.LocalEdge(pin, out curb, out forward))
                {
                    continue;
                }

                BikeRow best = default;
                float score = float.NegativeInfinity;

                for (int layout = 0; layout < 2; layout++)
                {
                    bool diagonal = layout == 1;
                    float inset = diagonal ? 1.1f : 1.36f;

                    for (int i = 0; i < 16; i++)
                    {
                        float distance = inset + .44f * i;
                        var anchor = curb + Plan.Right(forward) * distance;
                        var row = new BikeRow(station, anchor, forward, 0, diagonal);

                        ScanDocks(row, pin, distance, ref best, ref score);
                    }
                }

                if (best.count == 0)
                {
                    continue;
                }

                bikeRows.Add(best);

                for (int i = 0; i < best.count; i++)
                {
                    var center = best.At(i);

                    Reserve(center - best.Axis * .82f);
                    Reserve(center);
                    Reserve(center + best.Axis * .82f);
                }
            }
        }

        void ScanDocks(BikeRow row, Vector2 pin, float inset, ref BikeRow best, ref float score)
        {
            var station = row.station;
            var outward = row.Across;
            var axis = row.Axis;
            float width = row.diagonal ? .65f : .9f;
            var path = inset - width >= 2.32f ? -outward : outward;
            int run = 0;

            for (int i = -22; i <= 22; i++)
            {
                var center = row.At(i);

                if (!DockSpace(center, axis, path, width))
                {
                    run = 0;

                    continue;
                }

                run = Mathf.Min(run + 1, station.capacity);

                if (run < 3)
                {
                    continue;
                }

                var first = row.At(i - run + 1);
                float shift = ((first + center) * .5f - pin).magnitude;
                float value = run - .42f * shift - .07f * inset;

                if (shift <= 13 && value > score)
                {
                    score = value;
                    best = new BikeRow(station, first, row.forward, run, row.diagonal);
                }
            }
        }

        bool DockSpace(Vector2 center, Vector2 axis, Vector2 path, float width)
        {
            if (!Clear(center, 1.46f) || BlocksFootpath(center) || ground.NearCrosswalk(center, 3.56f))
            {
                return false;
            }

            // Reserve two metres of walking space on one side of the row.
            for (int i = 0; i <= 4; i++)
            {
                var test = center + path * (width + .5f * i);

                if (ground.Paved(test) || InsideBuilding(test))
                {
                    return false;
                }
            }

            for (int i = -4; i <= 4; i++)
            {
                var p = center + axis * (.215f * i);

                if (!Clear(p, .84f) || BlocksFootpath(p))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
