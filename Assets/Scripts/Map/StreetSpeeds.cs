using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal enum FlowGrade
    {
        Slow, Moderate, Open,
    }

    // A snapshot of simulated car speeds, taken only on opening the map.
    // Classes follow TOPIS general roads. The 96 m bins and two-car minimum
    // are display choices, independent of the speed model and the route cost.
    internal sealed class StreetSpeeds
    {
        internal const int Span = 96;

        internal struct Sample
        {
            internal int Count;
            internal float Sum;
            internal float Mean => Count == 0 ? 0 : Sum / Count;
        }

        internal readonly Dictionary<(Avenue road, int cell, bool positive), Sample> Bins =
            new Dictionary<(Avenue, int, bool), Sample>();

        internal static FlowGrade Grade(float speed)
        {
            if (speed < 15)
            {
                return FlowGrade.Slow;
            }

            return speed < 25 ? FlowGrade.Moderate : FlowGrade.Open;
        }

        internal void Add(Avenue road, float at, bool positive, float kph)
        {
            var key = (road, Mathf.FloorToInt(at / Span), positive);

            Bins.TryGetValue(key, out var sample);
            sample.Count++;
            sample.Sum += kph;
            Bins[key] = sample;
        }

        internal Sample At(Avenue road, float at, bool positive)
        {
            Bins.TryGetValue((road, Mathf.FloorToInt(at / Span), positive), out var sample);

            return sample;
        }

        internal void Read(Traffic traffic, Rect bounds)
        {
            Bins.Clear();

            foreach (var car in traffic.Cars)
            {
                if (!car.visible || car.Bending || car.kind == BodyKind.Bus || car.kind == BodyKind.Scooter ||
                    car.service?.Held == true || !bounds.Contains(car.pos))
                {
                    continue;
                }

                var road = car.lane?.guide?.avenue;

                if (road == null || road.local)
                {
                    continue;
                }

                float at = road.alongX ? car.pos.x : car.pos.y;
                float axis = road.alongX ? car.lane.axis.x : car.lane.axis.y;

                Add(road, at, axis > 0, car.speed * 3.6f);
            }
        }
    }
}
