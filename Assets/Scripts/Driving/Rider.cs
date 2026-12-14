using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Encounter
    {
        public bool ChangedLane { get; private set; }
        public bool SignaledChange { get; private set; }
        public float ChangeTime { get; private set; }
        public float GapAtChange { get; private set; }
        public float MinLateralGap { get; private set; }

        TrafficPath passingLane;
        TrafficPath startingLane;
        float stable;

        void PrepareRider(Traffic traffic, Vehicle driver)
        {
            passingLane = traffic.EastLane(1);
            startingLane = traffic.EastLane(2);
            Actor = traffic.Cars.Find(c => c.kind == BodyKind.Scooter);
            ChangedLane = false;
            SignaledChange = false;
            GapAtChange = 0;
            MinLateralGap = float.PositiveInfinity;
            ChangeTime = -1;
            stable = 0;
            approaching = true;

            if (Actor == null)
            {
                Release(true);

                return;
            }

            foreach (var car in traffic.Cars)
            {
                bool adjacent = car.lane == passingLane || car.lane == startingLane;
                float separation = car.pos.y - driver.Position.y;

                if (car != Actor && adjacent && separation > -60 && separation < 202)
                {
                    car.Restore();
                    car.Locate(-45 - car.color * 9);
                    car.speed = 0;
                }
            }

            Actor.Restore();
            Actor.assigned = true;
            Actor.speed = 8.3f;
            Actor.acceleration = 0;
            Actor.braking = false;
            Actor.Locate(passingLane.Along(driver.Position) - 26);
        }

        void RiderApproach(Vehicle driver, float time)
        {
            float distance = Actor.pos.y - driver.Position.y;

            Actor.speedCap = Mathf.Clamp(driver.Speed + 5, 10.25f, 16.25f);

            if (!Active && distance >= -14)
            {
                Trigger(driver, time);
            }

            if (Active)
            {
                Elapsed = time - onset;
            }
        }

        public void ObserveLaneChange(Vehicle driver, int indicator, float time, float dt)
        {
            if (Completed)
            {
                return;
            }

            float station = passingLane.Along(driver.Position);
            float center = passingLane.At(station).x;
            float divider = .5f * (center + startingLane.At(station).x);
            float along = Actor.pos.y - driver.Position.y;
            float length = Actor.halfLength + Vehicle.HalfLength;
            float width = Actor.halfWidth + Vehicle.Width * .5f;

            if (Mathf.Abs(along) < length)
            {
                float lateral = Mathf.Abs(Actor.pos.x - driver.Position.x) - width;

                MinLateralGap = Mathf.Min(MinLateralGap, Mathf.Max(0, lateral));
            }

            if (!ChangedLane && driver.Position.x < divider)
            {
                if (!Active)
                {
                    Trigger(driver, time);
                }

                ChangedLane = true;
                ChangeTime = time;
                SignaledChange = indicator == -1;
                GapAtChange = Mathf.Sign(along) * Mathf.Max(0, Mathf.Abs(along) - length);
                PassedClose = along < length + 3.5f || MinLateralGap < .59f;
            }

            bool aligned = Mathf.Abs(driver.Position.x - center) < .63f && driver.Forward.y > .997f;

            stable = ChangedLane && aligned && driver.Speed > 2.2f ? stable + dt : 0;

            if (stable >= 1.1f)
            {
                Release(false);
            }
            else if (driver.Position.y > 2315 || Elapsed > 30)
            {
                Release(true);
            }
        }
    }
}
