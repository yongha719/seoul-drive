using UnityEngine;

namespace SeoulDrive
{
    // Source windows start on integer seconds. The green pedestrian figure
    // blinks at 2 Hz during clearance. All transitions fall on this clock.
    internal readonly struct LampPhase
    {
        internal readonly bool Stop;
        internal readonly bool Go;
        internal readonly bool Amber;
        internal readonly bool Arrow;

        LampPhase(bool stop, bool go, bool amber = false, bool arrow = false)
        {
            Stop = stop;
            Go = go;
            Amber = amber;
            Arrow = arrow;
        }

        internal static int Tick(float time) => Mathf.FloorToInt(time * 4);

        internal static LampPhase Vehicle(Junction node, int approach, float time)
        {
            var state = node.State(approach, time);
            bool arrow = node.LeftRemaining(approach, time) > 0;
            bool clearing = state == LightState.Red && node.LeftClearance(approach, time);

            return new LampPhase(
                state == LightState.Red || state == LightState.Left,
                state == LightState.Green,
                state == LightState.Yellow || clearing,
                arrow
            );
        }

        internal static LampPhase Pedestrian(Junction node, int crossing, float time)
        {
            var phase = node.WalkAt(crossing, time);
            bool on = !phase.Flashing || Tick(time) % 2 == 0;

            return new LampPhase(!phase.Active, phase.Active && on);
        }
    }
}
