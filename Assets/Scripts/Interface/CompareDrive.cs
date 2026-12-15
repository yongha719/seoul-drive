using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            RectTransform comparison;
            Image compareTab;
            Text compareCaption;
            readonly Text[] sequenceTimes = new Text[3];

            RectTransform standardResults;
            RectTransform periodResults;
            readonly Text[] periodNames = new Text[3];
            readonly Text[] durations = new Text[3];
            readonly Text[] waits = new Text[3];
            readonly Text[] averages = new Text[3];
            readonly Text[] stopCounts = new Text[3];
            readonly Text[] returns = new Text[3];
            readonly Image[] movingBars = new Image[3];
            readonly Image[] waitingBars = new Image[3];

            void BuildComparison()
            {
                comparison = Rect(courses, "시간대별 주행", 0, 221, 828, 392);

                var overview = Card(comparison, 0, 0, 828, 142, 0x17383e).transform;

                Label(overview, "같은 길을 세 번 달려보세요", 20, 10, 780, 32, 22, White, true);
                Label(overview, "위에서 첫 시간대를 선택하세요. 도착할 때마다 소요 시간과 정차 기록을 비교할 수 있습니다.",
                    20, 46, 798, 30, 17, Hint);

                for (int i = 0; i < 3; i++)
                {
                    int x = 19 + 273 * i;
                    int color = i == 0 ? Accent : White;
                    int y = 154 + i * 82;
                    var course = Course.All[i];
                    var button = Button(comparison, 0, y, 828, 73, "", () => app.BeginComparison(course.Route));
                    var key = Card(button.transform, 15, 17, 38, 38, Black, .72f);

                    button.name = $"비교 시작 {course.Route}";
                    Label(key.transform, $"{i + 1}", 0, 0, 38, 38, 17, Accent, true, Middle);
                    Label(button.transform, course.Title, 70, 6, 440, 33, 20, White, true);
                    Label(button.transform, course.Description, 70, 35, 550, 31, 16, Hint);
                    Label(button.transform, Lengths[i] + "  ×  3", 570, 0, 132, 73, 16, Hint, false, End);
                    Label(button.transform, "출발  →", 715, 0, 93, 73, 18, Accent, true, End);

                    var chip = Card(overview, x, 85, 243, 40, Black, .62f).transform;

                    sequenceTimes[i] = Label(chip, "", 0, 0, 243, 40, 17, color, true, Middle);

                    if (i != 2)
                    {
                        Label(overview, "→", x + 243, 85, 30, 40, 17, Hint, false, Middle);
                    }
                }
            }

            void UpdateComparison()
            {
                for (int i = 0; i < sequenceTimes.Length; i++)
                {
                    var time = DriveSeries.TimeAt(Prefs.density, i);

                    sequenceTimes[i].text = $"{Commute.Hour(time):00}:00    {Commute.Label(time)}";
                }
            }

            void BuildComparisonResults()
            {
                periodResults = Rect(report, "시간대별 결과", 0, 179, 828, 273);
                Label(periodResults, "출발", 18, 0, 165, 35, 16, Hint);
                Label(periodResults, "소요 시간", 178, 0, 151, 35, 16, Hint, false, End);
                Label(periodResults, "정차 시간", 334, 0, 110, 35, 16, Hint, false, End);
                Label(periodResults, "정차 횟수", 451, 0, 95, 35, 16, Hint, false, End);
                Label(periodResults, "평균 속도", 554, 0, 150, 35, 16, Hint, false, End);
                Label(periodResults, "복귀", 712, 0, 94, 35, 16, Hint, false, End);

                for (int i = 0; i < periodNames.Length; i++)
                {
                    int y = 37 + 77 * i;
                    var row = Card(periodResults, 0, y, 828, 69, Surface).transform;

                    periodNames[i] = Label(row, "", 18, 0, 186, 54, 18, Accent, true);
                    durations[i] = Label(row, "", 211, 0, 118, 54, 25, White, true, End);
                    waits[i] = Label(row, "", 334, 0, 110, 54, 20, Orange, true, End);
                    stopCounts[i] = Label(row, "", 451, 0, 95, 54, 18, White, false, End);
                    averages[i] = Label(row, "", 554, 0, 150, 54, 18, White, false, End);
                    returns[i] = Label(row, "", 712, 0, 94, 54, 18, Hint, false, End);

                    Block(row, 18, 54, 788, 5, Border);
                    movingBars[i] = Block(row, 18, 54, 0, 5, Accent);
                    waitingBars[i] = Block(row, 18, 54, 0, 5, Orange);
                }
            }

            void ShowComparisonResults()
            {
                DriveSeries run = app.series;
                float longest = 1;

                for (int i = 0; i < 3; i++)
                {
                    longest = Mathf.Max(longest, run.Split(i).Duration);
                }

                for (int i = 0; i < 3; i++)
                {
                    var time = run.DensityAt(i);
                    var split = run.Split(i);
                    float moving = (split.Duration - split.Waiting) * 788 / longest;
                    float waiting = split.Waiting * 788 / longest;

                    periodNames[i].text = $"{Commute.Hour(time):00}:00    {Commute.Label(time)}";
                    periodNames[i].color = Color(i == run.Stage ? Accent : Hint);
                    durations[i].text = split.Completed ? TimeText(split.Duration) : "—";
                    waits[i].text = split.Completed ? TimeText(split.Waiting) : "—";
                    stopCounts[i].text = split.Completed ? $"{split.Stops} 회" : "—";
                    averages[i].text = split.Completed ? $"{split.Kph:F1} km/h" : "—";
                    returns[i].text = split.Completed ? $"{split.Recoveries} 회" : "—";
                    movingBars[i].rectTransform.sizeDelta = new Vector2(moving, 5);
                    waitingBars[i].rectTransform.sizeDelta = new Vector2(waiting, 5);
                    waitingBars[i].rectTransform.anchoredPosition = new Vector2(18 + moving, -54);
                }

                if (run.HasNext)
                {
                    var next = run.DensityAt(run.Stage + 1);

                    outcome.text = $"다음은 {Commute.Hour(next):00}:00  {Commute.Label(next)}    ·    Enter로 출발";
                }
                else
                {
                    outcome.text = "세 시간대 모두 도착했습니다";
                }

                summary.text = $"이번 주행    {Metres(sim.User.Odometer)}      정지 신호 통과 {sim.Reds}회" +
                    $"      제한속도 초과 {sim.Speeding:F1}초      차간 시간 1초 미만 {sim.ShortGap:F1}초";
                reportTip.text = "막대의 초록색은 이동 시간, 주황색은 시속 1km 미만으로 멈춘 시간입니다.\n" +
                    "정차 횟수는 출발 후 1초 이상 멈춘 경우만 셉니다. 일시 정지와 복기 시간은 제외합니다.";
            }
        }
    }
}
