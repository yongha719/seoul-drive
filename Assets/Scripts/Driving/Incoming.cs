using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficCar
    {
        internal bool upstream;
    }

    public sealed partial class Traffic
    {
        readonly FlowCalendar<TrafficCar> incoming = new FlowCalendar<TrafficCar>();
        readonly Dictionary<TrafficPath, FlowCalendar<TrafficCar>.Line> entrances =
            new Dictionary<TrafficPath, FlowCalendar<TrafficCar>.Line>();

        internal int UpstreamCount => incoming.Pending;

        // Outside the district there is no lane geometry or signal to
        // follow. Integrate a free approach once, up to the speed cap.
        void ApproachBoundary(TrafficCar car, float now, float dt)
        {
            var lane = car.lane;

            if (!entrances.TryGetValue(lane, out var line))
            {
                line = incoming.AddLine();
                entrances.Add(lane, line);
            }

            float metres = Mathf.Max(0, lane.entryOffset - car.travel);
            float top = car.cruise + .8f;
            float speed = Mathf.Min(car.speed, top);
            float acceleration = car.pullAway;
            float peak = Mathf.Sqrt(speed * speed + 2 * acceleration * metres);
            float pace = Mathf.Min(peak, top);
            float seconds = (pace - speed) / acceleration;
            float remaining = metres - (speed + pace) * seconds * .5f;

            seconds += Mathf.Max(0, remaining) / top;

            // Simultaneous arrivals in this step keep their submission order.
            double ready = now + (double)Mathf.Max(0, seconds - dt);

            car.upstream = true;
            car.neighbors = null;
            incoming.Schedule(line, car, ready, pace);
        }

        void ReceiveTraffic(Vehicle user, float now)
        {
            while (incoming.Ready(now, out var arrival))
            {
                var car = arrival.driver;
                float waiting = (float)(now - arrival.ready);
                float rolling = Mathf.Sqrt(car.pullAway);

                // A queued driver starts about half a metre before the
                // boundary. Avoid carrying full approach speed through a jam.
                car.speed = Mathf.Lerp(
                    arrival.pace,
                    Mathf.Min(rolling, arrival.pace),
                    Mathf.InverseLerp(.04f, .76f, waiting)
                );
                car.acceleration = car.pullAway;
                car.targetAcceleration = car.pullAway;

                if (EntryBusy(car, user))
                {
                    car.speed = 0;
                    incoming.Hold(now + .16);

                    continue;
                }

                incoming.Release(now + .24);
                car.upstream = false;
                car.braking = false;
                car.Advance(car.lane.entryOffset);
                car.CollectClaims();
                spatial.Arrive(car);
            }
        }
    }
}
