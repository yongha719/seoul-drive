using System.IO;

namespace SeoulDrive.EditorTools
{
    internal static class BlockBake
    {
        internal const string Output = "Artifacts/Teheran.sdc";

        internal static void Write(BlockNetwork network)
        {
            Directory.CreateDirectory("Artifacts");

            using var output = new BinaryWriter(File.Create(Output));
            using var directory = new MemoryStream();
            using var entries = new BinaryWriter(directory);
            using var buffer = new MemoryStream();
            using var data = new BinaryWriter(buffer);

            output.Write(BlockAtlas.Signature);
            output.Write(network.routes.Length);
            output.BaseStream.Position += 4 + network.routes.Length * BlockAtlas.EntryBytes;

            foreach (var route in network.routes)
            {
                buffer.SetLength(0);
                data.Write(route.p.Length);
                data.Write(route.junctions.Length);
                data.Write(route.stop.station);
                data.Write(route.stop.inset);
                data.Write(route.stop.weight);
                ApproachPace.Write(data, route.humps);

                foreach (var point in route.p)
                {
                    data.Write(point.x);
                    data.Write(point.z);
                }

                foreach (float station in route.junctions)
                {
                    data.Write(station);
                }

                int size = checked((int)buffer.Length);
                uint hash = SurfaceTiles.Checksum(buffer.GetBuffer(), size);
                var page = new BlockAtlas.Page(route, output.BaseStream.Position, size, hash);

                entries.Write(page.min.x);
                entries.Write(page.min.y);
                entries.Write(page.max.x);
                entries.Write(page.max.y);
                entries.Write(page.metres);
                entries.Write(page.offset);
                entries.Write(page.bytes);
                entries.Write(page.hash);

                output.Write(buffer.GetBuffer(), 0, size);
            }

            int bytes = checked((int)directory.Length);

            output.BaseStream.Position = 8;
            output.Write(SurfaceTiles.Checksum(directory.GetBuffer(), bytes));
            output.Write(directory.GetBuffer(), 0, bytes);
        }
    }
}
