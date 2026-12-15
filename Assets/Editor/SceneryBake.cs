using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SeoulDrive.EditorTools
{
    internal sealed partial class SceneryBake : IScenerySink
    {
        internal const string Output = "Artifacts/Teheran.sdr";
        readonly List<SceneryPage> pages = new List<SceneryPage>();
        readonly Dictionary<Vector2Int, List<TreeStamp>> trees = new Dictionary<Vector2Int, List<TreeStamp>>();
        readonly Dictionary<Vector2Int, List<LampStamp>> lights = new Dictionary<Vector2Int, List<LampStamp>>();
        readonly Dictionary<Vector2Int, List<StreetEmitter>> emitters = new Dictionary<Vector2Int, List<StreetEmitter>>();
        readonly FileStream file;
        readonly RoadWearBake wear;

        SceneryBake(FileStream stream, RoadWearBake wear)
        {
            file = stream;
            this.wear = wear;
        }

        internal static void Run()
        {
            Directory.CreateDirectory("Artifacts");

            var terrain = SurfaceGrid.Read();
            var ground = new Ground(terrain);
            var junctions = new Junctions(ground.Road);
            var surfaces = new Surfaces();
            var lettering = new Lettering(surfaces);
            var city = City.Source();
            var roadside = new Roadside(ground, junctions, surfaces, lettering);

            roadside.Prepare(city);
            SurfaceBake.Write(terrain, ground.Walkways);
            MarkingBake.Write(ground);
            BlockBake.Write(ground.Blocks);

            string scratch = Path.Combine("Artifacts", Path.GetRandomFileName());

            using (var wear = new RoadWearBake())
            using (var stream = new FileStream(
                scratch, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose))
            {
                var bake = new SceneryBake(stream, wear);

                new StreetSurface(ground, surfaces, lettering) { Concourse = roadside.Concourse }.Build(null, bake);
                var skyline = new Skyline(ground, surfaces, lettering)
                {
                    Concourse = roadside.Concourse,
                    Emit = bake.AddEmitter,
                };

                skyline.Build(null, city, bake);
                roadside.Emit = bake.AddEmitter;
                roadside.Build(null, city, bake);
                new Signals(ground, junctions, surfaces, bake.Signal).Build(null, city.survey, roadside.Layout, bake);
                bake.WriteStamps(bake.trees, SceneryKind.Trees, "가로수", tree => tree.position);
                bake.WriteStamps(bake.lights, SceneryKind.Lamps, "표시등", lamp => lamp.center);
                bake.WriteStamps(bake.emitters, SceneryKind.Emitters, "야간 조명", lamp => lamp.position);
                bake.WriteStations(roadside.Concourse);
                bake.Publish(roadside.Stops);
            }

            CheckDirectory(surfaces, lettering, ground.Transit, junctions);
        }

        void WriteStations(ConcoursePlan plan)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);

            foreach (var connection in plan.routes)
            {
                var path = connection.walk;
                var bounds = new Bounds(Plan.InSpace(path.Top), Vector3.zero);

                for (float s = -StationStair.Length; s < path.Length + 1.5f; s += .5f)
                {
                    bounds.Encapsulate(Plan.InSpace(path.Position(s, 0)));
                }

                buffer.SetLength(0);
                path.Write(writer);
                writer.Flush();
                bounds.Expand(3);

                var page = new SceneryPage
                {
                    name = $"{connection.station}역 {path.key}",
                    kind = SceneryKind.Station,
                    bounds = bounds,
                    count = checked((int)buffer.Length),
                    offset = file.Position,
                    indices = Array.Empty<int>(),
                };

                using (var stream = new DeflateStream(file, System.IO.Compression.CompressionLevel.Fastest, true))
                {
                    buffer.WriteTo(stream);
                }

                page.compressed = checked((int)(file.Position - page.offset));
                pages.Add(page);
            }

            Debug.Log($"Seoul Drive stations {plan.routes.Count} paths, {plan.stairs.Count} staircases");
        }

        public void Plant(TreeStamp stamp)
        {
            var key = Vector2Int.FloorToInt(stamp.position.Xz() / 96);

            if (!trees.TryGetValue(key, out var grove))
            {
                grove = new List<TreeStamp>();
                trees.Add(key, grove);
            }

            grove.Add(stamp);
        }

        void AddEmitter(StreetEmitter emitter)
        {
            if (!emitter.Valid)
            {
                throw new InvalidDataException($"조명의 위치나 방향이 잘못됐습니다. {emitter.position} {emitter.facing}");
            }

            var key = Vector2Int.FloorToInt(emitter.position.Xz() / 112);

            if (!emitters.TryGetValue(key, out var group))
            {
                group = new List<StreetEmitter>();
                emitters.Add(key, group);
            }

            group.Add(emitter);
        }

        void Signal(LampStamp lamp)
        {
            var key = Vector2Int.FloorToInt(lamp.center.Xz() / 160);

            if (!lights.TryGetValue(key, out var group))
            {
                group = new List<LampStamp>();
                lights.Add(key, group);
            }

            group.Add(lamp);
        }

        void WriteStamps<T>(
            Dictionary<Vector2Int, List<T>> groups, SceneryKind kind,
            string name, Func<T, Vector3> position) where T : struct
        {
            foreach (var pair in groups)
            {
                var items = pair.Value;
                var bounds = new Bounds(position(items[0]), Vector3.zero);

                foreach (var stamp in items)
                {
                    bounds.Encapsulate(position(stamp));
                }

                var page = new SceneryPage
                {
                    name = $"{name} {pair.Key}",
                    kind = kind,
                    bounds = bounds,
                    count = items.Count,
                    offset = file.Position,
                    indices = Array.Empty<int>(),
                };

                using (var stream = new DeflateStream(file, System.IO.Compression.CompressionLevel.Fastest, true))
                {
                    WriteArray(stream, items.ToArray());
                }

                pages.Add(page);
                page.compressed = checked((int)(file.Position - page.offset));
            }
        }

        public void Write(Geometry item, SceneryKind kind, string name, bool shadows, bool tangents, int layer)
        {
            var mesh = item.MakeMesh(name, tangents);

            try
            {
                var page = new SceneryPage
                {
                    name = name,
                    kind = kind,
                    bounds = mesh.bounds,
                    shadows = shadows,
                    tangents = tangents,
                    layer = layer,
                    count = mesh.vertexCount,
                    keys = item.Materials.Select(m => m.name).ToArray(),
                    indices = new int[mesh.subMeshCount],
                    offset = file.Position,
                };

                using (var stream = new DeflateStream(file, System.IO.Compression.CompressionLevel.Fastest, true))
                {
                    WriteArray(stream, mesh.vertices);
                    WriteArray(stream, mesh.normals);
                    WriteArray(stream, mesh.uv);

                    if (tangents)
                    {
                        WriteArray(stream, mesh.tangents);
                    }

                    for (int i = 0; i < mesh.subMeshCount; i++)
                    {
                        int[] triangles = mesh.GetTriangles(i);

                        page.indices[i] = triangles.Length;
                        WriteArray(stream, triangles);
                    }

                    if (kind == SceneryKind.Street)
                    {
                        wear.Append(item.Cell, page, stream);
                    }
                }

                page.compressed = checked((int)(file.Position - page.offset));
                pages.Add(page);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        static void WriteArray<T>(Stream stream, T[] values) where T : struct
        {
            stream.Write(MemoryMarshal.AsBytes(values.AsSpan()));
        }

        static void WritePage(BinaryWriter writer, SceneryPage page, Dictionary<string, ushort> slots)
        {
            writer.Write(page.name);
            writer.Write((byte)page.kind);
            WriteVector(writer, page.bounds.center);
            WriteVector(writer, page.bounds.size);
            writer.Write(page.shadows);
            writer.Write(page.tangents);
            writer.Write((byte)page.layer);
            writer.Write(page.count);
            writer.Write(page.offset);
            writer.Write(page.compressed);
            writer.Write(page.checksum);
            writer.Write(checked((ushort)page.indices.Length));

            for (int j = 0; j < page.indices.Length; j++)
            {
                writer.Write(page.indices[j]);
                writer.Write(slots[page.keys[j]]);
            }

            if (page.kind == SceneryKind.Street)
            {
                page.wear.Write(writer);
            }
        }

        static void WriteVector(BinaryWriter writer, Vector3 v)
        {
            writer.Write(v.x);
            writer.Write(v.y);
            writer.Write(v.z);
        }

        static void CheckRoadWear(List<SceneryPage> all)
        {
            int tiles = 0;
            long bytes = 0;

            foreach (SceneryPage page in all)
            {
                if (page.wear.Bytes == 0)
                {
                    continue;
                }

                if (page.kind != SceneryKind.Street || !page.tangents || !page.keys.Contains("Road"))
                {
                    throw new InvalidDataException($"차도가 없는 노면 범위 {page.name}");
                }

                var rect = page.wear.Region;
                var overlap = page.bounds;

                if (rect.xMin > overlap.max.x || rect.xMax < overlap.min.x ||
                    rect.yMin > overlap.max.z || rect.yMax < overlap.min.z)
                {
                    throw new InvalidDataException($"노면 위치 오류 {page.name} {rect}");
                }

                tiles++;
                bytes += page.wear.Bytes;
            }

            using var source = File.OpenRead(RoadWearBake.Path);
            using var reader = new BinaryReader(source);

            source.Position = 4;

            if (tiles == 0 || tiles != reader.ReadInt32())
            {
                throw new InvalidDataException($"누락된 노면 구역이 있습니다. {tiles}개 확인");
            }

            Debug.Log($"Seoul Drive road wear {tiles} tiles, {bytes} bytes with mips");
        }

        static void CheckLights(List<LampStamp> heads, Junctions junctions)
        {
            int missing = 0;

            foreach (var gate in junctions.Gates)
            {
                bool visible = heads.Any(head =>
                    head.site == gate.node.Site && head.approach == gate.approach &&
                    head.lenses > 2 && Vector2.Dot(head.normal, gate.forward) < -.78f &&
                    gate.Distance(head.center.Xz()) < -9 &&
                    Mathf.Abs(gate.Offset(head.center.Xz())) < gate.halfWidth + 4.4f
                );

                if (!visible)
                {
                    Debug.LogWarning($"Missing stop line view {gate.node.name} {gate.approach} {gate.point}");
                    missing++;
                }
            }

            int count = heads.Count(h => h.lenses == 2);

            Debug.Log($"Seoul Drive signal heads {heads.Count - count} drivers + {count} walkers, " +
                $"visible at {junctions.Gates.Count - missing}/{junctions.Gates.Count} stop lines");

            if (missing != 0 || count == 0)
            {
                throw new InvalidDataException($"전방 신호등이 없는 정지선 {missing}개");
            }
        }

        static void CheckDirectory(
            Surfaces surfaces, Lettering labels, TransitData transit, Junctions junctions)
        {
            using var index = SceneryCatalog.Open(Output);
            using var files = new SceneryFiles(3);
            var all = new List<SceneryPage>();
            var stops = new List<ShelterStamp>();
            var regions = index.Regions.ToArray();

            foreach (var region in regions)
            {
                using var contents = SceneryIndex.Open(index.Source(region), region);

                all.AddRange(contents.Pages);
                stops.AddRange(contents.Stops);
            }

            foreach (var station in transit.stops)
            {
                int count = stops.Count(stop =>
                    (stop.center - station.Shelter).sqrMagnitude < .01f &&
                    Vector2.Dot(stop.direction, station.Forward) > .99f
                );

                if (count != 1)
                {
                    throw new InvalidDataException($"정류장 {station.id}의 표지 수 {count}");
                }
            }

            var nodes = junctions.All.ToDictionary(node => node.Site);
            var heads = new List<LampStamp>();
            int shops = 0;
            int lamps = 0;
            int alleys = 0;

            foreach (SceneryPage page in all)
            {
                var data = page.Read(files);

                if (page.kind == SceneryKind.Station)
                {
                    StationRoute.Read(data, page.bytes);
                }

                if (page.kind == SceneryKind.Emitters)
                {
                    foreach (var glow in MemoryMarshal.Cast<byte, StreetEmitter>(data.AsSpan(0, page.bytes)))
                    {
                        if (!glow.Valid)
                        {
                            throw new InvalidDataException($"조명 정보가 손상됐습니다. {page.name}");
                        }

                        shops += glow.IsShop ? 1 : 0;
                        lamps += glow.IsShop ? 0 : 1;
                        alleys += glow.Alley ? 1 : 0;
                    }
                }

                if (page.kind == SceneryKind.Lamps)
                {
                    foreach (var stamp in MemoryMarshal.Cast<byte, LampStamp>(data.AsSpan(0, page.bytes)))
                    {
                        stamp.Validate(nodes[stamp.site]);
                        heads.Add(stamp);
                    }
                }

                ArrayPool<byte>.Shared.Return(data);

                foreach (string key in page.keys)
                {
                    if (surfaces.FromKey(key, labels) == null)
                    {
                        throw new InvalidDataException(key);
                    }
                }
            }

            if (lamps - alleys < 50 || alleys < 2400 || shops < 50)
            {
                throw new InvalidDataException("가로등이나 상가 조명이 누락됐습니다.");
            }

            Debug.Log($"Seoul Drive night lighting {lamps - alleys} lamp heads, {alleys} alley lamps, {shops} shopfronts");
            CheckRoadWear(all);
            CheckLights(heads, junctions);

            SceneryChecks.Verify(index, all, stops, regions);

            long bytes = new FileInfo(Output).Length + regions.Sum(region => region.length);

            Debug.Log($"Seoul Drive scenery {all.Count} pages in {index.SectorCount} sectors, " +
                $"{regions.Length} regions, {bytes} bytes, {regions.Sum(region => region.bytes)} unpacked");
        }
    }
}
