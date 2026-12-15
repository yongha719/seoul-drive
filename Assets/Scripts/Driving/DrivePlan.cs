using UnityEngine;

namespace SeoulDrive
{
    // Preview the choice with an independent navigator. A cancelled plan
    // cannot move the player, reset a signal cycle or change a pinned route.
    internal sealed class DrivePlan
    {
        internal Vehicle Car { get; } = new Vehicle();
        internal Navigation Nav { get; }
        internal int Start { get; private set; }
        internal RouteTarget? Target { get; private set; }
        internal int Seed { get; private set; }
        internal ParkingSession Parking { get; private set; }

        readonly ParkingSpaces spaces;

        internal DrivePlan(Ground ground, RouteAtlas router)
        {
            spaces = ground.Parking;
            Nav = new Navigation(ground.Streets);

            if (router != null)
            {
                Nav.Guide.UseAtlas(router);
            }
        }

        internal void Open(int saved, TrafficDensity density, int seed)
        {
            // Preview the same parking population that this plan will start.
            // Browsing the map does not consume any live traffic randomness.
            Seed = seed;
            Parking = new ParkingSession(spaces, density, Practice.FreeSeed(new System.Random(seed)));

            Clear();
            Choose(Mathf.Clamp(saved, 0, Departure.All.Length - 1));
        }

        internal bool Choose(int index)
        {
            var departure = Departure.All[index];
            var previous = Target;

            Start = index;
            Car.Place(departure.Position, departure.Heading, true);
            Nav.Reset(Course.All[(int)Route.Free]);
            Nav.Track(Car);
            Target = null;

            return !previous.HasValue || Pin(previous.Value);
        }

        internal bool Pin(Vector2 point)
        {
            return Pin(new RouteTarget(point));
        }

        internal bool Pin(RouteTarget target)
        {
            if (!Nav.Pin(Car, target))
            {
                return false;
            }

            Target = target;

            return true;
        }

        internal void Clear()
        {
            Target = null;
            Nav.CancelPin();
        }
    }
}
