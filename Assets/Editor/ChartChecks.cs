using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class ChartChecks
    {
        internal static void ValidateSource(ChartAtlas atlas)
        {
            using var hash = SHA256.Create();
            using var source = File.OpenRead("Assets/Editor/GeometrySource/District.json");

            if (!atlas.Fingerprint.SequenceEqual(hash.ComputeHash(source)))
            {
                throw new InvalidDataException("길찾기와 지도 원본이 다릅니다. Tools/navigator.py를 실행해 주세요.");
            }
        }

        internal static void Run(Action<bool, string> expect, Action<string> note)
        {
            using var book = ChartAtlas.Open(ChartAtlas.Source);

            ValidateSource(book);

            expect(StreetSpeeds.Grade(14.99f) == FlowGrade.Slow &&
                StreetSpeeds.Grade(15) == FlowGrade.Moderate &&
                StreetSpeeds.Grade(24.99f) == FlowGrade.Moderate &&
                StreetSpeeds.Grade(25) == FlowGrade.Open, "General road speed boundaries");

            var samples = new StreetSpeeds();
            var road = new Avenue
            {
                guide = "검사 도로",
                sections = new[]
                {
                    new RoadBand { at = -300, low = -11, median = 0, high = 12 },
                    new RoadBand { at = 300, low = -9, median = 2, high = 14 },
                },
            };

            samples.Add(road, -20, true, 3);
            samples.Add(road, -44, true, 5);
            samples.Add(road, -20, false, 28);
            samples.Add(road, -32, false, 36);
            samples.Add(road, 1, true, 12);

            var east = samples.At(road, -10, true);
            var west = samples.At(road, -10, false);

            expect(east.Mean == 4 && west.Mean == 32 &&
                samples.At(road, 0, true).Count == 1 &&
                samples.At(road, 0, false).Count == 0, "Traffic bands separate sides and bins");

            var overview = ChartFrame.Area(book.Limits, book.Limits.center, 0);
            var sheet = ChartGrid.Planner();
            var cabin = ChartGrid.Cabin();
            int refresh = 0;
            int cold = 0;
            int hot = 0;
            bool matches = true;
            bool margin = true;
            bool aligned = true;
            int slots = 0;

            void Check(int x, int y, int level, int column, int row)
            {
                refresh++;
                matches &= (uint)column < sheet.Width && (uint)row < sheet.Height;
                matches &= (x - column) % sheet.Width == 0 && (y - row) % sheet.Height == 0;
                book.Read(x, y, level);
            }

            sheet.Cover(overview, 0, book.Scale(0), Check);
            cold = refresh;
            sheet.Cover(overview, 0, book.Scale(0), Check);
            hot = refresh - cold;

            expect(cold > 0 && hot == 0 && cold <= sheet.Width * sheet.Height, "No repeated chart upload");
            expect(overview.Contains(new Vector2(-944, 308)) &&
                overview.Contains(new Vector2(1085, 2300)), "Map covers the entire district");

            foreach (var corner in new[]
            {
                new Vector2(-944, 308), new Vector2(-852, 2722), new Vector2(-780, -8),
                new Vector2(1085, 2300), new Vector2(959, 3030), new Vector2(0, -334),
            })
            {
                for (int zoom = 0; zoom <= ChartFrame.MaxZoom; zoom++)
                {
                    var area = ChartFrame.Area(book.Limits, corner, zoom);
                    int level = book.Level(zoom);
                    var point = ChartFrame.Pixel(area, corner);

                    margin &= area.Contains(corner);
                    aligned &= (ChartFrame.Point(area, point) - corner).sqrMagnitude < .000001f;
                    sheet.Cover(area, level, book.Scale(level), Check);
                }
            }

            void ReadCabin(int x, int y, int level, int column, int row)
            {
                slots++;
                matches &= (uint)column < cabin.Width && (uint)row < cabin.Height;
                book.Read(x, y, level);
            }

            for (int i = -30; i <= 330; i++)
            {
                var position = new Vector2(Mathf.Sin(.05f * i) * 870, i * 10);

                cabin.Cover(ChartFrame.Radius(position, 370), 1, book.Scale(1), ReadCabin);
            }

            expect(slots > 100 && slots < 1200, $"Rolling cockpit map cache {slots}");
            expect(margin && aligned && matches, "Planner corner selection and negative tile addresses");

            int reads = book.Reads;
            bool all = true;

            for (int level = 0; level < book.Levels; level++)
            {
                var rect = book.Cells(level);

                for (int y = rect.y; y < rect.yMax; y++)
                {
                    for (int x = rect.x; x < rect.xMax; x++)
                    {
                        all &= book.Read(x, y, level);
                    }
                }
            }

            expect(all && book.Reads == reads + book.Count && book.Count > 1000,
                "Read the chart directory, decompress and verify every tile");
            expect(!book.Read(-500, -500, 0) && book.Bytes[3] == 255,
                "Outside map has an opaque neutral fill");
            note($"Map tiles {book.Count} at {book.Levels} scales, first {cold}, repeat {hot}, " +
                $"driver {slots} reads in 361 views, CPU scratch {book.BufferBytes} bytes");
        }
    }
}
