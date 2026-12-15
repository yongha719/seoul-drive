using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Traffic
    {
        const int WarmupHz = 24;
        const int WarmupSeconds = 24;
        const int MinimumApproach = 2 * WarmupHz + 4;
        const int MaximumApproach = 8 * WarmupHz + 2;

        readonly int reserveTicks;
        bool openApproach;
        HashSet<TrafficCar> passingArrival;

        internal int DeferredAtStart { get; private set; }

        // Form the queue before occupying the selected lane. Cars already
        // inside their stopping distance can clear the slot. The rest see
        // our tail in time to brake normally, without a 24 s artificial jam.
        void ReserveLane(Vehicle driver)
        {
            openApproach = false;
            passingArrival = new HashSet<TrafficCar>();

            foreach (var car in Around(driver.Position))
            {
                if (!car.visible || car.lane.block != null)
                {
                    continue;
                }

                var delta = driver.Position - car.pos;
                float along = Vector2.Dot(delta, driver.Forward);
                float side = Mathf.Abs(Vector2.Dot(delta, driver.Right));
                float road = along - car.halfLength - Vehicle.HalfLength;
                float approach = car.speed * (.52f + car.speed / 6.8f) + car.standstillGap;

                if (along > 0 && side < 2.35f && road < approach &&
                    Vector2.Dot(car.direction, driver.Forward) > .8f)
                {
                    passingArrival.Add(car);
                }
            }
        }

        void FinishArrival(Vehicle driver)
        {
            foreach (var car in Around(driver.Position))
            {
                if (!car.visible || car.lane.block != null)
                {
                    continue;
                }

                var delta = driver.Position - car.pos;
                float along = Vector2.Dot(delta, driver.Forward);
                float side = Mathf.Abs(Vector2.Dot(delta, driver.Right));
                float length = Vehicle.HalfLength + car.halfLength;
                float stop = car.speed * (.45f + car.speed / 8);

                // Keep the same number of drivers. Any car occupying the
                // driver's footprint leaves through its ordinary return path.
                bool tooClose = side < car.halfWidth + 1.13f &&
                    along > -length - 1.4f &&
                    along < length + 1.25f + stop;

                if (car.Overlaps(driver) || tooClose)
                {
                    ReturnUpstream(car, driver.Position);
                    DeferredAtStart++;
                }
            }

            passingArrival = null;
        }

        void ReturnUpstream(TrafficCar car, Vector2 point)
        {
            float from = car.travel;

            car.Restore();

            if (car.lane.block != null)
            {
                MoveBackOnBlock(car, point, from);
            }
            else if (car.lane.entry != null)
            {
                PlaceFeederAtRear(car);
            }
            else
            {
                car.Locate(car.lane.entryOffset - 18 - car.decisions.ReturnDelay(100));
            }

            car.speed = 0;
        }
    }
}
