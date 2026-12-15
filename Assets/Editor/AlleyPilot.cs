using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public sealed partial class RoutePilot
    {
        internal static void TestFreeDrive()
        {
            var map = new Ground();

            foreach (TrafficDensity density in Enum.GetValues(typeof(TrafficDensity)))
            {
                var junctions = new Junctions(map.Road);

                using var log = new StreamWriter($"Artifacts/alley-{density}.log");
                var pilot = new RoutePilot(map, junctions, Route.Free, log, 4083, density);

                pilot.JoinFromAlley();
            }
        }

        void JoinFromAlley()
        {
            var approach = sim.Traffic.Paths.Find(
                p => p.entry != null && p.origin.x > 0 && Mathf.Abs(p.origin.y - 2192) < 4
            );
            var bend = approach?.entry ?? throw new InvalidOperationException("Missing Teheran-ro 64-gil");
            var driver = sim.User;
            float start = approach.Along(driver.Position);
            float distance = start - 4;

            guide.Clear();
            progress = 0;

            while (distance < bend.begin)
            {
                guide.Add(approach.At(distance));
                distance++;
            }

            float arc = distance - bend.begin;

            while (arc < bend.length)
            {
                bend.Sample(arc, out var point, out _);
                guide.Add(point);
                arc++;
            }

            for (int i = 0; i < 160; i++)
            {
                guide.Add(bend.to.At(bend.exit + arc - bend.length + i));
            }

            bool indicated = false;
            bool committed = false;
            bool local = false;
            float parked = 0;
            float joined = -1;
            bool passed = false;
            var replay = new DriveRecording();

            for (int i = 0; i < 120 * (sim.Junctions.DeparturePeriod + 110) && !sim.Done; i++)
            {
                float left = bend.begin - approach.Along(driver.Position);
                float limit = 5.45f;

                local |= sim.Nav.Local;

                if (!indicated && left < 28)
                {
                    sim.Signal(1);
                    indicated = true;
                }

                if (!committed)
                {
                    limit = Mathf.Min(limit, Mathf.Sqrt(3.45f * Mathf.Max(0, left - .9f)));

                    if (driver.Kph < .8f && left < 2.1f)
                    {
                        parked += Practice.StepSeconds;

                        if (parked > 1 && OpenLane(bend))
                        {
                            committed = true;
                            joined = sim.Duration;
                        }
                    }
                }
                else if (driver.Forward.y < .95f)
                {
                    limit = 3.55f;
                }
                else
                {
                    limit = 6.35f;
                }

                if (sim.Following < 36)
                {
                    limit = Mathf.Min(limit, Mathf.Max(0, (sim.Following - 2.25f) / 1.41f));
                }

                if (sim.MustYield)
                {
                    limit = 0;
                }

                float request = (limit - driver.Speed) * 2.6f + driver.Grade * 9.81f + .35f;
                var controls = new Controls
                {
                    steer = GuideWheel(),
                    gas = limit < .16f ? 0 : Mathf.Clamp(request / 4, 0, .54f),
                    brake = limit < .16f ? .48f : Mathf.Clamp(-request / 7, 0, .63f),
                };

                replay.Record(sim, controls);
                sim.Step(controls, 900);

                if (i % 60 == 0 || sim.Done)
                {
                    Trace(controls);
                }

                passed = committed && local && sim.Nav.Road == "테헤란로" && driver.Position.y > 2238;

                if (passed)
                {
                    break;
                }
            }

            string message = $"Free {sim.Traffic.Density} join at {joined:F1}s, " +
                $"total {sim.Duration:F1}s {driver.Odometer:F1}m, {sim.Nav.Road} {driver.Position}, " +
                $"result {sim.Result}, reds {sim.Reds}";

            log.WriteLine(message);
            Debug.Log($"Seoul Drive alley {message}");

            if (!passed || sim.Done || sim.Reds != 0 || sim.Nav.WrongWay || sim.Nav.Lost)
            {
                throw new InvalidOperationException(message);
            }

            replay.Save($"Artifacts/Free-{sim.Traffic.Density}.sdt", sim, initialSeed);
        }

        bool OpenLane(TurnLink bend)
        {
            Vector2 exit = bend.to.At(bend.exit);

            foreach (TrafficCar car in sim.Traffic.Around(exit))
            {
                if (!car.visible || Mathf.Abs(exit.x - car.pos.x) > 2.55f)
                {
                    continue;
                }

                float diff = car.pos.y - exit.y;

                if (diff < 12 + car.halfLength && diff > -16 - car.speed * 4.6f)
                {
                    return false;
                }
            }

            return !sim.People.InPath(sim.User.Nose, sim.User.Forward, 10);
        }
    }
}
