using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp : MonoBehaviour
    {
        Ground ground;
        Daylight daylight;
        Junctions junctions;
        Signals signals;
        Surfaces surfaces;
        Lettering lettering;
        City city;
        Transform world;
        Practice sim;
        RoadFleet fleet;
        DriverView view;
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
            ground = new Ground();
            junctions = new Junctions(ground.Road);
            city = JsonUtility.FromJson<City>(Resources.Load<TextAsset>("Route/City").text);

            Debug.Log($"Seoul Drive map {ground.Road.paint.Length} lines, {city.buildings.Length} buildings");
            yield return null;

            new StreetSurface(ground, surfaces, lettering).Build(world);
            yield return null;

            new Skyline(ground, surfaces, lettering).Build(world, city);
            Debug.Log("Seoul Drive skyline ready");
            yield return null;

            signals = new Signals(ground, junctions, surfaces);
            signals.Build(world);
            yield return null;

            var roadside = new Roadside(ground, junctions, surfaces, lettering);

            roadside.Build(world, city);
            Debug.Log("Seoul Drive streets ready");
            yield return null;

            sim = new Practice(ground, junctions);
            fleet = new RoadFleet(ground, surfaces, lettering, sim, world);
            pedestrians = new Pedestrians(ground, surfaces, sim, world, roadside.Stops);
            view = new DriverView(daylight, ground, surfaces, lettering);
            live = new ScenePose(sim.Traffic.Cars.Count);
            tape = new ReviewTape(sim);
            StartSession();

            if (validating)
            {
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

            view.Pose(driver, dt, immediate);
            signals.UpdateAt(driver.Clock);
            fleet.UpdateAt(frame, driver.Position, view.Exterior || view.Mode == View.Cabin && view.Mirrors);
            pedestrians.UpdateAt(driver, driver.Position);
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

            yield return DriverCapture("cabin", View.Cabin);
            SetPage(Page.Courses);
            yield return DriverCapture("courses", View.Cabin);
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
            LoadCourse(Route.East);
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
            ui.Hide();
            yield return CaptureRoad("approach", new Vector2(7.25f, 168), 1.22f, 0, 3);
            yield return CaptureRoad("shops", new Vector2(12.35f, 175), 1.32f, 53, 0);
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
            view.HideInterior();
            daylight.Eye.fieldOfView = 57;
            signals.UpdateAt(sim.Clock);
            live.Capture(sim);
            fleet.UpdateAt(live, pos, false);
            pedestrians.UpdateAt(live.Driver, pos);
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
