using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class StationChecks
    {
        static void CheckBends(StationRoute route, Action<bool, string> expect)
        {
            float closest = 100;
            float facing = 1;
            var before = route.Forward(0);

            for (float d = .1f; d < route.Length; d += .1f)
            {
                var next = route.Forward(d);

                facing = Mathf.Min(facing, Vector2.Dot(before, next));
                before = next;

                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector2 a = route.Position(d, sign * .45f);
                    Vector2 b = route.Position(d - 1.7f, sign * .45f);

                    closest = Mathf.Min(closest, Vector2.Distance(a, b));
                }
            }

            float angle = Mathf.Acos(Mathf.Clamp(facing, -1, 1)) * Mathf.Rad2Deg;

            expect(closest > .77f && angle < 10,
                $"Walking around corners at {route.key}, spacing {closest:F2}m, turn {angle:F1} deg per 10 cm");
        }

        static void ClearAtExits(ConcoursePlan plan, Action<bool, string> expect)
        {
            var sidewalk = WalkingSource.Read(plan);
            var nearby = new FacilityIndex<Vector2>(24);
            float total = 0;
            float minimum = 100;

            foreach (var path in sidewalk.paths)
            {
                total += (path.p.Length - 1) * path.step;

                for (float s = 0; s < (path.p.Length - 1) * path.step; s += .35f)
                {
                    var spot = path.At(s);

                    nearby.Add(spot, spot, spot, 2);
                }
            }

            foreach (var link in plan.routes)
            {
                for (float t = 0; t <= link.walk.Length; t += .15f)
                {
                    var p = link.walk.Position(t, 0);

                    foreach (var candidate in nearby.At(p))
                    {
                        minimum = Mathf.Min(minimum, Vector2.Distance(p, candidate));
                    }
                }
            }

            expect(minimum > 1.54f && total > 134900,
                $"Keep station paths separate from passers-by, closest {minimum:F3}m across {total:F0}m");
        }

        static void CheckCut(ConcoursePlan plan, Action<bool, string> expect)
        {
            var cuts = new StairCut(plan.stairs);
            int checkedSteps = 0;
            int issues = 0;
            float worst = 0;

            foreach (var stair in plan.stairs)
            {
                var apex = Plan.InSpace(stair.top + stair.axis * 1.75f, stair.level);
                var cross = Plan.InSpace(Plan.Right(stair.axis) * 2.1f);
                var edge = Plan.InSpace(stair.Bottom - stair.axis * .4f, stair.level);
                var fall = Vector3.up * .18f;
                Vector3[] corners = { apex - cross, apex + cross, edge + cross + fall, edge - cross + fall };
                float area = 0;

                for (int i = 1; i <= 2; i++)
                {
                    if (!cuts.Clip(corners[0], corners[i], corners[i + 1]))
                    {
                        issues++;

                        continue;
                    }

                    foreach (var face in cuts.Output)
                    {
                        var ab = (face.b - face.a).Xz();
                        var ac = (face.c - face.a).Xz();
                        var point = (face.a + face.b + face.c).Xz() / 3 - stair.top;
                        float along = Vector2.Dot(point, stair.axis);
                        float across = Mathf.Abs(Vector2.Dot(point, Plan.Right(stair.axis)));

                        if (across < StationStair.HalfWidth - .001f &&
                            along < -.001f && along > -StationStair.Length + .001f)
                        {
                            issues++;
                        }

                        area += .5f * Mathf.Abs(Plan.Cross(ab, ac));
                    }
                }

                float expected = (StationStair.Length + 2.15f) * 4.2f -
                    2 * StationStair.HalfWidth * StationStair.Length;

                worst = Mathf.Max(worst, Mathf.Abs(area - expected));
                checkedSteps++;
            }

            expect(checkedSteps >= 55 && issues == 0 && worst < .01f,
                $"Stair checks {checkedSteps} openings, {issues} errors, worst {worst:F4} square metres");
        }

        static void CheckFlow(StationRoute path, Action<bool, string> expect)
        {
            foreach (var density in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
            {
                foreach (bool outbound in new[] { false, true })
                {
                    var schedule = new StationWave(path, density, outbound, 380);
                    float rate = path.Rate(density, outbound);
                    float gap = float.MaxValue;
                    float previous = schedule.TimeOf(-11);
                    float first = schedule.TimeOf(0);

                    for (int k = -10; k <= 240; k++)
                    {
                        float now = schedule.TimeOf(k);

                        gap = Mathf.Min(gap, now - previous);
                        previous = now;
                    }

                    float actual = 240 * 3600 / (previous - first);

                    expect(gap >= 1.39f && Mathf.Abs(actual / rate - 1) < .045f,
                        $"Station pulse {path.key}, expected {rate:F1} actual {actual:F1}, gap {gap:F2}");

                    int sign = outbound ? 1 : -1;
                    var clock = new StationWave(path, density, outbound, 380);
                    var at = clock.PositionAt(0);
                    float fastest = 0;

                    for (float t = .04f; t < clock.Duration; t += .04f)
                    {
                        float next = clock.PositionAt(t);
                        float speed = (next - at) * sign / .04f;

                        if (speed < 0)
                        {
                            fastest = float.PositiveInfinity;
                        }

                        fastest = Mathf.Max(fastest, speed);
                        at = next;
                    }

                    expect(fastest < 1.65f && fastest > 1.1f,
                        $"Continuous station-to-lobby trip {path.key} speed {fastest:F2}");
                }
            }
        }

        internal static void Run(Ground ground, KerbPlan kerbs, ConcoursePlan plan, Action<bool, string> expect)
        {
            CheckCut(plan, expect);
            ClearAtExits(plan, expect);

            var stations = new HashSet<string>();
            var doors = new HashSet<(long, int)>();
            int samples = 0;
            int conflicts = 0;

            foreach (var connection in plan.routes)
            {
                StationRoute route = connection.walk;
                string origin = connection.station;

                CheckFlow(route, expect);
                CheckBends(route, expect);
                stations.Add(origin);
                expect(doors.Add(connection.hall.Key), $"Independent doorway at {origin}");

                if (origin == "역삼")
                {
                    expect(route.Rate(TrafficDensity.Normal, true) > 4 * route.Rate(TrafficDensity.Normal, false),
                        "Morning commuters leave Yeoksam station");
                    expect(route.Rate(TrafficDensity.Busy, false) > 3 * route.Rate(TrafficDensity.Busy, true),
                        "Evening commuters return to Yeoksam station");
                }

                for (float distance = 0; distance < route.Length - .7f; distance += .175f)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var p = route.Position(distance, side * .46f);

                        if (ground.Paved(p) || kerbs.InsideBuilding(p) || kerbs.BoardingZone(p))
                        {
                            conflicts++;
                        }

                        samples++;
                    }
                }
            }

            expect(doors.Count >= 32 && stations.Count == 8 && conflicts == 0,
                $"Station access {doors.Count} entrances, {stations.Count} stations, {conflicts}/{samples} conflicts");
        }
    }
}
