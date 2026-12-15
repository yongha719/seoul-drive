using System;
using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            static readonly string[] Cameras = { "운전석", "전방", "차량 뒤", "보닛" };
            static readonly string[] Skies = { "시간대 연동", "낮", "노을", "저녁", "새벽" };
            readonly Text[] choices = new Text[13];
            readonly Text[] stats = new Text[8];
            readonly Text[] names = new Text[8];
            Text outcome, summary, reportTip, reportLabel;

            static string TimeText(float duration)
            {
                return $"{(int)duration / 60:00}:{(int)duration % 60:00}";
            }

            void Change(Action change)
            {
                change();
                app.Configure(true);
                UpdateOptions();
            }

            void Option(int index, string title, Action<int> edit)
            {
                int x = index < 6 || index == 12 ? 0 : 427;
                int rowIndex = index == 12 ? 6 : index % 6;
                int y = 124 + rowIndex * 68;
                var row = Card(settings, x, y, 402, 63, Surface);

                Label(row.transform, title, 17, 0, 167, 63, 18, White, true);
                Button(row.transform, 184, 10, 42, 43, "−", () => Change(() => edit(-1)), Border, White, 21);
                choices[index] = Label(row.transform, "", 227, 0, 118, 63, 18, Accent, true, Middle);
                Button(row.transform, 346, 10, 42, 43, "+", () => Change(() => edit(1)), Border, White, 22);
            }

            void BuildOptions()
            {
                Header(settings, "환경 설정", "주행 중 F4로 길 안내 위치를 바꿀 수 있습니다. 설정은 이 PC에 저장됩니다.");
                Option(0, "카메라 시점", d => Prefs.camera = (View)(((int)Prefs.camera + d + 4) % 4));
                Option(1, "세로 시야각", d => Prefs.fov = Mathf.Clamp(Prefs.fov + d, 40, 85));
                Option(2, "시트 높이", d => Prefs.seat = Mathf.Clamp(Prefs.seat + d, -7, 10));
                Option(3, "시트 앞뒤", d => Prefs.back = Mathf.Clamp(Prefs.back + 2 * d, -8, 18));
                Option(4, "차체 흔들림", d => Prefs.motion = Mathf.Clamp(Prefs.motion + 10 * d, 0, 110));
                Option(5, "실시간 미러", _ => Prefs.mirrors = !Prefs.mirrors);
                Option(6, "그래픽", _ => Prefs.high = !Prefs.high);
                Option(7, "화면 밝기", d => Prefs.exposure = Mathf.Clamp(Prefs.exposure + d, -12, 12));
                Option(8, "소리 크기", d =>
                {
                    Prefs.volume = Mathf.Clamp(Prefs.volume + 5 * d, 0, 100);
                    Prefs.audio = Prefs.volume > 0;
                });
                Option(9, "연습 도움말", _ => Prefs.showCoach = !Prefs.showCoach);
                Option(10, "입력·차간거리", _ => Prefs.gauges = !Prefs.gauges);
                Option(11, "오토홀드", _ => Prefs.autoHold = !Prefs.autoHold);
                Option(12, "하늘과 조명", d =>
                {
                    int index = ((int)Prefs.lighting + d + Skies.Length) % Skies.Length;

                    Prefs.lighting = (CitySky)index;
                });

                Label(settings, "교통량을 유지한 채 밝은 낮에도 연습할 수 있습니다.",
                    427, 533, 402, 62, 16, Hint);
                Button(settings, 637, 610, 192, 51, "기본값 복원", () => Change(() => app.options = new Preferences()), Border);
                Label(settings, "오토홀드를 끄면 정차 후 브레이크를 놓을 때 차가 서서히 움직입니다.",
                    0, 610, 612, 51, 16, Hint);
            }

            static string On(bool value)
            {
                return value ? "켜짐" : "꺼짐";
            }

            void UpdateOptions()
            {
                choices[0].text = Cameras[(int)Prefs.camera];
                choices[1].text = $"{Prefs.fov}°";
                choices[2].text = $"{Prefs.seat:+0;-0;0} cm";
                choices[3].text = $"{-Prefs.back:+0;-0;0} cm";
                choices[4].text = $"{Prefs.motion}%";
                choices[5].text = On(Prefs.mirrors);
                choices[6].text = Prefs.high ? "고화질" : "성능 우선";
                choices[7].text = $"{Prefs.exposure / 10f:+0.0;-0.0;0.0} EV";
                choices[8].text = Prefs.audio ? $"{Prefs.volume}%" : "음소거";
                choices[9].text = On(Prefs.showCoach);
                choices[10].text = On(Prefs.gauges);
                choices[11].text = On(Prefs.autoHold);
                choices[12].text = Skies[(int)Prefs.lighting];
            }

            void BuildHelp()
            {
                Header(help, "조작과 자료", "G로 지도를 엽니다. F2에서 휠을 보정하고 F4로 운전 안내 위치를 옮깁니다.");
                string[] commands =
                {
                    "가속  /  브레이크", "좌우 조향", "방향지시등", "비상등", "좌우 살피기", "긴급 제동",
                    "주행  /  후진", "시점 전환", "화면 안내  /  음소거", "복귀  /  코스 재시작", "코스  /  휠  /  설정", "일시 정지  /  주행 복기",
                };
                string[] keys =
                {
                    "W  /  S", "A  /  D", "Q  /  E", "X", "Z  /  C   ·   우클릭 드래그", "Space",
                    "정차 중  V", "Tab", "H  /  M", "R  /  Home", "F1  /  F2  /  F3", "Esc  /  P",
                };

                for (int i = 0; i < keys.Length; i++)
                {
                    int x = i < 6 ? 0 : 430;
                    int y = 140 + (i % 6) * 49;

                    Label(help, commands[i], x, y, 225, 48, 18, White, true);
                    Label(help, keys[i], x + 137, y, 252, 48, 17, Accent, true, End);
                    Block(help, x, y + 48, 391, 1, Border);
                }

                Label(help, "휠 방향 패드   왼쪽·오른쪽은 방향지시등, 위는 확인·일시 정지, 아래는 복귀",
                    0, 454, 825, 33, 17, Hint);
                Label(help, "도로·표고 자료   서울특별시 열린데이터광장      /      건물·지도   © OpenStreetMap contributors",
                    0, 517, 825, 30, 16, Hint);
                Label(help, "Open Database License 1.0    ·    www.openstreetmap.org/copyright    ·    Geofabrik",
                    0, 547, 825, 27, 16, Hint);
                Label(help, "재질과 하늘   Poly Haven  (CC0)      /      글꼴   Pretendard  (OFL 1.1)",
                    0, 580, 825, 28, 16, Hint);
                Label(help, "건물 외관, 도로 폭과 신호 시간은 추정값을 포함합니다. 실제 주행 판단이나 면허 평가에는 사용할 수 없습니다.",
                    0, 632, 825, 31, 16, Orange);
            }

            void BuildReport()
            {
                reportLabel = Label(report, "", 0, 36, 800, 29, 18, Accent, true);
                outcome = Label(report, "", 0, 74, 831, 58, 37, White, true);
                summary = Label(report, "", 0, 135, 821, 39, 19, Hint);

                standardResults = Rect(report, "주행 항목", 0, 0, 828, 454);
                BuildComparisonResults();

                for (int i = 0; i < stats.Length; i++)
                {
                    var tile = Card(standardResults, (i % 4) * 210, 204 + (i / 4) * 125, 198, 111, Surface);

                    names[i] = Label(tile.transform, "", 17, 15, 176, 27, 17, Hint);
                    stats[i] = Label(tile.transform, "", 15, 47, 177, 47, 30, White, true);
                }

                var callout = Card(report, 0, 470, 829, 89, 0x17343c);

                reportTip = Label(callout.transform, "", 22, 4, 785, 82, 18, White);
                reportTip.horizontalOverflow = HorizontalWrapMode.Wrap;
                Button(report, 0, 601, 263, 58, "다른 코스 선택", () => app.SetPage(Page.Courses), Border);
                Button(report, 282, 601, 264, 58, "주행 복기  P", app.Review, Border);
                Button(report, 565, 601, 264, 58, "다시 도전  R", app.Retry, Accent, Black);
            }

            void Stat(int i, string name, string value)
            {
                names[i].text = name;
                stats[i].text = value;
            }

            void UpdateReport()
            {
                var e = sim.Hazard;
                bool drill = e.Kind != Incident.None && (sim.Nav.Course.Drill || e.EntrySpeed > 0);
                bool passing = e.Kind == Incident.Passing;
                bool complete = sim.Result == RunEnd.Finished || sim.Result == RunEnd.Exercise;

                outcome.text = sim.Result switch
                {
                    RunEnd.Finished => "목적지에 도착했습니다",
                    RunEnd.Collision => "차량과 접촉했습니다",
                    RunEnd.Person => "보행자와 접촉했습니다",
                    RunEnd.Curb => "연석에 닿았습니다",
                    RunEnd.OffRoute => "연습 경로를 벗어났습니다",
                    _ when passing && e.TestBypassed => "차로 변경을 마치지 못했습니다",
                    _ when passing && e.PassedClose => "이륜차와 간격이 좁았습니다",
                    _ when passing && !e.SignaledChange => "왼쪽 방향지시등을 확인하세요",
                    _ when passing => "왼쪽 차로에 진입했습니다",
                    _ when e.TestBypassed => "돌발 상황이 발생하지 않았습니다",
                    _ when e.Yielded => "옆 차가 진입을 보류했습니다",
                    _ when e.PassedClose => "보행자와 가까운 거리로 지나갔습니다",
                    _ when e.Avoided => "접촉 없이 통과했습니다",
                    _ => "연습을 마쳤습니다",
                };
                reportLabel.text = drill ? "돌발 연습    /    " + e.Title : "주행 기록    /    " + sim.Nav.Course.Title;

                if (app.series.Active)
                {
                    reportLabel.text = app.series.Progress + "    ·    " + sim.Nav.Course.Title;

                    if (app.OfferNext)
                    {
                        outcome.text = "구간 완료    ·    Enter로 다음 구간 시작";
                    }
                    else if (complete)
                    {
                        outcome.text = "세 구간을 모두 달렸습니다";
                    }
                }

                bool comparing = app.series.Comparing && sim.Result == RunEnd.Finished;

                standardResults.gameObject.SetActive(!comparing);
                periodResults.gameObject.SetActive(comparing);

                if (comparing)
                {
                    ShowComparisonResults();

                    return;
                }

                summary.text = $"주행 시간   {TimeText(sim.Duration)}        주행 거리   {Metres(sim.User.Odometer)}" +
                    $"        최고 속도   {sim.TopSpeed:F0} km/h        복귀   {sim.Recovered}회";

                if (passing)
                {
                    Stat(0, "접근 시 내 속도", $"{e.EntrySpeed:F1} km/h");
                    Stat(1, "차로 변경 시 간격", e.ChangedLane ? $"{e.GapAtChange:+0.0;-0.0;0} m" : "—");
                    Stat(2, "최소 측면 간격", float.IsInfinity(e.MinLateralGap) ? "—" : $"{e.MinLateralGap:F1} m");
                    Stat(3, "왼쪽 방향지시등", e.SignaledChange ? "사용" : "미사용");
                }
                else if (drill)
                {
                    Stat(0, "상황 시작 속도", e.EntrySpeed > 0 ? $"{e.EntrySpeed:F1} km/h" : "—");
                    Stat(1, "첫 제동까지", e.Reaction < 0 ? "미입력" : $"{e.Reaction:F2} 초");
                    Stat(2, "최소 전방 간격", float.IsInfinity(e.ClosestGap) ? "—" : $"{e.ClosestGap:F1} m");
                    Stat(3, "최대 감속도", $"{e.PeakBraking:F1} m/s²");
                }
                else
                {
                    Stat(0, "정지선 앞 정차", $"{sim.Stops} 회");
                    Stat(1, "녹색 통과", $"{sim.GreenPasses} 회");
                    Stat(2, "실선 통과", $"{sim.SolidLines} 회");
                    Stat(3, "지시등 없이 변경", $"{sim.NoSignal} 회");
                }

                Stat(4, "정지 신호 통과", $"{sim.Reds} 회");
                Stat(5, "제한속도 초과", $"{sim.Speeding:F1} 초");
                Stat(6, "차간 시간 1초 미만", $"{sim.ShortGap:F1} 초");
                Stat(7, complete ? "종료 속도" : "중단 속도", $"{sim.EventSpeed:F0} km/h");

                if (passing)
                {
                    reportTip.text = "내 차 중심이 차선을 넘을 때 이륜차가 앞에 있으면 +, 뒤에 있으면 −로 표시합니다. 복기 중에 Z를 눌러 왼쪽 창과 미러를 확인할 수 있습니다.";
                }
                else if (drill && e.BusClearDelay >= 0)
                {
                    float delta = e.Reaction - e.BusClearDelay;
                    string response = e.Reaction < 0
                        ? "제동 입력이 없었습니다."
                        : $"그보다 {Mathf.Abs(delta):F2}초 {(delta < 0 ? "먼저" : "뒤에")} 제동을 시작했습니다.";

                    reportTip.text = $"보행자가 움직인 지 {e.BusClearDelay:F2}초 뒤 버스 밖으로 보였습니다. " +
                        $"남은 거리 {e.DistanceAtClear:F1}m. {response}\n" +
                        "운전석에서 보행자까지 버스가 가린 시간만 계산합니다. 실제로 알아차린 순간은 알 수 없습니다.";
                }
                else if (drill)
                {
                    reportTip.text = e.TestBypassed
                        ? "원래 차로에서 다시 시도해 보세요. 앞차와의 거리와 속도 조건에 따라 상황이 발생하지 않을 수 있습니다."
                        : "반응 시간은 상황이 시작된 시점부터 브레이크 입력이 10%에 도달할 때까지입니다. 최소 전방 간격은 대상이 차폭 안에 들어왔을 때 측정합니다.";
                }
                else
                {
                    reportTip.text = complete
                        ? "주행 기록은 이 연습 환경에서 측정한 참고값입니다. 다음에는 연습 도움말을 끄고 같은 구간을 달려 보세요."
                        : "R을 누르면 최근에 지나온 직선 구간에서 다시 출발합니다. 처음부터 기록을 새로 측정하려면 Home을 누르세요.";
                }
            }
        }
    }
}
