using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            const float StripWidth = 1120;
            const float StripHeight = 422;
            const float PixelsPerMetre = 3;
            RectTransform departure;
            RectTransform departureBar;
            RawImage streets;
            DepartureTraffic moving;
            Text location;
            Text period;
            Text nextMenu;
            Text percentage;

            void BuildDeparture()
            {
                departure = Rect(root, "거리 준비", 240, 110, StripWidth, 680);

                Block(departure, -2000, -1100, 5200, 3000, 0x07121c);
                Mark(departure, 0, 1);
                Label(departure, "SEOUL DRIVE", 58, 0, 222, 45, 20, White, true);

                var key = Button(departure, 824, -2, 296, 48, "", app.ToggleAfterDeparture);

                nextMenu = Label(key.transform, "", 4, 0, 288, 48, 18, Accent, true, Middle);
                location = Label(departure, "", 0, 88, 733, 60, 39, White, true);
                period = Label(departure, "", 746, 91, 374, 60, 28, Accent, true, End);

                RectTransform inset = Rect(departure, "출발지", 0, 173, StripWidth, StripHeight);

                inset.gameObject.AddComponent<RectMask2D>();

                RectTransform paper = Rect(inset, "출발지 지도", 0, 0, StripHeight, StripWidth);

                paper.pivot = new Vector2(.5f, .5f);
                paper.anchoredPosition = new Vector2(StripWidth * .5f, -StripHeight * .5f);
                paper.localRotation = Quaternion.Euler(0, 0, -90);
                streets = paper.gameObject.AddComponent<RawImage>();
                streets.raycastTarget = false;
                streets.color = Color(0xafcbdb);

                moving = Rect(inset, "주변 차량", 0, 0, StripWidth, StripHeight)
                    .gameObject.AddComponent<DepartureTraffic>();
                moving.raycastTarget = false;

                float x = StripWidth / 2;
                float y = StripHeight / 2;
                var pin = Card(inset, x - 57, y - 76, 114, 39, Accent);

                Label(pin.transform, "출발 지점", 0, 0, 114, 39, 17, Black, true, Middle);
                Block(inset, x - 1, y - 38, 2, 34, Accent);
                Dot(inset, x - 13, y - 13, 26, Black);
                Dot(inset, x - 10, y - 10, 20, Accent);
                Dot(inset, x - 5, y - 5, 10, Black);

                Card(inset, 15, 377, 261, 31, Black, .87f);
                Label(inset, "© OpenStreetMap contributors  ·  서울특별시", 25, 378, 249, 29, 13, Hint);
                Block(inset, 998, 397, 75, 2, White);
                Block(inset, 998, 391, 2, 6, White);
                Block(inset, 1071, 391, 2, 6, White);
                Label(inset, "25 m", 987, 363, 98, 30, 16, White, true, Middle);

                Block(departure, 0, 625, StripWidth, 4, Border);
                departureBar = Block(departure, 0, 625, 0, 4, Accent).rectTransform;

                Label(departure, "주변 교통을 준비하고 있습니다", 0, 641, 419, 42, 20, White, true);
                percentage = Label(departure, "", 980, 641, 140, 42, 22, Accent, true, End);
            }

            internal void ShowDeparture(Departure start, TrafficDensity density)
            {
                var display = app.charts.Cabin;
                var size = new Vector2(StripHeight, StripWidth) / PixelsPerMetre;
                var area = new Rect(start.Position - size * .5f, size);

                streets.texture = display.Image;
                streets.uvRect = display.Focus(area, 2);
                moving.Center(start.Position, PixelsPerMetre);
                period.text = $"{Commute.Hour(density):00}:00    {Commute.Label(density)}";
                location.text = start.Title == start.Road ? start.Road : $"{start.Title}   ·   {start.Road}";
                percentage.text = "0%";
                departureBar.sizeDelta = new Vector2(0, 4);
                AfterDeparture(false);
            }

            internal void AfterDeparture(bool menuAfter)
            {
                nextMenu.text = menuAfter ? "F1     준비 후 코스 선택 취소" : "F1     준비 후 코스 선택";
            }

            internal void UpdateDeparture(float progress)
            {
                app.live.Capture(sim);
                moving.Refresh(app.live);
                departureBar.sizeDelta = new Vector2(progress * StripWidth, 4);
                percentage.text = $"{Mathf.FloorToInt(100 * progress)}%";
            }
        }
    }

    // A single mesh uses the same local pose as mirrors and review. Cars
    // outside the displayed strip never add vertices or UI objects.
    internal sealed class DepartureTraffic : MaskableGraphic
    {
        ScenePose cars;
        Vector2 center;
        float scale;

        internal void Center(Vector2 position, float pixelsPerMetre)
        {
            cars = null;
            center = position;
            scale = pixelsPerMetre;

            SetVerticesDirty();
        }

        internal void Refresh(ScenePose frame)
        {
            cars = frame;

            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();

            if (cars == null)
            {
                return;
            }

            Rect frame = rectTransform.rect;
            Color32 white = Surfaces.H(0xf6ffff);
            Color32 amber = Surfaces.H(0xffb763);
            Color32 blue = Surfaces.H(0x69a9ff);
            Color32 brake = Surfaces.H(0xff5859);

            foreach (var car in cars.Cars)
            {
                Vector2 offset = car.position - center;
                Vector2 pos = frame.center + new Vector2(offset.y, -offset.x) * scale;

                if (!frame.Contains(pos))
                {
                    continue;
                }

                var axis = new Vector2(car.forward.y, -car.forward.x);
                float half = car.kind == BodyKind.Bus ? 5.3f : car.kind == BodyKind.Scooter ? 1 : 2.3f;
                float width = car.kind == BodyKind.Bus ? 1.13f : car.kind == BodyKind.Scooter ? .48f : .86f;
                Vector2 side = new Vector2(axis.y, -axis.x) * (width * scale);
                Vector2 rear = pos - axis * (half * scale);
                Color32 paint = car.kind == BodyKind.Taxi ? amber : car.kind == BodyKind.Bus ? blue : white;

                Draw(mesh, rear, pos + axis * (half * scale), side, paint);

                if (car.brake)
                {
                    Draw(mesh, rear, rear + axis * 2.4f, side, brake);
                }
            }
        }

        static void Draw(VertexHelper mesh, Vector2 back, Vector2 front, Vector2 right, Color32 color)
        {
            int start = mesh.currentVertCount;

            mesh.AddVert(back - right, color, Vector2.zero);
            mesh.AddVert(front - right, color, Vector2.zero);
            mesh.AddVert(front + right, color, Vector2.zero);
            mesh.AddVert(back + right, color, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
