using System;
using System.Collections.Generic;

namespace SeoulDrive
{
    // One event per occupied entrance. For a live district T can be a
    // driver. A distant connection only needs a compact journey ID.
    internal sealed class FlowCalendar<T>
    {
        internal readonly struct Arrival
        {
            internal readonly T driver;
            internal readonly double ready;
            internal readonly float pace;

            internal Arrival(T driver, double ready, float pace)
            {
                this.driver = driver;
                this.ready = ready;
                this.pace = pace;
            }
        }

        internal sealed class Line
        {
            Arrival[] arrivals = Array.Empty<Arrival>();
            readonly int id;
            double opening = double.NegativeInfinity;
            int head;

            internal int position = -1;
            internal int Count { get; private set; }
            internal Arrival First => arrivals[head];
            internal double Due { get; private set; }

            internal Line(int id)
            {
                this.id = id;
            }

            internal bool Before(Line other)
            {
                return Due < other.Due || Due == other.Due && id < other.id;
            }

            internal void Clear()
            {
                Array.Clear(arrivals, 0, arrivals.Length);
                head = 0;
                Count = 0;
                position = -1;
                opening = double.NegativeInfinity;
            }

            int At(int offset) => (head + offset) & (arrivals.Length - 1);

            void Grow()
            {
                var larger = new Arrival[Math.Max(4, 2 * arrivals.Length)];
                int tail = arrivals.Length - head;

                Array.Copy(arrivals, head, larger, 0, tail);
                Array.Copy(arrivals, 0, larger, tail, head);

                head = 0;
                arrivals = larger;
            }

            internal void Add(Arrival entry)
            {
                if (Count == arrivals.Length)
                {
                    Grow();
                }

                // Appending a platoon and discharging it are constant time
                // after growth. Only a faster connecting trip changes order.
                int cursor = Count;

                while (cursor > 0 && arrivals[At(cursor - 1)].ready > entry.ready)
                {
                    arrivals[At(cursor)] = arrivals[At(cursor - 1)];
                    cursor--;
                }

                arrivals[At(cursor)] = entry;
                Count++;
                Due = Math.Max(First.ready, opening);
            }

            internal void Wait(double next)
            {
                opening = next;
                Due = Math.Max(First.ready, next);
            }

            internal void Depart(double next)
            {
                arrivals[head] = default;
                head = At(1);
                Count--;
                opening = next;

                if (Count > 0)
                {
                    Due = Math.Max(First.ready, next);
                }
            }
        }

        readonly List<Line> heap = new List<Line>();
        readonly List<Line> lines = new List<Line>();

        internal int Pending { get; private set; }
        internal int Active => heap.Count;
        internal double Next => heap.Count == 0 ? double.PositiveInfinity : heap[0].Due;

        internal Line AddLine()
        {
            var line = new Line(lines.Count);

            lines.Add(line);

            return line;
        }

        internal void Clear()
        {
            foreach (var line in lines)
            {
                line.Clear();
            }

            heap.Clear();
            Pending = 0;
        }

        internal void Schedule(Line line, T driver, double ready, float pace)
        {
            if (double.IsNaN(ready) || double.IsInfinity(ready))
            {
                throw new ArgumentOutOfRangeException(nameof(ready));
            }

            line.Add(new Arrival(driver, ready, pace));
            Pending++;

            if (line.position < 0)
            {
                line.position = heap.Count;
                heap.Add(line);
            }

            Earlier(line);
        }

        internal bool Ready(double now, out Arrival head)
        {
            if (heap.Count == 0 || heap[0].Due > now)
            {
                head = default;

                return false;
            }

            head = heap[0].First;

            return true;
        }

        internal void Hold(double next)
        {
            var line = heap[0];

            if (!(next > line.Due))
            {
                throw new ArgumentOutOfRangeException(nameof(next));
            }

            line.Wait(next);
            Later(line);
        }

        internal void Release(double next)
        {
            var line = heap[0];

            if (!(next >= line.Due))
            {
                throw new ArgumentOutOfRangeException(nameof(next));
            }

            line.Depart(next);
            Pending--;

            if (line.Count > 0)
            {
                Later(line);

                return;
            }

            line.position = -1;

            var last = heap[heap.Count - 1];

            heap.RemoveAt(heap.Count - 1);

            if (heap.Count > 0)
            {
                Later(last);
            }
        }

        void Place(int index, Line line)
        {
            heap[index] = line;
            line.position = index;
        }

        void Earlier(Line line)
        {
            int index = line.position;

            while (index > 0)
            {
                int parent = (index - 1) / 2;

                if (!line.Before(heap[parent]))
                {
                    break;
                }

                Place(index, heap[parent]);
                index = parent;
            }

            Place(index, line);
        }

        void Later(Line line)
        {
            int index = 0;

            while (2 * index + 1 < heap.Count)
            {
                int child = 2 * index + 1;

                if (child + 1 < heap.Count && heap[child + 1].Before(heap[child]))
                {
                    child++;
                }

                if (!heap[child].Before(line))
                {
                    break;
                }

                Place(index, heap[child]);
                index = child;
            }

            Place(index, line);
        }
    }
}
