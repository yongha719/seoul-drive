using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    // A test driver, only in the Editor. It can only see the simulated road and send pedals and steering.
    // No transforms, signal phases or other cars are overridden during these trips.
    public sealed partial class RoutePilot
    {
        readonly Practice sim;
        readonly List<Vector2> guide = new List<Vector2>();
        readonly StreamWriter log;
        readonly Route route;
        readonly int initialSeed;
        int progress;
        int changes;
        int turns;
        float previousSteer;
        float still;
        float brake;
        float acceleration;
        TrafficCar yieldingTo;
        float signalSeen;
        StopGate assessed;
        StopGate yellowCommit;

        RoutePilot(
            Ground ground, Junctions junctions, Route course, StreamWriter trace,
            int situationSeed = 0, TrafficDensity density = TrafficDensity.Normal)
        {
            sim = new Practice(ground, junctions, situationSeed);
            log = trace;
            route = course;
            initialSeed = situationSeed;

            sim.New(route, density, route == Route.Free ? 3 : 0);

            if (route == Route.Free)
            {
                return;
            }

            if (route == Route.Loop)
            {
                GuideLoop();
            }
            else
            {
                GuideArterial(course == Route.West);
            }
        }

        void GuideArterial(bool westbound)
        {
            // The third lane leads to the second and then the first. Both
            // offsets happen on a through connection inside a junction.
            var lane = sim.Traffic.Paths[westbound ? 5 : 4];
            ThroughLane crossing = null;
            int followed = 0;

            progress = (int)lane.Along(sim.User.Position) - 3;

            for (int i = 0; i < lane.length; i++)
            {
                if (crossing != null && i >= crossing.exit)
                {
                    lane = crossing.to;
                    crossing = null;
                    followed++;
                }

                crossing ??= lane.Approach(i);
                guide.Add(crossing == null ? lane.At(i) : crossing.At(i));
            }

            if (followed != 2)
            {
                throw new InvalidOperationException("The straight course must follow both junction offsets");
            }
        }

        void GuideLoop()
        {
            var paths = sim.Traffic.Paths;
            var road = paths[6];
            float at = road.Along(sim.User.Position) - 4;

            foreach (int next in new[] { 24, 27, 23, 6 })
            {
                var destination = paths[next];
                var turn = sim.Traffic.Turns.Find(link =>
                    (link.from.inner ?? link.from) == road && link.to == destination);

                if (turn == null)
                {
                    throw new InvalidOperationException($"Missing connection to {next} on Seolleung loop");
                }

                for (; at < turn.begin; at++)
                {
                    guide.Add(turn.from.At(at));
                }

                float arc = at - turn.begin;

                for (; arc < turn.length; arc++)
                {
                    turn.Sample(arc, out var position, out _);
                    guide.Add(position);
                }

                at = turn.exit + arc - turn.length;
                road = destination;
            }

            float finish = road.Along(sim.User.Position) + 28;

            for (; at <= finish; at++)
            {
                guide.Add(road.At(at));
            }
        }

        float GuideWheel()
        {
            var car = sim.User;
            var rear = car.Position - car.Forward * 1.61f;

            while (progress + 1 < guide.Count &&
                Vector2.SqrMagnitude(rear - guide[progress + 1]) < Vector2.SqrMagnitude(rear - guide[progress]))
            {
                progress++;
            }

            int look = Mathf.RoundToInt(3.4f + .54f * car.Speed);
            var aim = guide[Mathf.Min(progress + look, guide.Count - 1)] - rear;
            float curvature = 2 * Vector2.Dot(car.Right, aim) / Mathf.Max(1, aim.sqrMagnitude);
            float angle = Mathf.Atan(curvature * Vehicle.WheelBase) * Mathf.Rad2Deg;
            float wheel = Mathf.Clamp(angle * Vehicle.SteeringRatio / 450, -1, 1);

            previousSteer = Mathf.MoveTowards(previousSteer, wheel, 1.45f * Practice.StepSeconds);

            return previousSteer;
        }

        float Cap()
        {
            var v = sim.User;
            float stop = float.PositiveInfinity;
            float limit = Mathf.Min((sim.Nav.Limit - 3) / 3.6f, 12.2f);
            var gate = sim.Next;

            if (gate != assessed)
            {
                assessed = null;
                yellowCommit = null;
            }

            if (gate != null)
            {
                var state = gate.At(sim.Clock);

                if (state == LightState.Green)
                {
                    assessed = null;
                    yellowCommit = null;
                }
                else if (assessed == null)
                {
                    // Decide once on approach. Slowing down for amber cannot turn into a new go decision.
                    assessed = gate;
                    float stoppingDistance = v.Speed * .38f + v.Speed * v.Speed / 7;

                    if (state == LightState.Yellow && sim.StopDistance < stoppingDistance)
                    {
                        yellowCommit = gate;
                    }
                }

                if (state != LightState.Green && gate != yellowCommit)
                {
                    stop = sim.StopDistance - 1.63f;
                }
            }

            if (sim.Nav.UntilTurn < 52)
            {
                limit = Mathf.Min(limit, Mathf.Sqrt(12.6f + 3.5f * Mathf.Max(0, sim.Nav.UntilTurn - 22)));

                if (sim.Indicator != 1)
                {
                    sim.Signal(1);
                }
            }
            else if (Vector2.Dot(sim.Nav.TargetDirection, v.Forward) < .995f)
            {
                limit = Mathf.Min(limit, 3.8f);
            }

            if (sim.Following < 54)
            {
                limit = Mathf.Min(limit, (sim.Following - 2.47f) / 1.46f);
            }

            if (route == Route.Mixed && sim.Nav.UntilTurn > 52)
            {
                limit = CheckIndicator(limit);
            }

            var hazard = sim.Hazard;

            if (hazard.Active && hazard.Elapsed > .77f)
            {
                if (hazard.Kind == Incident.Crossing && hazard.Person.x > v.Position.x - 2)
                {
                    stop = Mathf.Min(stop, hazard.Person.y - v.Nose.y - 5.1f);
                    limit = Mathf.Min(limit, Mathf.Sqrt(Mathf.Max(0, stop * 6.1f)));
                }
                else if (hazard.Kind == Incident.SuddenStop && hazard.Elapsed < 3.8f)
                {
                    limit = 0;
                }
                else if (hazard.Kind == Incident.CutIn && hazard.Elapsed < 3.3f)
                {
                    limit = Mathf.Min(limit, Mathf.Max(3, hazard.Actor.speed - .55f));
                }
            }

            foreach (var person in sim.People.Nearby)
            {
                Vector2 offset = person.Position - v.Nose;
                float along = Vector2.Dot(offset, v.Forward);
                float side = Mathf.Abs(Vector2.Dot(offset, v.Right));

                if (person.Moving && along > 0 && side < 6 && along < 24)
                {
                    stop = Mathf.Min(stop, along - 3.65f);
                }
            }

            if (stop < 70)
            {
                limit = Mathf.Min(limit, Mathf.Sqrt(4.37f * Mathf.Max(0, stop)));
            }

            return Mathf.Max(0, limit);
        }

        float CheckIndicator(float limit)
        {
            // Respond to the blinker and relative position, even before the
            // vehicle begins moving laterally. No access to AI merge plans.
            Vehicle user = sim.User;
            TrafficCar closest = null;
            float distance = 25;

            foreach (var other in sim.Traffic.Around(user.Position))
            {
                if (!other.visible || Mathf.Abs(other.indicator) != 1 || Vector2.Dot(other.direction, user.Forward) < .94f)
                {
                    continue;
                }

                Vector2 delta = other.pos - user.Nose;
                float gap = Vector2.Dot(delta, user.Forward) - other.halfLength;
                float side = -other.indicator * Vector2.Dot(delta, user.Right);

                if (gap > 3 && gap < distance && side > 1.6f && side < 4.65f)
                {
                    closest = other;
                    distance = gap;
                }
            }

            if (closest != yieldingTo)
            {
                yieldingTo = closest;
                signalSeen = sim.Clock;
            }

            if (closest == null || sim.Clock - signalSeen < .71f || sim.Clock - signalSeen > 6)
            {
                return limit;
            }

            float desired = Mathf.Max(5, closest.speed - 1.56f);

            return Mathf.Min(limit, desired);
        }

        Controls PedalAndWheel()
        {
            var car = sim.User;
            float limit = Cap();
            float request = Mathf.Clamp((limit - car.Speed) * 2.19f, -6.5f, 2.34f);
            float compensated = request + car.Grade * 9.81f + .34f;
            float targetGas = Mathf.Clamp01(compensated / 4.05f);
            float targetBrake = Mathf.Clamp01(-compensated / 8.8f);

            if (limit < .3f)
            {
                targetGas = 0;
                targetBrake = Mathf.Max(.43f, targetBrake);
            }

            acceleration = Mathf.MoveTowards(acceleration, targetGas, 4 * Practice.StepSeconds);
            brake = Mathf.MoveTowards(brake, targetBrake, 4 * Practice.StepSeconds);

            return new Controls { gas = acceleration, brake = brake, steer = GuideWheel() };
        }

        bool Trip()
        {
            var v = sim.User;
            int lastLeg = 0;
            int amber = 0;
            var capture = route == Route.Mixed ? null : new DriveRecording();

            for (int i = 0; i < 120 * 1650 && !sim.Done; i++)
            {
                var controls = PedalAndWheel();

                capture?.Record(sim, controls);
                sim.Step(controls, 900);
                still = v.Kph < .4f ? still + Practice.StepSeconds : 0;

                if (i % 120 == 0 || sim.Done)
                {
                    Trace(controls);
                }

                if (sim.Nav.Leg != lastLeg)
                {
                    turns++;
                    lastLeg = sim.Nav.Leg;
                }

                if (i % 12 == 0)
                {
                    int count = 0;

                    foreach (var car in sim.Traffic.Cars)
                    {
                        count += car.destination == null ? 0 : 1;
                    }

                    changes += Mathf.Max(0, count - amber);
                    amber = count;
                }

                if (still > sim.Junctions.DeparturePeriod + 8)
                {
                    break;
                }
            }

            if (sim.Result == RunEnd.Finished && sim.Reds == 0)
            {
                capture?.Save($"Artifacts/{route}-{sim.Traffic.Density}.sdt", sim, initialSeed);
            }

            var other = sim.Traffic.Contact(v);
            string vehicle = other != null ? $"other {other.kind} P{sim.Traffic.Paths.IndexOf(other.lane)} {other.pos}" : "";
            string outcome = $"{route} {sim.Result}, z/x={v.Position.y:F1}/{v.Position.x:F1}, " +
                $"{sim.Duration:F1}s {v.Odometer:F1}m, turns {turns}, stops {sim.Stops}, " +
                $"green {sim.GreenPasses}, red {sim.Reds}, other lane change intentions {changes} {vehicle}";

            if (route == Route.Mixed)
            {
                var hazard = sim.Hazard;

                outcome += $" {sim.Traffic.Density} {hazard.Kind} at {hazard.Onset:F1}s " +
                    $"speed {hazard.EntrySpeed:F1} gap {hazard.ClosestGap:F1}, " +
                    $"avoided {hazard.Avoided}, skipped {hazard.TestBypassed}";
            }

            log.WriteLine(outcome);
            log.Flush();
            Debug.Log($"Seoul Drive route {outcome}");

            return sim.Result == RunEnd.Finished && sim.Reds == 0 && (route != Route.Loop || turns == 4)
                && (route != Route.Mixed || sim.Hazard.Avoided && sim.Hazard.Onset >= 0);
        }

        void Trace(Controls controls)
        {
            var car = sim.User;
            var gate = sim.Next;
            string eventInfo = "";

            if (route == Route.Mixed && sim.Hazard.Actor != null)
            {
                var actor = sim.Hazard.Actor;
                var stream = sim.Traffic;
                float separation = actor.pos.y - car.Nose.y - actor.halfLength;
                bool available = stream.SpaceFor(actor, stream.EastLane(1), car, 7, 7, out var blocked);

                eventInfo = $" {sim.Hazard.Kind} {actor.pos} {actor.speed:F1}m/s d={separation:F1} " +
                    $"canMerge={available} byDriver={blocked} onset={sim.Hazard.Onset:F1}";
            }

            log.WriteLine($"{sim.Duration,6:F1} {car.Position,18:F2} {car.Kph,5:F1}km/h " +
                $"hdg {car.Heading * Mathf.Rad2Deg,5:F1}° wheel {controls.steer,6:F3} " +
                $"gas {controls.gas:F2} brake {controls.brake:F2} leg {sim.Nav.Leg} " +
                $"next {gate?.node.name} {gate?.At(sim.Clock)} {sim.StopDistance:F1} gap {sim.Following:F1} " +
                $"walk {sim.MustYield} {sim.Advice}{eventInfo}");
        }

        public static void Mixed(bool targeted = false)
        {
            var ground = new Ground();
            var junctions = new Junctions(ground.Road);
            int failed = 0;

            foreach (var density in new[] { TrafficDensity.Normal, TrafficDensity.Light, TrafficDensity.Busy })
            {
                foreach (var incident in new[] { Incident.SuddenStop, Incident.CutIn, Incident.Crossing })
                {
                    if (targeted && incident != Incident.CutIn)
                    {
                        continue;
                    }

                    int seed = 0;

                    while (new System.Random(seed).Next(1, 4) != (int)incident)
                    {
                        seed++;
                    }

                    using var log = new StreamWriter($"Artifacts/mixed-{density}-{incident}.log");
                    var driver = new RoutePilot(ground, junctions, Route.Mixed, log, seed, density);

                    if (driver.sim.Hazard.Kind != incident || !driver.Trip())
                    {
                        failed++;
                    }
                }
            }

            if (failed > 0)
            {
                throw new InvalidOperationException($"{failed} mixed trips failed");
            }
        }

        public static void Run()
        {
            var ground = new Ground();
            var junctions = new Junctions(ground.Road);
            int failed = 0;

            foreach (TrafficDensity density in Enum.GetValues(typeof(TrafficDensity)))
            {
                foreach (var route in DriveSeries.Order(density))
                {
                    string suffix = density == TrafficDensity.Normal ? "" : $"-{density}";

                    using var log = new StreamWriter($"Artifacts/trip-{route}{suffix}.log");
                    var driver = new RoutePilot(ground, junctions, route, log, 0, density);

                    if (!driver.Trip())
                    {
                        failed++;
                    }
                }
            }

            if (failed != 0)
            {
                throw new InvalidOperationException($"{failed} routes failed");
            }
        }
    }
}
