using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class MarkingChecks
    {
        static void CheckCuts(Ground ground, PaintCut[] cuts, Action<bool, string> expect)
        {
            int previous = -1;
            float end = 0;
            bool ordered = true;

            foreach (var cut in cuts)
            {
                var stripe = ground.Road.paint[cut.index];

                ordered &= stripe.id == cut.id && stripe.k != 4 && cut.last > cut.first;
                ordered &= previous < cut.index || previous == cut.index && end < cut.first;
                previous = cut.index;
                end = cut.last;
            }

            expect(ordered && cuts.Length > 500, $"Lane paint gaps at crossings and humps {cuts.Length}");

            var test = new[]
            {
                new PaintCut { first = 8, last = 8.3f },
                new PaintCut { first = 9, last = 10.6f },
            };
            int cursor = 0;
            float visible = 0;
            float from = 0;

            for (int i = 0; i < 5 && from < 3; i++)
            {
                float until = PaintCut.VisibleEnd(test, 0, ref cursor, 7.75f, ref from, 3);

                visible += Mathf.Max(0, until - from);
                from = until;
            }

            expect(from == 3 && Mathf.Abs(visible - 1.1f) < .001f,
                $"Two gaps in one dash, visible length {visible:F2}m");
        }

        static void CheckSymbols(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var sheet = SymbolSheet.Read();

            CheckCuts(ground, sheet.cuts, expect);

            var marks = sheet.symbols;
            var nearStation = new Dictionary<string, int>();
            int warnings = 0;
            int limits = 0;
            int conflicts = 0;
            int restrictions = 0;
            int offRoad = 0;

            foreach (var mark in marks)
            {
                if (!mark.Matches(ground.Streets))
                {
                    note($"Stencil {mark.id} {mark.name} conflicts with {ground.Streets.Find(mark.Centre, mark.Forward).name}");
                    conflicts++;
                }

                if (!ground.Paved(mark.Centre))
                {
                    offRoad++;
                }

                if (mark.layer == "arrow")
                {
                    nearStation.Add(mark.id, mark.k);

                    if (mark.k < 5 || mark.k == 12 || mark.k >= 16 && mark.k <= 18)
                    {
                        restrictions++;
                    }
                }

                if (mark.layer == "text" && int.TryParse(mark.name, out _))
                {
                    limits++;
                    warnings += mark.school ? 1 : 0;
                }
            }

            expect(marks.Length > 6500 && offRoad == 0 && restrictions > 600,
                $"Stencils {marks.Length}, {restrictions} restrictions, off pavement {offRoad}");
            expect(warnings > 90 && limits > 370 && conflicts == 0,
                $"Posted speeds {limits}, school warnings {warnings}, street conflicts {conflicts}");
            expect(nearStation["05-0000213046"] == 5 && nearStation["05-0000192238"] == 6 &&
                nearStation["05-0000136283"] == 10, "Yeoksam U-turn, left and right paint");
        }

        sealed class RemoteSurface : IRoadSurface
        {
            readonly Ground original;
            internal int Reads { get; private set; }

            public RemoteSurface(Ground original)
            {
                this.original = original;
            }

            public float Height(Vector2 position) => original.Height(position);
            public float Rise(Vector2 position) => original.Rise(position);

            public bool Paved(Vector2 position)
            {
                Reads++;

                return original.Paved(position);
            }
        }

        static void VerifyArrivalGeometry(
            Ground source,
            RoadMarkings marks,
            Action<bool, string> expect,
            Action<string> note)
        {
            var surface = new RemoteSurface(source);
            var target = new Ground(surface, marks, source.Circuits);
            int points = 0;
            int faults = 0;

            foreach (TrafficDensity density in Enum.GetValues(typeof(TrafficDensity)))
            {
                var direct = new Traffic(source, new Junctions(source.Road), 4083, density, streamBlocks: true);
                var loaded = new Traffic(target, new Junctions(target.Road), 4083, density, streamBlocks: true);

                expect(direct.Paths.Count == loaded.Paths.Count && loaded.Stops.Count == direct.Stops.Count &&
                    direct.Turns.Count == loaded.Turns.Count && direct.MedianTurns.Count == loaded.MedianTurns.Count,
                    $"{density} keeps all service areas and connections");

                for (int i = 0; i < direct.Paths.Count; i++)
                {
                    var a = direct.Paths[i];
                    var b = loaded.Paths[i];

                    if (a.alleyKey != b.alleyKey || a.name != b.name || a.length != b.length ||
                        a.alleyCrossing != b.alleyCrossing || a.edgeClearance != b.edgeClearance)
                    {
                        faults++;
                    }

                    for (float at = 0; at <= a.length; at += 1.5f)
                    {
                        points++;

                        if (!a.At(at).Equals(b.At(at)) || !a.Direction(at).Equals(b.Direction(at)))
                        {
                            faults++;
                        }
                    }
                }

                for (int i = 0; i < direct.Stops.Count; i++)
                {
                    var a = direct.Stops[i];
                    var b = loaded.Stops[i];

                    if (a.Shift != b.Shift || a.At != b.At || !a.Pavement.Equals(b.Pavement))
                    {
                        faults++;
                    }
                }

                foreach (var a in source.Transit.stops)
                {
                    var b = target.Transit.Stop(a.id);
                    var service = a.lines[0];
                    var original = new BusCall(source, direct.Lane(a.lane), a, service, density);
                    var copy = new BusCall(target, loaded.Lane(b.lane), b, b.lines[0], density);

                    if (!a.Curb.Equals(b.Curb) || a.Footway != b.Footway || !a.Shelter.Equals(b.Shelter) ||
                        original.travel != copy.travel || original.shift != copy.shift ||
                        a.LinePosition(25, 1, out _) != b.LinePosition(25, 1, out _))
                    {
                        faults++;
                    }
                }
            }

            note($"Departure paths {points} poses, mismatches {faults}, surface probes {surface.Reads}");
            expect(faults == 0, "Baked lane shapes, platform reaches and alley setbacks match the survey");
            expect(surface.Reads == 0, "No distant pavement measurement on departure");
        }

        static void CheckLayoutDamage(string path, Action<bool, string> expect)
        {
            string damaged = path + ".test";
            byte[] bytes = File.ReadAllBytes(path);
            bool rejected = false;

            bytes[^1] ^= 1;

            try
            {
                File.WriteAllBytes(damaged, bytes);
                RoadMarkings.Read(damaged);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            finally
            {
                File.Delete(damaged);
            }

            expect(rejected, "Reject a damaged bus pull-in offset before creating drivers");
        }

        internal static void Run(Ground source, Action<bool, string> expect, Action<string> note)
        {
            CheckSymbols(source, expect, note);
            MarkingBake.Write(source);

            var file = MarkingBake.Output;
            var marks = RoadMarkings.Read(file);

            VerifyArrivalGeometry(source, marks, expect, note);
            CheckLayoutDamage(file, expect);

            int matches = 0;
            int approaches = 0;

            foreach (var road in source.approaches)
            {
                if (road.Value.Length == 0)
                {
                    continue;
                }

                approaches++;

                if (!marks.Approaches.TryGetValue(road.Key, out var zones))
                {
                    continue;
                }

                if (zones.Length != road.Value.Length)
                {
                    continue;
                }

                int index = 0;

                while (index < zones.Length && zones[index].Equals(road.Value[index]))
                {
                    index++;
                }

                if (index == zones.Length)
                {
                    matches++;
                }
            }

            expect(approaches >= 6 && matches == approaches && matches == marks.Approaches.Count,
                "Only affected through lanes and side entries keep an approach profile");

            var indexed = marks.Lines;
            var before = new Junctions(source.Road);
            var after = new Junctions(marks.Road);
            int changed = 0;
            int checks = 0;

            expect(marks.Road.islands.Length == 0 && marks.Road.markers.Length == 0,
                "No sign or signal pole survey in the active lane file");
            expect(marks.Road.paint.Length < source.Road.paint.Length / 4 &&
                Array.TrueForAll(marks.Road.paint, line => line.k == 4),
                "Only stop lines need their survey ID in the runtime map");
            expect(marks.Road.walks.Length == source.Road.walks.Length, "Crossings kept");
            expect(before.Gates.Count == after.Gates.Count, "All stop bars reconstructed");

            for (int i = 0; i < after.Gates.Count; i++)
            {
                var a = before.Gates[i];
                var b = after.Gates[i];

                if (a.point != b.point || a.forward != b.forward || a.source != b.source ||
                    a.halfWidth != b.halfWidth || a.skew != b.skew ||
                    a.UpstreamZebra != b.UpstreamZebra || a.ExitLength != b.ExitLength)
                {
                    changed++;
                }
            }

            for (int i = 0; i < source.Road.walks.Length; i++)
            {
                var a = source.Road.walks[i];
                var b = marks.Road.walks[i];

                if (a.id != b.id || a.a.Position != b.a.Position || a.b.Position != b.b.Position)
                {
                    changed++;
                }
            }

            expect(changed == 0, $"Changed stop lines or crossings {changed}");

            var grid = Reference(source.Road.paint);
            int mismatch = 0;

            foreach (var pair in grid)
            {
                var position = ((Vector2)pair.Key + Vector2.one * .5f) * 16;
                var candidates = indexed.At(position);

                if (pair.Value.Count != candidates.Length)
                {
                    mismatch++;

                    continue;
                }

                for (int i = 0; i < pair.Value.Count; i++)
                {
                    var a = pair.Value[i];
                    var b = indexed.Stripes[candidates[i]];

                    if (a.a != b.a || a.b != b.b || a.kind != b.kind || a.solid != b.solid)
                    {
                        mismatch++;
                    }
                }
            }

            expect(grid.Count == indexed.Cells && mismatch == 0, $"Lane candidates changed {mismatch}");

            var random = new System.Random(2219);

            foreach (var stripe in indexed.Stripes)
            {
                for (int sample = 0; sample < 12; sample++)
                {
                    var direction = stripe.axis;
                    var across = Plan.Right(direction);
                    float offset = (float)(random.NextDouble() * 6 - 3);
                    var point = Vector2.Lerp(stripe.a, stripe.b, (float)random.NextDouble()) + across * offset;
                    var a = source.Lines.Measure(point, direction);
                    var b = indexed.Measure(point, direction);
                    bool original = source.Lines.Crossed(point - across, point + across, out var oldHit);
                    bool packed = indexed.Crossed(point - across, point + across, out var newHit);

                    if (a.left != b.left || a.right != b.right || original != packed ||
                        oldHit.kind != newHit.kind || oldHit.solid != newHit.solid)
                    {
                        changed++;
                    }

                    checks++;
                }
            }

            long bytes = new FileInfo(file).Length;

            expect(bytes < new FileInfo(RoadData.Source).Length / 2, $"Lane pack {bytes} bytes");
            expect(changed == 0, $"Lane width and crossing checks {changed}/{checks}");
            expect(indexed.Bytes < indexed.References * 32, "No full stripe copy per cell");
            note($"Lanes {indexed.Stripes.Length} segments, {indexed.Cells} cells, " +
                $"{indexed.References} references, {indexed.Bytes} array bytes, " +
                $"{bytes} on disk, {checks} probes, {changed} differences");
        }

        // Original per-cell insertion order. Where two marks overlap, the
        // first source stripe determines whether the crossover is permitted.
        static Dictionary<Vector2Int, List<LaneIndex.Stripe>> Reference(PaintLine[] lines)
        {
            var grid = new Dictionary<Vector2Int, List<LaneIndex.Stripe>>();

            foreach (var line in lines)
            {
                if (line.k == 4 || line.k == 12 || line.k == 15)
                {
                    continue;
                }

                for (int i = 1; i < line.p.Length; i++)
                {
                    var stripe = new LaneIndex.Stripe(line, i);
                    var min = Vector2Int.FloorToInt((Vector2.Min(stripe.a, stripe.b) - Vector2.one * 6) / 16);
                    var max = Vector2Int.FloorToInt((Vector2.Max(stripe.a, stripe.b) + Vector2.one * 6) / 16);

                    for (int x = min.x; x <= max.x; x++)
                    {
                        for (int z = min.y; z <= max.y; z++)
                        {
                            var key = new Vector2Int(x, z);

                            if (!grid.TryGetValue(key, out var group))
                            {
                                group = new List<LaneIndex.Stripe>();
                                grid.Add(key, group);
                            }

                            group.Add(stripe);
                        }
                    }
                }
            }

            return grid;
        }
    }
}
