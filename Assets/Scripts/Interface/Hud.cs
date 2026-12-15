using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            RectTransform guidance, speed, coach, tutorial, caution, meter;
            Text roadName, upcoming, distance, km, gear, limit, note, startTip, device, gasLabel, stopLabel;
            Text signalCaption, laneHint, gapValue, laneValue, steering, status, trip;
            RectTransform arrowLamp;
            Image speedRing, leftLed, rightLed, gas, brake, position, glow;
            Image[] signalLights;
            RectTransform straight, rightTurn;
            float nextRefresh;

            void BuildHud()
            {
                guidance = Card(hud, 30, 28, 322, 102, Black, .91f).rectTransform;
                var directions = Card(guidance, 12, 12, 78, 78, 0x1b3d40).rectTransform;

                straight = Rect(directions, "직진", 0, 0, 78, 78);
                straight.pivot = new Vector2(.5f, .5f);
                straight.anchoredPosition = new Vector2(39, -39);
                Line(straight, 39, 54, 39, 23, 5, Accent);
                Line(straight, 39, 21, 26, 35, 5, Accent);
                Line(straight, 39, 21, 52, 35, 5, Accent);
                rightTurn = Rect(directions, "회전", 0, 0, 78, 78);
                rightTurn.pivot = new Vector2(.5f, .5f);
                rightTurn.anchoredPosition = new Vector2(39, -39);
                Line(rightTurn, 25, 57, 25, 32, 5, Accent);
                Line(rightTurn, 23, 32, 56, 32, 5, Accent);
                Line(rightTurn, 56, 32, 43, 19, 5, Accent);
                Line(rightTurn, 56, 32, 43, 45, 5, Accent);
                roadName = Label(guidance, "", 105, 14, 196, 22, 17, Accent, true);
                upcoming = Label(guidance, "", 105, 37, 196, 30, 23, White, true);
                distance = Label(guidance, "", 105, 68, 196, 22, 16, Hint);

                foreach (var value in new[] { upcoming, distance })
                {
                    value.resizeTextForBestFit = true;
                    value.resizeTextMinSize = 14;
                    value.resizeTextMaxSize = value.fontSize;
                    value.horizontalOverflow = HorizontalWrapMode.Wrap;
                    value.verticalOverflow = VerticalWrapMode.Truncate;
                }

                coach = Card(hud, 30, 139, 322, 52, Black, .87f).rectTransform;
                signalLights = new[]
                {
                    Dot(coach, 15, 18, 15, Border),
                    Dot(coach, 36, 18, 15, Border),
                    Dot(coach, 78, 18, 15, Border),
                };
                Dot(coach, 57, 18, 15, Border);
                arrowLamp = Rect(coach, "좌회전 신호", 56, 17, 17, 17);
                Line(arrowLamp, 2, 8.5f, 15, 8.5f, 2.8f, Accent);
                Line(arrowLamp, 2, 9, 8, 3, 2.8f, Accent);
                Line(arrowLamp, 2, 8, 8, 14, 2.8f, Accent);
                signalCaption = Label(coach, "", 105, 0, 207, 52, 17, White, true);
                laneHint = Label(coach, "", 16, 45, 290, 24, 16, Accent, true);

                speed = Card(hud, 30, 757, 288, 111, Black, .89f).rectTransform;
                speedRing = Dot(speed, 16, 24, 62, 0xde4144);
                Dot(speed, 22, 30, 50, White);
                limit = Label(speed, "", 16, 22, 62, 64, 29, Black, true, Middle);
                km = Label(speed, "", 82, 5, 109, 79, 57, White, true, End);
                gear = Label(speed, "", 206, 17, 56, 35, 25, Accent, true);
                Label(speed, "km/h", 206, 48, 56, 20, 16, Hint);
                status = Label(speed, "", 92, 75, 167, 22, 15, Hint, true, End);
                leftLed = Dot(speed, 93, 14, 9, Accent);
                rightLed = Dot(speed, 254, 14, 9, Accent);

                caution = Card(hud, 575, 55, 450, 58, Black, .91f).rectTransform;
                glow = Dot(caution, 17, 24, 10, Orange);
                note = Label(caution, "", 26, 0, 398, 58, 21, White, true, Middle);

                tutorial = Card(hud, 393, 802, 814, 67, Black, .95f).rectTransform;
                startTip = Label(tutorial, "", 25, 0, 239, 67, 20, Accent, true);
                Block(tutorial, 263, 18, 1, 31, Border);
                HintKey(tutorial, 284, "F1", "코스");
                HintKey(tutorial, 407, "F2", "휠 설정");
                HintKey(tutorial, 554, "Tab", "시점");
                HintKey(tutorial, 680, "Esc", "메뉴");
                device = Label(hud, "", 1215, 838, 350, 34, 16, White, true, End);

                meter = Card(hud, 1243, 697, 327, 171, Black, .91f).rectTransform;
                gasLabel = Label(meter, "가속", 17, 14, 87, 25, 16, White, true);
                stopLabel = Label(meter, "제동", 17, 45, 87, 25, 16, White, true);
                Block(meter, 111, 23, 193, 8, Border);
                Block(meter, 111, 54, 193, 8, Border);
                gas = Block(meter, 111, 23, 0, 8, Accent);
                brake = Block(meter, 111, 54, 0, 8, Red);
                steering = Label(meter, "", 17, 80, 83, 24, 16, White, true);
                Block(meter, 111, 89, 193, 6, Border);
                Block(meter, 207, 84, 1, 16, Hint);
                position = Dot(meter, 200, 85, 14, White);
                gapValue = Label(meter, "", 17, 114, 289, 24, 16, Hint);
                laneValue = Label(meter, "", 17, 138, 289, 24, 16, Hint);
                trip = Label(hud, "", 1194, 839, 375, 32, 16, White, true, End);
            }

            void HintKey(Transform parent, int x, string key, string caption)
            {
                var button = Card(parent, x, 17, 49, 33, Border);

                Label(button.transform, key, 0, 0, 49, 33, 16, White, true, Middle);
                Label(parent, caption, x + 58, 0, 81, 67, 17, White);
            }

            static void Set(RectTransform item, bool show)
            {
                if (item.gameObject.activeSelf != show)
                {
                    item.gameObject.SetActive(show);
                }
            }

            static string Metres(float distance)
            {
                return distance > 999 ? $"{distance / 1000:F1} km" : $"{Mathf.CeilToInt(Mathf.Max(0, distance))} m";
            }

            void UpdateHud()
            {
                bool opening = Current == Page.Ready;
                bool show = app.hud;
                bool coachOn = show && Prefs.showCoach && sim.Next != null && sim.StopDistance < 240;
                bool turning = sim.Nav.ShowTurn;
                bool adjusted = Prefs.fov < 55 || Prefs.seat != 0 || Prefs.back != 0;
                bool dial = show && (Prefs.camera != View.Cabin || Prefs.gauges || opening || adjusted);
                bool instruments = show && Prefs.gauges && !opening;
                var v = sim.User;

                Set(guidance, show);
                Set(straight, !turning);
                Set(rightTurn, turning);
                rightTurn.localScale = sim.Nav.Turn < 0 ? new Vector3(-1, 1, 1) : Vector3.one;
                Set(speed, dial);
                Set(tutorial, opening && show);
                Set(coach, coachOn);
                Set(meter, instruments);
                device.enabled = opening && show;
                trip.enabled = show && !instruments && !opening && Prefs.camera != View.Cabin;
                rightLed.enabled = sim.Flash && sim.Indicator > 0;
                leftLed.enabled = sim.Flash && (sim.Indicator < 0 || sim.Indicator == 2);

                if (!opening && Time.unscaledTime < nextRefresh && !app.validating)
                {
                    return;
                }

                nextRefresh = Time.unscaledTime + .048f;
                float top = Prefs.lowerGuidance ? Mathf.Clamp(86 / Mathf.Max(.1f, canvas.scaleFactor), 28, 165) : 28;

                guidance.anchoredPosition = new Vector2(30, -top);
                coach.anchoredPosition = new Vector2(30, -top - 111);
                roadName.text = sim.Nav.Road;
                upcoming.text = turning ? sim.Nav.Destination : sim.Next?.node.name ?? sim.Nav.Destination;
                distance.text = turning
                    ? $"{Metres(sim.Nav.UntilTurn)} 후 우회전"
                    : $"남은 거리   {Metres(sim.Nav.Remaining)}";

                if (sim.Nav.Free)
                {
                    FreeGuidance(turning);
                }
                else if (app.series.Active)
                {
                    roadName.text = app.series.Progress;
                }

                if (sim.Nav.Course.Drill)
                {
                    upcoming.text = sim.Nav.Course.Title;
                    distance.text = opening ? "돌발 연습" : "주행 중";
                }

                if (sim.Nav.Route == Route.BlindSpot)
                {
                    distance.text = sim.Hazard.ChangedLane ? "차로 안에서 직진" : "후방 확인 후 왼쪽 한 차로 이동";
                    straight.localRotation = Quaternion.Euler(0, 0, sim.Hazard.ChangedLane ? 0 : 38);
                }
                else
                {
                    straight.localRotation = Quaternion.identity;
                }

                if (coachOn)
                {
                    UpdateSignal();
                }

                if (dial)
                {
                    limit.text = sim.Nav.Limit.ToString();
                    km.text = Mathf.RoundToInt(v.Kph).ToString();
                    km.color = Color(v.Kph > sim.Nav.Limit + 1 ? Red : White);
                    gear.text = v.Reverse ? "R" : $"D{v.Gear}";
                    status.text = v.Holding ? "정차" : $"{v.Rpm:F0} rpm";
                }

                if (opening)
                {
                    device.text = app.UsingWheel ? "레이싱 휠 연결됨" : "키보드  ·  WASD / 방향키";
                    startTip.text = !app.UsingWheel ? "W  또는  ↑  로 출발" :
                        app.waitingForRelease ? "가속 페달을 놓으세요" : "가속 페달로 출발";
                }
                else if (instruments)
                {
                    UpdatePedals(v);
                }
                else if (trip.enabled)
                {
                    trip.text = $"{v.Odometer / 1000:F2} km     {TimeText(sim.Duration)}";
                }

                UpdateNotice(show && Prefs.showCoach);
            }

            void UpdatePedals(Vehicle driver)
            {
                var pedal = sim.Pedals;
                var gap = sim.TimeGap;
                var lane = sim.Lane;

                gasLabel.text = $"가속   {pedal.gas * 100:F0}%";
                stopLabel.text = $"제동   {(pedal.handbrake ? 100 : pedal.brake * 100):F0}%";
                gas.rectTransform.sizeDelta = new Vector2(pedal.gas * 193, 8);
                brake.rectTransform.sizeDelta = new Vector2((pedal.handbrake ? 1 : pedal.brake) * 193, 8);
                steering.text = $"휠  {driver.WheelAngle:F0}°";
                position.rectTransform.anchoredPosition = new Vector2(200 + 95 * pedal.steer, -85);
                gapValue.text = float.IsInfinity(gap) ? "앞차 간격    —" : $"앞차 간격    {sim.Following:F1} m   /   {gap:F1}초";
                laneValue.text = lane.HasBoth ? $"차로 중앙에서    {lane.Deviation:+0.00;-0.00;0} m" : "차로 중앙에서    —";
            }

            void UpdateSignal()
            {
                StopGate signal = sim.Next;
                LightState state = signal.At(sim.Clock);
                bool ending = state == LightState.Red && signal.node.LeftClearance(signal.approach, sim.Clock);
                bool amber = state == LightState.Yellow || ending;
                string title = state switch
                {
                    LightState.Green => sim.Next.LeftAt(sim.Clock) ? "직진·좌회전" : "진행",
                    LightState.Yellow => "황색",
                    LightState.Left => "좌회전",
                    _ => "정지",
                };

                Set(arrowLamp, signal.LeftAt(sim.Clock));
                signalCaption.text = $"{title}    정지선   {Metres(sim.StopDistance)}";
                signalLights[0].color = Color(state == LightState.Red || state == LightState.Left ? Red : Border);
                signalLights[1].color = Color(amber ? 0xffc456 : Border);
                signalLights[2].color = Color(state == LightState.Green ? Accent : Border);

                var lane = sim.Traffic.ApproachLane(sim.User.Position, signal);
                bool visible = lane.Incoming > 0 && !sim.User.Reverse;

                coach.sizeDelta = new Vector2(322, visible ? 80 : 52);
                laneHint.enabled = visible;

                if (visible)
                {
                    laneHint.color = Color(lane.Outgoing == 0 ? Orange : Accent);
                    laneHint.text = lane switch
                    {
                        { UTurnOnly: true } => "유턴 전용   ·   보행 신호 시",
                        { LeftOnly: true } => "1차로   ·   좌회전 전용",
                        { RightOnly: true } => $"{lane.Incoming}차로   ·   우회전 전용",
                        _ => $"{lane.Incoming}차로 직진   →   교차로 건너 {lane.Outgoing}차로",
                    };
                }
            }

            void FreeGuidance(bool turning)
            {
                var guide = sim.Nav.Guide;
                string label = sim.Nav.OneWay ? "일방통행" : Commute.Label(sim.Traffic.Density);

                if (!guide.Active)
                {
                    roadName.text = "자유 주행   ·   " + label;
                    upcoming.text = sim.Nav.Road;

                    var bay = guide.Target.Bay;

                    if (guide.Reached && bay != null && (sim.User.Position - bay.Point).sqrMagnitude < 27 * 27)
                    {
                        float along = Vector2.Dot(bay.Point - sim.User.Position, bay.Axis);

                        upcoming.text = guide.Destination;
                        distance.text = Mathf.Abs(along) < 1
                            ? "주차면 옆    ·    정차 후 V 후진"
                            : $"빈자리   {(along > 0 ? "앞" : "뒤")} {Mathf.Abs(along):F1} m   ·   정차 후 V";

                        return;
                    }

                    distance.text = guide.Reached
                        ? "목적지 도착   ·   G  지도"
                        : $"{sim.User.Odometer / 1000:F2} km    ·    G  지도";

                    return;
                }

                string direction = sim.Nav.Turn < 0 ? "좌회전" : "우회전";

                roadName.text = sim.Nav.Road + (sim.Nav.OneWay ? "   ·   일방통행" : "");
                upcoming.text = turning ? sim.Nav.DisplayStreet : guide.Destination;
                distance.text = turning
                    ? $"{Metres(guide.UntilTurn)} 후 {direction}"
                    : $"{Metres(guide.Remaining)} 남음   ·   G  지도";

                if (guide.OffPath)
                {
                    distance.text = "경로 이탈   ·   G  지도";
                }
            }

            void UpdateNotice(bool enabled)
            {
                string title = sim.Advice;
                int color = sim.Warning ? Orange : Accent;

                if (sim.Nav.Lost || sim.Nav.WrongWay)
                {
                    title = sim.Nav.Lost ? "연습 경로를 벗어났습니다" : "주행 방향을 확인하세요";
                    color = Orange;
                }
                else if (sim.MustYield)
                {
                    title = "횡단보도에 보행자가 있습니다";
                    color = Orange;
                }
                else if (sim.Nav.Free && !float.IsInfinity(sim.RoadEnd) && title.Length == 0)
                {
                    title = $"앞쪽 도로 끝까지 약 {sim.RoadEnd:F0} m   ·   G 지도";
                    color = Orange;
                }
                else if (sim.User.Kph > sim.Nav.Limit + 2 && title.Length == 0)
                {
                    title = sim.Nav.Local
                        ? "이면도로 주행 기준   30 km/h"
                        : $"주행 기준   {sim.Nav.Limit} km/h";
                    color = Orange;
                }
                else if (sim.TimeGap < 1 && sim.User.Kph > 15 && title.Length == 0)
                {
                    title = $"앞차 간격   {sim.TimeGap:F1}초";
                    color = Orange;
                }

                Set(caution, enabled && title.Length > 0);
                note.text = title;
                glow.color = Color(color);
            }
        }
    }
}
