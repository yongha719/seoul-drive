using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        static int CountRenderers()
        {
            return UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                FindObjectsInactive.Include
            ).Length;
        }

        // Rendering stress only. Move the camera several metres per frame,
        // much faster than the player. Physics is measured separately.
        IEnumerator TraverseDistrict()
        {
            const int leg = 900;
            const int frames = 2 * leg;
            const float stride = 3;
            var upload = new double[frames];
            var elapsed = new double[frames];
            string output = Path.Combine(Application.dataPath, "..", "Checks");

            Directory.CreateDirectory(output);
            ui.Hide();

            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-driveUncapped") >= 0)
            {
                Application.targetFrameRate = -1;
            }

            view.HideInterior();
            daylight.Eye.fieldOfView = 58;
            scenery.Focus(new Vector2(8, 26), true);

            int maxBacklog = 0;
            int misses = 0;

            var trees = scenery.Trees;
            var records = new string[frames + 1];

            records[0] = "frame,z,loaded,bytes,pending,uploaded,evicted,mainMs,frameMs,cached,sectors,trees,crowns,fine,calls,treeMs,regions,directoryBytes";

            // Object enumeration is deliberately outside the timed loop.
            int initialRenderers = CountRenderers();

            for (int i = -36; i < frames; i++)
            {
                int step = i < 0 ? 0 : i < leg ? i : frames - 1 - i;
                var point = new Vector2(i < leg ? 8 : -8, 26 + step * stride);
                double start = Time.realtimeSinceStartupAsDouble;

                scenery.Focus(point);
                signals.UpdateAt(sim.Clock + step / 60f, sim.Traffic.Density);

                double cost = (Time.realtimeSinceStartupAsDouble - start) * 1000;

                if (i >= 0 && i % 4 == 0 && !scenery.ReadyNear(point, SceneryStream.ReadyRadius))
                {
                    misses++;
                }

                maxBacklog = Mathf.Max(maxBacklog, scenery.Pending);
                daylight.Eye.transform.SetPositionAndRotation(
                    ground.At(point, 2.4f), Quaternion.Euler(4, i < leg ? 0 : 180, 0)
                );
                double treeStart = Time.realtimeSinceStartupAsDouble;

                trees.Draw(daylight, view);

                double treeCost = (Time.realtimeSinceStartupAsDouble - treeStart) * 1000;

                daylight.Eye.Render();

                yield return null;

                if (i >= 0)
                {
                    upload[i] = cost;
                    elapsed[i] = (Time.realtimeSinceStartupAsDouble - start) * 1000;
                    records[i + 1] = string.Format(
                        CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6},{7:F3},{8:F3},{9},{10},{11},{12},{13},{14},{15:F3},{16},{17}",
                        i, point.y, scenery.Loaded, scenery.ResidentBytes, scenery.Pending,
                        scenery.Uploads, scenery.Evicted, upload[i], elapsed[i],
                        scenery.CachedPages, scenery.LoadedSectors,
                        trees.Resident, trees.Submitted, trees.Detailed, trees.Calls, treeCost,
                        scenery.OpenRegions, scenery.DirectoryBytes
                    );
                }
            }

            int endRenderers = CountRenderers();
            Debug.Log($"Seoul Drive traversal limit {Application.targetFrameRate}, " +
                $"renderers (incl. disabled) {initialRenderers} at start, {endRenderers} on return, " +
                $"Unity allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()} bytes");
            File.WriteAllLines(Path.Combine(output, "traversal.csv"), records);
            Array.Sort(upload);
            Array.Sort(elapsed);

            Debug.Log($"Seoul Drive traversal {frames} frames, {stride} m/frame, " +
                $"peak {scenery.PeakCount}/{scenery.Total} pages, {scenery.PeakBytes} bytes, " +
                $"descriptors peak {scenery.PeakCached}, {scenery.SectorCount} sectors, " +
                $"regions peak {scenery.PeakRegions}/{scenery.RegionCount}, " +
                $"loaded {scenery.Uploads}, released {scenery.Evicted}, max queue {maxBacklog}, holes {misses}, " +
                $"stream CPU p95 {upload[frames * 95 / 100]:F3} ms, p99 {upload[frames * 99 / 100]:F3} ms, " +
                $"max {upload[^1]:F3} ms, total frame p95 {elapsed[frames * 95 / 100]:F2} ms");

            CheckGrove();

            if (misses != 0 || scenery.Evicted < 100 || scenery.PeakCount >= scenery.Total ||
                scenery.PeakCached >= scenery.Total || scenery.Uploads - scenery.Evicted != scenery.Loaded)
            {
                throw new InvalidOperationException("지도 로딩·해제 검사 실패");
            }
        }

        void CheckGrove()
        {
            var trees = scenery.Trees;

            Debug.Log($"Seoul Drive trees peak {trees.Peak}, submitted {trees.PeakSubmitted}, " +
                $"loaded {trees.Loaded}, released {trees.Released}, " +
                $"peak {trees.PeakCalls} batches, {trees.MeshCount} meshes");

            if (trees.Released == 0 || trees.Loaded - trees.Released != trees.Resident ||
                trees.Submitted > trees.Resident || trees.PeakSubmitted <= 0 ||
                trees.PeakCalls == 0 || trees.PeakCalls >= trees.PeakSubmitted ||
                trees.MeshCount != 2 * Planting.Varieties || !trees.SawBothLevels)
            {
                throw new InvalidOperationException("수목의 원근 전환·묶음 표시·구역 회수 검사 실패");
            }
        }
    }
}
