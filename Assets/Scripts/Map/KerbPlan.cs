using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Editor/bake input. Build the index once from the actual carriageway
    // envelope, rather than assuming an eastbound road through the origin.
    internal sealed partial class KerbPlan
    {
        internal readonly struct Fixture
        {
            internal readonly StreetPoint item;
            internal readonly Vector2 position;
            internal readonly Vector2 forward;
            internal readonly float stairs;
            internal readonly Vector2 reference;

            internal Fixture(StreetPoint item, Vector2 reference, Vector2 p, Vector2 forward, float stairs)
            {
                this.item = item;
                this.reference = reference;
                position = p;
                this.forward = forward;
                this.stairs = stairs;
            }
        }

        readonly struct Frontage
        {
            internal readonly Vector2 start;
            internal readonly Vector2 forward;
            internal readonly float length;

            internal Frontage(Vector2 a, Vector2 b)
            {
                start = a;
                forward = (b - a).normalized;
                length = (b - a).magnitude;
            }

            internal Vector2 Closest(Vector2 point)
            {
                float station = Vector2.Dot(point - start, forward);

                return start + forward * Mathf.Clamp(station, 0, length);
            }
        }

        internal readonly List<Fixture> landmarks = new List<Fixture>();

        readonly FacilityIndex<Frontage> streets = new FacilityIndex<Frontage>(40);
        readonly FacilityIndex<Building> lots = new FacilityIndex<Building>(28);
        readonly FacilityIndex<Vector2> used = new FacilityIndex<Vector2>(12);
        readonly FacilityIndex<BusStation> stops = new FacilityIndex<BusStation>(32);
        readonly FacilityIndex<Vector2> pickups = new FacilityIndex<Vector2>(16);
        readonly Ground ground;
        readonly Junctions junctions;

        internal KerbPlan(Ground ground, Junctions junctions, City city)
        {
            this.ground = ground;
            this.junctions = junctions;

            foreach (var road in ground.Guides.avenues)
            {
                for (int i = 1; i < road.sections.Length; i++)
                {
                    var a = road.sections[i - 1];
                    var b = road.sections[i];

                    AddEdge(road.alongX, a.at, a.low, b.at, b.low, road.alongX);
                    AddEdge(road.alongX, a.at, a.high, b.at, b.high, !road.alongX);
                }
            }

            foreach (var building in city.buildings)
            {
                var low = building.p[0].Position;
                var high = low;

                foreach (var vertex in building.p)
                {
                    low = Vector2.Min(low, vertex.Position);
                    high = Vector2.Max(high, vertex.Position);
                }

                lots.Add(building, low, high, .6f);
            }

            ReserveTransit();
            IndexFootways();
            ReserveSignals(city.survey);

            foreach (var item in city.points)
            {
                if (item.kind == "subway_entrance")
                {
                    Place(item, true);
                }
            }

            foreach (var item in city.points)
            {
                if (item.kind == "bus_stop")
                {
                    Place(item, false);
                }
            }

            PlaceRentals(city.survey.rentals);
            LoadTrees(city.survey.trees);
            AddParkingFixtures();
        }

        void AddEdge(bool alongX, float a, float low, float b, float high, bool positive)
        {
            var first = alongX ? new Vector2(a, low) : new Vector2(low, a);
            var last = alongX ? new Vector2(b, high) : new Vector2(high, b);
            var edge = positive ? new Frontage(first, last) : new Frontage(last, first);

            streets.Add(edge, first, last, 24);
        }

        void ReserveTransit()
        {
            foreach (var area in ground.Guides.serviceAreas)
            {
                if (area.pickup)
                {
                    var p = area.Access;
                    var last = area.walk.Position;

                    pickups.Add(p, p, p, 7);
                    paths.Add((p, last), p, last, 1.36f);
                }
            }

            foreach (var station in ground.Transit.stops)
            {
                stops.Add(station, station.Curb, station.Curb, 32);
                Reserve(station.Shelter);
                Reserve(station.SignPost);
            }
        }

        internal bool InsideBuilding(Vector2 point)
        {
            foreach (var building in lots.At(point))
            {
                var a = building.p[building.p.Length - 1].Position;
                bool inside = false;

                foreach (var vertex in building.p)
                {
                    var b = vertex.Position;

                    if (Plan.DistanceTo(a, b, point) < .36f)
                    {
                        return true;
                    }

                    if ((a.y > point.y) != (b.y > point.y) &&
                        point.x < a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y))
                    {
                        inside = !inside;
                    }

                    a = b;
                }

                if (inside)
                {
                    return true;
                }
            }

            return false;
        }

        internal bool BoardingZone(Vector2 point)
        {
            foreach (var pickup in pickups.At(point))
            {
                if ((point - pickup).sqrMagnitude < 7 * 7)
                {
                    return true;
                }
            }

            foreach (var station in stops.At(point))
            {
                Vector2 delta = point - station.Curb;
                float along = Vector2.Dot(delta, station.Forward);
                float side = Vector2.Dot(delta, station.Right);

                if (along > -14 && along < 22 && side > -4 && side < 4.35f)
                {
                    return true;
                }
            }

            return false;
        }

        bool AlreadyServed(Vector2 point)
        {
            foreach (var station in stops.At(point))
            {
                Vector2 delta = point - station.Curb;
                float along = Mathf.Abs(Vector2.Dot(delta, station.Forward));
                float side = Mathf.Abs(Vector2.Dot(delta, station.Right));

                if (along < 26 && side < 9)
                {
                    return true;
                }
            }

            return false;
        }

        internal void Reserve(Vector2 point)
        {
            used.Add(point, point, point, 9);
        }

        internal bool Clear(Vector2 p, float spacing)
        {
            foreach (var location in used.At(p))
            {
                if ((location - p).sqrMagnitude < spacing * spacing)
                {
                    return false;
                }
            }

            return !ground.Paved(p) && !BoardingZone(p) && !InsideBuilding(p);
        }

        internal bool Edge(Vector2 point, out Vector2 curb, out Vector2 direction, float radius = 18)
        {
            curb = default;
            direction = default;
            float nearest = radius * radius;

            foreach (var edge in streets.At(point))
            {
                var position = edge.Closest(point);
                float delta = (point - position).sqrMagnitude;

                if (delta < nearest)
                {
                    nearest = delta;
                    curb = position;
                    direction = edge.forward;
                }
            }

            return nearest < radius * radius;
        }

        bool SpanClear(Vector2 p, Vector2 forward, float begin, float end, float width)
        {
            var side = Plan.Right(forward) * width;

            for (float step = begin; step <= end; step += .5f)
            {
                var center = p + forward * step;

                if (!Clear(center, 1) || !Clear(center + side, 1) || !Clear(center - side, 1))
                {
                    return false;
                }
            }

            return true;
        }

        void Place(StreetPoint item, bool subway)
        {
            var origin = new Vector2(item.x, item.z);

            if (subway && item.accessId != 0 && ground.Paved(origin))
            {
                origin = item.access.Position;
            }

            if (!subway && (AlreadyServed(origin) || item.name.Contains("(중)")))
            {
                return;
            }

            if (!Edge(origin, out var curb, out var forward))
            {
                return;
            }

            var right = Plan.Right(forward);
            var anchor = subway ? origin : curb + right * 2;
            float distance = subway ? 12 * 12 : 8 * 8;
            int steps = subway ? 18 : 7;
            bool placed = false;
            var best = origin;

            for (int x = -steps; x <= steps; x++)
            {
                for (int z = -steps; z <= steps; z++)
                {
                    var p = anchor + new Vector2(x, z) * .58f;
                    float separation = (p - origin).sqrMagnitude;
                    float away = Vector2.Dot(p - curb, right);

                    if (separation >= distance || away < .72f || !Clear(p, subway ? 1.25f : 6.8f))
                    {
                        continue;
                    }

                    if (subway)
                    {
                        if (!Clear(p - right * .45f, .57f) || !Clear(p + right * .45f, .57f))
                        {
                            continue;
                        }
                    }
                    else if (away > 4 || junctions.Closest(p, 18) != null ||
                        !SpanClear(p, forward, -4, 3, .89f))
                    {
                        continue;
                    }

                    placed = true;
                    distance = separation;
                    best = p;
                }
            }

            if (!placed)
            {
                return;
            }

            float stairs = 0;

            if (subway)
            {
                var middle = best + right * 1.54f;

                if (SpanClear(middle, forward, .5f, 6.5f, 1.28f))
                {
                    stairs = 6.5f;
                    Reserve(middle + forward * 2);
                    Reserve(middle + forward * 5);
                }
            }
            else
            {
                Reserve(best - forward * 3.8f);
                Reserve(best + forward * 2.9f);
            }

            landmarks.Add(new Fixture(item, origin, best, forward, stairs));
            Reserve(best);
        }
    }
}
