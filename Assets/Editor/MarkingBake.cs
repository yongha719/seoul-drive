using System;
using System.IO;

namespace SeoulDrive.EditorTools
{
    internal static class MarkingBake
    {
        internal const string Output = "Artifacts/Teheran.sdm";

        internal static void Write(Ground ground)
        {
            var source = ground.Road;

            // Build approach profiles from exactly the paths used for this district.
            var traffic = new Traffic(ground, new Junctions(source), streamBlocks: true);

            if (ground.Layout != null || traffic.Turns.Count != ground.Guides.turns.Length ||
                traffic.MedianTurns.Count != ground.Guides.reversals.Length ||
                traffic.Paths.Count != ground.Guides.pairs.Length * 2 + ground.Guides.entries.Length)
            {
                throw new InvalidDataException("모든 회전과 진입로를 원본 노면에서 먼저 확인해야 합니다.");
            }

            var stops = Array.FindAll(source.paint, line => line.k == 4);
            var lanes = new LaneIndex(source.paint);

            Directory.CreateDirectory("Artifacts");

            using var file = new BinaryWriter(File.Create(Output));

            file.Write(RoadMarkings.Signature);
            file.Write(stops.Length);
            file.Write(source.walks.Length);

            foreach (var line in stops)
            {
                file.Write(line.id);
                Point(file, line.p[0]);
                Point(file, line.p[^1]);
            }

            foreach (var walk in source.walks)
            {
                file.Write(walk.id);
                Point(file, walk.a);
                Point(file, walk.b);
            }

            file.Write(lanes.Stripes.Length);

            foreach (var stripe in lanes.Stripes)
            {
                file.Write(stripe.a.x);
                file.Write(stripe.a.y);
                file.Write(stripe.b.x);
                file.Write(stripe.b.y);
                file.Write(checked((byte)stripe.kind));
                file.Write(stripe.solid);
            }

            file.Write(lanes.Pages.Count);

            foreach (var pair in lanes.Pages)
            {
                var page = pair.Value;

                file.Write(pair.Key.x);
                file.Write(pair.Key.y);

                for (int i = 1; i <= LaneIndex.CellsPerPage; i++)
                {
                    file.Write(checked((ushort)(page.start[i] - page.start[i - 1])));
                }

                foreach (int index in page.indices)
                {
                    file.Write(index);
                }
            }

            int count = 0;

            foreach (var entry in ground.approaches)
            {
                if (entry.Value.Length > 0)
                {
                    count++;
                }
            }

            file.Write(count);

            foreach (var entry in ground.approaches)
            {
                if (entry.Value.Length > 0)
                {
                    file.Write(entry.Key);
                    ApproachPace.Write(file, entry.Value);
                }
            }

            WriteLayout(file, ground, traffic);
        }

        static void WriteLayout(BinaryWriter file, Ground ground, Traffic traffic)
        {
            using var stream = new MemoryStream();
            using var data = new BinaryWriter(stream);

            data.Write(RoadLayout.SourceVersion());
            data.Write(traffic.Paths.Count);

            foreach (var path in traffic.Paths)
            {
                data.Write(path.alleyKey ?? path.name);
                data.Write(path.Samples.Length);

                foreach (float offset in path.Samples)
                {
                    data.Write(offset);
                }

                data.Write(path.entry != null);

                if (path.entry != null)
                {
                    data.Write(path.edgeClearance);
                }
            }

            data.Write(traffic.Stops.Count);

            foreach (var stop in traffic.Stops)
            {
                data.Write(stop.Width);
            }

            // Measure each stop once, including lines that do not operate
            // in the population used by the baker.
            data.Write(ground.Transit.stops.Length);

            foreach (var station in ground.Transit.stops)
            {
                var lane = traffic.Lane(station.lane);
                var call = new BusCall(ground, lane, station, station.lines[0], TrafficDensity.Normal);

                data.Write(station.id);
                data.Write(station.Curb.x);
                data.Write(station.Curb.y);
                data.Write(station.Footway);
                data.Write(station.QueueLength);
                data.Write(call.shift);
            }

            data.Flush();

            int length = checked((int)stream.Length);
            byte[] bytes = stream.GetBuffer();

            file.Write(length);
            file.Write(SurfaceTiles.Checksum(bytes, length));
            file.Write(bytes, 0, length);
        }

        static void Point(BinaryWriter file, MapPoint point)
        {
            file.Write(point.x);
            file.Write(point.z);
        }
    }
}
