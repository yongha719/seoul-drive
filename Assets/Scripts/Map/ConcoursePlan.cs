using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    internal sealed class StationDemand
    {
        [Serializable]
        internal sealed class Hour
        {
            public int hour;
            public float enter;
            public float exit;
        }

        [Serializable]
        internal sealed class Station
        {
            public string name;
            public int gates;
            public Hour[] hours;

            internal Vector3 GateRate(bool outbound)
            {
                if (gates < 1 || hours.Length != 3 ||
                    hours[0].hour != 6 || hours[1].hour != 8 || hours[2].hour != 18)
                {
                    throw new InvalidDataException($"Invalid demand profile at {name}");
                }

                float Rate(Hour slot)
                {
                    return (outbound ? slot.exit : slot.enter) / gates;
                }

                return new Vector3(Rate(hours[0]), Rate(hours[1]), Rate(hours[2]));
            }
        }

        public Station[] stations;

        internal static Dictionary<string, Station> Read()
        {
            const string file = "Assets/Editor/GeometrySource/StationDemand.json";
            var source = JsonUtility.FromJson<StationDemand>(File.ReadAllText(file));
            var result = new Dictionary<string, Station>();

            foreach (var station in source.stations)
            {
                result.Add(station.name, station);
            }

            return result;
        }
    }

    // Only the baker needs the street furniture, building footprints and search
    // grid. A visible district loads a small number of finished walking paths.
    internal sealed partial class ConcoursePlan
    {
        internal readonly struct Lobby
        {
            internal readonly (long, int) Key;
            internal readonly Vector2 point;
            internal readonly Vector2 normal;

            internal Lobby(long id, int index, Vector2 point, Vector2 normal)
            {
                Key = (id, index);
                this.point = point;
                this.normal = normal;
            }
        }

        internal readonly struct Connection
        {
            internal readonly string station;
            internal readonly Lobby hall;
            internal readonly StationRoute walk;

            internal Connection(string station, Lobby hall, StationRoute walk)
            {
                this.station = station;
                this.hall = hall;
                this.walk = walk;
            }
        }

        internal readonly List<Connection> routes = new List<Connection>();
        internal readonly List<StationStair> stairs = new List<StationStair>();
        internal readonly HashSet<(long, int)> doors = new HashSet<(long, int)>();
        readonly FacilityIndex<Lobby> destinations = new FacilityIndex<Lobby>(46);
        readonly FacilityIndex<(Vector2 a, Vector2 b, float width)> fixtures =
            new FacilityIndex<(Vector2, Vector2, float)>(12);
        readonly Ground ground;
        readonly KerbPlan layout;

        internal ConcoursePlan(Ground ground, City city, KerbPlan layout)
        {
            this.ground = ground;
            this.layout = layout;

            var demand = StationDemand.Read();
            var catchments = new FacilityIndex<Vector2>(45);

            foreach (var fixture in layout.landmarks)
            {
                if (fixture.stairs > 0)
                {
                    var stair = new StationStair(ground, fixture);

                    stairs.Add(stair);
                    catchments.Add(stair.top, stair.top, stair.top, Radius + 8);
                    Obstacle(stair.top, stair.Bottom, 1.94f);
                }
                else if (fixture.item.kind == "bus_stop")
                {
                    Vector2 a = fixture.position - fixture.forward * 3.8f;
                    Vector2 b = fixture.position + fixture.forward * 2.9f;

                    Obstacle(a, b, 1.72f);
                }
            }

            foreach (var bikes in layout.bikeRows)
            {
                Obstacle(bikes.first, bikes.At(bikes.count - 1), 1.92f);
            }

            IndexDoors(city, catchments);

            foreach (var fixture in layout.landmarks)
            {
                if (fixture.stairs <= 0)
                {
                    continue;
                }

                var stair = new StationStair(ground, fixture);
                string name = fixture.item.station;
                var rates = demand[name];

                // Leave unconnected exits unassigned. Redistributing all
                // passengers to a few easy paths would inflate those gates.
                if (!FindWay(stair, out var hall, out var line, out float pitch))
                {
                    continue;
                }

                int key = Mathf.RoundToInt(stair.top.x * 83 + stair.top.y * 103);
                var path = new StationRoute(
                    line, pitch, key, stair.level, rates.GateRate(false), rates.GateRate(true)
                );

                routes.Add(new Connection(name, hall, path));
                doors.Add(hall.Key);
            }
        }

        void Obstacle(Vector2 first, Vector2 last, float clearance)
        {
            fixtures.Add((first, last, clearance), first, last, clearance);
        }

        void IndexDoors(City city, FacilityIndex<Vector2> catchments)
        {
            foreach (var building in city.buildings)
            {
                var profile = new BuildingProfile(building);

                if (profile.Plinth < 3.3f || profile.Homes || profile.Landmark != TowerStyle.None)
                {
                    continue;
                }

                var p = building.p;
                float area = 0;
                var origin = p[0].Position;

                for (int i = 0; i < p.Length; i++)
                {
                    area += Plan.Cross(p[i].Position - origin, p[(i + 1) % p.Length].Position - origin);
                }

                for (int i = 0; i < p.Length; i++)
                {
                    Vector2 a = p[i].Position;
                    Vector2 b = p[(i + 1) % p.Length].Position;
                    Vector2 mid = (a + b) * .5f;

                    if ((b - a).sqrMagnitude < 6.4f * 6.4f || catchments.At(mid).Count == 0)
                    {
                        continue;
                    }

                    Vector2 normal = Plan.Right(b - a).normalized * Mathf.Sign(area);
                    var door = new Lobby(building.id, i, mid, normal);

                    if (Usable(door))
                    {
                        destinations.Add(door, mid, mid, Radius);
                    }
                }
            }
        }

        bool Usable(Lobby door)
        {
            var side = Plan.Right(door.normal);

            for (int i = -1; i <= 1; i++)
            {
                var p = door.point + side * (i * .96f);

                if (!layout.InsideBuilding(p - door.normal * 1.56f) ||
                    !layout.Clear(p + door.normal * .65f, .73f) ||
                    !layout.Clear(p + door.normal * 1.3f, .85f))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
