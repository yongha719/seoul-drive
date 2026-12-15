using System.Buffers;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficPath
    {
        // Paths in distinct districts may reuse a bit. A collision just
        // sends one more candidate through the normal geometric checks.
        internal ulong group = ulong.MaxValue;
        internal ulong Group => inner == null ? group : inner.Group;
    }

    public sealed partial class TrafficCar
    {
        const ulong CrossingLeft = 1UL << 63;
        internal ulong claims = ulong.MaxValue;
        internal Vector2 planningAxis;

        internal void CollectClaims()
        {
            ulong mask = lane.Group;

            planningAxis = Axis;

            if (destination != null)
            {
                mask |= destination.Group;
            }

            if (request != null)
            {
                mask |= request.Group;
            }

            if (lane.entry != null)
            {
                mask |= lane.entry.to.Group;
            }

            if (clearing != null)
            {
                mask |= clearing.from.Group;
            }

            if (turn != null)
            {
                mask |= turn.from.Group | turn.to.Group;

                if (turn.left)
                {
                    mask |= CrossingLeft;
                }
            }

            claims = mask;
        }

        internal ulong ScanFor(StopGate gate)
        {
            ulong mask = lane.Group;

            if (through != null)
            {
                mask |= through.to.Group;
            }

            if (destination != null)
            {
                mask |= destination.Group;
            }

            // A side-street queue must also see opposing left movements
            // still clearing the junction on its own axis.
            if (gate != null && (gate.alongX || gate.node.full && gate.Distance(pos) < 64))
            {
                mask |= CrossingLeft;
            }

            return mask;
        }
    }

    // Shared read-only neighbourhood for every observer in the same cell. Neither
    // the coordinate range nor storage is tied to the extent of the base map.
    sealed class TrafficIndex
    {
        const float Size = 48;
        const int Radius = 3;
        const int Width = Radius * 2 + 1;
        const int Retain = 24;

        sealed class Cell
        {
            public readonly List<TrafficCar> cars = new List<TrafficCar>(16);
            public readonly TrafficWindow nearby;
            public readonly Cell[] region = new Cell[Width * Width];
            public Vector2Int key;
            public int lastUse;
            public int count;
            public bool changed;
            public bool dirty;

            public Cell(ArrayPool<TrafficCar> storage)
            {
                nearby = new TrafficWindow(storage);
            }

            public void Place(TrafficCar car)
            {
                if (count == cars.Count)
                {
                    cars.Add(car);
                    changed = true;
                }
                else if (cars[count] != car)
                {
                    cars[count] = car;
                    changed = true;
                }

                count++;
                car.neighbors = nearby;
            }

            public void Commit()
            {
                if (count < cars.Count)
                {
                    cars.RemoveRange(count, cars.Count - count);
                    changed = true;
                }

                if (!changed)
                {
                    return;
                }

                foreach (var cell in region)
                {
                    if (cell != null)
                    {
                        cell.dirty = true;
                    }
                }

                changed = false;
            }

            public bool CloseTo(Cell other)
            {
                return Mathf.Abs(key.x - other.key.x) <= 2 &&
                    Mathf.Abs(key.y - other.key.y) <= 2;
            }

            public void Refresh()
            {
                if (!dirty)
                {
                    return;
                }

                int complete = 0;
                int crossings = 0;

                foreach (var cell in region)
                {
                    if (cell == null || cell.count == 0)
                    {
                        continue;
                    }

                    complete += cell.count;

                    if (CloseTo(cell))
                    {
                        crossings += cell.count;
                    }
                }

                nearby.Prepare(complete);
                nearby.Crossings.Prepare(crossings);

                // Always traverse the same Z/X order. Which car considers
                // a gap first must not depend on the lifetime of this cache.
                foreach (var cell in region)
                {
                    if (cell != null && cell.cars.Count > 0)
                    {
                        nearby.AddRange(cell.cars);

                        if (CloseTo(cell))
                        {
                            nearby.Crossings.AddRange(cell.cars);
                        }
                    }
                }

                dirty = false;
            }
        }

        readonly Dictionary<Vector2Int, Cell> cells = new Dictionary<Vector2Int, Cell>();
        readonly List<Cell> resident = new List<Cell>();
        readonly Stack<Cell> pool = new Stack<Cell>();
        readonly ArrayPool<TrafficCar> storage = ArrayPool<TrafficCar>.Create(2048, 1024);
        int revision;

        public int CandidateCount { get; private set; }
        public int OccupiedCells { get; private set; }
        internal int ResidentCount => resident.Count;

        // Link cells only on entry to a new area. Three cells cover the
        // following horizon, bus tails and turns on the opposite approach.
        Cell Find(Vector2 position)
        {
            var key = Vector2Int.FloorToInt(position / Size);

            if (!cells.TryGetValue(key, out var home))
            {
                home = pool.Count == 0 ? new Cell(storage) : pool.Pop();
                home.key = key;
                home.dirty = true;
                cells.Add(key, home);
                resident.Add(home);

                int slot = 0;

                for (int z = key.y - Radius; z <= key.y + Radius; z++)
                {
                    for (int x = key.x - Radius; x <= key.x + Radius; x++, slot++)
                    {
                        if (cells.TryGetValue(new Vector2Int(x, z), out var other))
                        {
                            home.region[slot] = other;
                            other.region[home.region.Length - 1 - slot] = home;
                        }
                    }
                }
            }

            home.lastUse = revision;

            return home;
        }

        void Release(int index)
        {
            var home = resident[index];

            for (int i = 0; i < home.region.Length; i++)
            {
                var other = home.region[i];

                if (other != null)
                {
                    other.region[home.region.Length - 1 - i] = null;
                    home.region[i] = null;
                }
            }

            home.nearby.Prepare(0);
            home.nearby.Crossings.Prepare(0);
            cells.Remove(home.key);
            resident[index] = resident[resident.Count - 1];
            resident.RemoveAt(resident.Count - 1);
            pool.Push(home);
        }

        public TrafficWindow Local(Vector2 point)
        {
            var home = Find(point);

            home.Refresh();

            return home.nearby;
        }

        public void Snapshot(ScenePose frame, Vector2 eye, float time)
        {
            const float range = ScenePose.Visibility;
            var center = Vector2Int.FloorToInt(eye / Size);
            int span = Mathf.CeilToInt((range + 3) / Size);

            for (int z = center.y - span; z <= center.y + span; z++)
            {
                for (int x = center.x - span; x <= center.x + span; x++)
                {
                    if (!cells.TryGetValue(new Vector2Int(x, z), out var cell))
                    {
                        continue;
                    }

                    foreach (var car in cell.cars)
                    {
                        if (car.visible && (car.pos - eye).sqrMagnitude <= range * range)
                        {
                            frame.Add(car, time);
                        }
                    }
                }
            }
        }

        public void Arrive(TrafficCar car)
        {
            var home = Find(car.pos);

            home.Refresh();

            if (home.count == 0)
            {
                OccupiedCells++;
            }

            home.Place(car);
            CandidateCount += 2 * home.nearby.Count;

            // Give current observers immediate access. At the next decision
            // Commit will restore spatial order even if nobody moves again.
            foreach (var cell in home.region)
            {
                if (cell != null && !cell.dirty)
                {
                    cell.nearby.Add(car);

                    if (cell.CloseTo(home))
                    {
                        cell.nearby.Crossings.Add(car);
                    }
                }
            }
        }

        public void Rebuild(List<TrafficCar> cars)
        {
            revision++;
            CandidateCount = 0;
            OccupiedCells = 0;

            foreach (var cell in resident)
            {
                cell.count = 0;
            }

            foreach (var car in cars)
            {
                if (!car.visible)
                {
                    continue;
                }

                car.CollectClaims();
                Find(car.pos).Place(car);
            }

            for (int i = resident.Count - 1; i >= 0; i--)
            {
                var home = resident[i];

                home.Commit();

                if (revision - home.lastUse > Retain)
                {
                    Release(i);
                }
            }

            foreach (var cell in resident)
            {
                if (cell.count == 0)
                {
                    continue;
                }

                cell.Refresh();
                OccupiedCells++;
                CandidateCount += cell.count * (cell.nearby.Count - 1);
            }
        }
    }
}
