using System;
using UnityEngine;

namespace SeoulDrive
{
    // The long edge of the panel follows Teheran-ro (+Z). Our 2D map uses
    // Vector2(x, z), and UI coordinates have their origin at the upper left.
    internal static class ChartFrame
    {
        internal const int Width = 1212;
        internal const int Height = 618;
        internal const int MaxZoom = 4;
        const float Border = 130;

        internal static Rect Area(Rect limits, Vector2 focus, int zoom)
        {
            float aspect = (float)Width / Height;
            float span = Mathf.Max(limits.width + Border * 2, (limits.height + Border * 2) / aspect);
            float across = span / (1 << zoom);
            var size = new Vector2(across, across * aspect);
            Vector2 center = zoom == 0 ? limits.center : new Vector2(
                Mathf.Clamp(focus.x, limits.xMin, limits.xMax),
                Mathf.Clamp(focus.y, limits.yMin, limits.yMax)
            );

            return new Rect(center - size * .5f, size);
        }

        internal static Rect Radius(Vector2 center, float radius)
        {
            Vector2 half = Vector2.one * radius;

            return new Rect(center - half, half * 2);
        }

        internal static Vector2 Pixel(Rect area, Vector2 point)
        {
            var delta = point - area.min;

            return new Vector2(delta.y, -delta.x) * (Height / area.width);
        }

        internal static Vector2 Point(Rect area, Vector2 pixel)
        {
            return area.min + new Vector2(-pixel.y, pixel.x) * (area.width / Height);
        }
    }

    // A circular texture cache. World tile (x,y) always occupies the same
    // physical slot modulo the cache dimensions. No copy of retained rows,
    // even when panning back across zero in the opposite direction.
    internal sealed class ChartGrid
    {
        struct Slot
        {
            internal int x, y, band;
            internal bool loaded;
        }

        internal delegate void Upload(int x, int y, int band, int column, int row);

        readonly Slot[] slots;

        internal int Width { get; }
        internal int Height { get; }
        internal Vector2 Metres { get; private set; }

        ChartGrid(int width, int height)
        {
            Width = width;
            Height = height;
            slots = new Slot[width * height];
        }

        internal static ChartGrid Planner() => new ChartGrid(5, 9);
        internal static ChartGrid Cabin() => new ChartGrid(4, 4);

        static int Wrap(int value, int count)
        {
            int index = value % count;

            return index < 0 ? index + count : index;
        }

        internal void Cover(Rect area, int band, float metresPerPixel, Upload upload)
        {
            float span = ChartAtlas.Tile * metresPerPixel;
            int left = Mathf.FloorToInt((area.xMin - metresPerPixel) / span);
            int right = Mathf.FloorToInt((area.xMax + metresPerPixel) / span);
            int bottom = Mathf.FloorToInt((area.yMin - metresPerPixel) / span);
            int top = Mathf.FloorToInt((area.yMax + metresPerPixel) / span);

            if (right - left >= Width || top - bottom >= Height)
            {
                throw new InvalidOperationException("표시할 안내 지도 범위가 버퍼보다 큽니다.");
            }

            Metres = new Vector2(Width * span, Height * span);

            for (int y = bottom; y <= top; y++)
            {
                int row = Wrap(y, Height);

                for (int x = left; x <= right; x++)
                {
                    int column = Wrap(x, Width);
                    ref Slot slot = ref slots[row * Width + column];

                    if (slot.loaded && slot.x == x && slot.y == y && slot.band == band)
                    {
                        continue;
                    }

                    upload(x, y, band, column, row);
                    slot = new Slot { loaded = true, x = x, y = y, band = band };
                }
            }
        }

        internal Vector2 UV(Vector2 point)
        {
            return new Vector2(point.x / Metres.x, point.y / Metres.y);
        }
    }
}
