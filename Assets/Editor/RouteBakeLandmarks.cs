using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    // Store directed distances from dispersed sector entries (ALT). The
    // number of landmarks is independent of the number of regional trips.
    internal sealed class RouteBakeLandmarks
    {
        readonly List<Vector2> points = new List<Vector2>();
        readonly Dictionary<int, int> indices = new Dictionary<int, int>();
        readonly List<RouteLink[]> exits = new List<RouteLink[]>();
        readonly List<RouteLink> links = new List<RouteLink>();
        readonly RouteSearch search = new RouteSearch();

        internal int Count => points.Count;

        internal void Register(RoadArc arc)
        {
            indices.Add(arc.id, points.Count);
            points.Add(arc.piece.start);
        }

        internal void WriteConnections(BinaryWriter writer, RouteSector sector, int id)
        {
            var arc = sector.arcs[id];

            if (indices[id] != exits.Count)
            {
                throw new InvalidDataException("구역 경계 도로 순서가 달라졌습니다.");
            }

            links.Clear();
            search.Within(sector, id, -1, links);
            writer.Write(id);
            writer.Write(arc.piece.start.x);
            writer.Write(arc.piece.start.y);
            writer.Write(links.Count);

            var neighbors = new RouteLink[links.Count];

            for (int i = 0; i < links.Count; i++)
            {
                var edge = links[i];
                int index = indices[edge.to];

                writer.Write(index);
                writer.Write(edge.cost);
                neighbors[i] = new RouteLink(index, edge.cost);
            }

            exits.Add(neighbors);
        }

        // Pick the point farthest from all selected points. Equal distances
        // preserve the original order rather than depending on hash iteration.
        int Next(Vector2 origin, float[] nearest)
        {
            float farthest = -1;
            int next = 0;

            for (int i = 0; i < Count; i++)
            {
                float distance = (points[i] - origin).sqrMagnitude;

                nearest[i] = Math.Min(nearest[i], distance);

                if (nearest[i] > farthest)
                {
                    next = i;
                    farthest = nearest[i];
                }
            }

            return next;
        }

        internal void WriteCosts(BinaryWriter writer)
        {
            int columns = Math.Min(RouteAtlas.MaxLandmarks, Count / 128);

            writer.Write(columns);

            if (columns == 0)
            {
                return;
            }

            var costs = new ushort[columns * Count];
            var nearest = new float[Count];

            Array.Fill(costs, ushort.MaxValue);
            Array.Fill(nearest, float.PositiveInfinity);

            int landmark = Next(points[0], nearest);

            Array.Fill(nearest, float.PositiveInfinity);

            for (int i = 0; i < columns; i++)
            {
                search.Clear();
                search.Offer(landmark, -1, 0);

                while (search.Take(out int key, out double cost))
                {
                    double units = Math.Floor(cost / RouteAtlas.CostUnit);

                    costs[key * columns + i] = (ushort)Math.Min(ushort.MaxValue, units);

                    foreach (var connection in exits[key])
                    {
                        search.Offer(connection.to, key, cost + connection.cost);
                    }
                }

                landmark = Next(points[landmark], nearest);
            }

            foreach (ushort cost in costs)
            {
                writer.Write(cost);
            }
        }
    }
}
