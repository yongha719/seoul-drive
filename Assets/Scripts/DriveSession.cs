using System;
using UnityEngine;

namespace SeoulDrive
{
    public enum Page
    {
        Ready, Driving, Courses, Wheel, Options, Report, Help, Review, Map, Preparing,
    }

    [Serializable]
    public sealed class Preferences
    {
        public View camera;
        public TrafficDensity density = TrafficDensity.Normal;
        public int departure;
        public int fov = 57;
        public int seat;
        public int back;
        public int motion = 80;
        public int volume = 55;
        public int exposure;
        public CitySky lighting;
        public bool high = true;
        public bool showCoach = true;
        public bool lowerGuidance = true;
        public bool mirrors = true;
        public bool autoHold = true;
        public bool gauges;
        public bool audio = true;

        public static Preferences Read()
        {
            var defaults = new Preferences();
            string saved = PlayerPrefs.GetString("driver.options.1");

            if (string.IsNullOrWhiteSpace(saved))
            {
                return defaults;
            }

            try
            {
                JsonUtility.FromJsonOverwrite(saved, defaults);
            }
            catch (ArgumentException)
            {
                return new Preferences();
            }

            return defaults;
        }
    }

    public sealed partial class DriveApp
    {
        readonly DriverInput input = new DriverInput();
        Preferences options;
        readonly DriveSeries series = new DriveSeries();
        bool OfferNext => series.HasNext && sim.Result == RunEnd.Finished;
        Dashboard ui;
        Soundscape audioScene;
        Page page;
        float accumulator;
        float mouseYaw;
        bool running;
        bool waitingForRelease;
        bool offeredWheel;
        bool recenter;
        bool hud = true;
        string prompt = "";

        bool InCar => page == Page.Ready || page == Page.Driving;
        bool UsingWheel => input.UsingWheel;
        WheelProfile Bindings => input.Profile;

        void StartSession()
        {
            options = validating ? new Preferences() : Preferences.Read();
            options.departure = Mathf.Clamp(options.departure, 0, Departure.All.Length - 1);

            if (options.lighting < CitySky.Automatic || options.lighting > CitySky.Predawn)
            {
                options.lighting = CitySky.Automatic;
            }

            ui = new Dashboard(this);
            audioScene = gameObject.AddComponent<Soundscape>();

            Configure();
            LoadCourse(preview ? Route.Loop : Route.Free);
            running = true;
        }

        void Configure(bool save = false)
        {
            view.FieldOfView = Mathf.Clamp(options.fov, 40, 85);
            view.SeatHeight = options.seat * .01f;
            view.SeatBack = options.back * .01f;
            sim.User.SeatBack = view.SeatBack;
            view.Motion = options.motion * .01f;
            view.Mirrors = options.mirrors;
            view.Mode = options.camera;
            sim.AutoHold = options.autoHold;
            daylight.Quality(options.high);
            daylight.AdjustExposure(options.exposure * .1f);

            if (save && !validating)
            {
                PlayerPrefs.SetString("driver.options.1", JsonUtility.ToJson(options));
                PlayerPrefs.Save();
            }

            recenter = true;
        }

        void SetPage(Page next, string notice = "")
        {
            bool starting = page == Page.Ready && next == Page.Driving;

            if (next == Page.Report && series.Comparing)
            {
                series.Finish(sim.Result, sim.Split);
            }

            page = next;
            prompt = notice;
            accumulator = 0;
            mouseYaw = 0;
            view.Look = 0;

            if (!starting)
            {
                input.ClearKeys();
            }

            Cursor.visible = page != Page.Driving;
            Cursor.lockState = CursorLockMode.None;

            if (!InCar)
            {
                ui.ClearBinding();
            }

            ui.Show(page);
        }

        void LoadCourse(Route route)
        {
            series.Leave();
            StartStage(route);
        }

        void BeginSeries()
        {
            series.Begin(options.density);
            StartStage(series.Current);
        }

        void BeginComparison(Route route)
        {
            series.BeginComparison(route, options.density);
            StartStage(series.Current);
        }

        void NextOrRetry()
        {
            if (series.Next(sim.Result))
            {
                StartStage(series.Current);

                return;
            }

            Retry();
        }

        void StartTrip(DrivePlan plan)
        {
            options.departure = plan.Start;
            Configure(true);
            series.Leave();
            StartStage(Route.Free, plan);
        }

        void StartStage(Route route, DrivePlan plan = null)
        {
            var previous = sim.Traffic;
            var density = series.Active ? series.Density : options.density;

            if (route == Route.Free)
            {
                BeginDeparture(density, plan);

                return;
            }

            if (series.Comparing)
            {
                series.RestartStage();
                sim.StartRecorded(route, density, 0, 0);
            }
            else
            {
                sim.New(route, density, options.departure);
            }

            if (sim.Traffic != previous)
            {
                fleet.ResetCars();
            }

            FreshStart();
        }

        void Retry()
        {
            if (series.Comparing && sim.Result == RunEnd.Finished)
            {
                StartStage(series.Current);

                return;
            }

            sim.Restore();
            FreshStart();
        }

        void FreshStart()
        {
            waitingForRelease = input.UsingWheel;
            tape.Clear();
            SetPage(Page.Ready);
            RenderTraffic(0, true);
            ui.Refresh();
        }

        void Review()
        {
            if (!tape.CanReview)
            {
                prompt = "조금 더 주행하면 복기할 수 있습니다";

                return;
            }

            tape.Begin();
            recenter = true;
            SetPage(Page.Review);
        }

        void CloseReview()
        {
            recenter = true;
            view.Mode = options.camera;
            SetPage(sim.Done ? Page.Report : Page.Courses);
        }

        void Back()
        {
            if (page == Page.Driving || page == Page.Ready)
            {
                SetPage(Page.Courses);

                return;
            }

            if (page == Page.Report)
            {
                SetPage(Page.Courses);

                return;
            }

            Continue();
        }

        void Continue()
        {
            if (sim.Done)
            {
                SetPage(Page.Report);

                return;
            }

            if (input.WheelSelected && !input.Ready)
            {
                SetPage(Page.Wheel, "휠을 다시 연결하거나 키보드를 선택하세요");

                return;
            }

            if (!input.IsNeutral)
            {
                prompt = "가속 페달을 놓은 뒤 다시 눌러 주세요";

                return;
            }

            waitingForRelease = false;
            SetPage(sim.Duration > 0 ? Page.Driving : Page.Ready);
        }

        void Update()
        {
            if (!running || validating)
            {
                return;
            }

            if (page == Page.Preparing)
            {
                if (Press(KeyCode.F1))
                {
                    ToggleAfterDeparture();
                }

                AdvanceDeparture();

                return;
            }

            float dt = Mathf.Min(.125f, Time.unscaledDeltaTime);

            input.Poll(page == Page.Driving, sim.User);

            if (input.ConnectedNow && input.UsingWheel)
            {
                waitingForRelease = true;
            }

            if (input.Lost || (page == Page.Driving && input.WheelSelected && !input.Ready))
            {
                SetPage(Page.Wheel, "휠 연결이 끊겨 주행을 멈췄습니다");
            }
            else if (input.ConnectedNow && !input.Ready && !offeredWheel)
            {
                offeredWheel = true;
                SetPage(Page.Wheel, "휠을 처음 연결했습니다. 조향과 페달을 맞춰 주세요.");
            }
            else if (input.ConnectedNow && input.UsingWheel && page == Page.Driving)
            {
                SetPage(Page.Wheel, "휠 연결을 확인한 뒤 계속하세요");
            }

            HandleKeys();

            if (page == Page.Preparing)
            {
                return;
            }

            if (InCar)
            {
                Drive(dt);
            }
            else if (page == Page.Review)
            {
                ReadLook();
                tape.Update(dt);
            }

            RenderTraffic(InCar || page == Page.Review ? dt : 0, recenter);
            recenter = false;
            ui.Refresh();

            bool sound = options.audio && page == Page.Driving && Application.isFocused;

            audioScene.SetState(sim, sound ? options.volume * .01f : 0, view.Mode != View.Chase);
        }

        static bool Press(KeyCode key)
        {
            return Input.GetKeyDown(key);
        }

        bool Hat(int angle)
        {
            return UsingWheel && input.NewHat && input.Hat == angle;
        }

        void HandleKeys()
        {
            bool enter = Press(KeyCode.Return) || Press(KeyCode.KeypadEnter);
            bool confirm = enter || Hat(0) || UsingWheel && input.Tapped(Bindings.confirm);
            bool retry = Press(KeyCode.R) || Hat(180) || UsingWheel && input.Tapped(Bindings.reset);

            if (page == Page.Review)
            {
                ReviewKeys(confirm);

                return;
            }

            if (page == Page.Map)
            {
                if (Press(KeyCode.G) || Press(KeyCode.Escape) || confirm)
                {
                    CloseMap();
                }
                else if (Input.mouseScrollDelta.y != 0)
                {
                    ui.ZoomAt(Input.mouseScrollDelta.y > 0 ? 1 : -1, Input.mousePosition);
                }
                else if (Press(KeyCode.Equals) || Hat(90))
                {
                    ui.Zoom(1);
                }
                else if (Press(KeyCode.Minus) || Hat(270))
                {
                    ui.Zoom(-1);
                }

                return;
            }

            if (Press(KeyCode.G) && (InCar || page == Page.Courses))
            {
                ShowMap();

                return;
            }

            if (Press(KeyCode.P) && (page == Page.Driving || page == Page.Report || page == Page.Courses))
            {
                Review();

                return;
            }

            if (Press(KeyCode.Escape))
            {
                if (ui.Binding)
                {
                    ui.ClearBinding();

                    return;
                }

                Back();

                return;
            }

            if (Press(KeyCode.F1) || Press(KeyCode.F2) || Press(KeyCode.F3))
            {
                Page target = Press(KeyCode.F1) ? Page.Courses : Press(KeyCode.F2) ? Page.Wheel : Page.Options;

                if (page == target)
                {
                    Continue();
                }
                else
                {
                    SetPage(target);
                }

                return;
            }

            if (page == Page.Wheel)
            {
                ui.WheelKeys(enter);

                return;
            }

            if (page == Page.Courses)
            {
                if (Press(KeyCode.LeftArrow) || Hat(270))
                {
                    ui.CycleTime(-1);
                }
                else if (Press(KeyCode.RightArrow) || Hat(90))
                {
                    ui.CycleTime(1);
                }

                if (Press(KeyCode.Tab))
                {
                    ui.ChangeCategory();
                }

                if (Press(KeyCode.Alpha0))
                {
                    BeginSeries();

                    return;
                }

                for (int i = 0; i < Course.All.Length; i++)
                {
                    if (Press((KeyCode)((int)KeyCode.Alpha1 + i)))
                    {
                        if (ui.ComparisonTab && i < 3)
                        {
                            BeginComparison((Route)i);
                        }
                        else
                        {
                            LoadCourse((Route)i);
                        }

                        return;
                    }
                }
            }

            if (confirm && page == Page.Report)
            {
                NextOrRetry();

                return;
            }

            if (retry)
            {
                Retry();

                return;
            }

            if (Press(KeyCode.Home))
            {
                StartStage(sim.Nav.Route);

                return;
            }

            if (confirm && !InCar)
            {
                Continue();

                return;
            }

            if (!InCar)
            {
                return;
            }

            if (confirm && page == Page.Ready && input.IsNeutral)
            {
                SetPage(Page.Driving);
            }
            else if (confirm && page == Page.Driving)
            {
                SetPage(Page.Courses);

                return;
            }

            if (Press(KeyCode.Tab))
            {
                CycleView();
            }

            if (Press(KeyCode.H))
            {
                hud = !hud;
            }

            if (Press(KeyCode.F4))
            {
                options.lowerGuidance = !options.lowerGuidance;
                Configure(true);
            }

            if (Press(KeyCode.M))
            {
                options.audio = !options.audio;
                Configure(true);
            }

            if (Press(KeyCode.Q) || Hat(270) || UsingWheel && input.Tapped(Bindings.leftSignal))
            {
                sim.Signal(-1);
            }

            if (Press(KeyCode.E) || Hat(90) || UsingWheel && input.Tapped(Bindings.rightSignal))
            {
                sim.Signal(1);
            }

            if (Press(KeyCode.X) || UsingWheel && input.Tapped(Bindings.hazards))
            {
                sim.Signal(2);
            }

            if (Press(KeyCode.V) || UsingWheel && input.Tapped(Bindings.shift))
            {
                sim.Shift();
            }
        }

        void CycleView()
        {
            options.camera = (View)(((int)options.camera + 1) % 4);
            Configure(true);
        }

        void ReviewKeys(bool confirm)
        {
            if (ui.ScrubReview())
            {
                recenter = true;
            }

            if (Press(KeyCode.P) || Press(KeyCode.Escape))
            {
                CloseReview();

                return;
            }

            if (Press(KeyCode.Space) || confirm)
            {
                tape.TogglePlaying();
            }

            if (Press(KeyCode.Tab))
            {
                view.Mode = (View)(((int)view.Mode + 1) % 4);
                recenter = true;
            }

            if (Press(KeyCode.UpArrow) || Press(KeyCode.DownArrow))
            {
                tape.ChangeSpeed();
            }

            if (Press(KeyCode.LeftArrow) || Press(KeyCode.RightArrow))
            {
                tape.Seek(tape.Time + (Press(KeyCode.LeftArrow) ? -.5f : .5f));
                recenter = true;
            }
        }

        void ReadLook()
        {
            bool lookLeft = Input.GetKey(KeyCode.Z) || UsingWheel && input.Held(Bindings.lookLeft);
            bool lookRight = Input.GetKey(KeyCode.C) || UsingWheel && input.Held(Bindings.lookRight);

            if (Input.GetMouseButton(1))
            {
                mouseYaw = Mathf.Clamp(mouseYaw + Input.GetAxisRaw("Mouse X") * 2.8f, -109, 109);
            }
            else
            {
                mouseYaw = 0;
            }

            view.Look = lookLeft ? -67 : lookRight ? 67 : mouseYaw;
        }

        void Drive(float dt)
        {
            ReadLook();

            var sample = input.Read(dt, sim.User.Speed);

            if (page == Page.Ready)
            {
                if (input.IsNeutral)
                {
                    waitingForRelease = false;
                }

                if (sample.gas <= .065f || waitingForRelease || sample.brake > .1f || sample.handbrake)
                {
                    sim.User.PreviewSteering(sample, input.Rotation);

                    return;
                }

                SetPage(Page.Driving);

                // A short pedal tap can span less than one physics step. The
                // stationary simulation must consume it before the next poll.
                dt = Mathf.Max(dt, Practice.StepSeconds);
            }

            Simulate(sample, input.Rotation, dt);
        }

        void Simulate(Controls sample, int rotation, float elapsed)
        {
            accumulator += elapsed;

            while (accumulator >= Practice.StepSeconds)
            {
                accumulator -= Practice.StepSeconds;
                sim.Step(sample, rotation);
                tape.Record();

                if (sim.Done)
                {
                    SetPage(Page.Report);

                    break;
                }
            }
        }

        void OnApplicationFocus(bool focused)
        {
            if (!running || validating || focused)
            {
                return;
            }

            input.Suspend();
            audioScene.SetState(sim, 0, true);

            if (InCar)
            {
                SetPage(Page.Courses, "다른 창으로 이동해 주행을 멈췄습니다");
            }
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= FailCheckOnException;
            departureSteps?.Dispose();
            input.Dispose();
            scenery?.Dispose();
            signals?.Release();
            terrain?.Dispose();
            navigation?.Dispose();
            circuits?.Dispose();
            view?.Dispose();
            charts?.Dispose();
        }
    }
}
