using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    // A link begins at a junction centre and ends at the next centre. Keep
    // stopped time, omit incomplete trips, and count all vehicles at detectors.
    // A driver turning off, disappearing or changing district cannot finish a
    // link using the position of a new trip.
    internal sealed class DistrictStudy
    {
        internal const string Headings =
            "density,seed,seconds,road,sign,link,metres,targetKph,entries,exits,travelSeconds,travelKph," +
            "occupancy,stoppedPercent,detector,targetPerHour,observedPerHour,coachPerHour";

        sealed class Link
        {
            internal readonly CorridorDirection route;
            internal readonly int number;
            internal readonly float from;
            internal readonly float to;
            internal readonly bool counted;
            internal int entered;
            internal int finished;
            internal double elapsed;
            internal int samples;
            internal int waiting;
            internal int hits;
            internal int coaches;

            internal Link(CorridorDirection route, int number)
            {
                this.route = route;
                this.number = number;

                from = route.positions[number];
                to = route.positions[number + 1];
                counted = !string.IsNullOrEmpty(route.detector) && OnRoute(route.detectorAt);
            }

            internal bool OnRoute(float station)
            {
                return route.positive ? station >= from && station < to : station <= from && station > to;
            }

            internal void Append(StringBuilder text, TrafficDensity density, int seed, int seconds)
            {
                var demand = route.At(density);
                int metres = route.metres[number];
                float kph = demand.linkKph[number];
                double speed = elapsed > 0 ? 3.6 * metres * finished / elapsed : 0;
                double stopped = 100d * waiting / Math.Max(1, samples);
                double occupied = Interval * samples / seconds;
                int sign = route.positive ? 1 : -1;
                string measured = counted ? route.detector : "";
                int target = counted ? demand.flow : 0;
                double rate = 3600d / seconds;

                text.Append(FormattableString.Invariant(
                    $"{density},{seed},{seconds},{route.road},{sign},{route.links[number]},{metres},{kph:F2},"));
                text.Append(FormattableString.Invariant(
                    $"{entered},{finished},{elapsed:F2},{speed:F2},{occupied:F2},{stopped:F2},"));
                text.AppendLine(FormattableString.Invariant(
                    $"{measured},{target},{hits * rate:F1},{coaches * rate:F1}"));
            }
        }

        struct Track
        {
            internal List<Link> chain;
            internal float station;
            internal Link measuring;
            internal float entered;
        }

        const float Interval = .2f;
        readonly Track[] tracks;
        readonly Dictionary<TrafficPath, List<Link>> active = new Dictionary<TrafficPath, List<Link>>();
        readonly List<Link> all = new List<Link>();

        internal int Pending { get; private set; }

        internal DistrictStudy(CorridorFlows references, Traffic traffic)
        {
            var chains = new Dictionary<(string, bool), List<Link>>();

            foreach (var road in references.directions)
            {
                var key = (road.guide, road.positive);

                if (!chains.TryGetValue(key, out var list))
                {
                    list = new List<Link>();
                    chains.Add(key, list);
                }

                for (int i = 0; i < road.metres.Length; i++)
                {
                    var link = new Link(road, i);

                    list.Add(link);
                    all.Add(link);
                }
            }

            tracks = new Track[traffic.Cars.Count];

            foreach (var path in traffic.Paths)
            {
                if (path.guide != null)
                {
                    bool positive = path.axis.x + path.axis.y > 0;

                    if (chains.TryGetValue((path.guide.road, positive), out var links))
                    {
                        active.Add(path, links);
                    }
                }
            }
        }

        void Cancel(ref Track track)
        {
            if (track.measuring != null)
            {
                track.measuring = null;
                Pending--;
            }
        }

        internal void Observe(int i, TrafficCar car, float now, bool recording)
        {
            ref Track track = ref tracks[i];
            var path = car.lane.inner ?? car.lane;
            var chain = car.visible && !car.Bending && active.TryGetValue(path, out var row) ? row : null;
            float at = path.axis.x != 0 ? car.pos.x : car.pos.y;
            float old = track.station;

            track.station = at;

            if (chain == null || chain != track.chain || Mathf.Abs(at - old) > 10)
            {
                Cancel(ref track);
                track.chain = chain;

                return;
            }

            bool moving = at != old;
            bool bus = car.kind == BodyKind.Bus;
            bool sample = !bus && car.kind != BodyKind.Scooter;
            var last = track.measuring;

            if (last != null && moving && !last.OnRoute(at))
            {
                float crossing = now - Interval * (at - last.to) / (at - old);

                if (crossing >= now - Interval - .001f && crossing <= now + .001f)
                {
                    last.finished++;
                    last.elapsed += crossing - track.entered;
                }

                Cancel(ref track);
            }

            if (!recording)
            {
                return;
            }

            foreach (var link in chain)
            {
                if (link.counted && moving)
                {
                    float detector = link.route.detectorAt;
                    bool hit = link.route.positive
                        ? old < detector && at >= detector
                        : old > detector && at <= detector;

                    if (hit)
                    {
                        link.hits++;
                        link.coaches += bus ? 1 : 0;
                    }
                }

                if (!sample || !link.OnRoute(at))
                {
                    continue;
                }

                link.samples++;
                link.waiting += car.speed < .35f ? 1 : 0;

                if (moving && track.measuring == null &&
                    (link.route.positive ? old < link.from : old > link.from))
                {
                    track.measuring = link;
                    track.entered = now - Interval * (at - link.from) / (at - old);
                    link.entered++;
                    Pending++;
                }
            }
        }

        internal void Append(StringBuilder text, TrafficDensity density, int seed, int seconds)
        {
            foreach (var link in all)
            {
                link.Append(text, density, seed, seconds);
            }
        }
    }
}
