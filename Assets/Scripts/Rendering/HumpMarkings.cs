using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class StreetSurface
    {
        // Yellow and white bands run at 45 degrees. Split the two shoulders
        // separately so the ramp returns to the kerb instead of ending in air.
        void DrawHumps()
        {
            foreach (var hump in ground.SourceHumps.humps)
            {
                float half = hump.width * .5f;

                if (hump.rise == 0)
                {
                    HumpStrip(hump, -half, half);

                    continue;
                }

                const float edge = .22f;

                HumpStrip(hump, -half, -half + edge);
                HumpStrip(hump, -half + edge, half - edge);
                HumpStrip(hump, half - edge, half);
            }
        }

        void HumpStrip(RoadHump hump, float left, float right)
        {
            const float step = .45f * 1.41421356f;
            var tile = paint.At(hump.Center);
            float half = hump.length * .5f;
            int begin = Mathf.FloorToInt((left - half) / step);
            int end = Mathf.CeilToInt((right + half) / step);
            int slices = Mathf.CeilToInt(hump.length / (hump.rise == 0 ? 1.1f : .3f));
            var cuts = new List<float>(slices + 5);

            for (int band = begin; band < end; band++)
            {
                float from = band * step;
                float until = (band + 1) * step;
                var material = (band & 1) == 0 ? mats.yellow : mats.white;

                cuts.Clear();

                for (int i = 0; i <= slices; i++)
                {
                    cuts.Add(hump.length * i / slices - half);
                }

                cuts.Add(Mathf.Clamp(left - from, -half, half));
                cuts.Add(Mathf.Clamp(left - until, -half, half));
                cuts.Add(Mathf.Clamp(right - from, -half, half));
                cuts.Add(Mathf.Clamp(right - until, -half, half));
                cuts.Sort();

                for (int i = 1; i < cuts.Count; i++)
                {
                    float a = cuts[i - 1];
                    float b = cuts[i];

                    if (b - a < .0001f || from + a >= right || until + b <= left)
                    {
                        continue;
                    }

                    var p = Surface(a, from);
                    var q = Surface(a, until);
                    var r = Surface(b, until);
                    var s = Surface(b, from);
                    var normal = Vector3.Cross(r - p, q - s).normalized;

                    if (normal.y < 0)
                    {
                        normal = -normal;
                    }

                    if ((q - p).sqrMagnitude < .000001f)
                    {
                        tile.Face(material, p, r, s, normal);
                    }
                    else if ((r - s).sqrMagnitude < .000001f)
                    {
                        tile.Face(material, p, q, s, normal);
                    }
                    else
                    {
                        tile.Quad(material, p, q, r, s, normal);
                    }
                }
            }

            Vector3 Surface(float along, float intercept)
            {
                float across = Mathf.Clamp(intercept + along, left, right);
                var p = hump.Center + hump.Right * across + hump.Along * along;

                return ground.At(p, .021f + hump.Profile(along, across));
            }
        }
    }
}
