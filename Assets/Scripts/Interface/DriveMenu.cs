using System;
using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            static readonly TrafficDensity[] Densities =
            {
                TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy,
            };

            static readonly string[] Lengths =
            {
                "2.47 km", "2.41 km", "2.05 km", "2.47 km", "급제동", "끼어들기", "보행자", "차로 변경",
            };

            readonly Image[] densities = new Image[Densities.Length];
            readonly Text[] flowLabels = new Text[Densities.Length];
            readonly Image[] rows = new Image[Lengths.Length];
            readonly Text[] courseTags = new Text[Lengths.Length];
            readonly Image[] departures = new Image[Departure.All.Length];
            readonly Text[] departureNames = new Text[Departure.All.Length];
            RectTransform cityDrive, drills;
            Image cityTab, drillTab;
            Text cityCaption, drillCaption, eastData, westData, seriesTitle, seriesRoute;
            enum Category
            {
                City, Compare, Drills,
            }

            Category category;
            public bool ComparisonTab => category == Category.Compare;

            void BuildCourses()
            {
                Label(courses, "강남 도심", 0, 22, 183, 53, 34, White, true);
                Label(courses, "테헤란로  ·  봉은사로  ·  도곡로", 162, 30, 254, 42, 17, Hint);
                cityTab = Button(courses, 418, 27, 130, 44, "", () => SelectCategory(Category.City));
                compareTab = Button(courses, 558, 27, 130, 44, "", () => SelectCategory(Category.Compare));
                drillTab = Button(courses, 698, 27, 130, 44, "", () => SelectCategory(Category.Drills));
                cityCaption = Label(cityTab.transform, "일상 주행", 0, 0, 130, 44, 18, White, true, Middle);
                compareCaption = Label(compareTab.transform, "시간대 비교", 0, 0, 130, 44, 18, White, true, Middle);
                drillCaption = Label(drillTab.transform, "상황 연습", 0, 0, 130, 44, 18, White, true, Middle);

                for (int i = 0; i < Densities.Length; i++)
                {
                    int index = i;
                    TrafficDensity density = Densities[i];
                    int hour = Commute.Hour(density);
                    string name = $"{hour:00}:00    {Commute.Label(density)}";
                    var option = Button(courses, i * 280, 94, 268, 54, "", () => SelectDensity(index));

                    densities[i] = option;
                    flowLabels[i] = Label(option.transform, name, 0, 0, 268, 54, 20, White, true, Middle);
                }

                eastData = Label(courses, "", 0, 156, 413, 40, 17, Hint);
                westData = Label(courses, "", 416, 156, 412, 40, 17, Hint, false, End);
                Block(courses, 0, 200, 828, 1, Border);
                cityDrive = Rect(courses, "일상 주행", 0, 221, 828, 392);
                drills = Rect(courses, "상황 연습", 0, 221, 828, 392);
                BuildDepartures();
                BuildComparison();

                for (int i = 0; i < rows.Length; i++)
                {
                    bool regular = i < 3;
                    var group = regular ? cityDrive : drills;
                    var course = Course.All[i];
                    int height = regular ? 51 : 70;
                    int y = regular ? 152 + i * 57 : (i - 3) * 80;
                    var card = Button(group, 0, y, 828, height, "", () => app.LoadCourse(course.Route));
                    var key = Card(card.transform, 12, (height - 38) / 2, 38, 38, Black, .7f);

                    rows[i] = card;
                    Label(key.transform, $"{i + 1}", 0, 0, 38, 38, 17, Accent, true, Middle);
                    Label(card.transform, course.Title, 65, 0, 188, height, 19, White, true);
                    Label(card.transform, course.Description, 258, 0, 461, height, 16, Hint);
                    courseTags[i] = Label(card.transform, "", 710, 0, 99, height, 16, Hint, true, End);
                }

                var series = Button(cityDrive, 0, 324, 828, 68, "", app.BeginSeries, 0x15343c);
                var zero = Card(series.transform, 12, 15, 38, 38, Black, .7f);

                Label(zero.transform, "0", 0, 0, 38, 38, 17, Accent, true, Middle);
                seriesTitle = Label(series.transform, "", 65, 4, 500, 30, 20, White, true);
                seriesRoute = Label(series.transform, "", 65, 33, 614, 28, 16, Hint);
                Label(series.transform, "3구간 시작", 655, 0, 151, 68, 17, Accent, true, End);

                Label(courses, "서울 TOPIS  ·  2026년 11월 평일     통과량은 선릉역 앞 D-42, 속도는 강남역–포스코사거리 기준",
                    0, 628, 829, 24, 15, Hint);
                Label(courses, "시간대는 새 주행에 적용됩니다.    ← →  시간대     Tab  주행 종류     G  지도     숫자  코스 시작",
                    0, 655, 829, 24, 15, Hint);
            }

            void BuildDepartures()
            {
                var panel = Card(cityDrive, 0, 0, 828, 143, 0x17383e).transform;

                Label(panel, "자유 주행", 19, 6, 139, 36, 22, White, true);
                Label(panel, "출발지를 고르거나 지도에서 경로를 미리 확인하세요", 144, 8, 478, 33, 16, Hint);

                for (int i = 0; i < departures.Length; i++)
                {
                    int index = i;
                    int x = 17 + i % 4 * 150;
                    int y = 46 + i / 4 * 45;
                    var button = Button(panel, x, y, 140, 38, "", () => SelectDeparture(index));

                    departures[i] = button;
                    departureNames[i] = Label(button.transform, Departure.All[i].Title,
                        0, 0, 140, 38, 16, White, true, Middle);
                }

                var plan = Button(panel, 630, 20, 181, 44, "지도에서 계획", () => app.ShowMap(true),
                    0x2b505b, White, 17);

                plan.name = "주행 계획 열기";
                Button(panel, 630, 73, 181, 56, "9    자유 주행 시작", () => app.LoadCourse(Route.Free),
                    Accent, Black, 18);
            }

            void SelectDeparture(int index)
            {
                Prefs.departure = index;
                app.Configure(true);
                UpdateCourses();
            }

            void SelectDensity(int index)
            {
                Prefs.density = Densities[index];
                app.Configure(true);
                UpdateCourses();
            }

            public void CycleTime(int direction)
            {
                int index = Array.IndexOf(Densities, Prefs.density);

                SelectDensity((index + direction + Densities.Length) % Densities.Length);
            }

            void SelectCategory(Category value)
            {
                category = value;
                UpdateCourses();
            }

            public void ChangeCategory()
            {
                SelectCategory(category switch
                {
                    Category.City => Category.Compare,
                    Category.Compare => Category.Drills,
                    _ => Category.City,
                });
            }

            static string Profile(string direction, TrafficHour hour)
            {
                return $"{direction} 방면    {hour.flow:N0} 대/시    ·    {hour.kph:F1} km/h";
            }

            void UpdateCourses()
            {
                void Tab(Category value, RectTransform panel, Image tab, Text title)
                {
                    bool selected = value == category;

                    panel.gameObject.SetActive(selected);
                    tab.color = Color(selected ? 0x194243 : Surface);
                    title.color = Color(selected ? Accent : Hint);
                }

                Tab(Category.City, cityDrive, cityTab, cityCaption);
                Tab(Category.Compare, comparison, compareTab, compareCaption);
                Tab(Category.Drills, drills, drillTab, drillCaption);
                UpdateComparison();

                for (int i = 0; i < Densities.Length; i++)
                {
                    bool selected = Densities[i] == Prefs.density;

                    densities[i].color = Color(selected ? Accent : Surface);
                    flowLabels[i].color = Color(selected ? Black : White);
                }

                for (int i = 0; i < departures.Length; i++)
                {
                    bool selected = i == Prefs.departure;

                    departures[i].color = Color(selected ? 0x2f5c60 : Black);
                    departureNames[i].color = Color(selected ? Accent : Hint);
                }

                for (int i = 0; i < rows.Length; i++)
                {
                    bool active = (int)sim.Nav.Route == i;

                    rows[i].color = Color(active ? 0x194243 : Surface);
                    courseTags[i].text = active ? "현재 코스" : Lengths[i];
                    courseTags[i].color = Color(active ? Accent : Hint);
                }

                Commute reference = sim.Traffic.Reference;
                var stages = DriveSeries.Order(Prefs.density);

                eastData.text = Profile("포스코", reference.At(Prefs.density, true));
                westData.text = Profile("강남역", reference.At(Prefs.density, false));
                seriesTitle.text = Commute.Label(Prefs.density) + " 이어 달리기";
                seriesRoute.text = string.Join("    →    ", Array.ConvertAll(stages, route => Course.All[(int)route].Title));
            }
        }
    }
}
