using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public static partial class Checks
    {
        static float BodySeparation(Vector2 a, Vector2 u, Vector2 b, Vector2 v, Vector2 axis)
        {
            // Projection of two SUVs onto an axis of either car.
            float length = Mathf.Abs(Vector2.Dot(u, axis)) + Mathf.Abs(Vector2.Dot(v, axis));
            float width = Mathf.Abs(Plan.Cross(u, axis)) + Mathf.Abs(Plan.Cross(v, axis));

            return Mathf.Abs(Vector2.Dot(b - a, axis)) - 2.38f * length - .93f * width;
        }

        static float TurnClearance(TurnLink first, TurnLink second)
        {
            float worst = float.MaxValue;

            for (float s = 0; s < first.length; s += .22f)
            {
                first.Sample(s, out var a, out var u);

                for (float t = 0; t < second.length; t += .22f)
                {
                    second.Sample(t, out var b, out var v);
                    float length = Mathf.Max(BodySeparation(a, u, b, v, u), BodySeparation(a, u, b, v, v));
                    float width = Mathf.Max(
                        BodySeparation(a, u, b, v, Plan.Right(u)),
                        BodySeparation(a, u, b, v, Plan.Right(v))
                    );

                    worst = Mathf.Min(worst, Mathf.Max(length, width));
                }
            }

            return worst;
        }

        static void TestCrossingClearance(Traffic traffic)
        {
            var east = traffic.Paths[0];
            var west = traffic.Paths[1];

            foreach (var turn in traffic.Turns)
            {
                if (!turn.left || turn.from != east)
                {
                    continue;
                }

                var opposite = traffic.Turns.Find(t => t.stop.node == turn.stop.node && t.from == west && t.left);
                float clearance = TurnClearance(turn, opposite);

                Note($"{turn.stop.node.name} opposed left turns, minimum separating distance {clearance:F2}m");
                Expect(clearance > .55f, $"Clear simultaneous left turns at {turn.stop.node.name}");
            }

            var user = new Vehicle();
            var placement = new Traffic(ground, junctions, 4083);
            bool clear = true;

            user.Place(new Vector2(40, 1327), 0);
            placement.Reset(user, 4);

            foreach (var car in placement.Cars)
            {
                if (!car.visible)
                {
                    continue;
                }

                foreach (var walk in ground.Road.walks)
                {
                    clear &= Plan.DistanceTo(walk.a.Position, walk.b.Position, car.pos) > car.halfLength + 1;
                }
            }

            Expect(clear, "Vehicles spawn outside crosswalks including the far side of Eonju-ro");
        }

        static void TestLaneAlignment(Traffic traffic)
        {
            var dividers = Array.FindAll(ground.Road.paint, stripe => stripe.k == 1);
            var center = new LaneIndex(dividers);
            int measured = 0;
            int outside = 0;
            int overlaps = 0;
            int approaches = 0;
            int intrusions = 0;

            using var log = new StreamWriter("Artifacts/lane-alignment.txt");

            foreach (var link in traffic.Turns)
            {
                int from = traffic.Paths.IndexOf(link.from);
                int to = traffic.Paths.IndexOf(link.to);

                log.WriteLine($"Path link {from} to {to} at {link.stop.node.name}");
            }

            for (int i = 0; i < traffic.Paths.Count; i++)
            {
                var path = traffic.Paths[i];
                float width = path.busLane ? 1.24f : .93f;
                int nearYellow = 0;
                int straddled = 0;
                int total = 0;
                float margin = 99;

                for (float t = 8; t < path.length - 8; t++)
                {
                    var at = path.At(t);
                    var direction = path.Direction(t);
                    var divider = center.Measure(at, direction);
                    var lane = ground.Lines.Measure(at, direction);
                    float separation = Mathf.Min(divider.left, divider.right) - width;

                    margin = Mathf.Min(margin, separation);

                    if (separation < 0)
                    {
                        nearYellow++;
                        log.WriteLine($"L{i} yellow {at:F2} {separation:F2}");
                    }

                    if (!lane.HasBoth || lane.Width < 2.45f || lane.Width > 4.45f)
                    {
                        continue;
                    }

                    total++;
                    bool playable = !path.main || (at.y >= 135 && at.y <= 2640);

                    if (playable)
                    {
                        approaches++;
                    }

                    if (Mathf.Min(lane.left, lane.right) < width)
                    {
                        if (playable)
                        {
                            intrusions++;
                        }

                        straddled++;
                        log.WriteLine($"L{i} edge {at:F2} {lane.left:F2}/{lane.right:F2}");
                    }
                }

                log.WriteLine($"Path {i} n={total} yellow={nearYellow} edge={straddled} clearance={margin:F2}m");
                Expect(nearYellow == 0, $"Lane {i} keeps the body clear of the centre divider");

                measured += total;
                outside += straddled;
                overlaps += nearYellow;
            }

            Note($"Lane guides: {measured} marked samples, {outside} edge, {overlaps} centre overlaps");
            Note($"Through lanes in course range and side streets: {intrusions} edges for {approaches} samples");
            Expect(approaches > 20000 && intrusions < .002f * approaches, "Through lane alignment");
        }
    }
}
