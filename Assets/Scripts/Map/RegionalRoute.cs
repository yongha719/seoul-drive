using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed partial class RouteAtlas
    {
        readonly RouteSearch region = new RouteSearch();
        readonly RouteSearch detail = new RouteSearch();
        readonly List<int> trail = new List<int>();
        readonly List<int> segments = new List<int>();
        RouteSector departure;
        RouteSector arrival;

        RoadArc Snap(Vector2 point, Vector2 heading, out RouteSector owner)
        {
            var center = frame.Project(point);
            bool driving = heading.sqrMagnitude > .1f;
            float best = float.PositiveInfinity;
            RoadArc match = null;

            owner = null;

            if (!coverage.TryGetValue(center.Cell(Width), out var candidates))
            {
                return null;
            }

            foreach (var page in candidates)
            {
                if (!page.Covers(center))
                {
                    continue;
                }

                var sector = Load(page);

                foreach (var arc in sector.arcs.Values)
                {
                    var piece = arc.piece;
                    float gap = Vector2.Distance(piece.Nearest(point), point);

                    if (gap > (piece.major ? SnapDistance : 10))
                    {
                        continue;
                    }

                    float dot = Vector2.Dot(heading, piece.direction);
                    float score = gap + (driving ? 13 * (1 - dot) : 0);

                    if (score < best || score == best && arc.id < match.id)
                    {
                        owner = sector;
                        match = arc;
                        best = score;
                    }
                }
            }

            return match;
        }

        bool Endpoint(int id, out RoadArc arc)
        {
            return departure.arcs.TryGetValue(id, out arc) ||
                arrival != departure && arrival.arcs.TryGetValue(id, out arc);
        }

        void Expand(int previous, ReadOnlySpan<RouteLink> links, double cost, Vector2 finish)
        {
            foreach (var link in links)
            {
                Vector2 position = Endpoint(link.to, out var arc)
                    ? arc.piece.start
                    : portals[byArc[link.to]].start;
                float lowerBound = Vector2.Distance(position, finish);

                region.Offer(link.to, previous, cost + link.cost, lowerBound);
            }
        }

        void ExpandSector(int id, double cost, Vector2 finish)
        {
            var source = portals[byArc[id]];

            foreach (var link in source.exits)
            {
                var next = portals[link.to];
                double price = cost + link.cost;

                // Multiple entries often share the same exits. Discard a
                // dominated arrival before touching the general search heap.
                if (next.searched == searchNumber && next.cheapest <= price)
                {
                    continue;
                }

                next.cheapest = price;
                region.Offer(next.arc, id, price, Estimate(link.to, finish));
            }
        }

        public bool Find(
            Vector2 position,
            Vector2 heading,
            Vector2 target,
            List<StreetGraph.Piece> path,
            Vector2 arrivalHeading = default)
        {
            LastShortcuts = 0;

            try
            {
                var first = Snap(position, heading, out departure);

                if (first == null)
                {
                    return false;
                }

                var goal = Snap(target, arrivalHeading, out arrival);
                bool directed = arrivalHeading.sqrMagnitude > .1f;

                if (goal == null || directed && Vector2.Dot(goal.piece.direction, arrivalHeading) < .8f)
                {
                    return false;
                }

                return Connect(first, goal, position, target, path, directed);
            }
            finally
            {
                departure = null;
                arrival = null;
            }
        }

        bool Connect(
            RoadArc first,
            RoadArc goal,
            Vector2 position,
            Vector2 target,
            List<StreetGraph.Piece> path,
            bool directed)
        {
            var road = first.piece;
            Vector2 start = road.Nearest(position);
            Vector2 finish = goal.piece.Nearest(target);

            if (Vector2.Distance(start, finish) < 5)
            {
                return false;
            }

            if (first.SameSection(goal, directed) && road.Along(start) < road.Along(finish))
            {
                path.Clear();
                path.Add(new StreetGraph.Piece(start, finish, road.name, road.major));

                return true;
            }

            PrepareBounds(finish);
            region.Clear();
            Expand(-1, first.Turns, Vector2.Distance(start, road.end), finish);

            while (region.Take(out int id, out double cost))
            {
                if (Endpoint(id, out var arc))
                {
                    if (arc.SameSection(goal, directed))
                    {
                        region.Trace(id, trail);
                        Reconstruct(road, start, finish, path);

                        return path.Count > 0;
                    }

                    Expand(id, arc.Turns, cost + arc.TravelCost, finish);
                }
                else
                {
                    ExpandSector(id, cost, finish);
                }
            }

            return false;
        }

        // Every shortcut ends at the first arc of the following sector.
        // Emit that arc on the next iteration, once and in its own frame.
        void Reconstruct(
            StreetGraph.Piece first,
            Vector2 start,
            Vector2 finish,
            List<StreetGraph.Piece> path)
        {
            path.Clear();

            if ((first.end - start).sqrMagnitude > .0001f)
            {
                path.Add(new StreetGraph.Piece(start, first.end, first.name, first.major));
            }

            for (int i = 0; i < trail.Count; i++)
            {
                int id = trail[i];

                if (Endpoint(id, out var arc))
                {
                    var piece = arc.piece;
                    var end = i == trail.Count - 1 ? finish : piece.end;

                    if ((piece.start - end).sqrMagnitude > .0001f)
                    {
                        path.Add(new StreetGraph.Piece(piece.start, end, piece.name, piece.major));
                    }

                    continue;
                }

                var sector = Load(portals[byArc[id]].page);
                int exit = trail[i + 1];

                detail.Within(sector, id, exit, null);
                detail.Trace(exit, segments);

                for (int step = 0; step + 1 < segments.Count; step++)
                {
                    path.Add(sector.arcs[segments[step]].piece);
                }

                LastShortcuts++;
            }
        }
    }
}
