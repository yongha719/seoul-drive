using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        static void PressPanel(RectTransform panel, Vector2 point)
        {
            var events = EventSystem.current;
            var probe = new PointerEventData(events);
            var hits = new List<RaycastResult>();
            var camera = panel.GetComponentInParent<Canvas>().worldCamera;

            probe.position = RectTransformUtility.WorldToScreenPoint(camera, panel.TransformPoint(point));
            probe.button = PointerEventData.InputButton.Left;
            events.RaycastAll(probe, hits);

            if (hits.Count == 0)
            {
                throw new InvalidOperationException($"화면 입력이 가려졌습니다. {panel.name} {probe.position}");
            }

            probe.pointerPressRaycast = hits[0];
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, probe, ExecuteEvents.pointerClickHandler);
        }

        static void PressButton(string title)
        {
            var target = GameObject.Find(title);

            if (!target || !target.TryGetComponent<UnityEngine.UI.Button>(out var button))
            {
                throw new InvalidOperationException($"주행 버튼을 찾지 못했습니다. {title}");
            }

            var rect = (RectTransform)button.transform;

            PressPanel(rect, rect.rect.center);
        }

        IEnumerator RenderMenu()
        {
            ui.Refresh();
            Canvas.ForceUpdateCanvases();
            daylight.Eye.Render();

            yield return null;
        }

        IEnumerator CheckPlan()
        {
            var here = sim.User.Position;
            var time = sim.Clock;
            int selected = options.departure;
            int hanti = Array.FindIndex(Departure.All, item => item.Title == "한티역");
            IEnumerator Preview()
            {
                yield return RenderMenu();
                PressButton("주행 계획 열기");

                yield return RenderMenu();

                var panel = GameObject.Find("주행 지도").GetComponent<RectTransform>();
                var area = ChartFrame.Area(charts.Planner.Limits, here, 0);

                PressPanel(panel, ChartFrame.Pixel(area, Departure.All[hanti].Position));
                yield return RenderMenu();
                PressPanel(panel, ChartFrame.Pixel(area, new Vector2(-845, 1861)));
            }

            SetPage(Page.Courses);
            yield return Preview();
            CloseMap();

            if (sim.Clock != time || sim.User.Position != here || page != Page.Courses ||
                selected != options.departure)
            {
                throw new InvalidOperationException("계획 취소 후 주행이 바뀌었습니다.");
            }

            yield return CheckParkingTrip(here);
            SetPage(Page.Courses);
            yield return Preview();
            yield return DriverCapture("plan", View.Cabin);
            PressButton("계획 주행 시작");

            yield return CheckDeparture("preparing-trip");

            if (sim.DepartureIndex != hanti || !sim.Nav.Free || sim.Nav.Road != "도곡로" ||
                !sim.Nav.Guide.Active || sim.Nav.Guide.Destination != "선릉로112길" ||
                page != Page.Ready || sim.Traffic.Contact(sim.User) != null)
            {
                throw new InvalidOperationException($"출발지 선택 실패 {sim.DepartureIndex} {sim.Nav.Guide.Destination}");
            }

            Debug.Log($"Seoul Drive plan Hanti to {sim.Nav.Guide.Destination}, {sim.Nav.Remaining:F1} m");
            yield return DriverCapture("hanti-start", View.Cabin);
            options.departure = selected;
        }

        IEnumerator CheckParkingTrip(Vector2 here)
        {
            var goal = Array.Find(ground.Parking.Lots, item => item.code == 69);

            yield return RenderMenu();
            PressButton("주행 계획 열기");
            yield return RenderMenu();
            PressButton("공영주차 표시");
            yield return RenderMenu();

            var panel = GameObject.Find("주행 지도").GetComponent<RectTransform>();
            var overview = ChartFrame.Area(charts.Planner.Limits, here, 0);

            PressPanel(panel, ChartFrame.Pixel(overview, goal.center));
            yield return RenderMenu();
            yield return DriverCapture("parking-plan", View.Cabin);
            PressButton("계획 주행 시작");
            yield return CheckDeparture();

            var guide = sim.Nav.Guide;
            var bay = guide.Target.Bay;

            if (!guide.Active || bay?.facility != goal || bay.reserved ||
                sim.Traffic.Parking.Occupied(bay, out _))
            {
                throw new InvalidOperationException(
                    $"선택한 주차장과 출발 상태가 다릅니다. {bay?.facility.name} {bay?.slot} → {goal.name}");
            }

            Debug.Log($"Seoul Drive planned parking {guide.Destination} slot {bay.slot}, {guide.Remaining:F0} m");
            yield return DriverCapture("parking-guidance", View.Cabin);

            ShowMap();
            yield return RenderMenu();
            PressButton("공영주차 표시");
            CloseMap();
        }

        IEnumerator CheckMapInput()
        {
            // Start with an actual event-system hit. A disabled chart or another
            // card intercepting clicks should fail the installed player's check.
            var panel = GameObject.Find("주행 지도").GetComponent<RectTransform>();
            var camera = panel.GetComponentInParent<Canvas>().worldCamera;
            var events = EventSystem.current;
            var probe = new PointerEventData(events);
            var hits = new List<RaycastResult>();
            var here = sim.User.Position;
            float clock = sim.Clock;

            void Click(float x, float y, PointerEventData.InputButton button)
            {
                probe.position = RectTransformUtility.WorldToScreenPoint(camera, panel.TransformPoint(x, -y, 0));
                probe.button = button;
                events.RaycastAll(probe, hits);

                if (hits.Count == 0)
                {
                    throw new InvalidOperationException("No map input surface");
                }

                probe.pointerPressRaycast = hits[0];
                ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, probe, ExecuteEvents.pointerClickHandler);
            }

            var overview = ChartFrame.Area(charts.Planner.Limits, here, 0);
            var east = ChartFrame.Pixel(overview, new Vector2(479, 1668));
            var north = ChartFrame.Pixel(overview, new Vector2(-845, 1861));
            var traffic = GameObject.Find("교통 표시").GetComponent<UnityEngine.UI.Button>();

            traffic.onClick.Invoke();
            yield return DriverCapture("map-traffic", View.Cabin);

            var layer = GameObject.Find("방향별 교통").GetComponent<StreetSpeedLayer>();

            if (layer.Sections < 10 || layer.Sections > layer.Available)
            {
                throw new InvalidOperationException($"모의 교통 표시 오류 {layer.Sections}/{layer.Available}");
            }

            Debug.Log($"Seoul Drive traffic layer {layer.Sections} directional sections");
            traffic.onClick.Invoke();

            // Confirm both a real UI hit on the previously cropped street and
            // cursor-anchored zoom. The same pixel must still pick that street.
            Click(north.x, -north.y, PointerEventData.InputButton.Left);

            if (!sim.Nav.Guide.Active || sim.Nav.Guide.Destination != "선릉로112길")
            {
                throw new InvalidOperationException($"지도 북쪽 선택 실패 {sim.Nav.Guide.Destination}");
            }

            yield return DriverCapture("map-north", View.Cabin);
            ui.ZoomAt(2, probe.position);
            Canvas.ForceUpdateCanvases();
            Click(north.x, -north.y, PointerEventData.InputButton.Left);

            if (!sim.Nav.Guide.Active || sim.Nav.Guide.Destination != "선릉로112길")
            {
                throw new InvalidOperationException($"확대 후 목적지 불일치 {sim.Nav.Guide.Destination}");
            }

            yield return DriverCapture("map-zoom", View.Cabin);
            ui.Zoom(-2);
            Canvas.ForceUpdateCanvases();

            // Yeoksam-ro, between Eonju-ro and Seolleung-ro.
            Click(east.x, -east.y, PointerEventData.InputButton.Left);

            if (!sim.Nav.Guide.Active || sim.Nav.Guide.Destination != "역삼로" || sim.Nav.Remaining < 1200)
            {
                throw new InvalidOperationException("Map click did not produce a route to Yeoksam-ro");
            }

            if (!Application.isEditor)
            {
                if (navigation == null || navigation.Loads == 0 || navigation.Resident > 8)
                {
                    throw new InvalidOperationException("Standalone map failed to use a bounded route cache");
                }

                Debug.Log($"Seoul Drive navigator {navigation.Resident}/{navigation.Count} sectors, " +
                    $"{navigation.Loads} reads, {navigation.LastShortcuts} regional shortcuts");
            }

            yield return DriverCapture("waypoint", View.Cabin);
            SetPage(Page.Driving);

            yield return DriverCapture("guided", View.Cabin);
            SetPage(Page.Map);

            yield return null;

            Click(east.x, -east.y, PointerEventData.InputButton.Right);

            if (sim.Nav.Guide.Active || sim.Nav.Remaining > 0 || sim.Clock != clock || sim.User.Position != here)
            {
                throw new InvalidOperationException("Clear pin must preserve the paused vehicle");
            }

            if (charts.Cabin.Uploads == 0 || charts.Planner.Uploads == 0 ||
                charts.Planner.PeakUpdates > charts.Planner.Slots || charts.Cabin.PeakUpdates > charts.Cabin.Slots)
            {
                throw new InvalidOperationException("안내 지도 조각 갱신 검사 실패");
            }

            PressButton("공영주차 표시");
            yield return RenderMenu();

            var lot = Array.Find(ground.Parking.Lots, item => item.code == 64);
            var point = ChartFrame.Pixel(overview, lot.center);

            PressPanel(panel, point);
            yield return RenderMenu();
            yield return DriverCapture("parking-map", View.Cabin);

            var bay = sim.Nav.Guide.Target.Bay;

            if (bay?.facility != lot || bay.reserved || sim.Traffic.Parking.Occupied(bay, out _))
            {
                throw new InvalidOperationException("진행 중 주차장 선택 오류");
            }

            PressButton("공영주차 표시");
            Click(east.x, -east.y, PointerEventData.InputButton.Right);

            if (sim.Nav.Guide.Target.Bay != null || sim.Clock != clock || sim.User.Position != here)
            {
                throw new InvalidOperationException("주차 위치 해제 후 주행 상태가 바뀌었습니다.");
            }

            Debug.Log($"Seoul Drive planner {charts.Planner.Slots} slots, cabin {charts.Cabin.Slots}, " +
                $"{charts.Reads} reads, pin north and south, zoom, clear and stationary player passed");
        }
    }
}
