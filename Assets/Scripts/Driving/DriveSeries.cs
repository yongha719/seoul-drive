using System;

namespace SeoulDrive
{
    // The time counters use simulation ticks, never wall time. Menus,
    // replay and the ready screen do not advance them.
    internal struct TripMeter
    {
        int waiting;
        int continuous;
        bool moving;

        public float Waiting => waiting * Practice.StepSeconds;
        public int Stops { get; private set; }

        internal void Read(float kph)
        {
            if (kph >= 3)
            {
                moving = true;
            }

            if (kph >= 1)
            {
                continuous = 0;

                return;
            }

            waiting++;
            continuous++;

            if (moving && continuous * Practice.StepSeconds >= 1)
            {
                moving = false;
                Stops++;
            }
        }
    }

    internal readonly struct DriveSplit
    {
        internal readonly float Duration;
        internal readonly float Waiting;
        internal readonly float Metres;
        internal readonly int Recoveries;
        internal readonly int Stops;
        internal bool Completed => Duration > 0;
        internal float Kph => Completed ? 3.6f * Metres / Duration : 0;

        internal DriveSplit(float duration, float waiting, float metres, int recoveries, int stops)
        {
            Duration = duration;
            Waiting = waiting;
            Metres = metres;
            Recoveries = recoveries;
            Stops = stops;
        }
    }

    public sealed class DriveSeries
    {
        static readonly Route[] Early = { Route.East, Route.West, Route.Loop };
        static readonly Route[] Morning = { Route.West, Route.East, Route.Loop };
        static readonly Route[] Evening = { Route.Loop, Route.East, Route.West };

        readonly DriveSplit[] splits = new DriveSplit[3];

        Route fixedRoute;
        TrafficDensity first;

        public bool Active { get; private set; }
        public bool Comparing { get; private set; }
        public int Stage { get; private set; }
        public TrafficDensity Density => DensityAt(Stage);
        public Route Current => Comparing ? fixedRoute : Order(first)[Stage];
        public bool HasNext => Active && Stage + 1 < splits.Length;
        public string Progress => Active ? $"{Commute.Label(Density)}  {Stage + 1} / 3" : "";

        public static Route[] Order(TrafficDensity density)
        {
            return density switch
            {
                TrafficDensity.Light => Early,
                TrafficDensity.Busy => Evening,
                _ => Morning,
            };
        }

        internal static TrafficDensity TimeAt(TrafficDensity start, int stage)
        {
            int index = start switch
            {
                TrafficDensity.Light => 0,
                TrafficDensity.Normal => 1,
                _ => 2,
            };

            return ((index + stage) % 3) switch
            {
                0 => TrafficDensity.Light,
                1 => TrafficDensity.Normal,
                _ => TrafficDensity.Busy,
            };
        }

        internal TrafficDensity DensityAt(int index) => Comparing ? TimeAt(first, index) : first;
        internal DriveSplit Split(int index) => splits[index];

        public void Begin(TrafficDensity density)
        {
            Leave();
            first = density;
            Active = true;
        }

        internal void BeginComparison(Route route, TrafficDensity density)
        {
            if (route != Route.East && route != Route.West && route != Route.Loop)
            {
                throw new ArgumentOutOfRangeException(nameof(route));
            }

            Begin(density);
            fixedRoute = route;
            Comparing = true;
        }

        internal void Finish(RunEnd result, DriveSplit split)
        {
            if (Comparing && result == RunEnd.Finished)
            {
                splits[Stage] = split;
            }
        }

        internal void RestartStage()
        {
            splits[Stage] = default;
        }

        public bool Next(RunEnd result)
        {
            if (!HasNext || result != RunEnd.Finished)
            {
                return false;
            }

            Stage++;

            return true;
        }

        public void Leave()
        {
            Active = false;
            Comparing = false;
            Stage = 0;
            Array.Clear(splits, 0, splits.Length);
        }
    }
}
