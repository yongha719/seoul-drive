using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // The boarding door is 4.24 m ahead of the simulation origin of this bus.
    // Stop positions use the signed road coordinate, not the GPS lateral offset.
    internal sealed class BusCall
    {
        internal const float DoorOffset = 4.24f;
        internal readonly TrafficPath path;
        internal readonly BusStation station;
        internal readonly BusDemand demand;
        internal readonly float travel;
        internal readonly float shift;
        internal readonly int sequence;

        internal BusCall(
            Ground ground, TrafficPath path, BusStation station,
            BusLine service, TrafficDensity density)
        {
            this.path = path;
            this.station = station;
            demand = service.At(density);
            sequence = service.sequence;
            travel = path.Along(station.Curb) - DoorOffset;
            shift = station.BusReach ?? Reach(ground, path);
        }

        static float Offset(float distance)
        {
            float t = distance < 0
                ? Mathf.InverseLerp(-35, -.5f, distance)
                : Mathf.InverseLerp(26, .5f, distance);

            return t * t * (3 - 2 * t);
        }

        // Limit the shift by the swept envelope, including the tail of the bus.
        float Reach(Ground ground, TrafficPath path)
        {
            float width = Vector2.Dot(station.Curb - path.At(travel + DoorOffset), path.right);
            float maximum = Mathf.Clamp(width - 1.54f, 0, 4.9f);

            for (float shift = maximum; shift > 0; shift -= .09f)
            {
                bool clear = true;

                for (int m = -34; m < 26 && clear; m++)
                {
                    float x = Offset(m) * shift;
                    float slope = (Offset(m + .5f) - Offset(m - .5f)) * shift;
                    Vector2 position = path.At(travel + m) + path.right * (x + 1.36f);
                    Vector2 heading = (path.Direction(travel + m) + path.right * slope).normalized;

                    clear = ground.Paved(position + heading * 5.33f) &&
                        ground.Paved(position) &&
                        ground.Paved(position - heading * 5.33f);
                }

                if (clear)
                {
                    return shift;
                }
            }

            return 0;
        }

        internal void Place(TrafficCar bus)
        {
            float distance = bus.travel - travel;

            if (distance < -35 || distance >= 26)
            {
                return;
            }

            float slope = (Offset(distance + .5f) - Offset(distance - .5f)) * shift;

            bus.pos += bus.lane.right * (shift * Offset(distance));
            bus.direction = (bus.direction + bus.lane.right * slope).normalized;
        }
    }

    internal sealed class BusService
    {
        // Low-floor front/rear service times. See Docs/Sources.md for the
        // field study, the separate door cycle and the observed rider counts.
        internal const float BoardingSeconds = 1.93f;
        internal const float AlightingSeconds = 1.53f;
        internal const float DoorCycle = 3;
        readonly System.Random passengers;
        readonly TrafficPath approach;
        readonly int atBranch;
        readonly float deadline;
        internal readonly TurnLink turn;
        readonly List<BusCall> calls = new List<BusCall>();
        int index;
        float departure;
        bool released;
        bool planned;

        internal readonly byte Sign;
        internal BusCall Current => index < calls.Count ? calls[index] : null;
        internal int Board { get; private set; }
        internal int Alight { get; private set; }
        internal float Arrival { get; private set; }
        internal Vector2 Threshold { get; private set; }
        internal Vector2 Direction { get; private set; }
        internal bool Boarding => Arrival >= 0 && !released;
        internal bool Planned => planned;
        internal bool InBay => Boarding && Current.shift > 2.86f;
        internal float Dwell => departure - Arrival;

        internal BusService(
            Ground ground, TrafficCar bus, TrafficDensity density, int seed, Traffic traffic = null)
        {
            passengers = new System.Random(seed);

            var data = ground.Transit;
            int number = TransitData.Line(bus.color);
            var origin = bus.initial;
            int itinerary = Array.FindIndex(
                data.trips, item => item.number == number && item.origin == origin.name
            );

            if (itinerary < 0)
            {
                throw new InvalidOperationException($"No itinerary for {number} along {origin.name}");
            }

            var trip = data.trips[itinerary];

            Sign = checked((byte)itinerary);

            foreach (int id in trip.calls)
            {
                var station = data.Stop(id);
                var line = station.Find(number);
                var path = traffic?.Lane(station.lane) ?? origin;

                if (!line.At(density).Operating || path.name != station.lane)
                {
                    continue;
                }

                calls.Add(new BusCall(ground, path, station, line, density));

                if (id == trip.after)
                {
                    atBranch = calls.Count;
                }
            }

            if (traffic != null && trip.site != 0)
            {
                approach = traffic.Lane(trip.incoming);
                var gate = approach.StopAt(trip.site);

                deadline = approach.Along(gate.point);

                if (trip.incoming != trip.outgoing)
                {
                    turn = traffic.Turns.Find(item =>
                        (item.from.inner ?? item.from) == approach &&
                        item.stop == gate && item.to.name == trip.outgoing);

                    if (turn == null)
                    {
                        throw new InvalidOperationException($"Missing turn for {number} at {trip.site}");
                    }

                    if (turn.from.inner == approach)
                    {
                        // Complete the last lane change before entering the
                        // pocket, including signalling at cruising speed.
                        deadline = turn.from.taper - 44;
                    }
                }
            }

            Reset();
        }

        internal bool CanStartAt(TrafficCar bus)
        {
            if (approach == null)
            {
                return true;
            }

            int moves = Mathf.Abs(approach.mainIndex - bus.lane.mainIndex) / 2;

            return bus.travel < deadline - 78 - 65 * moves;
        }

        // A coach stays in the outer lane until after the last call on
        // this leg. Reserve a separate gap for each lane of the approach.
        internal TrafficPath RequiredLane(TrafficCar bus)
        {
            if (approach == null || index < atBranch || !bus.lane.main ||
                bus.travel > deadline || bus.turn != null || (bus.lane.inner ?? bus.lane) == approach)
            {
                return null;
            }

            return approach;
        }

        internal void Reset()
        {
            index = 0;
            ClearCall();
        }

        void ClearCall()
        {
            planned = false;
            Arrival = -1;
            departure = -1;
            Board = 0;
            Alight = 0;
            released = false;
        }

        int Draw(float mean)
        {
            // The source gives means, not the passengers assigned to this vehicle.
            double threshold = Math.Exp(-mean);
            double product = passengers.NextDouble();
            int count = 0;

            while (product > threshold && count < 48)
            {
                product *= passengers.NextDouble();
                count++;
            }

            return count;
        }

        internal void Pose(TrafficCar bus)
        {
            if (planned && Current.path.name == bus.lane.name)
            {
                Current.Place(bus);
            }
        }

        internal byte Door(float now, bool front)
        {
            int count = front ? Board : Alight;

            if (count == 0 || !Boarding)
            {
                return 0;
            }

            float cycle = front ? BoardingSeconds : AlightingSeconds;
            float finish = Arrival + DoorCycle + count * cycle;
            float open = Mathf.InverseLerp(.18f, 1.02f, now - Arrival);
            float close = Mathf.InverseLerp(.64f, 1.48f, finish - now);

            return (byte)Mathf.RoundToInt(Mathf.SmoothStep(0, 255, Mathf.Min(open, close)));
        }

        internal bool OffersRoom(TrafficCar bus, TrafficCar follower, float time)
        {
            return CurbExit.OffersRoom(bus, follower, time, departure);
        }

        internal void Update(TrafficCar bus, float time, Vehicle user, ref float gap, ref float leader)
        {
            while (Current != null)
            {
                if (Current.path.name != bus.lane.name)
                {
                    if (bus.destination == null && RequiredLane(bus) != null)
                    {
                        int lanes = Mathf.Abs(approach.mainIndex - bus.lane.mainIndex) / 2;
                        float room = deadline - bus.travel - 56 - 46 * (lanes - 1);

                        gap = Mathf.Min(gap, room);
                        leader = 0;
                    }

                    return;
                }

                float remaining = Current.travel - bus.travel;

                if (released && remaining > -26)
                {
                    bus.indicator = -1;

                    return;
                }

                if (released || remaining < -1.6f && !Boarding)
                {
                    index++;
                    bus.indicator = 0;
                    ClearCall();

                    continue;
                }

                if (remaining > 310)
                {
                    return;
                }

                if (!planned)
                {
                    Board = Draw(Current.demand.On);
                    Alight = Draw(Current.demand.Off);

                    if (Board + Alight == 0)
                    {
                        index++;

                        continue;
                    }

                    planned = true;
                }

                if (remaining > 82)
                {
                    return;
                }

                if (remaining < .62f && bus.speed < .15f && !Boarding)
                {
                    float exchange = Mathf.Max(Board * BoardingSeconds, Alight * AlightingSeconds);

                    Arrival = time;
                    Direction = bus.direction;
                    Threshold = bus.pos + Plan.Right(bus.direction) * 1.235f;
                    departure = time + DoorCycle + exchange;
                }

                if (Boarding)
                {
                    bus.indicator = time > departure - 1.45f ? -1 : 0;

                    if (time >= departure && CurbExit.RoomToRejoin(bus, user, Current.shift, InBay))
                    {
                        released = true;

                        return;
                    }
                }
                else if (remaining < 43)
                {
                    bus.indicator = 1;
                }

                float berth = remaining + bus.standstillGap;

                if (berth < gap)
                {
                    gap = Mathf.Max(0, berth);
                    leader = 0;
                }

                return;
            }
        }
    }

    public sealed partial class TrafficCar
    {
        internal BusService transit;
        public bool Boarding => transit?.Boarding == true;

        public void ResetStops()
        {
            transit?.Reset();
        }

        public void ServeStop(float time, ref float gap, ref float leader, Vehicle user = null)
        {
            transit?.Update(this, time, user, ref gap, ref leader);
        }
    }
}
