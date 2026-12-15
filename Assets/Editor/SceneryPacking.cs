using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal sealed partial class SceneryBake
    {
        sealed class Partition
        {
            internal readonly List<SceneryPage> pages = new List<SceneryPage>();
            internal readonly List<ShelterStamp> shelters = new List<ShelterStamp>();
            internal readonly SceneryRegion region = new SceneryRegion
            {
                min = Vector2.positiveInfinity,
                max = Vector2.negativeInfinity,
            };

            internal void Cover(Vector2 point, Vector2 radius)
            {
                region.min = Vector2.Min(region.min, point - radius);
                region.max = Vector2.Max(region.max, point + radius);
            }
        }

        void Publish(List<(Vector2 center, Vector2 direction)> stops)
        {
            var network = DistrictNetwork.Load();
            var frame = network.Frame;
            var sections = new Dictionary<Vector2Int, Partition>();
            string directory = Path.Combine(Path.GetDirectoryName(Output), SceneryCatalog.Folder);
            float reach = ShelterStamp.Radius;

            Partition Owner(Vector2 center)
            {
                Vector2Int key = frame.Project(center).Cell(SceneryRegion.Width);

                if (!sections.TryGetValue(key, out var partition))
                {
                    partition = new Partition();
                    partition.region.key = key;
                    sections.Add(key, partition);
                }

                return partition;
            }

            foreach (var page in pages)
            {
                var center = page.bounds.center.Xz();
                var half = page.bounds.extents.Xz();
                var partition = Owner(center);

                partition.Cover(center, half + Vector2.one * page.Range);
                partition.pages.Add(page);
                reach = Mathf.Max(reach, page.Range + half.magnitude);
            }

            for (int i = 0; i < stops.Count; i++)
            {
                var (center, direction) = stops[i];
                var partition = Owner(center);

                partition.Cover(center, Vector2.one * ShelterStamp.Radius);
                partition.shelters.Add(new ShelterStamp(i, center, direction));
            }

            Directory.CreateDirectory(directory);
            file.Flush();

            var result = new List<SceneryRegion>();

            foreach (var partition in sections.Values)
            {
                var region = partition.region;
                var path = Path.Combine(directory, SceneryRegion.Name(region.key));

                WriteRegion(path, frame, partition);
                result.Add(region);
            }

            WriteCatalog(Output, frame, Mathf.CeilToInt(reach) + 1, result);
        }

        static uint Checksum(MemoryStream buffer)
        {
            return SurfaceTiles.Checksum(buffer.GetBuffer(), checked((int)buffer.Length));
        }

        void WriteRegion(string path, DistrictFrame frame, Partition partition)
        {
            var region = partition.region;
            var items = partition.pages;
            var materials = items.SelectMany(page => page.keys ?? Array.Empty<string>())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();
            var slots = new Dictionary<string, ushort>(StringComparer.Ordinal);

            for (int i = 0; i < materials.Length; i++)
            {
                slots.Add(materials[i], checked((ushort)i));
            }

            using var output = File.Create(path);
            using var writer = new BinaryWriter(output);

            writer.Write(SceneryIndex.Signature);
            writer.Write(region.key.x);
            writer.Write(region.key.y);
            writer.Write(0L);

            foreach (var page in items)
            {
                CopyPage(output, page);
            }

            long geometryEnd = output.Position;
            var sectors = new List<ScenerySector>();
            var groups = items.GroupBy(page => (
                cell: frame.Project(page.bounds.center.Xz()).Cell(SceneryIndex.Cell),
                band: page.Range
            ));

            using var buffer = new MemoryStream();
            using var data = new BinaryWriter(buffer);

            foreach (var group in groups)
            {
                var sector = new ScenerySector
                {
                    bounds = group.First().bounds,
                    range = group.Key.band,
                    count = group.Count(),
                    bytes = group.Sum(page => (long)page.Size()),
                    offset = output.Position,
                };

                buffer.SetLength(0);

                foreach (SceneryPage page in group)
                {
                    sector.bounds.Encapsulate(page.bounds);
                    WritePage(data, page, slots);
                }

                data.Flush();
                buffer.WriteTo(output);
                sector.checksum = Checksum(buffer);
                sector.length = checked((int)buffer.Length);
                sectors.Add(sector);
            }

            long directory = output.Position;

            buffer.SetLength(0);
            data.Write(geometryEnd);
            data.Write(materials.Length);

            foreach (string material in materials)
            {
                data.Write(material);
            }

            data.Write(partition.shelters.Count);

            foreach (var stop in partition.shelters)
            {
                data.Write(stop.id);
                data.Write(stop.center.x);
                data.Write(stop.center.y);
                data.Write(stop.direction.x);
                data.Write(stop.direction.y);
            }

            data.Write(sectors.Count);

            foreach (var sector in sectors)
            {
                WriteVector(data, sector.bounds.center);
                WriteVector(data, sector.bounds.size);
                data.Write(sector.range);
                data.Write(sector.count);
                data.Write(sector.bytes);
                data.Write(sector.offset);
                data.Write(sector.length);
                data.Write(sector.checksum);
            }

            data.Flush();
            buffer.WriteTo(output);
            region.length = output.Position;
            region.checksum = Checksum(buffer);
            region.count = items.Count;
            region.sectors = sectors.Count;
            region.bytes = sectors.Sum(s => s.bytes);
            output.Position = 12;
            writer.Write(directory);
        }

        // Compression happens once, while the mesh is still being generated.
        // Reorder from the temporary file one block at a time.
        void CopyPage(Stream output, SceneryPage page)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(page.compressed);

            try
            {
                file.Position = page.offset;
                SceneryFiles.ReadFully(file, buffer, page.compressed);
                page.offset = output.Position;
                page.checksum = SurfaceTiles.Checksum(buffer, page.compressed);
                output.Write(buffer, 0, page.compressed);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        internal static void WriteCatalog(
            string path,
            DistrictFrame frame,
            int reach,
            List<SceneryRegion> regions)
        {
            var groups = regions.GroupBy(region => SceneryCatalog.GroupKey(region.key))
                .OrderBy(group => group.Key.y)
                .ThenBy(group => group.Key.x)
                .ToArray();

            using var header = new MemoryStream();
            using var directory = new BinaryWriter(header);
            using var output = File.Create(path);
            using var writer = new BinaryWriter(output);
            using var buffer = new MemoryStream();
            using var data = new BinaryWriter(buffer);
            const int fixedBytes = 48;
            const int perGroup = 16;
            int length = fixedBytes + perGroup * groups.Length;

            output.Position = 12 + length;
            directory.Write(5186);
            directory.Write(frame.East);
            directory.Write(frame.North);
            directory.Write(frame.Angle);
            directory.Write(reach);
            directory.Write(regions.Sum(region => region.count));
            directory.Write(regions.Sum(region => region.sectors));
            directory.Write(regions.Count);
            directory.Write(groups.Length);

            foreach (var group in groups)
            {
                buffer.SetLength(0);

                foreach (var region in group.OrderBy(r => r.key.y).ThenBy(r => r.key.x))
                {
                    data.Write(region.key.x);
                    data.Write(region.key.y);
                    data.Write(region.min.x);
                    data.Write(region.min.y);
                    data.Write(region.max.x);
                    data.Write(region.max.y);
                    data.Write(region.count);
                    data.Write(region.sectors);
                    data.Write(region.bytes);
                    data.Write(region.length);
                    data.Write(region.checksum);
                }

                data.Flush();

                if (buffer.Length != group.Count() * SceneryRegion.RecordBytes)
                {
                    throw new InvalidDataException("지역별 레코드 크기 오류");
                }

                buffer.WriteTo(output);
                directory.Write(group.Key.x);
                directory.Write(group.Key.y);
                directory.Write(group.Count());
                directory.Write(Checksum(buffer));
            }

            directory.Flush();

            if (length != header.Length)
            {
                throw new InvalidDataException("지도 헤더 크기 오류");
            }

            output.Position = 0;
            writer.Write(SceneryCatalog.Signature);
            writer.Write(length);
            writer.Write(Checksum(header));
            header.WriteTo(output);
        }

        internal static void Install(string target)
        {
            using var source = SceneryCatalog.Open(Output);
            string directory = Path.Combine(Path.GetDirectoryName(target), SceneryCatalog.Folder);

            Directory.CreateDirectory(directory);

            foreach (var region in source.Regions)
            {
                string file = Path.Combine(directory, SceneryRegion.Name(region.key));

                File.Copy(source.Source(region), file, true);
            }

            File.Copy(Output, target, true);
        }
    }
}
