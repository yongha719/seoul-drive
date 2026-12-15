using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        Page beforeMap;

        bool choosingTrip;

        void ShowMap(bool plan = false)
        {
            choosingTrip = plan;
            beforeMap = page;
            SetPage(Page.Map);
        }

        void CloseMap()
        {
            if (beforeMap == Page.Courses)
            {
                SetPage(Page.Courses);

                return;
            }

            // Re-enter through the normal throttle and wheel readiness checks.
            Continue();

            if (page == Page.Map)
            {
                SetPage(Page.Courses, prompt);
            }
        }

        sealed partial class Dashboard
        {
            const int MapWidth = ChartFrame.Width;
            const int MapHeight = ChartFrame.Height;
            RectTransform map, viewport, pointer, heading;
            RawImage chart;
            Text focusLabel, driverKey;
            DrivePlan proposal;
            bool Planning => app.choosingTrip;
            Navigation MapNavigation => Planning ? proposal.Nav : sim.Nav;
            Vehicle MapCar => Planning ? proposal.Car : sim.User;
            Text mapTitle, mapCaption, mapScale, mapHint;
            RectTransform pin, clearPin;
            RouteRibbon trace;
            StreetSpeedLayer speeds;
            Image speedToggle;
            Text speedLabel;
            RectTransform roadKey, speedKey;
            Rect mapArea;
            bool trafficOn;
            Vector2 mapCenter;
            bool movedMap;
            string mapWarning;
            int zoom;

            float Scale => MapHeight / mapArea.width;

            void BuildMap()
            {
                map = Card(root, 160, 33, 1280, 834, Navy, .996f).rectTransform;
                mapTitle = Label(map, "", 35, 24, 370, 46, 32, White, true);
                mapTitle.resizeTextForBestFit = true;
                mapTitle.resizeTextMinSize = 19;
                mapTitle.resizeTextMaxSize = 32;
                mapTitle.horizontalOverflow = HorizontalWrapMode.Wrap;
                mapTitle.verticalOverflow = VerticalWrapMode.Truncate;
                parkingToggle = Button(map, 408, 34, 111, 48, "", ToggleParking);
                parkingToggle.name = "공영주차 표시";
                Label(parkingToggle.transform, "P  주차장", 0, 0, 111, 48, 17, White, true, Middle);
                speedToggle = Button(map, 533, 34, 117, 48, "", MapAction);
                speedLabel = Label(speedToggle.transform, "", 0, 0, 117, 48, 17, White, true, Middle);
                clearPin = Button(map, 664, 34, 111, 48, "안내 종료", ClearPin, Surface, Orange, 17).rectTransform;
                var focus = Button(map, 787, 34, 118, 48, "", Recenter);

                focusLabel = Label(focus.transform, "", 0, 0, 118, 48, 17, White, true, Middle);
                mapCaption = Label(map, "", 37, 69, 368, 26, 17, Hint);
                mapCaption.resizeTextForBestFit = true;
                mapCaption.resizeTextMinSize = 14;
                mapCaption.resizeTextMaxSize = 17;
                mapCaption.horizontalOverflow = HorizontalWrapMode.Wrap;
                mapCaption.verticalOverflow = VerticalWrapMode.Truncate;
                Button(map, 920, 34, 53, 48, "−", () => Zoom(-1), Surface, White, 24);
                Button(map, 1064, 34, 53, 48, "+", () => Zoom(1), Surface, White, 24);
                mapScale = Label(map, "", 977, 34, 83, 48, 18, White, true, Middle);
                Button(map, 1132, 34, 114, 48, "닫기  G", app.CloseMap, Accent, Black);

                viewport = Rect(map, "주행 지도", 34, 115, MapWidth, MapHeight);
                viewport.gameObject.AddComponent<RectMask2D>();

                RectTransform paper = Rect(viewport, "테헤란로", 0, 0, MapHeight, MapWidth);

                paper.pivot = new Vector2(.5f, .5f);
                paper.anchoredPosition = new Vector2(MapWidth * .5f, -MapHeight * .5f);
                paper.localRotation = Quaternion.Euler(0, 0, -90);
                chart = paper.gameObject.AddComponent<RawImage>();
                chart.raycastTarget = true;

                var input = viewport.gameObject.AddComponent<MapGesture>();

                input.click = PointMap;
                input.pan = Pan;

                var layer = Rect(viewport, "방향별 교통", 0, 0, MapWidth, MapHeight);

                speeds = layer.gameObject.AddComponent<StreetSpeedLayer>();
                speeds.raycastTarget = false;
                trace = Rect(viewport, "목적지 안내", 0, 0, MapWidth, MapHeight).gameObject.AddComponent<RouteRibbon>();
                trace.raycastTarget = false;

                AddHub(2978);
                AddHub(2217);
                AddHub(2212);
                AddHub(1424, "신논현역");
                AddHub(3211, "언주역");
                AddHub(3199, "선정릉역");
                AddHub(3002);
                AddHub(3021);
                AddHub(2214);
                AddHub(2219);
                AddHub(2207);
                AddHub(3049);
                AddHub(3048);
                AddHub(2967);
                AddHub(3009, "도성초교");
                AddHub(3984);
                AddHub(2946);
                AddHub(2968, "우성아파트");
                AddHub(3054);
                AddHub(2984, "경복아파트");
                AddHub(3022, "은마아파트");
                AddPlace("선정릉", -389, 2223);
                AddPlace("봉은사로", -761, 505, true);
                AddPlace("도곡로", 1001, 615, true);
                AddPlace("역삼로", 490, 1186, true);
                AddPlace("강남대로", -381, -4, true);
                AddPlace("삼성로", -351, 2737, true);
                AddPlace("논현로", -416, 880, true);
                AddPlace("테헤란로20길", 65, 596, true);
                AddPlace("테헤란로44길", 89, 1584, true);
                AddPlace("테헤란로64길", 135, 2190, true);
                AddPlace("테헤란로68길", 125, 2297, true);
                AddPlace("언주로", 267, 1428, true);
                AddPlace("선릉로", 248, 2018, true);

                BuildOriginLabels();
                BuildParkingLabels();
                pin = Rect(viewport, "도착 지점", 0, 0, 28, 28);
                Dot(pin, 0, 0, 28, Black);
                Dot(pin, 3, 3, 22, Orange);
                Dot(pin, 9, 9, 10, White);

                pointer = Rect(viewport, "현재 위치", 0, 0, 36, 36);
                Dot(pointer, 3, 3, 30, 0x224567);
                Dot(pointer, 7, 7, 22, White);
                Dot(pointer, 10, 10, 16, 0x227ed5);
                heading = Rect(pointer, "주행 방향", 0, 0, 36, 36);
                heading.pivot = new Vector2(.5f, .5f);
                heading.anchoredPosition = new Vector2(18, -18);
                Line(heading, 34, 10, 42, 18, 4, White);
                Line(heading, 42, 18, 34, 26, 4, White);

                BuildLegend();
            }

            void BuildLegend()
            {
                roadKey = Rect(map, "도로 범례", 36, 748, 594, 40);
                Dot(roadKey, 0, 13, 14, 0x3b99e8);
                driverKey = Label(roadKey, "내 위치", 24, 0, 107, 40, 17, White);
                Block(roadKey, 128, 18, 26, 4, 0x42bfb2);
                Label(roadKey, "주요 도로", 166, 0, 112, 40, 17, White);
                Block(roadKey, 286, 18, 26, 4, 0x92afba);
                Label(roadKey, "이면도로", 323, 0, 104, 40, 17, White);
                Line(roadKey, 444, 13, 452, 20, 3, Orange);
                Line(roadKey, 452, 20, 444, 27, 3, Orange);
                Label(roadKey, "일방통행", 469, 0, 110, 40, 17, White);

                speedKey = Rect(map, "모의 교통 범례", 36, 748, 602, 40);
                Label(speedKey, "모의 교통  km/h", 0, 0, 143, 40, 17, White, true);
                Block(speedKey, 154, 17, 19, 6, StreetSpeedLayer.Open);
                Label(speedKey, "원활  25 이상", 183, 0, 122, 40, 16, White);
                Block(speedKey, 302, 17, 19, 6, StreetSpeedLayer.Moderate);
                Label(speedKey, "서행  15~25", 331, 0, 113, 40, 16, White);
                Block(speedKey, 442, 17, 19, 6, StreetSpeedLayer.Slow);
                Label(speedKey, "정체  15 미만", 471, 0, 119, 40, 16, White);

                mapHint = Label(map, "", 635, 748, 609, 40, 17, Hint, false, End);
                Label(map, "© OpenStreetMap contributors   ·   서울특별시   ·   회색 도로는 주행 범위 밖일 수 있습니다.",
                    35, 790, 700, 25, 14, Hint);
            }

            void AddHub(int site, string label = null)
            {
                foreach (var node in app.junctions.All)
                {
                    if (node.Site == site)
                    {
                        AddPlace(label ?? node.name, node.center.x, node.center.y);

                        return;
                    }
                }
            }

            void PointMap(Vector2 point, bool clear)
            {
                if (!MapNavigation.Free)
                {
                    mapWarning = "자유 주행에서 목적지를 선택할 수 있습니다";
                    UpdateMap();

                    return;
                }

                if (clear)
                {
                    ClearPin();

                    return;
                }

                if (PickParking(point))
                {
                    return;
                }

                if (Planning && PickOrigin(point))
                {
                    return;
                }

                Vector2 goal = ChartFrame.Point(mapArea, point);
                PointToRoad(new RouteTarget(goal));
            }

            void PointToRoad(RouteTarget target)
            {
                bool found = Planning ? proposal.Pin(target) : sim.Nav.Pin(sim.User, target);

                mapWarning = found ? "" : "주행 가능한 도로 위의 다른 지점을 선택해 주세요";
                UpdateMap();
            }

            void ClearPin()
            {
                if (Planning)
                {
                    proposal.Clear();
                }
                else
                {
                    sim.Nav.CancelPin();
                }

                mapWarning = "";
                UpdateMap();
            }

            void Recenter()
            {
                movedMap = false;
                mapWarning = "";
                zoom = Mathf.Max(zoom, 1);
                UpdateMap();
            }

            void Pan(Vector2 delta)
            {
                if (zoom == 0)
                {
                    return;
                }

                mapCenter += new Vector2(delta.y, -delta.x) / Scale;
                movedMap = true;
                UpdateMap();
            }

            public void Zoom(int amount)
            {
                zoom = Mathf.Clamp(zoom + amount, 0, ChartFrame.MaxZoom);

                if (zoom == 0)
                {
                    movedMap = false;
                }

                UpdateMap();
            }

            public void ZoomAt(int amount, Vector2 mouse)
            {
                bool hit = RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    viewport, mouse, canvas.worldCamera, out Vector2 point
                );

                if (!hit || !viewport.rect.Contains(point))
                {
                    return;
                }

                int next = Mathf.Clamp(zoom + amount, 0, ChartFrame.MaxZoom);
                Vector2 target = ChartFrame.Point(mapArea, point);
                Vector2 delta = point - viewport.rect.center;
                float pixels = Scale * (1 << next) / (1 << zoom);

                mapCenter = target - new Vector2(-delta.y, delta.x) / pixels;
                movedMap = next != 0;
                zoom = next;
                UpdateMap();
            }

            void MapAction()
            {
                if (Planning)
                {
                    app.StartTrip(proposal);

                    return;
                }

                trafficOn = !trafficOn;

                if (trafficOn)
                {
                    speeds.Sample(sim.Traffic, app.charts.Planner.Limits);
                }

                UpdateMap();
            }

            void OpenMap()
            {
                var planner = app.charts.Planner;

                chart.texture = planner.Image;
                movedMap = false;
                mapWarning = "";

                if (Planning)
                {
                    proposal ??= new DrivePlan(app.ground, app.navigation);
                    int seed = app.validating ? 4579 : System.Environment.TickCount;

                    proposal.Open(Prefs.departure, Prefs.density, seed);
                    zoom = 0;
                }
                else if (trafficOn)
                {
                    speeds.Sample(sim.Traffic, planner.Limits);
                }

                UpdateMap();
            }

            void UpdateMap()
            {
                var nav = MapNavigation;
                var driver = MapCar;
                Vector2 position = driver.Position;
                var planner = app.charts.Planner;
                var focus = movedMap ? mapCenter : position;

                mapArea = ChartFrame.Area(planner.Limits, focus, zoom);
                mapCenter = mapArea.center;
                chart.uvRect = planner.Focus(mapArea, zoom);
                UpdateLegend();

                Vector2 ToPanel(Vector2 point) => ChartFrame.Pixel(mapArea, point);

                var guide = nav.Guide;
                bool pinned = nav.Free && (guide.Active || guide.Reached);

                trace.Draw(nav, position, mapCenter, Scale);
                pin.anchoredPosition = ToPanel(guide.Goal) + new Vector2(-14, 14);
                Set(pin, pinned);
                Set(clearPin, pinned);

                DrawMapLabels(ToPanel(position), ToPanel(guide.Goal), pinned);
                pointer.anchoredPosition = ToPanel(position) + new Vector2(-18, 18);
                heading.localRotation = Quaternion.Euler(0, 0, -driver.Heading * Mathf.Rad2Deg);
                UpdateMapHeader(nav, guide, pinned);
            }

            void UpdateLegend()
            {
                bool showTraffic = trafficOn && !Planning;
                bool selected = Planning || showTraffic;

                driverKey.text = Planning ? "출발지" : "내 위치";
                focusLabel.text = Planning ? "출발지로" : "내 위치";
                speedToggle.name = Planning ? "계획 주행 시작" : "교통 표시";
                speedToggle.color = Color(selected ? Accent : Surface);
                speedLabel.text = Planning ? "주행 시작" : trafficOn ? "교통 숨기기" : "교통 표시";
                speedLabel.color = Color(selected ? Black : White);
                speeds.Frame(mapArea);
                speeds.gameObject.SetActive(showTraffic);
                Set(roadKey, !showTraffic);
                Set(parkingToggle.rectTransform, MapNavigation.Free);
                parkingToggle.color = Color(parkingOn ? 0x2070b9 : Surface);
                Set(speedKey, showTraffic);
            }

            void UpdateMapHeader(Navigation nav, RouteGuide guide, bool pinned)
            {
                mapScale.text = $"{1 << zoom}×";
                mapTitle.text = sim.Nav.Road + "    ·    " + Commute.Label(sim.Traffic.Density);
                mapCaption.text = $"{sim.Nav.Course.Title}    ·    {sim.User.Odometer / 1000:F2} km 주행";
                mapHint.text = nav.Free
                    ? "도로 클릭  목적지 지정     ·     휠  확대     ·     드래그  이동"
                    : "휠  확대     ·     드래그  이동     ·     지도에서는 주행이 멈춥니다";

                if (pinned)
                {
                    mapCaption.text = guide.Reached
                        ? guide.Destination + " 도착   ·   계속 주행할 수 있습니다"
                        : $"목적지   {guide.Destination}    ·    남은 거리   {Metres(guide.Remaining)}";
                    mapHint.text = "클릭  목적지 변경    ·    우클릭  해제    ·    휠  확대    ·    드래그  이동";
                }

                if (Planning)
                {
                    var chosen = Departure.All[proposal.Start];

                    mapTitle.text = $"{chosen.Title} 출발    ·    {Commute.Label(Prefs.density)}";
                    mapCaption.text = pinned
                        ? $"{chosen.Road}   →   {guide.Destination}    ·    {Metres(guide.Remaining)}"
                        : $"{chosen.Road}   ·   목적지 없이 출발할 수 있습니다";
                    mapHint.text = "지점 선택  출발지 변경    ·    도로 클릭  목적지 지정    ·    우클릭  해제";
                }
                else if (trafficOn)
                {
                    mapHint.text = "현재 방향별 승용차 평균 속도    ·    96 m 구간에 2대 이상일 때 표시";
                }

                if (parkingOn && nav.Free)
                {
                    mapHint.text = "P  빈 일반 구획 수   ·   주차장 선택 시 오른쪽 빈자리로 안내";
                }

                if (!string.IsNullOrEmpty(mapWarning))
                {
                    mapCaption.text = mapWarning;
                }

                mapCaption.color = Color(string.IsNullOrEmpty(mapWarning) ? Hint : Orange);
            }
        }
    }
}
