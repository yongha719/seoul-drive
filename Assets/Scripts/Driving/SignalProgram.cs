using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Times are relative to the representative hour. Intervals wrap through
    // second zero. 'clear' is vehicle amber or flashing pedestrian clearance.
    [Serializable]
    internal struct SignalWindow
    {
        public int at;
        public int green;
        public int clear;
        public int EndGreen => at + green;
        public int Length => green + clear;
    }

    [Serializable]
    internal sealed class SignalApproach
    {
        public SignalWindow[] straight;
        public SignalWindow[] turn;
        public SignalWindow[] walk;
        public int throughLanes;
        public int leftLanes;
    }

    [Serializable]
    internal sealed class SignalHour
    {
        public int hour;
        public int seconds;
        public int source;
        public SignalApproach[] approaches;
    }

    [Serializable]
    internal sealed class SignalStop
    {
        public int axis;
        public string line;
        public string busMark;
        public float x;
        public float z;
        public float width;

        public Vector2 Forward => axis switch
        {
            0 => Vector2.up,
            1 => Vector2.down,
            2 => Vector2.right,
            3 => Vector2.left,
            _ => throw new ArgumentException($"Unknown approach {axis}"),
        };
    }

    [Serializable]
    internal sealed class SignalSite
    {
        public int id;
        public string name;
        public bool full;
        public float centerX;
        public float centerZ;
        public SignalStop[] stops;
        public float x;
        public float z;
        public SignalHour[] days;
    }

    [Serializable]
    internal sealed class SignalProgram
    {
        public SignalSite[] sites;

        public static SignalSite[] Read()
        {
            var asset = Resources.Load<TextAsset>("Route/Signals");

            return JsonUtility.FromJson<SignalProgram>(asset.text).sites;
        }

        public static int Approach(Vector2 forward)
        {
            if (Mathf.Abs(forward.x) > Mathf.Abs(forward.y))
            {
                return forward.x > 0 ? 2 : 3;
            }

            return forward.y > 0 ? 0 : 1;
        }
    }

    internal readonly struct WalkPhase
    {
        public readonly SignalWindow current;
        public readonly SignalWindow next;
        public readonly float elapsed;
        public readonly float nextIn;
        public readonly int sequence;
        public bool Active => elapsed < current.Length;
        public bool Flashing => Active && elapsed >= current.green;

        public WalkPhase(SignalWindow[] windows, int period, float time)
        {
            // Walking alternates directions at each opening. Derive the parity
            // from the clock, so an unseen crossing doesn't need a ticking agent.
            int cycle = Mathf.FloorToInt(time / period);
            float second = time - cycle * period;
            int index = windows.Length - 1;

            while (index >= 0 && windows[index].at > second)
            {
                index--;
            }

            if (index < 0)
            {
                index = windows.Length - 1;
                cycle--;
                second += period;
            }

            sequence = cycle * windows.Length + index;
            current = windows[index];
            next = windows[(index + 1) % windows.Length];
            elapsed = second - current.at;
            nextIn = next.at + (index == windows.Length - 1 ? period : 0) - second;
        }
    }

    public sealed class Junction
    {
        public readonly string name;
        public readonly Vector2 center;
        public readonly bool full;
        internal readonly List<StopGate> Gates = new List<StopGate>(4);
        readonly SignalSite site;
        SignalHour current;

        public int Site => site.id;
        public int Period => current.seconds;
        public bool MeasuredTime => current.source == Site;
        internal int Hour => current.hour;

        internal Junction(string name, Vector2 center, bool full, SignalSite site)
        {
            this.name = name;
            this.center = center;
            this.full = full;
            this.site = site;

            if ((center - new Vector2(site.x, site.z)).sqrMagnitude > 12 * 12)
            {
                throw new ArgumentException($"Signal {site.id} too far from {name}");
            }

            SelectHour(8);
        }

        internal void SelectHour(int hour)
        {
            foreach (var schedule in site.days)
            {
                if (schedule.hour == hour)
                {
                    current = schedule;

                    return;
                }
            }

            throw new ArgumentException($"Signal {Site} missing hour {hour}");
        }

        internal SignalApproach Approach(int index) => current.approaches[index];

        // The physical head is shared by every plan. Some approaches only
        // permit a left turn before the morning peak.
        internal bool HasTurnLens(int index)
        {
            foreach (var plan in site.days)
            {
                if (plan.approaches[index].turn.Length != 0)
                {
                    return true;
                }
            }

            return false;
        }

        internal float LeftRemaining(int approach, float time)
        {
            var windows = Approach(approach).turn;

            if (windows.Length == 0)
            {
                return 0;
            }

            float second = Mathf.Repeat(time, Period);

            foreach (var opening in windows)
            {
                float elapsed = second - opening.at;

                if (elapsed < 0)
                {
                    elapsed += Period;
                }

                if (elapsed < opening.green)
                {
                    return opening.green - elapsed;
                }
            }

            return 0;
        }

        internal bool LeftClearance(int approach, float time)
        {
            float second = Mathf.Repeat(time, Period);

            foreach (var opening in Approach(approach).turn)
            {
                float elapsed = second - opening.at;

                if (elapsed < 0)
                {
                    elapsed += Period;
                }

                if (elapsed >= opening.green && elapsed < opening.Length)
                {
                    return true;
                }
            }

            return false;
        }

        internal LightState State(int approach, float time)
        {
            float second = Mathf.Repeat(time, Period);

            foreach (var opening in Approach(approach).straight)
            {
                float elapsed = second - opening.at;

                if (elapsed < 0)
                {
                    elapsed += Period;
                }

                if (elapsed < opening.green)
                {
                    return LightState.Green;
                }

                if (elapsed < opening.Length)
                {
                    return LightState.Yellow;
                }
            }

            return LeftRemaining(approach, time) > 0 ? LightState.Left : LightState.Red;
        }

        internal int Crossing(Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var relative = (a + b) * .5f - center;

            if (Mathf.Abs(delta.x) > Mathf.Abs(delta.y))
            {
                return relative.y < 0 ? 2 : 3;
            }

            return relative.x > 0 ? 0 : 1;
        }

        internal WalkPhase WalkAt(int index, float time)
        {
            var windows = Approach(index).walk;

            return windows.Length > 0 ? new WalkPhase(windows, Period, time) : default;
        }

        internal bool Walking(int index, float time) => WalkAt(index, time).Active;
    }
}
