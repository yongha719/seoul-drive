using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed class SceneryStream : IDisposable
    {
        internal const int ReadyRadius = 215;
        const float RefreshMetres = 20;
        // Allow one search interval, then 28 frames of file reads at
        // 3 m/frame. Short pages used to enter the check radius first.
        internal const float MinimumRange = ReadyRadius + RefreshMetres + 28 * 3;
        const float RetainMetres = 104;
        const double FrameBudgetMs = 1.35;
        const int Workers = 3;

        readonly SceneryCatalog index;
        readonly SceneryFiles files = new SceneryFiles(Workers);
        readonly Transform root;
        readonly Surfaces surfaces;
        readonly Lettering lettering;
        internal List<StationRoute> Stations { get; } = new List<StationRoute>();

        internal StreetLighting Emitters { get; } = new StreetLighting();
        internal GroveDisplay Trees { get; }
        readonly LampDisplay lamps;
        readonly Dictionary<SceneryPage, SceneryView> resident = new Dictionary<SceneryPage, SceneryView>();
        readonly List<SceneryPage> wanted = new List<SceneryPage>();
        readonly List<SceneryPage> evictions = new List<SceneryPage>();
        readonly List<SceneryPage> queue = new List<SceneryPage>();
        readonly Dictionary<SceneryPage, Task<byte[]>> reading = new Dictionary<SceneryPage, Task<byte[]>>();
        readonly Comparison<SceneryPage> byDistance;
        Vector2 focus;
        bool started;
        int cursor;

        internal List<ShelterStamp> Stops { get; } = new List<ShelterStamp>();
        internal int OpenRegions => index.OpenCount;
        internal int RegionCount => index.RegionCount;
        internal int PeakRegions => index.PeakRegions;
        internal long DirectoryBytes => index.LocalBytes + index.HeaderBytes;
        internal int Total => index.Count;
        internal int CachedPages => index.CachedPages;
        internal int LoadedSectors => index.LoadedSectors;
        internal int SectorCount => index.SectorCount;
        internal int PeakCached { get; private set; }
        internal int Loaded => resident.Count;
        internal int Pending => queue.Count - cursor + reading.Count + evictions.Count;
        internal int Uploads { get; private set; }
        internal int Evicted { get; private set; }
        internal long ResidentBytes { get; private set; }
        internal long PeakBytes { get; private set; }
        internal int PeakCount { get; private set; }

        internal SceneryStream(
            string archive, Ground ground, Transform root,
            Surfaces surfaces, Lettering lettering, LampDisplay lamps)
        {
            index = SceneryCatalog.Open(archive);
            this.root = root;
            this.lamps = lamps;
            this.surfaces = surfaces;
            this.lettering = lettering;
            byDistance = Compare;

            // The same recipes as the baker populate the shared material cache.
            _ = new Skyline(ground, surfaces, lettering);
            Trees = new GroveDisplay(new Planting(ground, surfaces, root));
        }

        int Compare(SceneryPage a, SceneryPage b)
        {
            return a.DistanceSquared(focus).CompareTo(b.DistanceSquared(focus));
        }

        void Schedule(Vector2 eye)
        {
            focus = eye;
            started = true;
            queue.Clear();
            evictions.Clear();
            cursor = 0;

            foreach (SceneryPage page in resident.Keys)
            {
                float outer = page.Range + RetainMetres;

                if (page.DistanceSquared(eye) > outer * outer)
                {
                    evictions.Add(page);
                }
            }

            index.Query(eye, wanted, Stops);
            PeakCached = Math.Max(PeakCached, CachedPages);

            foreach (SceneryPage page in wanted)
            {
                if (!resident.ContainsKey(page) && !reading.ContainsKey(page))
                {
                    queue.Add(page);
                }
            }

            queue.Sort(byDistance);
        }

        void RetireOne()
        {
            int last = evictions.Count - 1;
            SceneryPage old = evictions[last];

            evictions.RemoveAt(last);
            resident[old].Retire(Trees, lamps, Stations, Emitters);
            resident.Remove(old);
            ResidentBytes -= old.bytes;
            Evicted++;
        }

        void StartReads()
        {
            while (cursor < queue.Count && reading.Count < Workers)
            {
                var page = queue[cursor++];

                reading.Add(page, Task.Run(() => page.Read(files)));
            }
        }

        bool CompleteOne(bool wait, bool discard = false)
        {
            SceneryPage ready = null;

            foreach (var item in reading)
            {
                if (item.Value.IsCompleted)
                {
                    ready = item.Key;

                    break;
                }

                if (wait && ready == null)
                {
                    ready = item.Key;
                }
            }

            if (ready == null)
            {
                return false;
            }

            Task<byte[]> job = reading[ready];

            reading.Remove(ready);

            byte[] data = job.GetAwaiter().GetResult();

            try
            {
                if (discard || ready.DistanceSquared(focus) > ready.Range * ready.Range)
                {
                    return true;
                }

                var view = new SceneryView();

                view.Display(ready, data, root, Trees, surfaces, lettering, lamps, Stations, Emitters);
                resident.Add(ready, view);
                ResidentBytes += ready.bytes;
                PeakBytes = Math.Max(PeakBytes, ResidentBytes);
                PeakCount = Math.Max(PeakCount, Loaded);
                Uploads++;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(data);
            }

            return true;
        }

        internal void Focus(Vector2 eye, bool settle = false)
        {
            float distance = (eye - focus).sqrMagnitude;
            bool jump = !started || distance > 126 * 126;
            bool flush = settle || jump;

            if (jump || distance >= RefreshMetres * RefreshMetres || settle && distance > .1f)
            {
                Schedule(eye);
            }

            Pump(flush, FrameBudgetMs);
        }

        // While the driver is choosing a new start, never synchronously
        // flush a whole district just because the camera has teleported.
        internal void BeginDeparture(Vector2 eye)
        {
            Schedule(eye);
            StartReads();
        }

        internal void LoadDeparture(double budgetMs)
        {
            Pump(false, budgetMs);
        }

        void Pump(bool flush, double budgetMs)
        {
            long start = Stopwatch.GetTimestamp();

            while (Pending > 0)
            {
                StartReads();

                if (evictions.Count != 0)
                {
                    RetireOne();
                }
                else if (!CompleteOne(flush))
                {
                    break;
                }

                // A page is indivisible. Stop between uploads, never while the
                // renderer is using a partially copied index or vertex buffer.
                if (!flush && Stopwatch.GetTimestamp() - start > budgetMs * Stopwatch.Frequency / 1000)
                {
                    break;
                }
            }
        }

        internal bool ReadyNear(Vector2 point, float radius)
        {
            index.Query(point, wanted);

            foreach (SceneryPage page in wanted)
            {
                if (page.DistanceSquared(point) <= radius * radius && !resident.ContainsKey(page))
                {
                    UnityEngine.Debug.LogWarning(
                        $"Scenery pending {page.name} at {point}, focus {focus}, queued {Pending}"
                    );

                    return false;
                }
            }

            return true;
        }

        public void Dispose()
        {
            try
            {
                while (reading.Count > 0)
                {
                    CompleteOne(true, true);
                }
            }
            finally
            {
                files.Dispose();
                Emitters.Clear();
                Stops.Clear();
                Stations.Clear();
                Trees.Dispose();
                index.Dispose();
            }
        }
    }
}
