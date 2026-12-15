using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public static partial class Checks
    {
        static void TestDrillRange()
        {
            var drive = new Practice(ground, junctions);

            foreach (Route route in new[] { Route.Emergency, Route.Merge, Route.Crosswalk })
            {
                int successes = 0;

                foreach (float target in new[] { 33f, 41, 47, 51 })
                {
                    drive.New(route);
                    var v = drive.User;
                    var encounter = drive.Hazard;
                    float brakeAt = -1;
                    float power = 0;

                    for (int i = 0; i < 43 * 120 && !drive.Done; i++)
                    {
                        float opening = target < 36 ? .324f : target < 43 ? .46f : target < 50 ? .62f : .78f;
                        float desired = Mathf.Clamp(.1f + (target - v.Kph) * .093f, 0, opening);

                        power = Mathf.MoveTowards(power, desired, 1.63f * Dt);

                        var controls = new Controls { gas = power };

                        if (encounter.Active && encounter.Elapsed > .81f)
                        {
                            if (brakeAt < 0)
                            {
                                brakeAt = drive.Duration;
                            }

                            float pressure = Mathf.Clamp01(.16f + (drive.Duration - brakeAt) * 2);

                            controls = new Controls { brake = pressure };
                        }

                        drive.Step(controls, 900);
                    }

                    bool ok = drive.Result == RunEnd.Exercise && encounter.Completed &&
                        !encounter.TestBypassed && encounter.Avoided && encounter.EntrySpeed > 20;

                    if (ok)
                    {
                        successes++;
                    }
                    else
                    {
                        Note($"Drill {route} at {target} km/h {drive.Result}, " +
                            $"trigger {encounter.EntrySpeed:F1}, bypass {encounter.TestBypassed} z {v.Position.y:F1}");
                    }

                    Expect(ok, $"{route} at {target} km/h");
                }

                Note($"Drills {route} {successes}/4, target speeds 33, 41, 47, 51 km/h");
            }

            drive.New(Route.East);

            // Separate the consequence of moving into an occupied lane from the
            // curb test. Traffic outside this test section still runs normally.
            var adjacentLane = drive.Traffic.EastLane(2);
            var parked = drive.Traffic.Cars.Find(c => c.lane == adjacentLane && c.kind == BodyKind.Sedan);

            ClearTestSection(drive);
            parked.Locate(adjacentLane.Along(drive.User.Position) + 6);
            parked.speed = 0;
            parked.stopped = true;

            DriveAcross(drive);
            Expect(drive.Result == RunEnd.Collision, "Adjacent vehicle prevents crossing its lane");
            Expect(drive.Traffic.Contact(drive.User) == parked, "Correct collision partner");

            drive.New(Route.East);
            ClearTestSection(drive);
            DriveAcross(drive);

            Note($"Curb check result {drive.Result} pos={drive.User.Position:F2} speed={drive.EventSpeed:F1}");
            Expect(drive.Result == RunEnd.Curb, "Curb interruption");
            drive.Restore();
            Expect(!drive.Done && drive.Recovered == 1 && drive.User.Kph == 0, "Return to a safe checkpoint");

            var car = new Vehicle { AutoHold = false };

            car.Step(new Controls { brake = .6f }, 900, 0, Dt);

            for (int i = 0; i < 3 * 120; i++)
            {
                car.Step(default, 900, 0, Dt);
            }

            Expect(car.Kph > 3 && car.Kph < 6, "Creep after release");

            TestReplay();
            TestPassing();
        }

        static void ClearTestSection(Practice drive)
        {
            foreach (var driver in drive.Traffic.Cars)
            {
                if (Vector2.Distance(driver.pos, drive.User.Position) < 85)
                {
                    driver.Locate(-90);
                    driver.speed = 0;
                }
            }
        }

        static void TestRightTurnAtRed()
        {
            foreach (bool stop in new[] { true, false })
            {
                foreach (bool turn in new[] { true, false })
                {
                    var sim = new Practice(ground, junctions);

                    sim.New(Route.Loop);
                    var crossing = sim.Junctions.Closest(new Vector2(0, 2019));

                    Expect(crossing.State(0, sim.Clock) == LightState.Red, "Seolleung starts red");
                    sim.User.Place(new Vector2(14.28f, 1990.5f), 0);
                    ClearTestSection(sim);

                    for (int i = 0; i < 120 * 14 && !sim.Done; i++)
                    {
                        var pedal = new Controls();

                        if (!stop || i > 94)
                        {
                            pedal.gas = Mathf.Clamp((3.65f - sim.User.Speed) * .65f, .08f, .5f);
                        }

                        if (turn && sim.User.Position.y >= 2004.5f && sim.Nav.Leg == 0)
                        {
                            pedal.steer = .495f;
                        }

                        sim.Step(pedal, 900);

                        if (sim.Nav.Leg == 1 || sim.User.Position.y > 2022)
                        {
                            break;
                        }
                    }

                    string label = $"Seolleung stop={stop} right={turn}";

                    Expect(!sim.Done && (turn ? sim.Nav.Leg == 1 : sim.User.Position.y > 2022), label + " path");
                    Expect(sim.Reds == (stop && turn ? 0 : 1), label + " signal");
                }
            }
        }

        static void DriveAcross(Practice drive)
        {
            for (int i = 0; i < 120 * 15 && !drive.Done; i++)
            {
                drive.Step(new Controls { gas = .5f, steer = .32f }, 900);
            }
        }

        static void TestPassing()
        {
            foreach (bool wait in new[] { true, false })
            {
                var sim = new Practice(ground, junctions);
                float moveAt = wait ? 8.5f : 1.3f;
                bool blind = false;

                sim.New(Route.BlindSpot);
                Expect(sim.Hazard.Actor.kind == BodyKind.Scooter, "Passing rider present");

                for (int step = 0; step < 120 * 35 && !sim.Done; step++)
                {
                    if (wait && step == 240)
                    {
                        sim.Signal(-1);
                    }

                    var input = DriveApp.PassingCheckInput(sim, moveAt);

                    sim.Step(input, 900);
                    blind |= sim.BlindLeft;
                }

                var incident = sim.Hazard;

                Note($"Rider change start {moveAt:F1}s: {sim.Result} {sim.User.Position}, " +
                    $"merge gap {incident.GapAtChange:F1}m, side {incident.MinLateralGap:F2}m, " +
                    $"signal {incident.SignaledChange} close {incident.PassedClose}");

                if (wait)
                {
                    Expect(blind && incident.ChangedLane, "Rider comes past left mirror");
                    Expect(sim.Result == RunEnd.Exercise && incident.SignaledChange, "Signaled merge completed");
                    Expect(!incident.PassedClose && incident.GapAtChange > 5, "Merge after rider");
                }
                else
                {
                    Expect(!incident.SignaledChange, "Unsignaled merge flagged");
                    Expect(sim.Result == RunEnd.Collision || incident.PassedClose, "Early merge recorded");
                }

                sim.New(Route.East);
                Expect(!sim.Traffic.HasRider, "Exercises reset motorcycle scene");
            }
        }

        static void TestReplay()
        {
            var drive = new Practice(ground, junctions);
            var tape = new ReviewTape(drive);
            var controls = new Controls { gas = .62f };

            drive.New(Route.Emergency);
            tape.Clear();

            for (int step = 0; step < 120 * 25 && !drive.Done; step++)
            {
                if (drive.Hazard.Elapsed >= .61f)
                {
                    controls = new Controls { brake = 1 };
                }

                drive.Step(controls, 900);
                tape.Record();
            }

            var final = drive.User.Position;
            var stopped = drive.Traffic.Cars[0].pos;

            Expect(tape.HasEvent && tape.CanReview && tape.BrakeAt > tape.Trigger, "Replay markers");
            tape.Begin();
            tape.Seek(tape.Trigger - .3f);

            Expect(tape.Current.Driver.Pedals.gas > 0 && tape.Current.Driver.Kph > 30, "Accelerating before event");
            tape.Seek(tape.BrakeAt + .12f);
            Expect(tape.Current.Driver.Pedals.brake > .9f, "Review of brake application");
            tape.TogglePlaying();
            tape.Update(1);
            Expect(Mathf.Abs(tape.Time - tape.BrakeAt - .62f) < .01f, "Half speed review");
            Expect(drive.User.Position == final && drive.Traffic.Cars[0].pos == stopped, "Review is read only");
        }
    }
}
