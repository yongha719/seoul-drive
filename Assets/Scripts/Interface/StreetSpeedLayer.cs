using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    internal sealed class StreetSpeedLayer : MaskableGraphic
    {
        internal const int Open = 0x69e895;
        internal const int Moderate = 0xffc25e;
        internal const int Slow = 0xff6065;

        readonly StreetSpeeds snapshot = new StreetSpeeds();
        Rect area;
        Rect bounds;

        internal int Sections { get; private set; }
        internal int Available => snapshot.Bins.Count;

        internal void Sample(Traffic traffic, Rect limits)
        {
            bounds = limits;
            snapshot.Read(traffic, limits);
            SetVerticesDirty();
        }

        internal void Frame(Rect view)
        {
            if (view == area)
            {
                return;
            }

            area = view;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Sections = 0;

            if (area.width <= 0)
            {
                return;
            }

            float ratio = ChartFrame.Height / area.width;
            float thickness = Mathf.Clamp(2.75f * ratio, 1.22f, 4.8f);

            foreach (var pair in snapshot.Bins)
            {
                if (pair.Value.Count < 2)
                {
                    continue;
                }

                var (road, cell, positive) = pair.Key;
                float lower = road.alongX ? bounds.xMin : bounds.yMin;
                float upper = road.alongX ? bounds.xMax : bounds.yMax;
                float start = Mathf.Max(lower, cell * StreetSpeeds.Span);
                float end = Mathf.Min(upper, (cell + 1) * StreetSpeeds.Span);
                int tint = StreetSpeeds.Grade(pair.Value.Mean) switch
                {
                    FlowGrade.Slow => Slow,
                    FlowGrade.Moderate => Moderate,
                    _ => Open,
                };

                var a = Project(road, start, positive, ratio);
                var b = Project(road, end, positive, ratio);

                if (Mathf.Max(a.x, b.x) < -8 || Mathf.Min(a.x, b.x) > ChartFrame.Width + 8 ||
                    Mathf.Max(a.y, b.y) < -ChartFrame.Height - 8 || Mathf.Min(a.y, b.y) > 8)
                {
                    continue;
                }

                var m = Project(road, (start + end) * .5f, positive, ratio);
                Color32 ink = Surfaces.H(tint);

                Stroke(mesh, a, m, thickness, ink);
                Stroke(mesh, m, b, thickness, ink);
                Sections++;
            }
        }

        Vector2 Project(Avenue road, float station, bool positive, float ratio)
        {
            var points = road.sections;
            int lo = 0;
            int hi = points.Length - 1;

            while (lo + 1 < hi)
            {
                int mid = (lo + hi) / 2;

                if (station < points[mid].at)
                {
                    hi = mid;
                }
                else
                {
                    lo = mid;
                }
            }

            var a = points[lo];
            var b = points[hi];
            float t = Mathf.InverseLerp(a.at, b.at, station);
            float median = Mathf.Lerp(a.median, b.median, t);
            bool high = road.alongX != positive;
            float edge = high ? Mathf.Lerp(a.high, b.high, t) : Mathf.Lerp(a.low, b.low, t);
            float offset = Mathf.Max(1.96f / ratio, .52f * Mathf.Abs(edge - median));
            float position = median + (high ? offset : -offset);
            var point = road.alongX ? new Vector2(station, position) : new Vector2(position, station);

            return ChartFrame.Pixel(area, point);
        }

        static void Stroke(VertexHelper mesh, Vector2 a, Vector2 b, float thickness, Color32 ink)
        {
            Vector2 side = Plan.Right((b - a).normalized) * thickness;
            int i = mesh.currentVertCount;

            mesh.AddVert(a - side, ink, Vector2.zero);
            mesh.AddVert(b - side, ink, Vector2.zero);
            mesh.AddVert(b + side, ink, Vector2.zero);
            mesh.AddVert(a + side, ink, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
