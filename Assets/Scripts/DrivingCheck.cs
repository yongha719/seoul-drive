using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        struct DriveFrame
        {
            internal double frame, render, simulation, presentation;
            internal long managed;
            internal int nearby, loaded, pending, uploads, evicted;
            internal int circuits, locals, stations, opened, closed;
            internal float kph, station;
        }

        static DriveRecording ReadTake(string name)
        {
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Path.GetFileName(name) != name || name.Contains(".."))
            {
                throw new ArgumentException("주행 입력 파일 이름을 확인하세요.");
            }

            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Artifacts"));
            return DriveRecording.Load(Path.Combine(root, name + ".sdt"));
        }

        DriveRecording OpenTake(string name)
        {
            DriveRecording trace = ReadTake(name);

            series.Leave();
            options.density = trace.Density;
            options.departure = trace.Departure;
            sim.StartRecorded(trace.Course, trace.Density, trace.Departure, trace.Seed);
            fleet.ResetCars();
            FreshStart();
            SetPage(Page.Driving);

            return trace;
        }

        IEnumerator CheckTimeComparison()
        {
            options.density = TrafficDensity.Light;
            SetPage(Page.Courses);
            ui.ChangeCategory();

            yield return RenderMenu();
            yield return DriverCapture("compare-order", View.Cabin);
            PressButton("비교 시작 East");

            for (int leg = 0; leg < 3; leg++)
            {
                var density = DriveSeries.TimeAt(TrafficDensity.Light, leg);
                var trace = ReadTake("East-" + density);

                if (page != Page.Ready || series.Stage != leg || !series.Comparing ||
                    sim.Traffic.Density != density || sim.Nav.Route != Route.East)
                {
                    throw new InvalidOperationException($"시간대 비교 출발 오류 {leg}");
                }

                SetPage(Page.Driving);

                for (int i = 0; i < trace.Count; i++)
                {
                    sim.Step(trace.Read(sim, i), 900);

                    if (i % 600 == 0)
                    {
                        yield return null;
                    }
                }

                trace.Verify(sim);
                SetPage(Page.Report);

                var split = series.Split(leg);

                if (!split.Completed || split.Waiting <= 0 || split.Waiting >= split.Duration ||
                    split.Stops <= 0 || OfferNext != (leg < 2))
                {
                    throw new InvalidOperationException($"시간대 비교 결과 오류 {leg}");
                }

                Debug.Log($"Seoul Drive comparison {density} duration {split.Duration:F2}, " +
                    $"waiting {split.Waiting:F2}, {split.Stops} stops, {split.Kph:F2} km/h");

                yield return DriverCapture($"compare-{density}", View.Cabin);

                if (OfferNext)
                {
                    NextOrRetry();
                }
            }

            Retry();

            if (series.Stage != 2 || series.Split(2).Completed || !series.Split(1).Completed)
            {
                throw new InvalidOperationException("비교 결과 재시작 오류");
            }
        }

        IEnumerator BenchmarkDrive(string selection)
        {
            string[] cases = selection == "Tour"
                ? new[] { "Free-Busy", "East-Light", "East-Normal", "East-Busy", "Loop-Normal" }
                : new[] { selection };

            view.Mode = View.Cabin;
            options.camera = View.Cabin;
            options.mirrors = true;
            view.Mirrors = true;

            foreach (string name in cases)
            {
                DriveRecording trace = OpenTake(name);

                yield return BenchmarkCase(trace, name);
            }
        }

        IEnumerator BenchmarkCase(DriveRecording trace, string name)
        {
            const int step = 2;
            int count = (trace.Count + step - 1) / step;
            var values = new DriveFrame[count];
            int misses = 0;
            int peak = 0;
            int tick = 0;
            bool counter = AllocationMeter.Available();

            var local = sim.Traffic.Local;
            var atlas = ground.Circuits;
            int initialReads = atlas.Loads;

            // Warm up the viewport, shadows and mirrors with the same starting point.
            // Measure 120 Hz controls two at a time. This does not measure device latency.
            yield return PrepareShot();

            for (int frame = 0; frame < count; frame++)
            {
                double before = Time.realtimeSinceStartupAsDouble;
                long memory = counter ? GC.GetAllocatedBytesForCurrentThread() : 0;

                for (int j = 0; j < step && tick < trace.Count; j++)
                {
                    if (sim.Done)
                    {
                        throw new InvalidOperationException($"Stopped before end of {name} at tick {tick}");
                    }

                    Controls sample = trace.Read(sim, tick++);

                    Simulate(sample, 900, Practice.StepSeconds);
                }

                double physics = Time.realtimeSinceStartupAsDouble;

                RenderTraffic(step * Practice.StepSeconds);
                ui.Refresh();
                audioScene.SetState(sim, options.volume * .01f, true);

                double scene = Time.realtimeSinceStartupAsDouble;

                view.RenderScheduledMirror();
                daylight.Eye.Render();

                double rendered = Time.realtimeSinceStartupAsDouble;
                long allocated = counter ? GC.GetAllocatedBytesForCurrentThread() - memory : -1;

                if (frame % 30 == 0 && !scenery.ReadyNear(sim.User.Position, SceneryStream.ReadyRadius))
                {
                    misses++;
                }

                yield return null;

                values[frame] = new DriveFrame
                {
                    frame = (Time.realtimeSinceStartupAsDouble - before) * 1000,
                    simulation = (physics - before) * 1000,
                    presentation = (scene - physics) * 1000,
                    render = (rendered - scene) * 1000,
                    managed = allocated,
                    nearby = live.Cars.Count,
                    loaded = scenery.Loaded,
                    pending = scenery.Pending,
                    uploads = scenery.Uploads,
                    evicted = scenery.Evicted,
                    circuits = local.Active,
                    locals = local.Current,
                    stations = local.Stored,
                    opened = atlas.Loads - initialReads,
                    closed = local.Releases,
                    kph = sim.User.Kph,
                    station = sim.User.Odometer,
                };
                peak = Math.Max(peak, live.Cars.Count);
            }

            trace.Verify(sim);

            if (misses > 0 || scenery.Uploads - scenery.Evicted != scenery.Loaded)
            {
                throw new InvalidOperationException($"Streaming errors along {name}, gaps {misses}");
            }

            ReportDrive(name, values, peak);
        }

        void ReportDrive(string name, DriveFrame[] frames, int peak)
        {
            string output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Checks"));
            var timings = new double[frames.Length];
            double ms = 0;
            long bytes = 0;
            int slow = 0;

            Directory.CreateDirectory(output);

            using var csv = new StreamWriter(Path.Combine(output, $"drive-{name}.csv"));

            csv.WriteLine(
                "frame,ms,simulationMs,presentationMs,renderMs,managedBytes," +
                "nearby,loaded,pending,uploads,evicted,kph,metres," +
                "circuits,localDrivers,storedStations,circuitReads,circuitReleases"
            );

            for (int i = 0; i < frames.Length; i++)
            {
                DriveFrame f = frames[i];

                csv.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1:F4},{2:F4},{3:F4},{4:F4},{5},{6},{7},{8},{9},{10},{11:F2},{12:F2}," +
                    "{13},{14},{15},{16},{17}",
                    i, f.frame, f.simulation, f.presentation, f.render, f.managed,
                    f.nearby, f.loaded, f.pending, f.uploads, f.evicted, f.kph, f.station,
                    f.circuits, f.locals, f.stations, f.opened, f.closed
                ));
                timings[i] = f.frame;
                ms += f.frame;
                bytes += f.managed;

                if (f.frame > 1000.0 / 60)
                {
                    slow++;
                }
            }

            Array.Sort(timings);
            int n = frames.Length;

            string managed = bytes < 0 ? "allocation counter unavailable" : $"{bytes / n} B/frame";

            Debug.Log($"Seoul Drive benchmark {name}, {n} frames, {sim.User.Odometer:F1}m, " +
                $"{n * 1000 / ms:F1} fps, median {timings[n / 2]:F2} ms, " +
                $"p95 {timings[n * 95 / 100]:F2} ms, p99 {timings[n * 99 / 100]:F2} ms, " +
                $"{slow} over 16.67 ms, {managed}, peak nearby {peak}, gaps 0");
        }
    }
}
