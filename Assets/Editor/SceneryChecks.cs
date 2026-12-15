using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class SceneryChecks
    {
        internal static void Verify(
            SceneryCatalog catalog,
            List<SceneryPage> all,
            List<ShelterStamp> stops,
            SceneryRegion[] regions)
        {
            if (catalog.OpenCount != 0 || catalog.CachedPages != 0 || catalog.LoadedGroups != 0 ||
                all.Count != catalog.Count || new HashSet<SceneryPage>(all).Count != all.Count ||
                !stops.Select(s => s.id).OrderBy(id => id).SequenceEqual(Enumerable.Range(0, stops.Count)))
            {
                throw new InvalidDataException("지역 파일을 열기 전 목록 또는 지역 간 중복 오류");
            }

            if (all.Any(page => page.Range < SceneryStream.MinimumRange))
            {
                throw new InvalidDataException("필수 영역 안으로 들어오기 전에 읽을 여유가 없는 배경입니다.");
            }

            var first = all.GroupBy(page => page.source).Select(group => group.Min(p => p.offset));

            if (first.Count() < 2 || first.Distinct().Count() != 1)
            {
                throw new InvalidDataException("같은 위치에 있는 서로 다른 지역의 첫 블록을 검사할 수 없습니다.");
            }

            var pages = new List<SceneryPage>();
            var nearby = new List<ShelterStamp>();
            int peak = 0;
            int inspected = 0;

            void Visit(Vector2 eye)
            {
                catalog.Query(eye, pages, nearby);

                var expected = all.Where(p => p.DistanceSquared(eye) <= p.Range * p.Range);
                var exhaustive = new HashSet<SceneryPage>(expected);
                var stopsHere = stops.Where(stop => stop.Near(eye)).Select(stop => stop.id);

                if (exhaustive.Count != pages.Count || !exhaustive.SetEquals(pages) ||
                    !nearby.Select(stop => stop.id).SequenceEqual(stopsHere.OrderBy(id => id)))
                {
                    throw new InvalidDataException($"지역 경계에서 배경이나 승객 누락 {eye}");
                }

                peak = Math.Max(peak, pages.Count);
                inspected++;
            }

            for (int i = -100; i < 2950; i += 37)
            {
                Visit(new Vector2(i % 2 == 0 ? 0 : 475, i));
            }

            foreach (var region in regions)
            {
                double e = region.key.x * SceneryRegion.Width;
                double n = region.key.y * SceneryRegion.Width;

                foreach (var metres in new[] { -.25f, .25f })
                {
                    Visit(catalog.Frame.Local(new ProjectedPoint(e + metres, n + metres)));
                    Visit(catalog.Frame.Local(new ProjectedPoint(e + metres, n + 384)));
                    Visit(catalog.Frame.Local(new ProjectedPoint(e + 384, n + metres)));
                }
            }

            foreach (var stop in stops)
            {
                Visit(stop.center);
            }

            Vector2 focus = new Vector2(9, 1430);

            Visit(focus);

            var original = new HashSet<SceneryPage>(pages);

            using var files = new SceneryFiles(3);
            var requests = pages.GroupBy(p => p.source).Take(6).Select(g => g.First()).ToArray();

            // A worker can start before a jump and finish after the directory
            // has been released. The payload still belongs to the old region.
            var pending = requests.Select(p => Task.Run(() => ReadHash(files, p))).ToArray();

            Visit(new Vector2(-20000, -20000));

            if (pages.Count != 0 || catalog.CachedPages != 0 || catalog.LoadedSectors != 0 ||
                catalog.OpenCount != 0 || catalog.LoadedGroups != 0)
            {
                throw new InvalidDataException("이동한 뒤에도 사용하지 않는 지역 파일이 열려 있습니다.");
            }

            for (int i = 0; i < requests.Length; i++)
            {
                if (pending[i].GetAwaiter().GetResult() != ReadHash(files, requests[i]))
                {
                    throw new InvalidDataException("지역을 반납하는 동안 압축 블록이 바뀌었습니다.");
                }
            }

            Visit(focus);

            if (requests.Length < 2 || files.Retained > 3 || !original.SetEquals(pages) ||
                catalog.CachedPages < pages.Count || catalog.CachedPages >= all.Count ||
                catalog.LastVisited > catalog.CachedPages || catalog.OpenCount >= regions.Length)
            {
                throw new InvalidDataException("다시 불러온 지도 블록, 지역 수 또는 캐시 크기 오류");
            }

            CheckDamage(catalog, regions, requests[0]);
            CheckScale(catalog, regions, focus, original);

            Debug.Log($"Seoul Drive geography {inspected} samples, resident peak {peak}, " +
                $"{catalog.OpenCount}/{regions.Length} regions, {catalog.LoadedGroups} local groups, " +
                $"{catalog.CachedPages} cached, {catalog.LastVisited} visited, {original.Count} returned");
        }

        static uint ReadHash(SceneryFiles files, SceneryPage page)
        {
            byte[] bytes = page.Read(files);

            try
            {
                return SurfaceTiles.Checksum(bytes, page.bytes);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }

        static void ExpectDamage(Action read, string location)
        {
            try
            {
                read();
            }
            catch (InvalidDataException)
            {
                return;
            }

            throw new InvalidDataException($"손상된 지도를 읽었습니다. {location}");
        }

        static void CheckDamage(SceneryCatalog catalog, SceneryRegion[] regions, SceneryPage page)
        {
            const string badCatalog = "Artifacts/bad-catalog.sdr";
            const string badBlock = "Artifacts/bad-block.sdg";
            var directory = File.ReadAllBytes(SceneryBake.Output);

            directory[16] ^= 1;
            File.WriteAllBytes(badCatalog, directory);

            ExpectDamage(() =>
            {
                using var copy = SceneryCatalog.Open(badCatalog);
            }, "상위 목차");

            ExpectDamage(() =>
            {
                using var copy = SceneryIndex.Open(catalog.Source(regions[1]), regions[0]);
            }, "다른 지역 파일");

            var payload = new byte[page.compressed];

            using (var source = File.OpenRead(page.source))
            {
                source.Position = page.offset;
                SceneryFiles.ReadFully(source, payload, payload.Length);
            }

            payload[payload.Length / 2] ^= 1;
            File.WriteAllBytes(badBlock, payload);

            using var files = new SceneryFiles(1);
            var broken = new SceneryPage
            {
                name = page.name,
                source = badBlock,
                compressed = page.compressed,
                bytes = page.bytes,
                checksum = page.checksum,
            };

            ExpectDamage(() => ReadHash(files, broken), "압축 데이터");
        }

        static void CheckScale(
            SceneryCatalog catalog,
            SceneryRegion[] regions,
            Vector2 focus,
            HashSet<SceneryPage> original)
        {
            var copies = new List<SceneryRegion>();
            var visible = new List<SceneryPage>();
            var records = new List<string>
            {
                "districts,pages,sectors,visited,cached,resident,bytes,regions,open,groups,active,header,catalog,localDirectory"
            };

            for (int district = 0; district < 1000; district++)
            {
                var shift = new Vector2Int(district % 32 * 16, district / 32 * 16);
                var origin = catalog.Frame;
                var offset = origin.Local(new ProjectedPoint(
                    origin.East + shift.x * SceneryRegion.Width,
                    origin.North + shift.y * SceneryRegion.Width
                ));

                foreach (var region in regions)
                {
                    copies.Add(new SceneryRegion
                    {
                        key = region.key + shift,
                        min = region.min + offset,
                        max = region.max + offset,
                        count = region.count,
                        sectors = region.sectors,
                        bytes = region.bytes,
                        length = region.length,
                        checksum = region.checksum,
                    });
                }

                if (district != 0 && district != 9 && district != 99 && district != 999)
                {
                    continue;
                }

                // Only the remote catalogue records are synthetic. All files
                // touched by this query must be genuine, independent regions.
                string path = $"Artifacts/layout-{district + 1}.sdr";

                SceneryBake.WriteCatalog(path, origin, catalog.Reach, copies);

                using var copy = SceneryCatalog.Open(path);

                if (copy.OpenCount != 0 || copy.CachedPages != 0 || copy.LoadedGroups != 0)
                {
                    throw new InvalidDataException("시작 시 원거리 목차를 미리 펼쳤습니다.");
                }

                copy.Query(focus, visible);

                if (visible.Count != original.Count || !original.SetEquals(visible) ||
                    copy.OpenCount != catalog.OpenCount || copy.LoadedGroups != catalog.LoadedGroups ||
                    copy.LastVisited != catalog.LastVisited || copy.CachedPages != catalog.CachedPages ||
                    copy.LocalBytes != catalog.LocalBytes || copy.Count != catalog.Count * (district + 1))
                {
                    throw new InvalidOperationException("원거리 지역이 현재 위치의 조회량에 영향을 줍니다.");
                }

                records.Add(
                    $"{district + 1},{copy.Count},{copy.SectorCount},{copy.LastVisited},{copy.CachedPages}," +
                    $"{visible.Count},{visible.Sum(p => (long)p.bytes)},{copies.Count},{copy.OpenCount}," +
                    $"{copy.GroupCount},{copy.LoadedGroups},{copy.HeaderBytes},{new FileInfo(path).Length},{copy.LocalBytes}"
                );
            }

            File.WriteAllLines("Artifacts/scenery.csv", records);
            Debug.Log($"Seoul Drive 1000 district catalog {records.Last()}");
        }
    }
}
