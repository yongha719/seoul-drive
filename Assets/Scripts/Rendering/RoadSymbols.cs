using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class StreetSurface
    {
        void DrawSymbols(RoadSymbol[] marks)
        {
            foreach (var mark in marks)
            {
                if (!mark.Matches(ground.Streets))
                {
                    continue;
                }

                var frame = new Stencil(this, mark);

                frame.Draw();
            }
        }

        // Transverse units span -0.5 .. 0.5 and the longitudinal origin
        // is the foot of the mark. The bake fits this frame between lines.
        readonly struct Stencil
        {
            readonly StreetSurface surface;
            readonly RoadSymbol record;
            readonly Vector2 along;
            readonly Vector2 across;
            readonly Vector2 origin;
            readonly float ink;
            readonly Material white;

            internal Stencil(StreetSurface surface, RoadSymbol mark)
            {
                this.surface = surface;
                record = mark;
                along = mark.Forward * mark.length;
                across = Plan.Right(mark.Forward) * mark.width;
                origin = mark.Centre - .5f * along;
                ink = Mathf.Clamp(.03f * mark.length, .106f, .158f);
                white = surface.mats.white;
            }

            Vector2 Point(float x, float y)
            {
                return origin + x * across + y * along;
            }

            void Stroke(float u, float v, float x, float y)
            {
                surface.Strip(white, Point(u, v), Point(x, y), ink, .018f);
            }

            void Triangle(Vector2 a, Vector2 b, Vector2 c)
            {
                var road = surface.ground;

                surface.paint.At(record.Centre).Face(
                    white, road.At(a, .0185f), road.At(b, .0185f), road.At(c, .0185f), Vector3.up);
            }

            internal void Draw()
            {
                if (record.layer == "text")
                {
                    Text();

                    return;
                }

                if (record.layer == "diamond")
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Stroke(0, .015f, side * .44f, .5f);
                        Stroke(0, .985f, side * .44f, .5f);
                    }

                    return;
                }

                if (record.k == 19)
                {
                    Triangle(Point(-.48f, 0), Point(.48f, 0), Point(0, 1));

                    return;
                }

                if (record.k == 21)
                {
                    Stroke(0, .04f, -.44f, .94f);
                    Stroke(0, .04f, .44f, .94f);
                    Stroke(-.44f, .94f, .44f, .94f);

                    return;
                }

                Arrows(record.k);
            }

            void Text()
            {
                var center = record.Centre;
                var road = surface.ground;
                var forward = record.Forward;
                var right = Plan.Right(forward);
                var baseline = Plan.InSpace(right, road.Grade(center, right)).normalized;
                var vertical = Plan.InSpace(forward, road.Grade(center, forward)).normalized;
                float width = record.width;
                float height = record.length;

                if (record.school)
                {
                    SpeedRing();

                    width *= .68f;
                    height *= .62f;
                }

                surface.text.Write(
                    surface.paint.At(center), record.name, road.At(center, .026f),
                    baseline, vertical, width, height, 0xedece4, stretch: true);
            }

            void SpeedRing()
            {
                var marker = surface.paint.At(record.Centre);
                var red = surface.mats.Lit(0xb94032, .26f);
                var road = surface.ground;
                var center = record.Centre;
                var previous = across * .48f;

                for (int i = 1; i <= 32; i++)
                {
                    float angle = i * Mathf.PI / 16;
                    var next = .48f * (across * Mathf.Cos(angle) + along * Mathf.Sin(angle));

                    for (int part = 0; part < 2; part++)
                    {
                        float outer = part == 0 ? 1 : .942f;
                        float inner = part == 0 ? .942f : .814f;

                        marker.Quad(
                            part == 0 ? white : red,
                            road.At(center + previous * outer, .021f),
                            road.At(center + next * outer, .021f),
                            road.At(center + next * inner, .021f),
                            road.At(center + previous * inner, .021f), Vector3.up);
                    }

                    previous = next;
                }
            }

            void Arrows(int code)
            {
                bool banned = code <= 4 || code == 12 || code >= 16 && code <= 18;
                bool straight = code == 2 || code == 7 || code == 8 || code == 9 ||
                    code >= 14 && code <= 18;
                bool left = code == 3 || code == 5 || code == 8 || code == 11 ||
                    code == 12 || code == 13 || code == 14 || code == 18;
                bool right = code == 1 || code == 3 || code == 6 || code == 9 ||
                    code == 13 || code == 14 || code == 17;
                bool reverse = code == 4 || code == 10 || code == 11 || code == 15 ||
                    code == 16 || code == 20;
                bool doubleTurn = left && right;
                float stem = right ? -.208f : .208f;

                if (doubleTurn || !left && !right && !reverse)
                {
                    stem = 0;
                }

                if (reverse)
                {
                    stem = code == 20 ? -.23f : .23f;
                }

                float lower = banned ? 2.1f / record.length : 0;
                float upper = straight ? .59f : .597f;

                if (reverse && !straight && !left)
                {
                    upper = .862f;
                }

                if (banned)
                {
                    Restriction(stem, lower);
                }

                Stroke(stem, lower, stem, upper);

                if (straight)
                {
                    float half = .30f / record.width;

                    Triangle(Point(stem - half, upper), Point(stem + half, upper), Point(stem, 1));
                }

                if (left || right)
                {
                    float height = straight ? (banned ? .565f : .31f) : .78f;

                    if (left)
                    {
                        Turn(stem, -1, height);
                    }

                    if (right)
                    {
                        Turn(stem, 1, height);
                    }
                }

                if (reverse)
                {
                    Hook(stem, left || straight);
                }
            }

            void Restriction(float stem, float gap)
            {
                float halfWidth = .395f / record.width;
                float start = gap * .495f;
                float end = gap * .955f;

                Stroke(stem, 0, stem, start - .019f);
                Stroke(stem - halfWidth, start, stem + halfWidth, end);
                Stroke(stem - halfWidth, end, stem + halfWidth, start);
            }

            void Turn(float stem, int side, float height)
            {
                float reach = side * .48f;
                float shoulder = reach - side * .57f / record.width;
                float rise = Mathf.Min(.212f, 1.04f / record.length);
                float start = height - rise;
                float lastX = stem;
                float lastY = start;

                for (int i = 1; i <= 6; i++)
                {
                    float angle = i * Mathf.PI / 12;
                    float x = shoulder + (stem - shoulder) * Mathf.Cos(angle);
                    float y = start + rise * Mathf.Sin(angle);

                    Stroke(lastX, lastY, x, y);

                    lastX = x;
                    lastY = y;
                }

                Triangle(Point(shoulder, height - rise), Point(shoulder, height + rise), Point(reach, height));
            }

            void Hook(float stem, bool combined)
            {
                float crown = combined ? .43f : .862f;
                float drop = combined ? .16f : .417f;
                float lastX = stem;
                float lastY = crown;

                for (int i = 1; i <= 12; i++)
                {
                    float angle = i * Mathf.PI / 12;
                    float x = stem * Mathf.Cos(angle);
                    float y = crown + .114f * Mathf.Sin(angle);

                    Stroke(lastX, lastY, x, y);

                    lastX = x;
                    lastY = y;
                }

                Stroke(-stem, crown, -stem, drop);

                float half = .295f / record.width;

                Triangle(Point(-stem - half, drop), Point(-stem + half, drop), Point(-stem, .028f));
            }
        }
    }
}
