using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal enum TaxiMeter : byte
    {
        Occupied, Vacant, Booked,
    }

    public enum StreetActivity
    {
        None, TaxiPickup, CurbWait, Joining, TaxiDropoff, TaxiQueue,
    }

    [System.Serializable]
    public sealed class ServiceArea
    {
        public string lane;
        public float at;
        public float x;
        public float z;
        public bool pickup;
        public bool staged;
        public string rank;
        public bool shelter;
        public float width, shift;
        public MapPoint curb, landing, walk;

        internal Vector2 Access => pickup ? landing.Position : new Vector2(x, z);
        internal Vector2 RankCenter => curb.Position + Along * 1.86f + Plan.Right(Along) * 1.23f;
        internal Vector2 Along => lane[lane.Length - 1] switch
        {
            'S' => Vector2.right,
            'N' => Vector2.left,
            'E' => Vector2.up,
            'W' => Vector2.down,
            _ => throw new System.ArgumentException(lane),
        };
    }

    // A reservation belongs to the vehicle that accepted the passenger. A queue
    // upstream of the pickup cannot start the boarding timer prematurely.
    public sealed class CurbStop
    {
        public readonly TrafficPath Lane;
        internal readonly ThroughLane Continuation;
        public StreetActivity Service { get; private set; }
        public readonly bool Taxi;
        readonly TrafficDensity density;
        float nextRequest;
        float dwell;
        public readonly float At;
        public readonly bool Staged;
        public readonly Vector2 Pavement;
        public readonly Vector2 WalkEnd;
        public readonly float Shift;
        public readonly string Rank;
        internal readonly float Width;
        public readonly float Approach;
        public readonly float Return;
        public bool Recessed => Held && Shift > 2.86f;
        public TrafficCar Driver { get; private set; }
        public float Due { get; private set; }
        public float Remaining { get; private set; }
        public float Door { get; private set; }
        public float Arrival { get; private set; }
        public bool Leaving { get; private set; }
        public bool Held => !Leaving && Arrival >= 0;

        public CurbStop(
            TrafficPath lane,
            ServiceArea location,
            Ground ground,
            TrafficDensity density,
            float? measuredWidth = null)
        {
            this.density = density;
            Taxi = location.pickup;
            Rank = location.rank;
            Staged = location.staged;
            Service = Taxi ? StreetActivity.TaxiPickup : StreetActivity.CurbWait;
            At = lane.Along(lane.guide.Origin(location.at));

            // Where a new through lane opens on the right, it occupies
            // part of the surveyed width. It cannot double as a taxi bay.
            var link = lane.Approach(At);

            if (link?.outside != null && At > link.open + TrafficPath.Widening && At < link.begin)
            {
                Continuation = link.outside;
                lane = Continuation.from;
            }

            Lane = lane;

            Vector2 center = lane.At(At);
            float distance = measuredWidth ?? 0;

            // The runtime lane may be shifted a few decimetres from its
            // original guide to leave room for coaches. Find the kerb from
            // this final centre, including the wide bays beside Seolleung.
            float maximum = string.IsNullOrEmpty(Rank) ? 6 : location.width + 1.25f;

            while (!measuredWidth.HasValue && distance < maximum && ground.Paved(center + lane.right * distance))
            {
                distance += .05f;
            }

            Width = distance;
            Shift = string.IsNullOrEmpty(Rank)
                ? Mathf.Clamp(distance - (Taxi ? 1.22f : 1.69f), .04f, 2.7f)
                : Mathf.Clamp(distance - 1.25f, .04f, location.shift + .6f);
            Approach = Mathf.Max(22, Shift * 5.3f);
            Return = Mathf.Max(15, Shift * 4.4f);
            Pavement = Taxi ? location.landing.Position : center + lane.right * (distance + .84f);
            WalkEnd = location.walk.Position;
        }

        public void Reset(float next)
        {
            Driver = null;
            Service = Taxi ? StreetActivity.TaxiPickup : StreetActivity.CurbWait;
            Due = next;
            Arrival = -1;
            Remaining = 0;
            Door = 0;
            Leaving = false;
        }

        void ChooseVisit(TrafficCar car, bool staged)
        {
            // Behavioural assumptions, independent of route and paint.
            // A rank can have an empty taxi waiting for a fare. Elsewhere
            // the vehicle is stopping for a passenger or a brief wait.
            float purpose = car.decisions.Visit();
            float duration = car.decisions.Visit();
            float variation = car.decisions.Visit();
            bool rank = !string.IsNullOrEmpty(Rank);
            bool peak = density == TrafficDensity.Busy;
            float frequency = density == TrafficDensity.Light ? 1.67f : peak ? .83f : 1;
            float empty = peak ? .14f : .23f;

            nextRequest = (rank ? 21 + 25 * variation : 32 + 35 * variation) * frequency;

            if (!Taxi)
            {
                Service = StreetActivity.CurbWait;
                dwell = 9 + 21 * duration * duration;
            }
            else if (!staged && car.meter == TaxiMeter.Occupied)
            {
                Service = StreetActivity.TaxiDropoff;
                dwell = 7.4f + duration * 4.7f;
            }
            else if (!staged && rank && car.meter == TaxiMeter.Vacant && purpose < empty)
            {
                Service = StreetActivity.TaxiQueue;
                dwell = 12 + duration * (Shift > 2.86f ? 26 : 11);
            }
            else
            {
                if (staged || car.meter == TaxiMeter.Occupied)
                {
                    car.meter = TaxiMeter.Vacant;
                }

                Service = StreetActivity.TaxiPickup;
                dwell = 6.9f + duration * 5.7f;
            }
        }

        public void Reserve(TrafficCar car, float now, bool staged = false)
        {
            ChooseVisit(car, staged);

            Driver = car;
            car.lane = Lane;
            car.through = Continuation;
            car.service = this;
            car.indicator = 1;
            car.cooldown = 20;
            Arrival = -1;
            Leaving = false;
            Due = now + 60;
        }

        public void FollowCurb(TrafficCar car)
        {
            float distance = car.travel - At;
            float progress = Mathf.InverseLerp(-Approach, -.3f, distance);
            float slope = 6 * progress * (1 - progress) / (Approach - .3f);
            float blend = Mathf.SmoothStep(0, 1, progress);

            if (distance > 0)
            {
                progress = Mathf.InverseLerp(0, Return, distance);
                slope = -6 * progress * (1 - progress) / Return;
                blend = 1 - Mathf.SmoothStep(0, 1, progress);
            }

            car.pos += Lane.right * (Shift * blend);
            car.direction = (car.direction + Lane.right * (Shift * slope)).normalized;
        }

        public void Plan(TrafficCar car, float now, Vehicle user, ref float gap, ref float speed)
        {
            float distance = At - car.travel;

            if (Leaving)
            {
                if (distance < -Return)
                {
                    car.indicator = 0;
                    car.service = null;
                    Reset(now + nextRequest);
                }

                return;
            }

            if (distance < .55f && car.speed < .18f && Arrival < 0)
            {
                Arrival = now;
                Due = now + dwell;
            }

            if (Arrival >= 0)
            {
                Remaining = Due - now;

                if (Service == StreetActivity.TaxiPickup || Service == StreetActivity.TaxiDropoff)
                {
                    float age = now - Arrival;
                    float open = Mathf.InverseLerp(.7f, 1.49f, age);
                    float shut = Service == StreetActivity.TaxiDropoff ? 5.16f : 4.45f;
                    float closing = Mathf.InverseLerp(shut, shut + .72f, age);

                    Door = Mathf.SmoothStep(0, 1, Mathf.Min(open, 1 - closing));

                    if (age >= shut)
                    {
                        car.SettleFare(Service == StreetActivity.TaxiPickup);
                    }
                }

                car.indicator = Remaining > 1.65f ? 2 : -1;

                if (Remaining <= 0 && CanDepart(car, user))
                {
                    Leaving = true;

                    return;
                }
            }

            float stopGap = distance + car.standstillGap;

            if (stopGap < gap)
            {
                gap = Mathf.Max(0, stopGap);
                speed = 0;
            }
        }

        static bool CanDepart(TrafficCar car, Vehicle user)
        {
            if (car.service.Recessed)
            {
                return CurbExit.RoomToRejoin(car, user, car.service.Shift, true);
            }

            Vector2 relative = user.Position - car.pos;
            float lateral = Vector2.Dot(relative, car.lane.right);
            float ahead = Vector2.Dot(relative, car.lane.axis);
            float closing = Mathf.Max(0, Vector2.Dot(user.Forward, car.lane.axis) * user.Speed);

            return lateral < -2.35f - car.service.Shift || lateral > 2.1f ||
                ahead > 6.5f || ahead < -5 - 1.6f * closing || ahead < -4.8f && closing < .4f;
        }
    }

    public sealed partial class TrafficCar
    {
        public CurbStop service;
        internal TaxiMeter meter;
        float nextFareMetres;

        internal bool ReadyForFare => rolling >= nextFareMetres;

        internal void StartTaxiTrip()
        {
            // Peek at the first visit draw on a copy. Dispatch, paint
            // and replay must not advance any driver's decision stream.
            var forecast = decisions;
            float purpose = forecast.Visit();

            meter = purpose > .71f
                ? TaxiMeter.Occupied
                : purpose > .46f ? TaxiMeter.Booked : TaxiMeter.Vacant;
            nextFareMetres = 0;
        }

        internal void SettleFare(bool boarded)
        {
            var next = boarded ? TaxiMeter.Occupied : TaxiMeter.Vacant;

            if (meter == next)
            {
                return;
            }

            // An estimated minimum journey. The next eligible stop
            // still has to be on this driver's route and available.
            meter = next;
            nextFareMetres = rolling + (boarded ? 680 + 830 * patience : 85 + 115 * patience);
        }

        public StreetActivity Activity => service != null ? service.Service :
            lane.entry != null ? StreetActivity.Joining : StreetActivity.None;

        internal bool InBay => transit?.InBay == true || service?.Recessed == true;
        public bool CurbBlocked => Boarding || service != null && !service.Leaving && !service.Recessed;
    }

    public sealed partial class Traffic
    {
        public readonly List<CurbStop> Stops = new List<CurbStop>();
        readonly List<TaxiExit> alighting = new List<TaxiExit>(12);
        public int TaxiBoardings { get; private set; }
        public int TaxiDropoffs { get; private set; }
        public int TaxiQueues { get; private set; }
        public int RoadsideWaits { get; private set; }
        public int Departures { get; private set; }
        public int Bypasses { get; private set; }

        void CreateCurbStops()
        {
            var areas = ground.Guides.serviceAreas;

            for (int i = 0; i < areas.Length; i++)
            {
                var area = areas[i];

                Stops.Add(new CurbStop(Lane(area.lane), area, ground, Density, ground.Layout?.WidthAt(i)));
            }
        }

        void PlanStops(float now)
        {
            if (!streetLife)
            {
                return;
            }

            for (int i = alighting.Count - 1; i >= 0; i--)
            {
                if (alighting[i].Done(now))
                {
                    alighting.RemoveAt(i);
                }
            }

            foreach (CurbStop stop in Stops)
            {
                if (stop.Driver != null || stop.Due > now)
                {
                    continue;
                }

                bool taxi = stop.Taxi;

                TrafficCar first = null;
                Vector2 approach = stop.Lane.At(stop.At - 40.5f);

                foreach (var car in Around(approach))
                {
                    if (car.lane != stop.Lane || !car.visible || car.assigned || car.service != null ||
                        car.turn != null || car.destination != null || car.through != stop.Continuation ||
                        car.kind == BodyKind.Bus || car.kind == BodyKind.Scooter ||
                        taxi != (car.kind == BodyKind.Taxi))
                    {
                        continue;
                    }

                    float gap = stop.At - car.travel;

                    if (gap < 37 || gap > 44 || taxi && !car.ReadyForFare)
                    {
                        continue;
                    }

                    // Preserve the stable dispatch order even across cell edges.
                    if (first == null || car.slot < first.slot)
                    {
                        first = car;
                    }
                }

                if (first != null)
                {
                    stop.Reserve(first, now);
                }
            }
        }

        void ResetCurbStops(float now, Vehicle vehicle, bool staged)
        {
            alighting.Clear();
            TaxiBoardings = 0;
            TaxiDropoffs = 0;
            TaxiQueues = 0;
            RoadsideWaits = 0;
            Departures = 0;
            Bypasses = 0;

            foreach (var stop in Stops)
            {
                int delay = Density == TrafficDensity.Light ? 75 : Density == TrafficDensity.Busy ? 26 : 42;

                stop.Reset(now + random.Next(4, delay));

                if (!streetLife)
                {
                    continue;
                }

                bool taxi = stop.Taxi;
                bool first = staged && stop.Staged;
                float odds = Density == TrafficDensity.Light ? .10f : Density == TrafficDensity.Busy ? .56f : .29f;

                if (first || random.NextDouble() < odds)
                {
                    ArrangeStop(stop, now, vehicle, first && taxi);
                }
            }
        }

        void ArrangeStop(CurbStop stop, float time, Vehicle user, bool arriving)
        {
            bool taxi = stop.Taxi;
            float at = stop.At - (arriving ? 24 : 0);
            float nearest = float.PositiveInfinity;
            TrafficCar chosen = null;
            var source = stop.Lane.inner ?? stop.Lane;

            if (Vector2.Distance(stop.Lane.At(at), user.Position) < 16)
            {
                return;
            }

            foreach (var candidate in Cars)
            {
                if (candidate.initial != source || candidate.service != null ||
                    candidate.lane != source && candidate.lane != stop.Lane ||
                    candidate.kind == BodyKind.Bus || candidate.kind == BodyKind.Scooter ||
                    taxi != (candidate.kind == BodyKind.Taxi))
                {
                    continue;
                }

                float distance = Mathf.Abs(candidate.travel - at);

                if (distance < nearest)
                {
                    chosen = candidate;
                    nearest = distance;
                }
            }

            if (chosen == null)
            {
                return;
            }

            // Only during initial placement, leave braking space for the queue.
            foreach (var car in Cars)
            {
                if (car != chosen && car.lane == stop.Lane && car.travel > at - 24 &&
                    car.travel < stop.At + 11)
                {
                    if (car.service != null)
                    {
                        return;
                    }

                    car.Restore();
                    car.Locate(car.lane.entryOffset - 14 - car.color * 6);
                    car.speed = 0;
                }
            }

            // A driver may have drawn a through lane at a different junction
            // before being moved here as part of the initial population.
            chosen.Restore();
            stop.Reserve(chosen, time, arriving);
            chosen.Locate(at);
            chosen.speed = arriving ? 7.3f : 0;
            chosen.braking = true;
        }

        void ServiceCurb(TrafficCar car, float time, Vehicle vehicle, ref float gap, ref float leader)
        {
            var stop = car.service;
            bool waiting = stop.Held;
            bool leaving = stop.Leaving;

            stop.Plan(car, time, vehicle, ref gap, ref leader);

            if (!waiting && stop.Held)
            {
                if (stop.Service == StreetActivity.TaxiPickup)
                {
                    TaxiBoardings++;
                }
                else if (stop.Service == StreetActivity.TaxiDropoff)
                {
                    TaxiDropoffs++;
                    alighting.Add(new TaxiExit(car));
                }
                else if (stop.Service == StreetActivity.TaxiQueue)
                {
                    TaxiQueues++;
                }
                else
                {
                    RoadsideWaits++;
                }
            }

            if (!leaving && stop.Leaving)
            {
                Departures++;
            }
        }
    }
}
