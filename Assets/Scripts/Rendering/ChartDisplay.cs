using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SeoulDrive
{
    // A staging tile is the only CPU-readable texture. The repeating UVs
    // of the two GPU sheets address the rolling windows in ChartGrid.
    internal sealed class ChartDisplay : IDisposable
    {
        const int Tile = ChartAtlas.Tile;
        readonly ChartAtlas book;
        readonly Texture2D transfer;
        readonly ChartGrid grid;
        readonly ChartGrid.Upload copy;

        internal Texture2D Image { get; }
        internal Rect Limits => book.Limits;
        internal int Uploads { get; private set; }
        internal int Slots => grid.Width * grid.Height;
        internal int PeakUpdates { get; private set; }

        internal ChartDisplay(ChartAtlas book, ChartGrid grid, string label)
        {
            this.book = book;
            this.grid = grid;
            copy = Upload;

            transfer = new Texture2D(Tile, Tile, TextureFormat.RGBA32, false)
            {
                name = label + " · 전송",
            };
            Image = new Texture2D(
                Tile * grid.Width, Tile * grid.Height, TextureFormat.RGBA32, false
            )
            {
                name = label,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat,
            };

            Image.Apply(false, true);
        }

        void Upload(int x, int y, int level, int column, int row)
        {
            book.Read(x, y, level);
            transfer.LoadRawTextureData(book.Bytes);
            transfer.Apply(false, false);
            Graphics.CopyTexture(
                transfer, 0, 0, 0, 0, Tile, Tile,
                Image, 0, 0, column * Tile, row * Tile
            );
            Uploads++;
        }

        internal Rect Focus(Rect area, int zoom)
        {
            int level = book.Level(zoom);
            int prior = Uploads;

            grid.Cover(area, level, book.Scale(level), copy);
            PeakUpdates = Math.Max(PeakUpdates, Uploads - prior);

            return new Rect(grid.UV(area.min), grid.UV(area.size));
        }

        internal Vector2 UV(Vector2 point) => grid.UV(point);

        public void Dispose()
        {
            Object.Destroy(transfer);
            Object.Destroy(Image);
        }
    }

    internal sealed class DriverCharts : IDisposable
    {
        readonly ChartAtlas book;
        ChartDisplay map;

        internal ChartDisplay Cabin { get; }
        internal ChartDisplay Planner => map ??= new ChartDisplay(book, ChartGrid.Planner(), "주행 지도");
        internal int Reads => book.Reads;

        internal DriverCharts()
        {
            string path = Application.isEditor
                ? ChartAtlas.Source
                : Path.Combine(Application.streamingAssetsPath, ChartAtlas.FileName);

            book = ChartAtlas.Open(path);
            Cabin = new ChartDisplay(book, ChartGrid.Cabin(), "차내 안내");
        }

        public void Dispose()
        {
            Cabin.Dispose();
            map?.Dispose();
            book.Dispose();
        }
    }
}
