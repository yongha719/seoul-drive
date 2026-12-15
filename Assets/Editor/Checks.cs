using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public static partial class Checks
    {
        const float Dt = 1f / 120;
        static int count;
        static readonly List<string> Notes = new List<string>();
        static readonly List<string> Errors = new List<string>();
        static Ground ground;
        static Junctions junctions;

        static void Expect(bool passed, string label)
        {
            count++;

            if (!passed)
            {
                Errors.Add(label);
            }
        }

        static void Note(string text)
        {
            Notes.Add(text);
            Debug.Log($"Seoul Drive test {text}");
        }

        static void TestFleet()
        {
            var numbers = new HashSet<string>();
            var bodies = new HashSet<string>();
            var cabs = new HashSet<int>();
            int vans = 0;
            int count = 0;

            for (int slot = 0; slot < 5000; slot++)
            {
                var kind = (BodyKind)(slot % 4);
                int hue = slot % 14;
                int model = FleetStyle.Model(kind, slot, hue);
                string shape = FleetStyle.Shape(kind, model);

                numbers.Add(FleetStyle.Registration(kind, slot));
                bodies.Add(shape);

                if (kind == BodyKind.Taxi)
                {
                    cabs.Add(model);
                }

                if (shape == "Courier")
                {
                    vans++;
                }

                if (kind == BodyKind.Bus || model == FleetStyle.Model(kind, slot, hue))
                {
                    count++;
                }
            }

            Expect(numbers.Count == 5000, $"Unique number plates per slot {numbers.Count}");
            Expect(bodies.Count == 6 && vans > 40 && vans < 320 && count == 5000,
                $"Fleet shapes {bodies.Count}, courier vans {vans}");
            Expect(cabs.Count >= 3, "White, silver and orange cabs");
            TestRiderFoot();
        }

        static void TestRiderFoot()
        {
            var hip = new Vector3(-.116f, .88f, -.094f);
            var knee = new Vector3(-.245f, .637f, .266f);
            var ankle = new Vector3(-.207f, .283f, .113f);
            var leg = new CourierLeg(hip, knee, ankle);
            float error = 0;
            float motion = 0;
            float margin = 1;
            var previous = ankle;

            for (int sample = 0; sample <= 255; sample++)
            {
                leg.Fit(sample / 255f, out Vector3 joint, out Vector3 foot);

                float thigh = Vector3.Distance(joint, hip) - Vector3.Distance(knee, hip);
                float calf = Vector3.Distance(joint, foot) - Vector3.Distance(knee, ankle);
                float clearance = Mathf.Max(foot.y - .281f, -foot.x - .335f);

                error = Mathf.Max(error, Mathf.Max(Mathf.Abs(thigh), Mathf.Abs(calf)));
                motion = Mathf.Max(motion, Vector3.Distance(foot, previous));
                margin = Mathf.Min(margin, clearance);
                previous = foot;
            }

            Expect(error < .0002f && motion < .012f && margin > -.001f,
                $"Courier ankle continuity {motion:F4} m, reach error {error:F5}, board gap {margin:F3}");
            Expect(Mathf.Abs(previous.y - .086f) < .001f,
                $"Courier plants the left sole, ankle height {previous.y:F3} m");
        }

        public static void Run()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();

            count = 0;
            Errors.Clear();
            Notes.Clear();
            ground = new Ground();
            junctions = new Junctions(ground.Road);

            SweepChecks.Run();
            TestWheel();
            TestDeviceFrames();
            TestFleet();
            AudioChecks.Run(Expect, Note);
            TestDynamics();
            HandlingAudit.Run(Expect, Note);
            TestSteeringAndBrake();
            TestMap();
            PeopleChecks.Run(Expect, Note);
            SurfaceChecks.Run(Expect, Note);
            MarkingChecks.Run(ground, Expect, Note);
            BlockChecks.Run(ground, Expect, Note);
            RouteChecks.Run(Expect, Note);
            ChartChecks.Run(Expect, Note);
            CityChecks.Run(Expect, Note);
            TestQueueRelease();
            TestBlockedCrossing();
            TestPavementAtBend();
            TestRightTurnAtRed();
            TestIncidents();
            TestDrillRange();

            Note($"{count - Errors.Count}/{count} checks passed ({timer.Elapsed.TotalSeconds:F2}s)");

            Directory.CreateDirectory("Artifacts");
            File.WriteAllLines("Artifacts/tests.txt", Notes);
            File.AppendAllLines("Artifacts/tests.txt", Errors);

            if (Errors.Count != 0)
            {
                throw new InvalidOperationException(string.Join("\n", Errors));
            }
        }

        static void TestWheel()
        {
            const int mask = 0b_10100101;
            const int product = 1;
            var setup = new WheelSetup();
            var a = new[] { 0f, 0, 1, 0, 0, -1, 0, 0 };

            Expect(setup.Capture(a, mask, product), "Neutral");
            Expect(!setup.Capture(a, mask, product), "Missing left endpoint");
            a[0] = 1;

            Expect(setup.Capture(a, mask, product), "Left reversed axis");
            Expect(!setup.Capture(a, mask, product), "Repeated left endpoint");
            a[0] = -1;

            Expect(setup.Capture(a, mask, product), "Right reversed axis");
            a[0] = 0;
            a[2] = -1;

            Expect(setup.Capture(a, mask, product), "Inverted throttle");
            Expect(!setup.Capture(a, mask, product), "Combined pedals rejected");
            a[2] = 1;
            a[5] = 1;

            Expect(setup.Capture(a, mask, product), "Brake");
            Expect(setup.Capture(a, mask, product), "Check");
            Expect(setup.Profile.IsValid(mask, product), "Profile valid");
            Expect(!setup.Profile.IsValid(5, product), "Disconnected brake");
            Expect(!setup.Profile.IsValid(mask, product + 1), "Other device");

            var profile = JsonUtility.FromJson<WheelProfile>(JsonUtility.ToJson(setup.Profile));
            var sample = profile.Normalize(a);

            Expect(sample.gas == 0 && sample.brake == 1 && sample.steer == 0, "Brake independent");
            a[0] = -.5f;
            a[2] = 0;
            a[5] = -1;

            sample = profile.Normalize(a);

            Expect(Mathf.Abs(sample.gas - .5f) < .02f && sample.brake == 0, "Throttle range");
            Expect(Mathf.Abs(sample.steer - .5f) < .01f, "Steering range");

            var still = new WheelLoad(25, 1, 0, 0, 0);
            var city = new WheelLoad(25, 1, 14, .03f, 0);
            var corner = new WheelLoad(25, 1, 14, .22f, -4);
            var off = new WheelLoad(25, 0, 20, .2f, -8);
            var maximum = new WheelLoad(99, 3, 25, 0, -10);
            var crest = new WheelLoad(25, 1, 14, .03f, 0, roadMotion: 1);
            var disabled = new WheelLoad(25, 0, 14, .03f, 0, roadMotion: 1);

            Expect(crest.damper > city.damper && crest.spring + crest.damper <= 2500,
                "Front suspension motion adds passive damping within the same wheel budget");
            Expect(disabled.damper == 0 && disabled.spring == 0,
                "No suspension feedback when the wheel is disabled");
            Expect(city.spring > still.spring && still.damper > city.damper, "Speed dependent steering");
            Expect(corner.spring < city.spring, "Tyre saturation at high slip");
            Expect(off.spring + off.damper == 0, "Feedback disabled");
            Expect(maximum.spring + maximum.damper <= 2500, "Requested feedback cap");
        }

        static float BrakingRun(float grade)
        {
            var v = new Vehicle();
            var gas = new Controls { gas = .8f };
            var brake = new Controls { brake = 1 };

            for (int t = 0; t < 900 && v.Kph < 50; t++)
            {
                v.Step(gas, 900, 0, Dt);
            }

            Expect(v.Kph >= 50 && v.Kph < 50.2f, "Approach speed 50");

            float start = v.Position.y;

            for (int t = 0; t < 550 && v.Speed > .001f; t++)
            {
                v.Step(brake, 900, grade, Dt);
            }

            Expect(v.Kph < .01f && v.Holding, "Stopped and held");

            return v.Position.y - start;
        }

        static void TestDynamics()
        {
            float flat = BrakingRun(0);
            float uphill = BrakingRun(.06f);
            float downhill = BrakingRun(-.06f);

            Expect(uphill < flat && flat < downhill, "Grade affects braking distance");
            Expect(flat > 10 && flat < 14, "Flat braking envelope");
            Note($"50 km/h full brake, no reaction delay, +6% {uphill:F2} m, flat {flat:F2} m, -6% {downhill:F2} m");

            var car = new Vehicle();
            var turn = new Controls { steer = 1, gas = .14f };

            for (int t = 0; t < 180; t++)
            {
                car.Step(turn, 900, 0, Dt);
            }

            float radius = car.Odometer / car.Heading;

            Expect(car.WheelAngle == 450 && car.Heading > 0, "Wheel turns right");
            Expect(radius > 4.4f && radius < 5.1f, "Full lock radius at crawl");
            Note($"900 degrees, low-speed rear axle radius estimate {radius:F2} m");

            car.ChangeDirection();
            Expect(!car.Reverse, "Cannot reverse in motion");
            car.Stop();
            car.ChangeDirection();
            car.Step(turn, 900, 0, Dt);
            Expect(car.Reverse && car.Speed < 0, "Reverse selected");

            car.Place(Vector2.zero, 0);

            for (int t = 0; t < 3000; t++)
            {
                turn.gas = 1;
                turn.steer = Mathf.Sin(t * .014f) * .42f;
                car.Step(turn, 900, 0, Dt);
                turn.steer = 0;
            }

            Expect(float.IsFinite(car.Position.x) && Mathf.Abs(car.Cornering) < 10, "Saturated tyre forces");
        }

        static void TestQueueRelease()
        {
            var traffic = new Traffic(ground, junctions);
            var observer = new Vehicle();
            var lane = traffic.EastLane(1);
            var gate = lane.NextGate(new Vector2(7, 578));
            var driver = traffic.Cars.FindAll(c => c.lane == lane);
            var first = driver[0];
            var second = driver[1];
            float green = 2;

            observer.Place(new Vector2(48, 670), 0);

            foreach (var car in traffic.Cars)
            {
                car.Restore();
                car.Locate(-300);
            }

            while (green < 360 && (gate.At(green) != LightState.Green || gate.At(green - .25f) == LightState.Green))
            {
                green += .25f;
            }

            float stop = lane.Along(gate.point) - 1.94f;
            float firstRoll = float.PositiveInfinity;
            float secondRoll = float.PositiveInfinity;

            first.assigned = true;
            second.assigned = true;
            first.Locate(stop - first.halfLength);
            second.Locate(first.travel - first.halfLength - 1.94f - second.halfLength);

            for (int i = -180; i < 560; i++)
            {
                float elapsed = i * Dt;

                traffic.Step(observer, green + elapsed, Dt);

                if (first.speed > .1f)
                {
                    firstRoll = Mathf.Min(firstRoll, elapsed);
                }

                if (second.speed > .1f)
                {
                    secondRoll = Mathf.Min(secondRoll, elapsed);
                }
            }

            Note($"Green light queue starts at {firstRoll:F2}s and {secondRoll:F2}s");
            Expect(green < 360, "Queue test has a green light");
            Expect(firstRoll > .2f && firstRoll < 1.6f, "Leader responds to green after reaction time");
            Expect(secondRoll > firstRoll + .17f && secondRoll < 3.7f, "Queue starts progressively");
            Expect(first.travel - second.travel > first.halfLength + second.halfLength, "Queue maintains space");
        }

        static void TestBlockedCrossing()
        {
            // Simultaneous approach recorded in the congested Jinseon High School test.
            // Replay the relative positions, without depending on how a preceding queue formed.
            var traffic = new Traffic(ground, junctions);
            var observer = new Vehicle();
            var through = traffic.Cars.Find(c => c.lane == traffic.Paths[25]);
            var clearing = traffic.Cars.Find(c => c.lane == traffic.Paths[28]);
            float clearance = float.PositiveInfinity;
            float braking = 0;

            traffic.ClearPopulation();
            traffic.Cars.Add(through);
            traffic.Cars.Add(clearing);
            observer.Place(new Vector2(108, 1916), 0);
            through.Restore();
            clearing.Restore();
            through.Locate(through.lane.Along(new Vector2(200.05f, 2023.58f)));
            through.speed = 6.44f;
            through.acceleration = .44f;
            clearing.Locate(clearing.lane.Along(new Vector2(191.2f, 2018.67f)));
            clearing.speed = .86f;
            clearing.acceleration = 2.49f;

            for (int i = 0; i < 840; i++)
            {
                traffic.Step(observer, 172.5f + i * Dt, Dt);
                var delta = through.pos - clearing.pos;
                float lateral = Mathf.Abs(delta.x) - through.halfLength - clearing.halfWidth;
                float along = Mathf.Abs(delta.y) - clearing.halfLength - through.halfWidth;

                clearance = Mathf.Min(clearance, Mathf.Max(lateral, along));
                braking = Mathf.Min(braking, through.acceleration);
            }

            Note($"Crossing traffic clearance {clearance:F2}m, peak deceleration {-braking:F2}m/s2");
            Expect(clearance > .1f && braking < -1, "New green yields to driver clearing the junction");
            Expect(through.pos.x < 190 && clearing.pos.y > 2030, "Both drivers continue after the crossing");
        }

        static void TestPavementAtBend()
        {
            // A waiting pedestrian at the opposite end of the curved approach used to
            // keep the outside lane at Doseong Elementary closed for an entire phase.
            var observer = new Vehicle();
            var people = new FootTraffic(ground, junctions);
            var traffic = new Traffic(ground, junctions) { Walkers = people };
            var lane = traffic.Paths[27];
            var first = traffic.Cars.Find(c => c.lane == lane);

            observer.Place(new Vector2(453, 1922), 0);
            traffic.ClearPopulation();
            traffic.Cars.Add(first);
            first.Restore();
            first.assigned = true;
            first.Locate(lane.Along(new Vector2(465.6f, 2049.9f)));

            var gate = lane.NextGate(first.pos);
            float initial = first.travel;
            float green = gate.node.Period + gate.FirstGreen.at;

            for (int i = -120; i < 840; i++)
            {
                float time = green + i * Dt;

                people.UpdateAt(time, observer.Position, false);
                traffic.Step(observer, time, Dt);

                if (i == -1)
                {
                    Expect(first.travel - initial < .5f, "Queue remains stopped during red");
                }
            }

            Note($"Curved approach opens at {gate.node.name}, progress in seven seconds {first.travel - initial:F1}m");
            Expect(gate.At(green) == LightState.Green && first.travel - initial > 9,
                "A waiting pedestrian beyond the curb does not block the through lane");
        }

        static void TestMap()
        {
            var traffic = new Traffic(ground, junctions);
            int matched = 0;

            foreach (var gate in junctions.Gates)
            {
                var before = gate.point - gate.forward;
                var after = gate.point + gate.forward;

                Expect(junctions.Crossed(before, after, gate.forward) == gate, $"Stop line {gate.node.name}");
                matched += gate.measured ? 1 : 0;
            }

            Note($"{matched}/{junctions.Gates.Count} stops matched, {traffic.Cars.Count} AI vehicles, {traffic.Turns.Count} turns");
            Expect(traffic.Turns.Count == ground.Guides.turns.Length,
                "All configured movements have a clear path past their stop bars");
            TestLaneAlignment(traffic);
            TestCrossingClearance(traffic);

            foreach (var turn in traffic.Turns)
            {
                Expect(turn.Usable(ground), $"Asphalt on turn at {turn.stop.node.name}");
            }

            for (int i = 0; i < traffic.Paths.Count; i++)
            {
                var path = traffic.Paths[i];
                var missing = new List<int>();
                float margin = path.main ? 0 : 8;

                if (path.main)
                {
                    int[] sites = { 3054, 2978, 2207, 22207, 2217, 2975, 2219, 2974, 2212, 2972, 2214, 2215 };

                    foreach (int site in sites)
                    {
                        var node = junctions.All.Find(item => item.Site == site);
                        float station = path.Along(node.center) - 55;

                        if (station < path.entryOffset)
                        {
                            Expect(path.StopAt(site) == null, $"Before opening {path.name} at {node.name}");

                            continue;
                        }

                        Expect(path.NextGate(path.At(station))?.node == node, $"{path.name} signal {node.name}");
                    }
                }

                float end = Mathf.Min(path.length - margin, path.DrivingEnd);

                for (float t = path.entryOffset + margin; t < end; t += 1)
                {
                    var pos = path.At(t);

                    if (!ground.Fits(pos, path.Direction(t)))
                    {
                        missing.Add((int)t);
                    }
                }

                if (missing.Count > 0)
                {
                    Note($"Lane {i}, off asphalt {missing.Count} m, {path.At(missing[0])} to {path.At(missing[^1])}");
                }

                Expect(missing.Count == 0, $"Lane {i} must stay on pavement");
            }
        }

        static void TestIncidents()
        {
            foreach (var incident in new[] { Incident.SuddenStop, Incident.CutIn, Incident.Crossing })
            {
                ProbeIncident(incident, .6f);
                ProbeIncident(incident, 3.5f);
            }
        }

        static void ProbeIncident(Incident incident, float delay)
        {
            var car = new Vehicle();
            var traffic = new Traffic(ground, junctions);
            var start = incident == Incident.Crossing ? new Vector2(11.45f, 2195) : new Vector2(8.12f, 2108);
            var hazard = traffic.Hazard;
            float clock = junctions.All[8].Approach(0).straight[0].at;
            bool crash = false;
            float triggered = -1;

            car.Place(start, 0);
            traffic.Reset(car, clock, incident);

            for (int frame = 0; frame < 120 * 40; frame++)
            {
                var pedal = new Controls { gas = Mathf.Clamp(.1f + (12.7f - car.Speed) * .33f, 0, .71f) };
                float time = clock + frame * Dt;

                if (hazard.Active && triggered < 0)
                {
                    triggered = car.Position.y;
                }

                if (hazard.Active && hazard.Elapsed >= delay)
                {
                    pedal = new Controls { brake = .8f };
                }

                hazard.WatchInput(pedal, time);
                car.Step(pedal, 900, ground.Grade(car.Position, car.Forward), Dt);
                traffic.Step(car, time, Dt);

                if (traffic.Contact(car) != null || hazard.TouchesPerson(car))
                {
                    crash = true;
                    hazard.Contact();

                    break;
                }

                if (hazard.Completed)
                {
                    break;
                }
            }

            Note($"{incident} brake at {delay:F1}s, onset z={triggered:F1}, {hazard.EntrySpeed:F1} km/h, " +
                $"reaction {hazard.Reaction:F2}s, min {hazard.ClosestGap:F2}m, crash {crash}, bypass {hazard.TestBypassed}");
            Expect(triggered > 0 && hazard.Completed && !hazard.TestBypassed, $"Trigger {incident}");

            if (incident == Incident.Crossing)
            {
                Note($"Bus sight line cleared after {hazard.BusClearDelay:F2}s at {hazard.DistanceAtClear:F2}m");
                Expect(hazard.BusClearDelay > .2f && hazard.BusClearDelay < 3.5f, "Bus occludes the initial crossing");
                Expect(hazard.DistanceAtClear > 0 && hazard.DistanceAtClear < 43, "Measured opening of sight line");
            }

            if (delay < 1)
            {
                Expect(!crash && hazard.Avoided, $"Brake in time {incident}");
                Expect(Mathf.Abs(hazard.Reaction - delay) < .03f, $"Reaction clock {incident}");
            }
            else if (incident != Incident.CutIn)
            {
                Expect(crash, $"Late brake {incident}");
            }
        }
    }
}
