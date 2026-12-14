using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public enum LightState
    {
        Red,
        Green,
        Yellow,
        Left,
    }

    public sealed class Junction
    {
        public readonly string name;
        public readonly Vector2 center;
        public readonly bool protectedLeft;
        public readonly float offset;
        public readonly bool full;
        public readonly bool crossTraffic;

        public Junction(
            string name, float x, float z, float offset,
            bool full, bool protectedLeft, bool crossTraffic)
        {
            this.name = name;
            this.center = new Vector2(x, z);
            this.offset = offset;
            this.full = full;
            this.protectedLeft = protectedLeft;
            this.crossTraffic = crossTraffic;
        }

        public float ThroughTime => full ? 36 : 38;
        public float CrossTime => full ? 28 : 27;
        public float LeftGreen => protectedLeft ? 6 : 0;
        public float ArrowTime => protectedLeft ? LeftGreen + 5 : 0;
        public float Clearance => full ? 4 : 3;
        public float ThroughEnd => ThroughTime + 3 + Clearance;
        public float CrossStart => ThroughEnd + ArrowTime;
        public float Period => CrossStart + CrossTime + 3 + Clearance;

        public float ArrowRemaining(float time)
        {
            return ThroughEnd + LeftGreen - Mathf.Repeat(time + offset, Period);
        }

        public LightState State(bool alongX, float time)
        {
            float t = Mathf.Repeat(time + offset, Period);

            if (!alongX)
            {
                if (t < ThroughTime)
                {
                    return LightState.Green;
                }

                if (t < ThroughTime + 3)
                {
                    return LightState.Yellow;
                }

                if (t >= ThroughEnd && t < ThroughEnd + LeftGreen)
                {
                    return LightState.Left;
                }
            }
            else
            {
                if (t >= CrossStart && t < CrossStart + CrossTime)
                {
                    return LightState.Green;
                }

                if (t >= CrossStart + CrossTime && t < CrossStart + CrossTime + 3)
                {
                    return LightState.Yellow;
                }
            }

            return LightState.Red;
        }

        public float WalkFraction(bool walkingAcrossTeheran, float time)
        {
            float t = Mathf.Repeat(time + offset, Period);
            float start = walkingAcrossTeheran ? CrossStart : 0;
            float light = walkingAcrossTeheran ? CrossTime : ThroughTime;

            return (t - start - 1.5f) / (light - 2.5f);
        }
    }

    public sealed class StopGate
    {
        public readonly Junction node;
        public readonly Vector2 point;
        public readonly Vector2 forward;
        public readonly Vector2 right;
        public readonly float halfWidth;
        public readonly float skew;
        public readonly bool alongX;
        public readonly bool measured;
        public readonly string source;

        public StopGate(
            Junction junction, Vector2 center, Vector2 direction,
            float width, Vector2? endA = null, Vector2? endB = null, string id = "")
        {
            node = junction;
            point = center;
            forward = direction;
            right = Plan.Right(direction);
            halfWidth = width * .5f;
            alongX = Mathf.Abs(direction.x) > .5f;
            source = id;

            if (endA.HasValue && endB.HasValue)
            {
                Vector2 delta = endB.Value - endA.Value;
                float lateral = Vector2.Dot(right, delta);

                if (Mathf.Abs(lateral) > 1)
                {
                    skew = Vector2.Dot(forward, delta) / lateral;
                    measured = true;
                }
            }
        }

        public float Distance(Vector2 position)
        {
            var difference = point - position;

            return Vector2.Dot(difference, forward) - skew * Vector2.Dot(difference, right);
        }

        public float Offset(Vector2 position)
        {
            return Vector2.Dot(position - point, right);
        }

        public bool Covers(Vector2 position, Vector2 direction)
        {
            return Vector2.Dot(direction, forward) > .66f && Mathf.Abs(Offset(position)) < halfWidth + .65f;
        }

        public LightState At(float time)
        {
            return node.State(alongX, time);
        }
    }

    public sealed class Junctions
    {
        public readonly List<Junction> All = new List<Junction>();
        public readonly List<StopGate> Gates = new List<StopGate>();
        readonly PaintLine[] marks;

        public Junctions(RoadData map)
        {
            marks = map.paint;

            // Local stop-line centres identify the appropriate municipal features.
            // Timing offsets and phase durations are independent practice settings.
            Add("강남역", 0, -5, 17, true, false, true)
                .East(8, -26, 16).West(-6, 15, 14);
            Add("국기원입구", 0, 321, 6, false, false, true)
                .East(9, 299, 13).West(-9, 349, 13)
                .South(-25, 317, 7).North(27, 325, 7);
            Add("국기원입구 동측", 0, 514, 30, false, false, false)
                .East(9, 507, 13).West(-9, 522, 13);
            Add("역삼역", 0, 875, 21, true, false, true)
                .East(12, 849, 18).West(-10, 906, 15)
                .South(-36, 871, 15).North(40, 882, 15);
            Add("고등교육재단", 0, 1165, 8, false, false, false)
                .East(10, 1158, 14).West(-9, 1172, 13);
            Add("르네상스사거리", 0, 1430, 14, true, true, true)
                .East(12, 1400, 17).West(-10, 1463, 17)
                .South(-38, 1421, 13).North(37, 1437, 13);
            Add("국민은행 테헤란로", 0, 1714, 4, false, false, false)
                .East(10, 1706.4f, 14).West(-8, 1721, 13);
            Add("선릉역", 0, 2019, 36, true, true, true)
                .East(12, 1995, 18).West(-10, 2046, 18)
                .South(-33, 2017, 9).North(35, 2024, 8);
            Add("삼성증권", 0, 2385, 19, false, false, false)
                .East(10, 2377, 13).West(-10, 2391, 17);
            Add("포스코사거리", 0, 2741, 14, true, false, true)
                .East(10, 2712, 13).West(-8, 2773, 13)
                .South(-34, 2732, 16).North(33, 2751, 16);

            Add("진선여고", 189, 2019, 39, false, false, true)
                .East(189, 2001, 7).West(185, 2038, 7)
                .South(174, 2016, 9).North(208, 2023, 10);
            Add("도성초교사거리", 472, 2018, 7, true, false, true)
                .East(477, 1990, 10).West(467, 2045, 8)
                .South(446, 2014, 10).North(501, 2019, 11);
            Add("도성초교", 475, 1843, 27, false, false, false)
                .East(480, 1829, 10).West(471, 1859, 7);
            Add("개나리아파트 정문", 478, 1662, 10, false, false, false)
                .East(482, 1649, 10).West(474, 1676, 10);
            Add("개나리아파트", 484, 1428, 44, true, false, true)
                .East(492, 1401, 10).West(479, 1466, 10)
                .South(457, 1420, 15).North(511, 1434, 19);
            Add("역삼2지구대", 262, 1429, 11, false, false, false)
                .South(255, 1423, 13).North(271, 1435, 13);
        }

        Junction building;

        Junctions Add(
            string name, float x, float z, float offset,
            bool full, bool arrow, bool cross)
        {
            building = new Junction(name, x, z, offset, full, arrow, cross);
            All.Add(building);

            return this;
        }

        Junctions East(float x, float z, float w) => Stop(x, z, w, Vector2.up);
        Junctions West(float x, float z, float w) => Stop(x, z, w, Vector2.down);
        Junctions South(float x, float z, float w) => Stop(x, z, w, Vector2.right);
        Junctions North(float x, float z, float w) => Stop(x, z, w, Vector2.left);

        Junctions Stop(float x, float z, float width, Vector2 forward)
        {
            var target = new Vector2(x, z);
            StopGate best = new StopGate(building, target, forward, width);
            float min = 3.1f;

            foreach (var line in marks)
            {
                if (line.k != 4)
                {
                    continue;
                }

                var a = line.p[0].Position;
                var b = line.p[line.p.Length - 1].Position;
                var delta = b - a;
                var center = (a + b) * .5f;
                float distance = (center - target).magnitude;

                if (distance >= min || Mathf.Abs(Vector2.Dot(forward, delta.normalized)) > .35f)
                {
                    continue;
                }

                // A divided stop bar can have a separate feature for each group of
                // lanes. Use the survey line's station and slope across the full approach.
                var half = new StopGate(building, center, forward, width, a, b, line.id);
                var location = target + forward * half.Distance(target);

                best = new StopGate(
                    building, location, forward, Mathf.Max(width, delta.magnitude), a, b, line.id
                );
                min = distance;
            }

            Gates.Add(best);

            return this;
        }

        public Junction Closest(Vector2 point, float radius = 65)
        {
            float min = radius * radius;
            Junction found = null;

            foreach (var node in All)
            {
                float distance = (node.center - point).sqrMagnitude;

                if (distance < min)
                {
                    found = node;
                    min = distance;
                }
            }

            return found;
        }

        public StopGate Ahead(Vector2 point, Vector2 heading, float max = 400)
        {
            StopGate best = null;

            foreach (var gate in Gates)
            {
                if (!gate.Covers(point, heading))
                {
                    continue;
                }

                float distance = gate.Distance(point);

                if (distance > -.12f && distance < max)
                {
                    best = gate;
                    max = distance;
                }
            }

            return best;
        }

        public StopGate Crossed(Vector2 previous, Vector2 next, Vector2 heading)
        {
            foreach (var gate in Gates)
            {
                if (gate.Covers(next, heading) && gate.Distance(previous) >= 0 && gate.Distance(next) < 0)
                {
                    return gate;
                }
            }

            return null;
        }
    }
}
