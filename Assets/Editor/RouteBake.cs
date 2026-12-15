using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class RouteBake
    {
        internal const string Output = "Artifacts/Teheran.sdn";

        sealed class Partition
        {
            internal readonly RouteSector sector;
            internal readonly SortedSet<int> entries = new SortedSet<int>();
            internal int size;
            internal uint hash;

            internal Partition(Vector2Int cell)
            {
                sector = new RouteSector(cell);
            }
        }

        // The midpoint assigns both directions of a road to one sector.
        // No cut is made through the middle of an original traffic movement.
        static List<Partition> PartitionRoads(DistrictNetwork source)
        {
            var frame = source.Frame;
            var sectors = new Dictionary<Vector2Int, Partition>();
            var ordered = new List<Partition>();
            var owners = new Partition[source.arcs.Length];

            for (int i = 0; i < source.arcs.Length; i++)
            {
                var arc = source.arcs[i];
                var road = source.roads[arc.road];
                var a = source.points[arc.a].Position;
                var b = source.points[arc.b].Position;
                var cell = frame.Project((a + b) * .5f).Cell(RouteAtlas.Width);
                var piece = new StreetGraph.Piece(a, b, road.name, road.major);

                if (!sectors.TryGetValue(cell, out var owner))
                {
                    owner = new Partition(cell);
                    ordered.Add(owner);
                    sectors.Add(cell, owner);
                }

                if (piece.length <= .001f || arc.next.Length == 0)
                {
                    throw new InvalidDataException($"Broken routing arc {i} at way {road.id}");
                }

                owners[i] = owner;

                owner.sector.arcs.Add(i, new RoadArc
                {
                    id = i,
                    way = arc.road,
                    piece = piece,
                    turns = new RouteLink[arc.next.Length],
                    turnCount = arc.next.Length,
                });
            }

            for (int i = 0; i < source.arcs.Length; i++)
            {
                var arc = owners[i].sector.arcs[i];

                for (int j = 0; j < arc.turnCount; j++)
                {
                    int key = source.arcs[i].next[j];
                    var other = owners[key].sector.arcs[key];

                    if (source.arcs[i].b != source.arcs[key].a)
                    {
                        throw new InvalidDataException($"Disconnected turn {i} to {key}");
                    }

                    if (owners[i] != owners[key])
                    {
                        owners[key].entries.Add(key);
                    }

                    arc.turns[j] = new RouteLink(key, TurnCost(arc.piece, other.piece));
                }
            }

            return ordered;
        }

        static int TurnCost(StreetGraph.Piece from, StreetGraph.Piece to)
        {
            if (Vector2.Dot(from.direction, to.direction) >= .72f)
            {
                return 0;
            }

            bool right = Vector2.Dot(Plan.Right(from.direction), to.direction) > 0;

            return right ? 22 : 51;
        }

        static void WriteDetail(BinaryWriter writer, RouteSector sector, Dictionary<string, int> names)
        {
            var named = new HashSet<int>();

            writer.Write(sector.arcs.Count);

            foreach (var arc in sector.arcs.Values)
            {
                writer.Write(arc.id);
                writer.Write(arc.way);

                if (named.Add(arc.way))
                {
                    string name = arc.piece.name ?? "";

                    if (!names.TryGetValue(name, out int code))
                    {
                        code = names.Count;
                        names.Add(name, code);
                    }

                    writer.Write(code);
                    writer.Write(arc.piece.major);
                }

                writer.Write(arc.piece.start.x);
                writer.Write(arc.piece.start.y);
                writer.Write(arc.piece.end.x);
                writer.Write(arc.piece.end.y);
                writer.Write(checked((ushort)arc.turnCount));

                foreach (var link in arc.Turns)
                {
                    writer.Write(link.to);
                    writer.Write(checked((byte)link.cost));
                }
            }
        }

        static void WriteBounds(BinaryWriter writer, RouteSector sector, DistrictFrame frame)
        {
            double west = double.PositiveInfinity;
            double east = double.NegativeInfinity;
            double south = double.PositiveInfinity;
            double north = double.NegativeInfinity;

            void Include(Vector2 point)
            {
                var projected = frame.Project(point);

                west = Math.Min(west, projected.East);
                east = Math.Max(east, projected.East);
                south = Math.Min(south, projected.North);
                north = Math.Max(north, projected.North);
            }

            foreach (var arc in sector.arcs.Values)
            {
                Include(arc.piece.start);
                Include(arc.piece.end);
            }

            const double margin = RouteAtlas.SnapDistance + .05;

            writer.Write(west - margin);
            writer.Write(south - margin);
            writer.Write(east + margin);
            writer.Write(north + margin);
        }

        static void WriteIndex(BinaryWriter writer, List<Partition> partitions, DistrictFrame frame)
        {
            var table = new RouteBakeLandmarks();

            foreach (var partition in partitions)
            {
                foreach (int id in partition.entries)
                {
                    table.Register(partition.sector.arcs[id]);
                }
            }

            writer.Write(table.Count);

            writer.Write(partitions.Count);

            foreach (var partition in partitions)
            {
                var sector = partition.sector;

                writer.Write(sector.cell.x);
                writer.Write(sector.cell.y);
                writer.Write(partition.size);
                writer.Write(partition.hash);
                WriteBounds(writer, sector, frame);
                writer.Write(partition.entries.Count);

                foreach (int id in partition.entries)
                {
                    table.WriteConnections(writer, sector, id);
                }
            }

            table.WriteCosts(writer);
        }

        internal static void Write(DistrictNetwork source, string output = Output)
        {
            var partitions = PartitionRoads(source);
            var names = new Dictionary<string, int>();

            Directory.CreateDirectory("Artifacts");

            using var stream = File.Create(output);
            using var file = new BinaryWriter(stream);
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);

            file.Write(RouteAtlas.Signature);
            file.Write(RouteAtlas.Width);

            long directory = stream.Position;

            file.Write(0L);
            file.Write(0);
            file.Write(0u);

            foreach (var partition in partitions)
            {
                buffer.SetLength(0);
                WriteDetail(writer, partition.sector, names);
                partition.size = checked((int)buffer.Length);
                partition.hash = SurfaceTiles.Checksum(buffer.GetBuffer(), partition.size);
                file.Write(buffer.GetBuffer(), 0, partition.size);
            }

            buffer.SetLength(0);
            writer.Write(source.easting);
            writer.Write(source.northing);
            writer.Write(source.rotation);

            var labels = new string[names.Count];

            foreach (var item in names)
            {
                labels[item.Value] = item.Key;
            }

            writer.Write(labels.Length);

            foreach (var name in labels)
            {
                writer.Write(name);
            }

            WriteIndex(writer, partitions, source.Frame);

            long offset = stream.Position;
            int size = checked((int)buffer.Length);

            file.Write(buffer.GetBuffer(), 0, size);
            stream.Position = directory;
            file.Write(offset);
            file.Write(size);
            file.Write(SurfaceTiles.Checksum(buffer.GetBuffer(), size));
        }
    }
}
