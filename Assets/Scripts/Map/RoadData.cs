using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public struct MapPoint
    {
        public float x, z;
        public Vector2 Position => new Vector2(x, z);
    }

    [Serializable]
    public sealed class PaintLine
    {
        public string id;
        public int k, sub;
        public bool active;
        public MapPoint[] p;
    }

    [Serializable]
    public sealed class StreetObject
    {
        public string layer, id, name;
        public float angle, length;
        public int k, count, back, reverse;
        public MapPoint[] p;
        public Vector2 Position => p[0].Position;
    }

    [Serializable]
    public sealed class Walk
    {
        public MapPoint a, b;
        public string id;
        [NonSerialized] internal CrossingRefuge waiting;
    }

    [Serializable]
    public struct PavedMedian
    {
        public float first, last;
    }

    [Serializable]
    public sealed class RoadData
    {
        internal const string Source = "Assets/Editor/GeometrySource/Road.json";

        public PaintLine[] paint;
        public StreetObject[] markers;
        public Walk[] walks;
        public PaintLine[] islands;
        public PavedMedian[] pavedMedians;
    }

    [Serializable]
    public sealed class Building
    {
        public long id;
        public string name, use;
        public int built;
        public float levels, height, near, area;
        public ShopUse[] trades;
        public MapPoint[] front;
        public MapPoint[] p;
    }

    [Serializable]
    public sealed class StreetPoint
    {
        public string kind, name;
        public string station;
        public string[] lines;
        public int accessId;
        public MapPoint access;
        public float x, z;
    }

    [Serializable]
    internal sealed class Streetscape
    {
        [Serializable]
        internal struct Tree
        {
            public float x;
            public float z;
            public int type;
        }

        [Serializable]
        internal struct Rental
        {
            public int id;
            public int capacity;
            public float x;
            public float z;
        }

        public Rental[] rentals;
        public Tree[] trees;
        public MapPoint[] walkSignals;
    }

    [Serializable]
    internal sealed class ParkPlan
    {
        [Serializable]
        internal struct Tree
        {
            public float x, z;
            public int type;
            public float scale;
        }

        public Tree[] trees;
        public PaintLine[] walls;

        internal static ParkPlan Read()
        {
            const string path = "Assets/Editor/GeometrySource/Parks.json";

            return JsonUtility.FromJson<ParkPlan>(File.ReadAllText(path));
        }
    }

    [Serializable]
    public sealed class City
    {
        public Building[] buildings;
        public StreetPoint[] points;
        [NonSerialized] internal Streetscape survey;

        internal static City Source()
        {
            const string sources = "Assets/Editor/GeometrySource/";
            var city = JsonUtility.FromJson<City>(File.ReadAllText(sources + "City.json"));

            // The registry, shop join and parcel audit use the survey.
            // Only the offline scene and its obstruction tests use the inset.
            foreach (var site in city.buildings)
            {
                if (site.front != null && site.front.Length >= 3)
                {
                    site.p = site.front;
                    site.front = null;
                }
            }

            city.survey = JsonUtility.FromJson<Streetscape>(File.ReadAllText(sources + "Streetscape.json"));

            return city;
        }
    }

    public static class Plan
    {
        public static Vector2 Forward(float radians)
        {
            return new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
        }

        public static Vector2 Right(Vector2 forward)
        {
            return new Vector2(forward.y, -forward.x);
        }

        public static float Heading(Vector2 forward)
        {
            return Mathf.Atan2(forward.x, forward.y);
        }

        public static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        public static Vector3 InSpace(Vector2 flat, float height = 0)
        {
            return new Vector3(flat.x, height, flat.y);
        }

        public static Vector2 Xz(this Vector3 location)
        {
            return new Vector2(location.x, location.z);
        }

        public static float Side(Vector2 a, Vector2 b, Vector2 point)
        {
            return Cross(b - a, point - a);
        }

        public static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            return Side(a, b, c) * Side(a, b, d) < 0 &&
                Side(c, d, a) * Side(c, d, b) <= 0;
        }

        public static float DistanceTo(Vector2 a, Vector2 b, Vector2 point)
        {
            var edge = b - a;
            float t = Vector2.Dot(point - a, edge) / Mathf.Max(.00001f, edge.sqrMagnitude);

            return (point - (a + edge * Mathf.Clamp01(t))).magnitude;
        }
    }

    public sealed class Ground
    {
        readonly IRoadSurface terrain;
        internal readonly RoadLayout Layout;
        internal readonly Dictionary<string, ApproachPace[]> approaches;
        EditorSidewalks sourceWalks;
        internal WalkingSource Walkways { get; set; }

        public Vector2[][] Surfaces { get; private set; }
        public Vector2[][] Edges { get; private set; }
        internal readonly FacilityIndex<Walk> Walks = new FacilityIndex<Walk>(48);
        public RoadData Road { get; }
        public LaneIndex Lines { get; }
        public Neighborhood Area { get; }
        public StreetIndex Streets { get; }
        public BlockNetwork Blocks { get; }
        internal BlockAtlas Circuits { get; }
        public TransitData Transit { get; }
        public LaneCatalog Guides { get; }
        public CorridorFlows Flows { get; }
        internal ParkingSpaces Parking { get; }

        public Ground() : this(SurfaceGrid.Read())
        {
        }

        internal Ground(IRoadSurface terrain, RoadMarkings markings = null, BlockAtlas circuits = null)
        {
            this.terrain = terrain;
            Layout = markings?.Layout;
            approaches = markings?.Approaches ?? new Dictionary<string, ApproachPace[]>();

            Road = markings?.Road ?? JsonUtility.FromJson<RoadData>(File.ReadAllText(RoadData.Source));

            foreach (var walk in Road.walks)
            {
                Walks.Add(walk, walk.a.Position, walk.b.Position, 16);
            }

            Lines = markings?.Lines ?? new LaneIndex(Road.paint);
            Area = JsonUtility.FromJson<Neighborhood>(Resources.Load<TextAsset>("Route/Neighborhood").text);
            if (circuits == null)
            {
                Blocks = BlockNetwork.Read(SourceHumps);
                circuits = new BlockAtlas(Blocks);
            }

            Circuits = circuits;
            Guides = LaneCatalog.Read(Road);
            Streets = new StreetIndex(Area, Guides.avenues);
            Flows = CorridorFlows.Read();
            Parking = new ParkingSpaces();

            Transit = TransitData.Read(this);
        }

        internal void Sidewalks(Vector2 eye, List<WalkingStrip> paths)
        {
            if (terrain is SurfaceTiles streamed)
            {
                streamed.Sidewalks(eye, paths);

                return;
            }

            sourceWalks ??= new EditorSidewalks(Walkways ?? WalkingSource.Read());
            sourceWalks.Sidewalks(eye, paths);
        }

        // Only the editor needs the triangulated source. The installed player
        // loads baked street geometry inside the visual streaming radius.
        internal void LoadTopology()
        {
            using var stream = File.OpenRead("Assets/Editor/GeometrySource/Topology.bytes");
            using var file = new BinaryReader(stream);

            if (Encoding.ASCII.GetString(file.ReadBytes(4)) != "ST01")
            {
                throw new InvalidDataException("도로 메시 형식이 일치하지 않습니다.");
            }

            Surfaces = ReadGeometry(file);
            Edges = ReadGeometry(file);

            if (stream.Position != stream.Length)
            {
                throw new InvalidDataException("도로 데이터 크기가 일치하지 않습니다.");
            }
        }

        static Vector2[][] ReadGeometry(BinaryReader file)
        {
            var arrays = new Vector2[file.ReadInt32()][];

            for (int i = 0; i < arrays.Length; i++)
            {
                arrays[i] = new Vector2[file.ReadInt32()];

                for (int j = 0; j < arrays[i].Length; j++)
                {
                    arrays[i][j] = new Vector2(file.ReadSingle(), file.ReadSingle());
                }
            }

            return arrays;
        }

        public void ReleaseMeshData()
        {
            Surfaces = null;
            Edges = null;
        }

        internal void AttachPace(TrafficPath path)
        {
            string key = path.alleyKey ?? path.name;

            if (!approaches.TryGetValue(key, out var sections) && SourceHumps != null)
            {
                sections = ApproachPace.Scan(SourceHumps, path.length, path.At);
                approaches.Add(key, sections);
            }

            path.humps = sections ?? Array.Empty<ApproachPace>();
        }

        internal HumpMap SourceHumps => (terrain as SurfaceGrid)?.Humps;
        internal float Rise(Vector2 pos) => terrain.Rise(pos);

        internal void Roll(Vehicle car, float dt)
        {
            car.Ride.Step(terrain, car.Position, car.Forward, dt);
        }

        public float Height(Vector2 pos) => terrain.Height(pos);

        public float Grade(Vector2 pos, Vector2 direction)
        {
            return (Height(pos + direction * 2) - Height(pos - direction * 2)) * .25f;
        }

        public Vector3 At(Vector2 pos, float lift = 0)
        {
            return Plan.InSpace(pos, Height(pos) + lift);
        }

        public Vector3 Up(Vector2 pos)
        {
            return new Vector3(-Grade(pos, Vector2.right), 1, -Grade(pos, Vector2.up)).normalized;
        }

        public Quaternion Orientation(Vector2 pos, Vector2 forward)
        {
            var direction = Plan.InSpace(forward, Grade(pos, forward));

            return Quaternion.LookRotation(direction, Up(pos));
        }

        internal bool NearCrosswalk(Vector2 point, float margin)
        {
            foreach (var walk in Walks.At(point))
            {
                if (Plan.DistanceTo(walk.a.Position, walk.b.Position, point) < margin)
                {
                    return true;
                }
            }

            return false;
        }

        public bool Paved(Vector2 pos) => terrain.Paved(pos);

        public bool Fits(Vector2 center, Vector2 forward)
        {
            Vector2 side = Plan.Right(forward) * .86f;
            Vector2 front = center + forward * 1.96f;
            Vector2 rear = center - forward * 1.96f;

            return Paved(front - side) && Paved(front + side)
                && Paved(rear - side) && Paved(rear + side);
        }
    }
}
