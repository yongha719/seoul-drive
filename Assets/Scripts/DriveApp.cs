using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp : MonoBehaviour
    {
        Ground ground;
        SurfaceTiles terrain;
        BlockAtlas circuits;
        RouteAtlas navigation;
        Daylight daylight;
        CityLights lights;
        Junctions junctions;
        LampDisplay signals;
        Surfaces surfaces;
        Lettering lettering;
        SceneryStream scenery;
        Transform world;
        Practice sim;
        RoadFleet fleet;
        DriverView view;
        DriverCharts charts;
        Pedestrians pedestrians;
        ReviewTape tape;
        ScenePose live;
        bool validating;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Run()
        {
            new GameObject("Seoul Drive").AddComponent<DriveApp>();
        }

        IEnumerator Start()
        {
            validating = Array.IndexOf(Environment.GetCommandLineArgs(), "-driveCheck") >= 0;
            preview = validating && Array.IndexOf(Environment.GetCommandLineArgs(), "-drivePreview") >= 0;

            if (validating)
            {
                Application.logMessageReceived += FailCheckOnException;
            }

            Application.runInBackground = validating;
            daylight = new Daylight();
            surfaces = new Surfaces();
            lettering = new Lettering(surfaces);
            world = new GameObject("테헤란로").transform;
            if (!Application.isEditor)
            {
                terrain = SurfaceTiles.Open(Path.Combine(Application.streamingAssetsPath, SurfaceTiles.FileName));
                circuits = BlockAtlas.Open(Path.Combine(Application.streamingAssetsPath, BlockAtlas.FileName));
                navigation = RouteAtlas.Open(Path.Combine(Application.streamingAssetsPath, RouteAtlas.FileName));
            }

            var marks = terrain == null
                ? null
                : RoadMarkings.Read(Path.Combine(Application.streamingAssetsPath, RoadMarkings.FileName));

            ground = terrain == null ? new Ground() : new Ground(terrain, marks, circuits);
            junctions = new Junctions(ground.Road);
            signals = new LampDisplay(junctions, surfaces);
            var archive = Path.Combine(Application.streamingAssetsPath, SceneryCatalog.FileName);
            System.Collections.Generic.List<ShelterStamp> stops;
            System.Collections.Generic.List<StationRoute> stations;
            StreetLighting emitters;

            if (Application.isEditor && !File.Exists(archive))
            {
                // The editor can preview changed source data before a new bake.
                var city = City.Source();
                var roadside = new Roadside(ground, junctions, surfaces, lettering);

                roadside.Prepare(city);
                new StreetSurface(ground, surfaces, lettering) { Concourse = roadside.Concourse }.Build(world);

                var lighting = new System.Collections.Generic.List<StreetEmitter>();
                var skyline = new Skyline(ground, surfaces, lettering)
                {
                    Concourse = roadside.Concourse,
                    Emit = lighting.Add,
                };

                skyline.Build(world, city);
                roadside.Emit = lighting.Add;

                var heads = new System.Collections.Generic.List<LampStamp>();

                roadside.Build(world, city);
                new Signals(ground, junctions, surfaces, heads.Add).Build(world, city.survey, roadside.Layout);
                signals.Attach(heads.ToArray());
                stops = new System.Collections.Generic.List<ShelterStamp>();

                foreach (var stop in roadside.Stops)
                {
                    stops.Add(new ShelterStamp(stops.Count, stop.center, stop.direction));
                }

                stations = roadside.Concourse.routes.ConvertAll(connection => connection.walk);
                emitters = new StreetLighting();
                emitters.Add(lighting.ToArray());
            }
            else
            {
                scenery = new SceneryStream(archive, ground, world, surfaces, lettering, signals);
                stops = scenery.Stops;
                stations = scenery.Stations;
                emitters = scenery.Emitters;

                Debug.Log($"Seoul Drive map {ground.Lines.Stripes.Length} stripes, " +
                    $"{ground.Lines.Bytes} array bytes, {scenery.Total} scenery pages");
            }

            yield return null;

            sim = new Practice(ground, junctions, validating ? 4083 : (int?)null);

            if (navigation != null)
            {
                sim.Nav.Guide.UseAtlas(navigation);
            }

            fleet = new RoadFleet(ground, surfaces, lettering, world);
            lights = new CityLights(world, fleet, ground, emitters);
            pedestrians = new Pedestrians(ground, surfaces, sim, world, stops) { Stations = stations };
            charts = new DriverCharts();
            view = new DriverView(daylight, ground, surfaces, lettering, charts.Cabin);
            live = new ScenePose();
            tape = new ReviewTape(sim);
            StartSession();

            if (validating)
            {
                if (page == Page.Preparing)
                {
                    yield return CheckDeparture();
                }

                yield return preview ? CapturePreview() : CheckVisuals();
            }
        }

        static void FailCheckOnException(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Assert)
            {
                Application.Quit(2);
            }
        }

        void RenderTraffic(float dt, bool immediate = false)
        {
            var frame = page == Page.Review ? tape.Current : live;

            if (frame == live)
            {
                live.Capture(sim);
            }

            var driver = frame.Driver;

            daylight.SetHour(sim.Traffic.Density, options.lighting);
            surfaces.Night.Change(daylight.Sky);
            scenery?.Focus(driver.Position, immediate);
            signals.UpdateAt(driver.Clock, sim.Traffic.Density);
            view.Pose(driver, dt, immediate);
            scenery?.Trees.Draw(daylight, view);
            fleet.UpdateAt(frame, driver.Position, view.Exterior || view.Mode == View.Cabin && view.Mirrors);
            lights.UpdateAt(daylight, options.high, driver.Position, frame, true);
            pedestrians.UpdateAt(frame, driver.Position);
        }

        void CheckWheelContact()
        {
            var car = fleet.Player;
            var position = new Vector2(7.5f, 810);
            var forward = Vector2.up;
            var road = ground.Orientation(position, forward);
            float heightError = 0;
            float maximumPitch = 0;
            int samples = 0;

            car.Show(true);

            for (int i = 0; i <= 120; i++)
            {
                float time = i * Practice.StepSeconds;
                float acceleration = i >= 8 && i < 79 ? -7.6f : 0;

                car.Pose(ground, position, forward, acceleration < 0, 0, time * 8, acceleration, 2.7f, 4, time);

                var local = Quaternion.Inverse(road) * car.root.rotation;
                float pitch = Mathf.DeltaAngle(0, local.eulerAngles.x);

                maximumPitch = Mathf.Max(pitch, maximumPitch);

                foreach (Transform part in car.root)
                {
                    if (part.name != "Rim")
                    {
                        continue;
                    }

                    // The tyre contact point must not follow the sprung body.
                    Vector3 contact = part.position - road * (Vector3.up * .335f);
                    float error = contact.y - ground.Height(contact.Xz()) - .003f;

                    heightError = Mathf.Max(Mathf.Abs(error), heightError);
                    samples++;
                }
            }

            car.Show(false);

            if (samples != 484 || maximumPitch < .75f || maximumPitch > 1.45f || heightError > .001f)
            {
                throw new InvalidOperationException($"Suspension: samples={samples} pitch={maximumPitch} error={heightError}");
            }

            Debug.Log($"Seoul Drive tyre contact {samples} samples, height error {heightError * 1000:F3}mm, " +
                $"peak pitch {maximumPitch:F2} degrees");
        }

        IEnumerator CheckVisuals()
        {
            CheckWheelContact();
            daylight.Eye.targetTexture = new RenderTexture(Screen.width, Screen.height, 24);
            daylight.Eye.targetTexture.Create();
            Debug.Log($"Seoul Drive validation {Screen.width}x{Screen.height} batch={Application.isBatchMode}");

            var arguments = Environment.GetCommandLineArgs();
            int driving = Array.IndexOf(arguments, "-driveBench");

            if (driving >= 0)
            {
                yield return BenchmarkDrive(arguments[driving + 1]);

                Debug.Log("Seoul Drive checks complete");
                Application.Quit();

                yield break;
            }

            if (Array.IndexOf(arguments, "-driveCompare") >= 0)
            {
                yield return CheckTimeComparison();

                Debug.Log("Seoul Drive checks complete");
                Application.Quit();

                yield break;
            }

            if (Array.IndexOf(arguments, "-driveTraverse") >= 0)
            {
                yield return TraverseDistrict();

                Debug.Log("Seoul Drive checks complete");
                Application.Quit();

                yield break;
            }

            if (Array.IndexOf(arguments, "-driveDeliveries") >= 0)
            {
                yield return CaptureDeliveries();

                Debug.Log("Seoul Drive checks complete");
                Application.Quit();

                yield break;
            }

            if (Array.IndexOf(arguments, "-driveNight") >= 0)
            {
                yield return CheckNight();

                Debug.Log("Seoul Drive checks complete");
                Application.Quit();

                yield break;
            }

            yield return DriverCapture("cabin", View.Cabin);
            SetPage(Page.Courses);
            yield return DriverCapture("courses", View.Cabin);
            ui.ChangeCategory();
            yield return DriverCapture("compare", View.Cabin);
            ui.ChangeCategory();
            yield return DriverCapture("drills", View.Cabin);
            ui.ChangeCategory();
            ShowMap();
            yield return DriverCapture("district", View.Cabin);
            yield return CheckMapInput();
            ui.Zoom(2);
            yield return DriverCapture("district-close", View.Cabin);
            CloseMap();
            SetPage(Page.Wheel);
            yield return DriverCapture("wheel", View.Cabin);
            yield return CheckVirtualWheel();
            SetPage(Page.Options);
            yield return DriverCapture("options", View.Cabin);
            SetPage(Page.Help);
            yield return DriverCapture("controls", View.Cabin);
            SetPage(Page.Driving);
            sim.Signal(2);
            yield return DriverCapture("signals", View.Cabin);
            sim.Signal(2);
            view.Look = -55;
            yield return DriverCapture("left", View.Cabin);
            view.Look = 59;
            yield return DriverCapture("right", View.Cabin);
            view.Look = 0;
            view.Mirrors = false;
            yield return DriverCapture("no-mirrors", View.Cabin);
            view.Mirrors = true;
            yield return DriverCapture("chase", View.Chase);
            options.density = TrafficDensity.Busy;
            LoadCourse(Route.Free);

            yield return CheckDeparture("preparing");

            SetPage(Page.Driving);
            yield return DriverCapture("busy", View.Cabin);
            yield return FrameTimes();
            options.density = TrafficDensity.Light;
            LoadCourse(Route.West);
            SetPage(Page.Driving);
            yield return DriverCapture("west", View.Cabin);
            yield return CheckExercises();
            yield return CheckPassingRider();
            options.density = TrafficDensity.Normal;
            yield return FrameTimes();
            yield return CheckPlan();
            ui.Hide();
            yield return CaptureRoad("approach", new Vector2(7.25f, 168), 1.22f, 0, 3);
            yield return CaptureRoad("shops", new Vector2(12.35f, 175), 1.32f, 53, 0);
            yield return CaptureRoad("storeys", new Vector2(392.1f, 179), 1.53f, -18, -14);
            yield return CaptureRoad("shops-main", new Vector2(11.52f, 327), 1.41f, 39, -3);
            yield return CaptureRoad("shops-west", new Vector2(-12.24f, 251), 1.26f, -140, -5);
            yield return CaptureRoad("pharmacy", new Vector2(-10.13f, 1984), 1.28f, -149, -4);
            yield return CaptureRoad("bay-26", new Vector2(100.6f, 756.33f), 1.31f, -78, 3);
            yield return CaptureRoad("bay-64", new Vector2(66.45f, 2192.92f), 1.4f, -84, 3);
            yield return CaptureRoad("bay-69", new Vector2(-136.52f, 2389.65f), 1.51f, 84, 4);
            yield return CaptureRoad("bay-78", new Vector2(39.33f, 2594.55f), 1.42f, 78, 3);
            yield return CaptureRoad("bay-hanti", new Vector2(826.15f, 1868), 1.27f, -3, 4);
            yield return CaptureRoad("bay-local", new Vector2(1030.2f, 2630), 1.48f, 3, 2);
            yield return CheckParkingManeuver();
            ui.Hide();
            sim.New(Route.Emergency);
            var lead = sim.Hazard.Actor;
            lead.braking = true;
            yield return CaptureRoad("lead", lead.pos + new Vector2(-1.76f, -9), 1.24f, 12, 4);

            for (int i = 0; i < 715; i++)
            {
                sim.Step(new Controls { gas = .67f }, 900);
            }

            yield return DriverCapture("brake", View.Cabin);
            sim.New(Route.Crosswalk);
            yield return CaptureRoad("bus", sim.Hazard.Actor.pos + new Vector2(-4.85f, -10), 1.32f, 18, 0);
            sim.New(Route.East);
            yield return CaptureRoad("crossing", new Vector2(7.45f, 792), 1.22f, 0, 2);
            yield return CaptureRoad("crest", new Vector2(7.45f, 1170), 6.3f, -4, 5);
            yield return CaptureRoad("aerial", new Vector2(-53, 1830), 95, 20, 30);
            yield return CaptureStreetLife();
            yield return CapturePassBy();

            if (terrain != null)
            {
                Debug.Log($"Seoul Drive surface {terrain.Resident}/{terrain.Count} tiles, " +
                    $"{terrain.BufferBytes} bytes, {terrain.Loads} reads");
            }

            Debug.Log($"Seoul Drive light heads peak {signals.Peak}, resident {signals.Resident}, " +
                $"on {signals.Bright}, loaded {signals.Loaded}, released {signals.Released}, " +
                $"peak {signals.PeakBatches} batches");

            if (signals.Resident == 0 || signals.Bright == 0 || signals.PeakBatches == 0 ||
                signals.Released == 0 || signals.Loaded - signals.Released != signals.Resident)
            {
                throw new InvalidOperationException("신호등 표시·회수 검사 실패");
            }

            if (circuits != null)
            {
                var local = sim.Traffic.Local;

                Debug.Log($"Seoul Drive local streets {local.Active}/{circuits.Count}, " +
                    $"session peak {local.Peak}/{local.Population} drivers, {local.Stored} stored, " +
                    $"{local.Releases} released, {circuits.Loads} cumulative reads");
            }

            if (scenery != null)
            {
                CheckGrove();
                Debug.Log($"Seoul Drive map peak {scenery.PeakCount}/{scenery.Total} pages, " +
                    $"{scenery.PeakBytes} bytes, loaded {scenery.Uploads}, released {scenery.Evicted}, " +
                    $"regions peak {scenery.PeakRegions}/{scenery.RegionCount}, directory {scenery.DirectoryBytes} bytes");
            }

            Debug.Log("Seoul Drive checks complete");
            Application.Quit();
        }

        IEnumerator CheckVirtualWheel()
        {
            // Offline player validation never connects to a real device or writes a calibration.
            var map = new WheelProfile
            {
                productId = 25,
                steering = 0,
                left = -1,
                right = 1,
                gas = 1,
                idleGas = 1,
                fullGas = -1,
                brake = 5,
                idleBrake = 1,
                fullBrake = -1,
                shift = 0,
                hazards = 62,
            };
            var frame = new DriverInput.Sample
            {
                product = map.productId,
                mask = 0b_100011,
                pov = -1,
                x = -.4f,
                y = 1,
                rz = -.3f,
            };

            input.ApplySample(1, frame, "검증용 가상 입력    ·    실물 G923 미사용", map);
            var sample = input.WheelControls(false);

            if (sample.steer >= 0 || sample.brake < .6f || sample.gas > 0 || input.Rotation != 900)
            {
                throw new InvalidOperationException("Virtual wheel did not match its calibrated axes.");
            }

            yield return DriverCapture("wheel-simulated", View.Cabin);
            input.ApplySample(0, default);
            input.WheelSelected = false;
        }

        internal static Controls PassingCheckInput(Practice session, float moveAt)
        {
            var car = session.User;
            float stage = Mathf.Clamp01((session.Duration - moveAt) / 2.5f);
            float target = Mathf.SmoothStep(11.45f, 8.08f, stage);
            float look = 5.5f + car.Speed * .27f;
            Vector2 rear = car.Position - car.Forward * 1.61f;
            Vector2 aim = new Vector2(target - rear.x, look);
            float curvature = 2 * Vector2.Dot(car.Right, aim) / aim.sqrMagnitude;
            float steering = Mathf.Atan(curvature * Vehicle.WheelBase) * Mathf.Rad2Deg;

            return new Controls
            {
                gas = Mathf.Clamp(.11f + (10.5f - car.Speed) * .37f, 0, .55f),
                steer = Mathf.Clamp(steering * Vehicle.SteeringRatio / 450, -.42f, .42f),
            };
        }

        IEnumerator CheckExercises()
        {
            foreach (var route in new[] { Route.Emergency, Route.Merge, Route.Crosswalk })
            {
                LoadCourse(route);
                SetPage(Page.Driving);

                for (int i = 0; i < 120 * 40 && !sim.Done; i++)
                {
                    float power = Mathf.Clamp(.1f + (12.7f - sim.User.Speed) * .33f, 0, .71f);
                    var control = new Controls { gas = power };

                    if (sim.Hazard.Active && sim.Hazard.Elapsed >= .71f)
                    {
                        control = new Controls { brake = .86f };
                    }

                    Simulate(control, 900, Practice.StepSeconds);
                }

                if (sim.Result != RunEnd.Exercise || !tape.HasEvent || !sim.Hazard.Avoided)
                {
                    throw new InvalidOperationException($"Exercise {route} ended with {sim.Result}.");
                }

                Debug.Log($"Seoul Drive {route}: reaction {sim.Hazard.Reaction:F2}s, " +
                    $"gap {sim.Hazard.ClosestGap:F1}m, camera samples {tape.Length:F2}s");

                if (route == Route.Emergency)
                {
                    yield return DriverCapture("result", View.Cabin);
                }
                else if (route == Route.Crosswalk)
                {
                    if (tape.BusClearAt <= tape.Trigger)
                    {
                        throw new InvalidOperationException("Missing occlusion marker");
                    }

                    yield return DriverCapture("bus-report", View.Cabin);
                }

                Review();

                if (route == Route.Crosswalk)
                {
                    tape.SeekNear(tape.BusClearAt + .05f, .1f);

                    if (Mathf.Abs(tape.Time - tape.BusClearAt) > .001f)
                    {
                        throw new InvalidOperationException("Failed to seek to the bus sight line");
                    }

                    yield return DriverCapture("first-sight", View.Cabin);
                }

                float after = route == Route.Crosswalk ? 2.86f : route == Route.Merge ? 2.07f : 1.21f;

                tape.Seek(tape.Trigger + after);
                yield return DriverCapture("review-" + route, View.Cabin);
                CloseReview();
            }
        }

        IEnumerator CheckPassingRider()
        {
            LoadCourse(Route.BlindSpot);
            SetPage(Page.Driving);

            bool seen = false;

            for (int i = 0; i < 120 * 35 && !sim.Done; i++)
            {
                if (i == 240)
                {
                    sim.Signal(-1);
                }

                Simulate(PassingCheckInput(sim, 8.5f), 900, Practice.StepSeconds);
                float separation = sim.Hazard.Actor.pos.y - sim.User.Position.y;

                if (i == 325)
                {
                    yield return DriverCapture("rear-rider", View.Cabin);
                }

                if (!seen && separation > .8f)
                {
                    seen = true;
                    view.Look = -68;
                    yield return DriverCapture("side-rider", View.Cabin);
                    view.Look = 0;
                    yield return DriverCapture("rider-chase", View.Chase);
                }
            }

            if (!seen || sim.Result != RunEnd.Exercise || sim.Hazard.PassedClose || !sim.Hazard.SignaledChange)
            {
                throw new InvalidOperationException("Rider passing check did not finish.");
            }

            yield return DriverCapture("rider-report", View.Cabin);
            Review();
            tape.Seek(tape.ResponseAt);
            yield return DriverCapture("rider-review", View.Chase);
            CloseReview();
            Debug.Log($"Seoul Drive rider merge gap {sim.Hazard.GapAtChange:F1}m");
        }

        IEnumerator FrameTimes()
        {
            LoadCourse(Route.East);
            SetPage(Page.Driving);
            view.Mode = View.Cabin;
            options.camera = View.Cabin;

            const int warmup = 40;
            const int count = 220;
            double start = 0;
            var elapsed = new double[count];

            for (int i = -warmup; i < count; i++)
            {
                if (i == 0)
                {
                    start = Time.realtimeSinceStartupAsDouble;
                }

                double before = Time.realtimeSinceStartupAsDouble;

                Simulate(new Controls { gas = .59f }, 900, 1 / 60f);
                RenderTraffic(1 / 60f);
                ui.Refresh();
                view.RenderScheduledMirror();
                daylight.Eye.Render();
                yield return null;

                if (i >= 0)
                {
                    elapsed[i] = (Time.realtimeSinceStartupAsDouble - before) * 1000;
                }
            }

            double seconds = Time.realtimeSinceStartupAsDouble - start;

            Array.Sort(elapsed);
            Debug.Log($"Seoul Drive offscreen test {sim.Traffic.Density} {count / seconds:F1} frames/s, " +
                $"median {elapsed[count / 2]:F1}ms, p95 {elapsed[count * 95 / 100]:F1}ms");
        }

        IEnumerator DriverCapture(string label, View mode)
        {
            view.Mode = mode;
            options.camera = mode;
            RenderTraffic(0, true);
            view.RenderMirrors();
            ui.Refresh();
            Canvas.ForceUpdateCanvases();

            yield return Capture(label);
        }

        IEnumerator CaptureRoad(string label, Vector2 pos, float up, float yaw, float pitch)
        {
            up = SceneCameraHeight(pos, up);
            daylight.SetHour(sim.Traffic.Density, options.lighting);
            surfaces.Night.Change(daylight.Sky);
            scenery?.Focus(pos, true);
            view.HideInterior();
            daylight.Eye.fieldOfView = 57;
            signals.UpdateAt(sim.Clock, sim.Traffic.Density);
            live.Capture(sim, pos);
            fleet.UpdateAt(live, pos, false);
            lights.UpdateAt(daylight, options.high, pos, live, false);
            pedestrians.UpdateAt(live, pos);
            daylight.Eye.transform.SetPositionAndRotation(
                ground.At(pos, up),
                Quaternion.Euler(pitch, yaw, 0)
            );

            yield return Capture(label);
        }

        IEnumerator Capture(string label)
        {
            for (int i = 0; i < 16; i++)
            {
                signals.Draw();
                scenery?.Trees.Draw(daylight, view);
                daylight.Eye.Render();
                yield return null;
            }

            var pixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;

            RenderTexture.active = daylight.Eye.targetTexture;
            pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            pixels.Apply();
            RenderTexture.active = previous;
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Checks"));

            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, label + ".png"), pixels.EncodeToPNG());
            Destroy(pixels);
            Debug.Log($"Seoul Drive captured {label} on {SystemInfo.graphicsDeviceName}");
        }
    }
}
