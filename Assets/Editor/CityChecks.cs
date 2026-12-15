using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class CityChecks
    {
        internal static void CheckPreparation(Ground ground, Action<bool, string> expect)
        {
            const int seed = 4083;
            const int start = 6;
            var baseline = new Practice(ground, new Junctions(ground.Road), seed);
            var sliced = new Practice(ground, new Junctions(ground.Road), seed);
            var brake = new Controls { brake = 1 };
            var density = TrafficDensity.Light;

            baseline.New(Route.Free, density, start);

            int count = 0;
            float previous = 0;
            bool ordered = true;

            using (var progress = sliced.PrepareFree(density, start))
            {
                while (progress.MoveNext())
                {
                    float fraction = progress.Current;

                    ordered &= fraction > previous && fraction <= 1;
                    ordered &= sliced.Duration == 0 && sliced.Clock == baseline.Clock;
                    previous = fraction;
                    count++;
                }
            }

            expect(ordered && count == Traffic.ArrivalTicks && previous == 1,
                "Yield each traffic tick in order with the player's time frozen");
            expect(sliced.Nav.Road == baseline.Nav.Road && sliced.User.Position == baseline.User.Position &&
                sliced.Traffic.Contact(sliced.User) == null, "Prepare the selected street without moving the user");

            bool matched = SameQueue(baseline.Traffic, sliced.Traffic);

            for (int i = 0; i < 240; i++)
            {
                baseline.Step(brake, 900);
                sliced.Step(brake, 900);
            }

            expect(matched && SameQueue(baseline.Traffic, sliced.Traffic),
                "Stepping through preparation preserves the queue at handover and two seconds later");
        }

        static bool SameQueue(Traffic first, Traffic second)
        {
            if (first.Cars.Count != second.Cars.Count || first.UpstreamCount != second.UpstreamCount)
            {
                return false;
            }

            for (int i = 0; i < first.Cars.Count; i++)
            {
                var a = first.Cars[i];
                var b = second.Cars[i];

                if (a.slot != b.slot || !a.pos.Equals(b.pos) || a.speed != b.speed || a.acceleration != b.acceleration ||
                    a.indicator != b.indicator || a.visible != b.visible || a.braking != b.braking)
                {
                    return false;
                }
            }

            return true;
        }

        internal static void CheckComparison(Action<bool, string> expect)
        {
            var run = new DriveSeries();
            var meter = new TripMeter();

            for (int i = 0; i < 240; i++)
            {
                meter.Read(.2f);
            }

            expect(meter.Waiting == 2 && meter.Stops == 0, "Initial wait counts as time only");
            meter.Read(3.3f);

            for (int i = 0; i < 360; i++)
            {
                meter.Read(i == 148 ? 1.2f : .5f);
            }

            expect(meter.Stops == 1 && meter.Waiting > 4.98f, "Creeping does not multiply a stop");
            meter.Read(12);
            meter.Read(0);
            meter.Read(15);

            expect(meter.Stops == 1, "A single stopped sample is not a new stop");

            foreach (var route in new[] { Route.East, Route.West, Route.Loop })
            {
                foreach (TrafficDensity first in Enum.GetValues(typeof(TrafficDensity)))
                {
                    var hours = new HashSet<TrafficDensity>();

                    run.BeginComparison(route, first);
                    expect(run.Density == first && run.Comparing, "Start comparison with the chosen departure");

                    for (int i = 0; i < 3; i++)
                    {
                        var period = DriveSeries.TimeAt(first, i);
                        var split = new DriveSplit(180 + 30 * i, 45 + 15 * i, 2000, i, 3 + i);

                        hours.Add(run.Density);
                        expect(run.Current == route && run.Density == period, "Keep the route constant");
                        expect(!run.Split(i).Completed && !run.Next(RunEnd.Collision), "Unfinished runs cannot advance");

                        run.Finish(RunEnd.Collision, split);
                        expect(!run.Split(i).Completed, "Do not record partial results");
                        run.Finish(RunEnd.Finished, split);
                        expect(run.Split(i).Completed && run.Split(i).Stops == i + 3,
                            "Keep each time period's own queue result");
                        expect(run.Next(RunEnd.Finished) == (i < 2), "Comparison ends at three drives");
                    }

                    expect(hours.Count == 3 && !run.HasNext && run.Split(0).Kph == 40 && run.Split(2).Waiting == 75,
                        "Three distinct time periods and average speed includes stopping time");

                    run.RestartStage();
                    expect(!run.Split(2).Completed && run.Split(1).Completed && run.Stage == 2,
                        "Restart replaces only the current result");

                    run.Begin(first);
                    expect(!run.Comparing && !run.Split(1).Completed, "Normal tour clears old results");
                    run.Leave();
                }
            }
        }

        static void TestNoForcedIncident(Ground ground, Action<bool, string> expect)
        {
            var vehicle = new Vehicle();
            var junctions = new Junctions(ground.Road);
            var traffic = new Traffic(ground, junctions);
            var encounter = traffic.Hazard;

            vehicle.Place(new Vector2(8, 1813), 0);

            for (int seed = 0; seed < 4; seed++)
            {
                traffic.Reset(vehicle, 8, Incident.Mixed, new System.Random(seed));

                if (encounter.Kind == Incident.Crossing)
                {
                    continue;
                }

                encounter.BeforeMotion(traffic, vehicle, 10, Practice.StepSeconds);
                expect(encounter.Actor == null && !encounter.Completed,
                    "No car should be moved ahead or held waiting for a stationary driver");
            }
        }

        static void TestSightOnCurve(Action<bool, string> expect)
        {
            var user = new Vehicle();

            // Halfway through the turn from Yeoksam-ro to Eonju-ro. The taxi is
            // outside a straight beam but directly on our intended path.
            user.Place(new Vector2(476.88f, 1441.68f), -170.9f * Mathf.Deg2Rad);
            user.PreviewSteering(new Controls { steer = .401f }, 900);

            var taxi = new Vector2(470.24f, 1435.58f);
            var gap = user.CurveGap(taxi, Vector2.left, 2.34f, .93f);

            expect(gap > 3 && gap < 6, $"Taxi around the bend, estimated gap {gap:F2}m");
            expect(float.IsPositiveInfinity(user.CurveGap(taxi, Vector2.right, 2.34f, .93f)),
                "Do not treat oncoming traffic as the lead car");

            user.PreviewSteering(default, 900);
            expect(float.IsPositiveInfinity(user.CurveGap(taxi, Vector2.left, 2.34f, .93f)),
                "Straight traffic is independent of the adjacent exit");
        }

        static void TestExitAtZebra(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 1151, TrafficDensity.Busy);
            var user = new Vehicle();
            var lane = traffic.Paths[4];
            var cars = traffic.Cars.FindAll(c => c.lane == lane && c.kind == BodyKind.Sedan);
            var gate = lane.NextGate(new Vector2(10, 275));
            float time = gate.node.Period + gate.FirstGreen.EndGreen - .48f;
            float[] positions = { 275.65f, 296.5f, 317.4f, 339.1f, 354.1f, 368.4f, 378.2f, 386, 392.4f };
            float[] speeds = { 9.7f, 9.6f, 9.2f, 8, 6.6f, 4.3f, 2.2f, .4f, 0 };
            float[] braking = { 0, .1f, .4f, 1, 1.4f, 1.8f, 1.7f, .8f, .2f };

            user.Place(new Vector2(47, 378), 0);
            traffic.Reset(user, time);

            foreach (var car in traffic.Cars)
            {
                car.Restore();
                car.Locate(-5000);
            }

            for (int i = 0; i < positions.Length; i++)
            {
                var car = cars[i];

                car.Locate(lane.Along(new Vector2(0, positions[i])));
                car.speed = speeds[i];
                car.acceleration = -braking[i];
            }

            expect(gate.At(time) == LightState.Green, "Test before the end of green at Gukgiwon");
            traffic.Step(user, time, Practice.StepSeconds);

            expect(cars[0].lastLeadSpeed == 0 && cars[0].clearRoad < 23,
                $"Keep far zebra clear, {cars[0].clearRoad:F1}m at {cars[0].lastLeadSpeed:F1}m/s, box {gate.ExitLength:F1}m");
        }

        static void TestSideRoadZebra(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Busy);
            var user = new Vehicle();
            var lane = traffic.Paths[27];
            float[] positions = { 2586.4f, 2574.9f, 2560.9f, 2548.2f, 2537, 2527.7f, 2520.3f };
            float[] speeds = { 6.1f, 6.1f, 5.7f, 4.8f, 3.4f, 1.4f, .1f };
            float[] braking = { .1f, .2f, .5f, 1.1f, 1.5f, 1.3f, .4f };
            var gate = lane.NextGate(new Vector2(453, positions[0]));
            var cars = traffic.Cars.FindAll(car => car.lane == lane);
            float time = gate.node.Period + gate.FirstGreen.at + 2;

            user.Place(new Vector2(28, 1987), 0);
            traffic.Reset(user, time);

            foreach (var car in traffic.Cars)
            {
                car.Restore();
                car.Locate(-5000);
            }

            for (int i = 0; i < positions.Length; i++)
            {
                var car = cars[i];

                car.Locate(lane.Along(new Vector2(0, positions[i])));
                car.speed = speeds[i];
                car.acceleration = -braking[i];
            }

            expect(gate.At(time) == LightState.Green, "Daechi 4 crossing is green for through traffic");
            traffic.Step(user, time, Practice.StepSeconds);

            expect(cars[0].lastLeadSpeed < .1f && cars[0].clearRoad < 5.2f,
                $"Protect the far zebra on Yeoksam-ro too, gap {cars[0].clearRoad:F2}m");
        }

        static void TestQueueInsideBox(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Busy);
            var user = new Vehicle();
            var lane = traffic.Paths[7];
            var gate = lane.NextGate(lane.At(103));
            float time = gate.node.Period + gate.FirstGreen.at + 1;
            var cars = traffic.Cars.FindAll(c => c.lane == lane && c.kind == BodyKind.Sedan);

            user.Place(new Vector2(51, 1722), 0);
            traffic.Reset(user, time);

            foreach (var car in traffic.Cars)
            {
                car.Restore();
                car.Locate(-5000);
            }

            // There is space behind the nearest moving car, but the stopped
            // queue on the far side cannot take another vehicle.
            float bar = lane.Along(gate.point);

            for (int i = 0; i < 6; i++)
            {
                var car = cars[i];

                car.Locate(bar - 5 + 15.4f * i);
                car.acceleration = 0;
                car.speed = i == 0 || i == 5 ? 0 : 5;
            }

            expect(gate.At(time) == LightState.Green, "Green phase at POSCO");
            traffic.Step(user, time, Practice.StepSeconds);
            float margin = gate.Distance(cars[0].pos + lane.axis * cars[0].halfLength);

            expect(cars[0].clearRoad <= margin + .05f && cars[0].lastLeadSpeed < .1f,
                $"Hold a stop target for the entire queue, {cars[0].clearRoad:F2}/{margin:F2}m");
        }

        static void TestAbortedYellow(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network);
            var user = new Vehicle();
            var car = traffic.Cars.Find(item => item.lane == traffic.Paths[7] && item.kind == BodyKind.Sedan);
            var gate = car.lane.NextGate(car.lane.At(110));
            float time = gate.node.Period + gate.FirstGreen.EndGreen + gate.FirstGreen.clear - .65f;

            user.Place(new Vector2(51, 1722), 0);
            traffic.Reset(user, time);

            foreach (var other in traffic.Cars)
            {
                other.Restore();
                other.Locate(-5000);
            }

            car.Locate(car.lane.Along(gate.point) - car.halfLength - 6.7f);
            car.speed = 2.36f;
            car.acceleration = .68f;
            car.committed = gate;

            expect(gate.At(time) == LightState.Yellow, "Approach slowed down during amber");

            for (int step = 0; step < 4 * 120; step++)
            {
                traffic.Step(user, time + step * Practice.StepSeconds, Practice.StepSeconds);
            }

            float margin = gate.Distance(car.pos + car.direction * car.halfLength);

            expect(margin > .1f && car.speed < .25f, $"Reconsider a delayed amber, stop line margin {margin:F2}m");
        }

        static void TestThroughBus(Practice drive, Action<bool, string> expect)
        {
            drive.New(Route.East);
            TrafficCar bus = drive.Traffic.Cars.Find(car =>
                car.kind == BodyKind.Bus && car.lane.axis.y > 0
            );
            float leader = 12;
            float available = 200;

            bus.ResetStops();
            bus.Locate(bus.lane.Along(new Vector2(0, 180)));
            bus.speed = 4;
            bus.ServeStop(100, ref available, ref leader);
            expect(available > 40, "Through bus skips the non-route stop near Gangnam");

            bus.Locate(bus.lane.Along(new Vector2(0, 1554.66f)));
            bus.speed = 0;
            bus.ServeStop(200, ref available, ref leader);
            expect(bus.Boarding, "Board at Centerfield, front door aligned with stop 23306");
        }

        static void TestArrivalQueue(Practice drive, Action<bool, string> expect)
        {
            // Arrive in a westbound queue at Seolleung. Holding this lane
            // throughout the warm-up used to push the nearest car past 70 m.
            drive.StartRecorded(Route.Free, TrafficDensity.Busy, 2, 52859);

            float gap = drive.Following;
            var pedals = new Controls { brake = 1 };

            expect(gap > 1 && gap < 20, $"Arrive behind the queue at Seolleung, gap {gap:F1}m");

            for (int i = 0; i < 720 && !drive.Done; i++)
            {
                drive.Step(pedals, 900);
            }

            expect(!drive.Done && drive.User.Kph < .1f, "The following traffic can brake behind an arriving driver");
        }

        static void TestRecordedStart(Practice drive, Action<bool, string> expect)
        {
            var pedals = new Controls { gas = .33f };
            var samples = new ScenePose();

            drive.StartRecorded(Route.Free, TrafficDensity.Busy, 3, 4083);

            for (int i = 0; i < 300; i++)
            {
                drive.Step(pedals, 900);
            }

            samples.Capture(drive);
            drive.New(Route.Free, TrafficDensity.Light, 0);
            expect(drive.Clock != samples.Driver.Clock, "Ordinary free drives vary between starts");
            drive.StartRecorded(Route.Free, TrafficDensity.Busy, 3, 4083);

            for (int i = 0; i < 300; i++)
            {
                drive.Step(pedals, 900);
            }

            var replay = new ScenePose();

            replay.Capture(drive);
            expect(samples.Driver.Clock == replay.Driver.Clock, "Recorded drive restores the clock after changing area");
            expect(samples.Cars.Count == replay.Cars.Count, "Recorded drive restores the traffic population");
            bool identical = samples.Cars.Count == replay.Cars.Count;

            for (int i = 0; identical && i < samples.Cars.Count; i++)
            {
                TrafficPose first = samples.Cars[i];
                TrafficPose second = replay.Cars[i];

                identical = first.slot == second.slot &&
                    first.position == second.position &&
                    first.forward == second.forward &&
                    first.brake == second.brake &&
                    first.flashing == second.flashing;
            }

            expect(identical, "Recorded drive reproduces every nearby traffic pose");
        }

        static void TestInstruments(Practice drive, Action<bool, string> expect)
        {
            drive.New(Route.East);
            var input = new Controls { gas = .65f };

            for (int i = 0; i < 120 * 9; i++)
            {
                drive.User.Step(input, 900, 0, Practice.StepSeconds);
            }

            var recorded = new DriverPose(drive);
            int selected = drive.User.Gear;

            drive.User.Place(new Vector2(8.2f, 10), 0);
            expect(selected > 1, "Automatic shifts before display sample");
            expect(recorded.Gear == selected && drive.User.Gear == 1, "Review preserves the displayed gear");
        }

        internal static void TestTrades(City city, Action<bool, string> expect, Action<string> note)
        {
            int buildings = 0;
            int usable = 0;
            int upper = 0;
            int failures = 0;

            foreach (var b in city.buildings)
            {
                if (b.trades == null || b.trades.Length == 0)
                {
                    continue;
                }

                var profile = new BuildingProfile(b);
                var plan = new TradePlan(b, 8);
                int available = 8 - (plan.Lobby >= 0 ? 1 : 0);
                var unique = new HashSet<string>();

                buildings++;

                if (profile.Homes || b.trades.Length > 8)
                {
                    failures++;
                }

                foreach (var trade in b.trades)
                {
                    bool fits = b.levels == 0 || b.levels >= trade.floor;

                    if (trade.floor < 1 || trade.floor > 5 || !fits || trade.style < 0 || trade.style > 6 ||
                        string.IsNullOrWhiteSpace(trade.sign))
                    {
                        failures++;
                    }

                    if (trade.floor > 1 && trade.floor <= profile.Storeys)
                    {
                        upper++;
                    }
                }

                for (int i = 0; i < 8; i++)
                {
                    var trade = plan.ForBay(i, out bool label);

                    if (trade != null && (i == plan.Lobby || trade.floor != 1 || label && !unique.Add(trade.sign)))
                    {
                        failures++;
                    }
                }

                if (unique.Count != Math.Min(plan.GroundCount, available))
                {
                    failures++;
                }

                usable += unique.Count;
            }

            note($"Trade mix {buildings} buildings, {usable} ground units and {upper} upper candidates");
            expect(buildings >= 2000 && usable > 3200 && upper > 1800 && failures == 0,
                $"Trade signs respect floors, capacity and private entrances ({failures} errors)");
        }

        static void TestStreetFronts(Action<bool, string> expect, Action<string> note)
        {
            var city = City.Source();
            int matched = 0;
            int houses = 0;
            int shops = 0;
            int impossible = 0;
            int landmarkCount = 0;

            foreach (var site in city.buildings)
            {
                var profile = new BuildingProfile(site);

                if (site.built > 0)
                {
                    matched++;
                }

                if (site.use == "apartments" || site.use == "house" || site.use == "residential")
                {
                    houses++;

                    if (profile.Shops || !profile.Homes)
                    {
                        impossible++;
                    }
                }

                if (profile.Shops && site.near < 35)
                {
                    shops++;
                }

                if (profile.Metres <= 0 || profile.Storeys <= 0 || profile.Plinth >= profile.Metres)
                {
                    impossible++;
                }

                if (profile.Landmark != TowerStyle.None)
                {
                    landmarkCount++;
                }

                if (site.id == 117823787)
                {
                    expect(profile.Landmark == TowerStyle.Finance && profile.Storeys == 45, "Finance tower geometry");
                    expect(Mathf.Abs(profile.Metres - 202.65f) < .01f, "Finance tower register height");
                }

                if (site.id == 466291216)
                {
                    expect(profile.Landmark == TowerStyle.Posco && !profile.Shops, "Linked POSCO halls");
                    expect(Mathf.Abs(profile.Metres - 135.6f) < .01f, "Tallest POSCO tower");
                }
            }

            TestTrades(city, expect, note);
            note($"City register {matched}, homes {houses}, shops near roads {shops}, landmarks {landmarkCount}");
            expect(matched >= 3000 && houses > 1600 && shops > 250, "Observed land use");
            expect(impossible == 0, "Valid storeys and no shops on residential buildings");
            expect(landmarkCount >= 5, "Distinctive complexes visible from the road");
        }

        internal static void TestDistrictStarts(
            Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var links = new Dictionary<string, string>
            {
                ["신논현역"] = "봉은사로",
                ["선정릉역"] = "선릉로",
                ["한티역"] = "도곡로",
                ["뱅뱅사거리"] = "강남대로",
            };

            foreach (var start in Departure.All)
            {
                if (!links.TryGetValue(start.Title, out var road))
                {
                    continue;
                }

                var direction = Plan.Forward(start.Heading);
                var match = ground.Streets.Find(start.Position, direction);
                var lane = ground.Lines.Measure(start.Position, direction);

                expect(match.name == road && !match.wrongWay, $"Heading at {start.Title}");
                expect(lane.HasBoth && Mathf.Abs(lane.Deviation) < .15f, $"Lane at {start.Title}");
                expect(!ground.NearCrosswalk(start.Position, 20), $"No zebra at {start.Title}");
                links.Remove(start.Title);
                note($"Start {start.Title} {match.name} at {start.Position}, offset {lane.Deviation:F2}m");
            }

            expect(links.Count == 0, "Free driving starts include four outer arterials");
        }

        public static void Run(Action<bool, string> expect, Action<string> note)
        {
            var ground = new Ground();
            var junctions = new Junctions(ground.Road);
            var drive = new Practice(ground, junctions, 4083);
            var series = new DriveSeries();

            CheckComparison(expect);
            CheckPreparation(ground, expect);
            TestNoForcedIncident(ground, expect);
            FlowAudit.TestTiming(expect);
            TestSightOnCurve(expect);
            SignalChecks.Run(junctions, expect, note);
            SignalChecks.TurnLanes(drive.Traffic, expect);
            SignalChecks.TestBay(ground, expect);
            TransitChecks.Run(ground, junctions, expect);
            KerbChecks.Run(ground, junctions, expect);
            TestExitAtZebra(ground, expect);
            TestQueueInsideBox(ground, expect);
            TestSideRoadZebra(ground, expect);
            TestAbortedYellow(ground, expect);
            TestThroughBus(new Practice(ground, junctions, 4192), expect);
            TestRecordedStart(new Practice(ground, junctions, 4083), expect);
            TestArrivalQueue(new Practice(ground, junctions, 52859), expect);
            LocalityChecks.Run(ground, junctions, expect, note);
            TestStreetFronts(expect, note);
            TestQueueCompression(ground, expect, note);
            TestReceivingLane(ground, expect, note);
            TestNewArrivals(ground, expect);

            // Route ends must include the streets outside the active radius.
            var fullDistrict = new Traffic(ground, junctions);

            TestBlockTraffic(ground, fullDistrict, expect, note);
            TestEntryClearance(ground, fullDistrict, expect);
            CorridorChecks.Run(ground, expect, note);
            TestOuterRoads(ground, expect);
            TestGuidance(drive, expect, note);
            TestInstruments(drive, expect);
            TestDistrictStarts(ground, expect, note);

            for (int i = 0; i < 28; i++)
            {
                var site = junctions.All[i];

                expect(site.Gates.TrueForAll(gate => gate.measured), $"Core surveyed bars at {site.name}");
            }

            foreach (TrafficDensity density in Enum.GetValues(typeof(TrafficDensity)))
            {
                var routes = new HashSet<Route>();

                series.Begin(density);

                for (int i = 0; i < 3; i++)
                {
                    routes.Add(series.Current);
                    expect(!series.Next(RunEnd.Curb) && series.Stage == i, "Retry preserves stage");
                    expect(series.Next(RunEnd.Finished) == (i < 2), "Only completed stages advance");
                }

                expect(routes.SetEquals(new[] { Route.East, Route.Loop, Route.West }), "Series covers ordinary routes");

                int closeStarts = 0;
                int queued = 0;

                for (int i = 0; i < Departure.All.Length; i++)
                {
                    drive.New(Route.Free, density, i);

                    var user = drive.User;
                    string place = Departure.All[i].Title;

                    expect(ground.Fits(user.Position, user.Forward), $"Paved departure {place} {density}");
                    expect(!drive.Nav.WrongWay && !drive.Nav.Lost, $"Departure heading {place}");
                    expect(drive.Traffic.Contact(user) == null, $"Clear departure {place}");
                    expect(drive.Duration == 0 && user.Odometer == 0 && drive.Stops == 0, "Fresh trip after pre-roll");

                    if (!drive.Nav.Local)
                    {
                        float nearest = float.PositiveInfinity;

                        foreach (var car in drive.Traffic.Cars)
                        {
                            if (!car.visible || car.lane.guide?.road != drive.Nav.Road)
                            {
                                continue;
                            }

                            float range = Vector2.Distance(car.pos, user.Position);

                            nearest = Mathf.Min(nearest, range);

                            if (range < 160 && car.speed < 1.3f && !car.Boarding)
                            {
                                queued++;
                            }
                        }

                        if (nearest < 18)
                        {
                            closeStarts++;
                        }
                    }

                    expect(drive.Hazard.Kind == Incident.None, "No scripted incident in free drive");
                    expect(drive.Traffic.Density == density, "Free drive time profile");
                    expect(drive.Nav.Road == Departure.All[i].Road, $"Street match {place}");
                }

                note($"{density} departures on selected roads, {closeStarts} near traffic, {queued} waiting within 160m");

                if (density == TrafficDensity.Busy)
                {
                    expect(closeStarts >= 2, "Busy departures share the road from the first frame");
                    expect(queued >= 12, "Busy departures have time to form queues");
                }

                drive.New(Route.Merge, density);
                expect(drive.Traffic.Density == density, "Exercise time profile");
            }

            series.Leave();
            expect(!series.Active && !series.HasNext, "Standalone course clears series");
            drive.New(Route.Free);

            int samples = 0;
            int fits = 0;
            int wrongWayDetected = 0;
            int oneWaySamples = 0;
            bool allFree = true;
            int named = 0;
            int oneWay = 0;
            float length = 0;

            foreach (var way in ground.Area.roads)
            {
                if (way.oneWay)
                {
                    oneWay++;
                }

                for (int j = 1; j < way.p.Length; j++)
                {
                    Vector2 from = way.p[j - 1].Position;
                    Vector2 line = way.p[j].Position - from;
                    Vector2 heading = line.normalized;
                    float metres = line.magnitude;

                    length += metres;

                    for (float along = 3; along < metres - 3; along += 2)
                    {
                        Vector2 point = from + heading * along;
                        var match = ground.Streets.Find(point, heading);

                        samples++;
                        fits += ground.Fits(point, heading) ? 1 : 0;
                        named += match.name == way.name ? 1 : 0;

                        if (way.oneWay)
                        {
                            oneWaySamples++;
                            wrongWayDetected += ground.Streets.Find(point, -heading).wrongWay ? 1 : 0;
                        }

                        drive.User.Place(point, Plan.Heading(heading));
                        drive.Nav.Track(drive.User);
                        allFree &= !drive.Nav.Lost && !drive.Nav.Arrived;
                    }
                }
            }

            expect(fits == samples, "Vehicle fits on every sampled side road centre");
            expect(named > samples * .96f, "Spatial street names along the exported network");
            expect(wrongWayDetected > oneWaySamples * .97f, "Travel against one-way is recognised");
            expect(allFree, "Unrestricted road choice in Free");
            note($"Side streets {ground.Area.roads.Length} ways, {length:F1}m gross, " +
                $"{oneWay} one-way, {fits}/{samples} fit, {named} named, {wrongWayDetected}/{oneWaySamples} reversed");

            var east = new Vector2(7, 252);
            var west = new Vector2(-7, 252);

            expect(!ground.Streets.Find(east, Vector2.up).wrongWay, "East carriageway");
            expect(ground.Streets.Find(east, Vector2.down).wrongWay, "Wrong way east");
            expect(!ground.Streets.Find(west, Vector2.down).wrongWay, "West carriageway");
            expect(ground.Streets.Find(west, Vector2.up).wrongWay, "Wrong way west");
            expect(ground.Streets.Find(new Vector2(620, -333), Vector2.right).limit == 30,
                "Use the lower driving reference on Seoun-ro");
            expect(ground.Streets.Find(new Vector2(471, 1800), Vector2.down).limit == 30,
                "Doseong school zone");
            expect(ground.Streets.Find(new Vector2(998, 1564), Vector2.up).limit == 50,
                "Use the major road reference away from school markings");

            TestSparseFrames(drive, expect, note);
        }

        static void TestGuidance(Practice drive, Action<bool, string> expect, Action<string> note)
        {
            drive.New(Route.Free, TrafficDensity.Normal);
            var nav = drive.Nav;
            var user = drive.User;
            var goal = new Vector2(10, 780);

            expect(nav.Pin(user, goal), "Pin on eastbound Teheran-ro");
            expect(nav.Guide.Active && nav.Remaining > 590 && nav.Remaining < 630, "Distance to pin along through road");
            expect(nav.Turn == 0, "Straight heading for the direct route");
            expect(!nav.Pin(user, new Vector2(-360, 2050)), "Out of district pin rejected");
            expect(nav.Guide.Active && nav.Remaining > 590, "Invalid point preserves previous destination");

            drive.Restore();
            expect(nav.Guide.Active && nav.Remaining > 590 && nav.Remaining < 630, "Recovery keeps the destination");
            expect(drive.Traffic.Contact(user) == null, "Safe check point on recovery");

            int count = nav.Guide.Searches;

            for (int z = 169; z < 715; z++)
            {
                user.Place(new Vector2(8, z), 0);
                nav.Track(user);
            }

            expect(nav.Remaining < 77 && nav.Remaining > 51, "Route progression along the road");
            expect(nav.Guide.Searches == count, "Following a route does not trigger repeated searches");
            user.Place(new Vector2(9, 778), 0);
            nav.Track(user);
            expect(nav.Guide.Reached && !nav.Lost && !nav.Arrived, "Arrival leaves free driving active");

            drive.New(Route.Free, TrafficDensity.Normal, 3);
            expect(!nav.Guide.Active && !nav.Guide.Reached, "New trip clears guidance");

            var east = new Vector2(14, 2477);
            expect(nav.Pin(user, east), "Route from Teheran-ro 64-gil");
            expect(nav.Turn == 1 && nav.UntilTurn > 53 && nav.UntilTurn < 83, "Right turn onto eastbound arterial");
            expect(nav.Remaining > 322 && nav.Remaining < 391, "Direct minor-road route");
            count = nav.Guide.Searches;
            var stored = new DriverPose(drive);

            expect(stored.UntilTurn < 83, "Driver sees the imminent turn");
            expect(stored.Trail?.Count > 2 && stored.NextTurn == 1, "Driver records a turn and its original trace");

            user.Place(new Vector2(-7, 2118), Mathf.PI);
            nav.Track(user);
            expect(nav.Guide.Searches > count && nav.Guide.Active && !nav.Lost, "New route after a missed turn");

            user.Place(new Vector2(71, 2296), -Mathf.PI * .5f);
            var upstream = new Vector2(151, 2296);

            expect(nav.Pin(user, upstream), "A destination behind the user can be reached by a circuit");
            expect(nav.Remaining > 180, "No illegal reverse route on 68-gil");
            note($"One-way detour {nav.Remaining:F0}m, {nav.Guide.Path.Count} waypoints");
            nav.CancelPin();
            expect(!nav.Guide.Active && nav.Remaining == 0, "Clear route without resetting user position");
            expect(stored.Trail?.Count > 2 && (stored.Trail[^1] - east).magnitude < 14,
                "A replay keeps the original route after a new destination and clear");
            expect(new DriverPose(drive).Trail == null, "An unpinned drive records no trace");

            drive.New(Route.East);
            expect(!nav.Pin(user, goal), "A pin cannot redirect a fixed course");
        }

        static void TestOuterRoads(Ground ground, Action<bool, string> expect)
        {
            var places = new (string road, float x, float z, Vector2 direction)[]
            {
                ("논현로", 430, 870, Vector2.right),
                ("논현로", 655, 875, Vector2.left),
                ("역삼로", 556, 1070, Vector2.up),
                ("역삼로", 530, 1150, Vector2.down),
                ("역삼로", 466, 2410, Vector2.up),
                ("역삼로", 452, 2710, Vector2.down),
                ("삼성로", 338, 2751, Vector2.right),
                ("삼성로", 519, 2768, Vector2.left),
                ("강남대로", 671, -19, Vector2.right),
                ("강남대로", 865, 3, Vector2.left),
                ("강남대로", -587, 6, Vector2.left),
                ("언주로", -630, 1353, Vector2.right),
                ("서운로", 621, -332, Vector2.right),
                ("선릉로", -664, 1816, Vector2.right),
                ("봉은사로", -763, 490, Vector2.up),
                ("도곡로", 1002, 1564, Vector2.up),
                ("사평대로", -786, -175, Vector2.down),
                ("사임당로", 589, -244, Vector2.up),
                ("효령로", 990, -213, Vector2.down),
                ("서초대로", -7, -134, Vector2.down),
            };

            foreach (var place in places)
            {
                var point = new Vector2(place.x, place.z);
                var result = ground.Streets.Find(point, place.direction);
                string site = $"{place.road} at {point}";

                expect(ground.Fits(point, place.direction), $"Driving clearance {site}");
                expect(result.name == place.road && !result.local, $"Recognises artery {site}");
                expect(!result.wrongWay, $"Recognises correct lane of {site}");
                expect(ground.Streets.Find(point, -place.direction).wrongWay, $"Reversed at {site}");
            }
        }

        static void TestReceivingLane(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road));
            var user = new Vehicle();
            TrafficPath middle = traffic.EastLane(1);
            TrafficPath adjacent = traffic.EastLane(2);
            TrafficCar follower = traffic.Cars.Find(c => c.lane == adjacent && c.kind == BodyKind.Sedan);

            traffic.ClearPopulation();
            traffic.Cars.Add(follower);
            user.Place(new Vector2(8.12f, 2160), 0);
            follower.Restore();
            follower.speed = 12;
            follower.assigned = true;
            follower.Merge(middle, 0, 3.5f);
            follower.AdvanceManeuver(1.11f);
            follower.Locate(adjacent.Along(new Vector2(11.5f, 2140)));
            traffic.Step(user, 94.2f, Practice.StepSeconds);

            expect(follower.clearRoad < 16 && follower.targetAcceleration < -4, "Watch the new lane before crossing");
            float closest = float.PositiveInfinity;

            for (int i = 1; i < 5 * 120; i++)
            {
                traffic.Step(user, 94.2f + i * Practice.StepSeconds, Practice.StepSeconds);

                float gap = user.Position.y - follower.pos.y - follower.halfLength - Vehicle.HalfLength;

                closest = Mathf.Min(closest, gap);
            }

            note($"Braking while changing lanes, minimum clearance behind the driver {closest:F2}m");
            expect(closest > .45f && follower.speed < .35f, "Brakes before reaching a stopped player");
        }

        static void TestNewArrivals(Ground ground, Action<bool, string> expect)
        {
            var drive = new Practice(ground, new Junctions(ground.Road), 3157);

            drive.New(Route.East);

            var traffic = drive.Traffic;
            var lane = traffic.EastLane(1);
            var car = traffic.Cars.Find(c => c.lane == lane);
            var pose = new ScenePose();

            traffic.ClearPopulation();
            traffic.Cars.Add(car);
            drive.User.Place(lane.At(63), 0);
            car.Restore();
            car.Locate(-.034f);
            car.speed = 8;
            traffic.Step(drive.User, 4, Practice.StepSeconds);
            pose.Capture(drive);

            expect(car.visible && pose.Cars.Count == 1, "First visible frame includes an arriving car");

            for (int i = 1; i <= 20; i++)
            {
                traffic.Step(drive.User, 4 + i * Practice.StepSeconds, Practice.StepSeconds);
                pose.Capture(drive);
                expect(pose.Cars.Count == 1, "Exactly one car through the next spatial refresh");
            }

            drive.User.Place(lane.At(1), 0);
            car.Locate(-.034f);
            car.speed = 8;
            traffic.Step(drive.User, 4.2f, Practice.StepSeconds);
            expect(!car.visible, "Do not respawn into the driver's occupied lane");
        }

        static void TestQueueCompression(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var junctions = new Junctions(ground.Road);
            var traffic = new Traffic(ground, junctions, 35582, TrafficDensity.Busy);
            var observer = new Vehicle();
            var road = traffic.Paths[7];
            var taxi = traffic.Cars.Find(c => c.lane == road && c.kind == BodyKind.Taxi);
            var lead = traffic.Cars.Find(c => c.lane == road && c.kind == BodyKind.Sedan);
            var start = road.Along(new Vector2(-12.6f, 1737));
            var bar = road.NextGate(road.At(start));
            float time = bar.node.Period + bar.FirstGreen.EndGreen - 5;

            // The leader is still moving but will stop just past the crossing
            // when the queue compacts at the end of the through phase.
            traffic.ClearPopulation();
            traffic.Cars.Add(taxi);
            traffic.Cars.Add(lead);
            observer.Place(new Vector2(31, 1922), 0);
            taxi.Restore();
            lead.Restore();
            taxi.assigned = true;
            lead.assigned = true;
            taxi.Locate(start);
            taxi.speed = 7.3f;
            taxi.acceleration = -.65f;

            for (int frame = 0; frame < 10 * 120; frame++)
            {
                float t = Mathf.Min(4, frame * Practice.StepSeconds);
                float position = 1720.6f - 5.45f * t + .68125f * t * t;

                lead.Locate(road.Along(new Vector2(-12.6f, position)));
                lead.speed = 5.45f - 1.3625f * t;
                lead.acceleration = t < 4 ? -1.3625f : 0;
                traffic.Step(observer, time + frame * Practice.StepSeconds, Practice.StepSeconds);
            }

            float margin = bar.Distance(taxi.pos + taxi.direction * taxi.halfLength);

            note($"Decelerating queue at 1714m, taxi stop line margin {margin:F2}m");
            expect(margin > .1f && margin < 5 && taxi.speed < .15f, "Leave a blocked crossing clear on green");
        }

        static void TestBlockTraffic(Ground ground, Traffic traffic, Action<bool, string> expect, Action<string> note)
        {
            var paths = traffic.Paths.FindAll(
                path => path.length > 115 && (path.At(0) - path.At(path.length)).sqrMagnitude < .01f
            );
            var user = new Vehicle();
            int samples = 0;
            int valid = 0;

            expect(paths.Count >= 15, "Neighbourhood traffic follows connected blocks");

            foreach (var path in paths)
            {
                for (float at = 0; at < path.length; at += .5f)
                {
                    Vector2 point = path.At(at);
                    Vector2 ahead = path.Direction(at);

                    samples++;

                    if (ground.Fits(point, ahead) && Vector2.Dot(ahead, path.Direction(at + .5f)) > .983f)
                    {
                        valid++;
                    }
                }
            }

            expect(valid == samples && samples > 12000, "Continuous swept paths through local turns");

            user.Place(new Vector2(31, 1922), 0);
            traffic.Reset(user, 4);

            int drivers = traffic.Cars.FindAll(c => paths.Contains(c.lane) && c.visible).Count;
            var first = traffic.Cars.Find(c => c.visible && paths.Contains(c.lane));

            expect(drivers >= 25 && first != null, "Moving vehicles inside neighbourhoods");
            note($"{paths.Count} local circuits, {drivers} neighbourhood drivers, {valid}/{samples} paved samples");

            if (first == null)
            {
                return;
            }

            float atUser = first.travel + 32;
            float start = first.rolling;
            bool contact = false;

            user.Place(first.lane.At(atUser), Plan.Heading(first.lane.Direction(atUser)));

            for (int i = 0; i < 120 * 15; i++)
            {
                traffic.Step(user, 4 + i * Practice.StepSeconds, Practice.StepSeconds);
                contact |= traffic.Contact(user) != null;
            }

            float stopped = first.rolling;

            expect(!contact && first.speed < .12f && stopped - start > 16, "Brake before a stopped driver on a local road");
            user.Place(new Vector2(31, 1922), 0);

            for (int i = 0; i < 120 * 6; i++)
            {
                traffic.Step(user, 19 + i * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(first.rolling - stopped > 8, "Resume local traffic when the driver pulls away");

            for (int trial = 0; trial < 25; trial++)
            {
                user.Place(first.pos, Plan.Heading(first.direction));
                traffic.ClearNear(user.Position);
                expect(traffic.Cars.TrueForAll(
                    c => !c.visible || (c.pos - user.Position).sqrMagnitude >= 13 * 13
                ), "Clear a local checkpoint without wrapping back to it");
            }
        }

        static void TestEntryClearance(Ground ground, Traffic traffic, Action<bool, string> expect)
        {
            for (int i = 0; i < traffic.Paths.Count; i++)
            {
                var path = traffic.Paths[i];
                var start = path.At(path.entryOffset);
                float last = path.DrivingEnd;
                var end = path.At(last);
                var first = path.NextGate(start);
                bool entryFits = ground.Fits(start, path.Direction(path.entryOffset));
                bool exitFits = ground.Fits(end, path.Direction(last));

                expect(entryFits, $"Entering car fits at lane {i} origin");
                expect(exitFits, $"Departing car fits until lane {i} ends");

                if (first == null)
                {
                    continue;
                }

                // At a district boundary a car may already be cruising when its
                // first red becomes visible. Include the nose and brake onset.
                float stop = path.limit * path.limit / 6 + path.limit * .4f + 4;

                expect(first.Distance(start) >= stop,
                    $"Lane {i} has room for a red at {first.node.name} from {path.limit:F1} m/s");
            }
        }

        static void TestSparseFrames(Practice drive, Action<bool, string> expect, Action<string> note)
        {
            drive.New(Route.Free, TrafficDensity.Busy, 1);

            var traffic = drive.Traffic;
            var frame = new ScenePose();
            var ids = new HashSet<int>();
            int maximum = 0;
            bool exact = true;

            for (int step = 0; step < 150; step++)
            {
                Vector2 focus = new Vector2(step % 3 == 0 ? 183 : -4, -40 + 19 * step);

                frame.Capture(drive, focus);
                ids.Clear();

                foreach (TrafficPose pose in frame.Cars)
                {
                    ids.Add(pose.slot);
                }

                bool matches = ids.Count == frame.Cars.Count;

                foreach (var other in traffic.Cars)
                {
                    bool visible = other.visible &&
                        (other.pos - focus).sqrMagnitude <= ScenePose.Visibility * ScenePose.Visibility;

                    matches &= visible == ids.Contains(other.slot);
                }

                maximum = Mathf.Max(maximum, ids.Count);
                exact &= matches;
            }

            int count = traffic.Cars.Count;
            int brute = count * (count - 1);

            expect(exact, "Frames contain all and only nearby actors");
            expect(maximum < count / 2, "Review frames keep a local subset");
            expect(traffic.CandidateCount < brute / 2, "Spatial candidate reduction");
            note($"Busy {count} actors, peak {maximum} per pose, {traffic.CandidateCount}/{brute} pairs");
        }
    }
}
