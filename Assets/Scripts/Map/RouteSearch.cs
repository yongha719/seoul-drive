using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    internal interface IStreetRouter
    {
        bool Find(
            Vector2 position,
            Vector2 heading,
            Vector2 target,
            List<StreetGraph.Piece> path,
            Vector2 arrivalHeading = default);
    }

    // In the detailed graph the edge cost is the extra cost of a turn.
    // In the regional graph it includes all road lengths through a sector.
    internal readonly struct RouteLink
    {
        internal readonly int to;
        internal readonly float cost;

        internal RouteLink(int to, float cost)
        {
            this.to = to;
            this.cost = cost;
        }
    }

    internal sealed class RoadArc
    {
        internal int id;
        internal int way;
        internal StreetGraph.Piece piece;
        internal RouteLink[] turns;
        internal int turnCount;
        internal ReadOnlySpan<RouteLink> Turns => new ReadOnlySpan<RouteLink>(turns, 0, turnCount);
        internal float TravelCost => piece.length * (piece.major ? 1 : 1.37f);

        internal bool SameSection(RoadArc other, bool directed)
        {
            if (id == other.id)
            {
                return true;
            }

            if (way != other.way)
            {
                return false;
            }

            // The same physical section can have several directed records
            // when a via-way restriction preserves the previous approach.
            // Their available exits differ, but a trip may end on any of them.
            bool same = piece.start.Equals(other.piece.start) && piece.end.Equals(other.piece.end);
            bool reverse = piece.start.Equals(other.piece.end) && piece.end.Equals(other.piece.start);

            return same || !directed && reverse;
        }
    }

    internal sealed class RouteSector
    {
        internal readonly Dictionary<int, RoadArc> arcs;
        // Detailed pages are short-lived. A slot owns its arcs and their
        // storage until eviction, while path pieces remain independent values.
        readonly List<RoadArc> slots;
        internal Vector2Int cell;
        internal long touched;

        internal RouteSector(Vector2Int cell, int size = 0)
        {
            this.cell = cell;
            arcs = new Dictionary<int, RoadArc>(size);
            slots = new List<RoadArc>(size);
        }

        internal RoadArc Rent(int id, int turns)
        {
            int index = arcs.Count;

            if (index == slots.Count)
            {
                slots.Add(new RoadArc());
            }

            var arc = slots[index];

            if (arc.turns == null || arc.turns.Length < turns)
            {
                arc.turns = new RouteLink[Math.Max(2, turns)];
            }

            arc.id = id;
            arc.turnCount = turns;
            arcs.Add(id, arc);

            return arc;
        }
    }

    // A state is a directed road section at its start, after paying the
    // preceding turn penalty. Searching crossroads alone loses turn bans.
    internal sealed class RouteSearch
    {
        readonly struct Visit
        {
            internal readonly int id;
            internal readonly int previous;
            internal readonly double cost;
            internal readonly double estimate;

            internal Visit(int id, int previous, double cost, double estimate)
            {
                this.id = id;
                this.previous = previous;
                this.cost = cost;
                this.estimate = estimate;
            }
        }

        readonly Dictionary<int, Visit> best = new Dictionary<int, Visit>(256);
        readonly List<Visit> queue = new List<Visit>(192);

        internal void Clear()
        {
            queue.Clear();
            best.Clear();
        }

        internal void Offer(int arc, int previous, double cost, float remaining = 0)
        {
            if (best.TryGetValue(arc, out var old) && old.cost <= cost)
            {
                return;
            }

            var visit = new Visit(arc, previous, cost, cost + remaining);
            int i = queue.Count;

            best[arc] = visit;
            queue.Add(visit);

            while (i > 0)
            {
                int parent = (i - 1) / 2;

                if (queue[parent].estimate <= visit.estimate)
                {
                    break;
                }

                queue[i] = queue[parent];
                i = parent;
            }

            queue[i] = visit;
        }

        Visit Pop()
        {
            var first = queue[0];
            var last = queue[^1];
            int i = 0;

            queue.RemoveAt(queue.Count - 1);

            if (queue.Count == 0)
            {
                return first;
            }

            while (2 * i + 1 < queue.Count)
            {
                int child = 2 * i + 1;

                if (child + 1 < queue.Count && queue[child + 1].estimate < queue[child].estimate)
                {
                    child++;
                }

                if (last.estimate <= queue[child].estimate)
                {
                    break;
                }

                queue[i] = queue[child];
                i = child;
            }

            queue[i] = last;

            return first;
        }

        internal bool Take(out int id, out double cost)
        {
            while (queue.Count != 0)
            {
                var first = Pop();

                if (first.cost == best[first.id].cost)
                {
                    id = first.id;
                    cost = first.cost;

                    return true;
                }
            }

            id = -1;
            cost = 0;

            return false;
        }

        internal void Trace(int id, List<int> route)
        {
            route.Clear();

            for (int at = id; at >= 0; at = best[at].previous)
            {
                route.Add(at);

                if (route.Count > best.Count)
                {
                    throw new InvalidDataException("경로의 이전 구간 연결을 확인해 주세요.");
                }
            }

            route.Reverse();
        }

        // A sector search ends at the first arc outside the sector. The
        // same solver bakes costs and expands only shortcuts on the chosen route.
        internal void Within(RouteSector sector, int entry, int target, List<RouteLink> exits)
        {
            Clear();
            Offer(entry, -1, 0);

            while (Take(out int key, out double cost))
            {
                if (key == target)
                {
                    return;
                }

                if (!sector.arcs.TryGetValue(key, out var arc))
                {
                    exits?.Add(new RouteLink(key, (float)cost));

                    continue;
                }

                foreach (var turn in arc.Turns)
                {
                    Offer(turn.to, key, cost + arc.TravelCost + turn.cost);
                }
            }

            if (target >= 0)
            {
                throw new InvalidDataException("구역을 연결하는 경로가 없습니다.");
            }
        }
    }
}
