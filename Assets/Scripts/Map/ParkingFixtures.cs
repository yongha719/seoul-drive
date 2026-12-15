using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal enum ParkingFixtureKind
    {
        Booth, Meter, Board, Guard,
    }

    internal readonly struct ParkingFixture
    {
        internal readonly ParkingFixtureKind kind;
        internal readonly Vector2 point;
        internal readonly Vector2 facing;

        internal ParkingFixture(ParkingFixtureKind kind, Vector2 point, Vector2 facing)
        {
            this.kind = kind;
            this.point = point;
            this.facing = facing;
        }
    }

    internal sealed partial class KerbPlan
    {
        internal readonly List<ParkingFixture> parking = new List<ParkingFixture>();

        void AddParkingFixtures()
        {
            AddBooth(91.3f, 763.49f);
            AddBooth(57.85f, 2198.09f);

            foreach (var bay in ground.Parking.Spaces)
            {
                if (bay.lot == 69 && bay.ordinal % 2 == 0)
                {
                    ByCurb(bay, bay.Point + bay.Axis * (bay.length * .42f), ParkingFixtureKind.Meter);
                }
                else if (bay.last && (bay.lot == 78 || bay.lot == 63))
                {
                    ByCurb(bay, bay.Point + bay.Axis * 2.73f, ParkingFixtureKind.Board);
                }
            }

            for (int i = 0; i < 7; i++)
            {
                var center = new Vector2(36.55f + 4.8f * i, 747.77f);

                if (ClearOfObjects(center, Vector2.right, Vector2.up, .87f, .16f))
                {
                    AddFixture(ParkingFixtureKind.Guard, center, Vector2.up);
                }
            }
        }

        void AddBooth(float x, float z)
        {
            var center = new Vector2(x, z);

            if (ClearOfObjects(center, Vector2.right, Vector2.up, 1.23f, .79f))
            {
                AddFixture(ParkingFixtureKind.Booth, center, Vector2.down);
            }
        }

        void ByCurb(ParkingSpace bay, Vector2 end, ParkingFixtureKind kind)
        {
            float setback = bay.width * .5f + .34f;

            for (int i = 0; i < 28; i++)
            {
                var candidate = end + bay.Outward * (setback + .15f * i);

                if (ground.Paved(candidate))
                {
                    continue;
                }

                if (ClearOfObjects(candidate, bay.Axis, bay.Outward, .21f, .19f))
                {
                    AddFixture(kind, candidate, -bay.Outward);

                    return;
                }

                if (InsideBuilding(candidate))
                {
                    return;
                }
            }
        }

        bool ClearOfObjects(Vector2 center, Vector2 axis, Vector2 across, float span, float side)
        {
            for (int p = -1; p <= 1; p++)
            {
                for (int q = -1; q <= 1; q++)
                {
                    var sample = center + axis * (span * p) + across * (side * q);

                    if (!Clear(sample, .84f) || BlocksFootpath(sample) || ground.NearCrosswalk(sample, 2))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        void AddFixture(ParkingFixtureKind kind, Vector2 center, Vector2 face)
        {
            parking.Add(new ParkingFixture(kind, center, face));
            Reserve(center);
        }
    }
}
