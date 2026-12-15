using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class SweepChecks
    {
        internal static void Run()
        {
            var all = TrafficSweep.Cases(TrafficSweep.Group.All);
            var signals = TrafficSweep.Cases(TrafficSweep.Group.Signals);
            var arrivals = TrafficSweep.Cases(TrafficSweep.Group.Departures);
            var files = new HashSet<string>();

            foreach (var trial in all)
            {
                if (!files.Add(trial.Name) || trial.departure >= Departure.All.Length)
                {
                    throw new InvalidOperationException($"Duplicate or invalid traffic test {trial.Name}");
                }
            }

            if (signals.Count != 120 || arrivals.Count != 8 * 3 * Departure.All.Length ||
                all.Count != signals.Count + arrivals.Count)
            {
                throw new InvalidOperationException("Traffic coverage changed");
            }

            if (signals[0].seed != 5017 || signals[^1].seed != 6616 ||
                arrivals[0].seed != 34781 || arrivals[^1].departure != Departure.All.Length - 1)
            {
                throw new InvalidOperationException("Traffic seed sequence changed");
            }

            Debug.Log($"Seoul Drive sweep definitions {signals.Count} traffic, {arrivals.Count} departures");
        }
    }
}
