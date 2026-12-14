using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            RectTransform review, triggerMark, brakingMark, clearMark, playHead;
            Text caption, playPause, speedChoice, telemetry, reviewMoments, playPosition;
            Image timeline;
            bool dragging;
            ReviewTape Tape => app.tape;

            void BuildReview()
            {
                review = Card(root, 140, 715, 1320, 155, Black, .95f).rectTransform;
                caption = Label(review, "주행 복기", 25, 14, 136, 34, 23, Accent, true);
                telemetry = Label(review, "", 154, 14, 589, 34, 19, White, true);
                reviewMoments = Label(review, "", 660, 13, 632, 33, 17, Orange, true, End);
                reviewMoments.supportRichText = true;
                Block(review, 28, 62, 1260, 6, Border);
                timeline = Block(review, 28, 62, 1, 6, Accent);
                triggerMark = Block(review, 28, 56, 4, 18, Orange).rectTransform;
                clearMark = Block(review, 28, 56, 4, 18, 0x91ccff).rectTransform;
                brakingMark = Block(review, 28, 56, 4, 18, Red).rectTransform;
                playHead = Dot(review, 28, 65, 11, White).rectTransform;

                var toggle = Button(review, 26, 89, 173, 47, "", () => Tape.TogglePlaying(), Surface);
                var rate = Button(review, 209, 89, 108, 47, "", () => Tape.ChangeSpeed(), Surface);

                playPause = Label(toggle.transform, "", 0, 0, 173, 47, 17, White, true, Middle);
                speedChoice = Label(rate.transform, "", 0, 0, 108, 47, 17, White, true, Middle);
                Button(review, 326, 89, 96, 47, "−0.5초", () => Tape.Seek(Tape.Time - .5f), Surface, White, 17);
                Button(review, 431, 89, 96, 47, "+0.5초", () => Tape.Seek(Tape.Time + .5f), Surface, White, 17);
                playPosition = Label(review, "", 554, 89, 235, 47, 18, Hint, true);
                Label(review, "드래그 또는 ← → 이동   ·   Z C 좌우   ·   Tab 시점", 698, 89, 390, 47, 16, Hint, false, End);
                Button(review, 1116, 89, 176, 47, "복기 종료    P", app.CloseReview, Accent, Black, 17);
            }

            public bool ScrubReview()
            {
                if (!Input.GetMouseButton(0))
                {
                    dragging = false;

                    return false;
                }

                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(review, Input.mousePosition, null, out var point))
                {
                    return false;
                }

                bool clicked = Input.GetMouseButtonDown(0);

                if (clicked)
                {
                    dragging = point.x >= 20 && point.x <= 1297 && Mathf.Abs(point.y + 65) < 19;
                }

                if (!dragging)
                {
                    return false;
                }

                float time = Mathf.InverseLerp(28, 1288, point.x) * Tape.Length;

                Tape.SeekNear(time, Tape.Length * 9 / 1260);

                return true;
            }

            void RefreshReview()
            {
                var driver = Tape.Current.Driver;
                float pressure = driver.Pedals.handbrake ? 1 : driver.Pedals.brake;
                float length = Mathf.Max(.01f, Tape.Length);
                float active = Mathf.Clamp01(Tape.Time / length);
                string steer = Mathf.Abs(driver.WheelAngle) < .5f ? "0" : $"{driver.WheelAngle:+0;-0}";

                timeline.rectTransform.sizeDelta = new Vector2(1260 * active, 6);
                playHead.anchoredPosition = new Vector2(22.5f + 1260 * active, -59.5f);
                telemetry.text = $"{driver.Kph:F1} km/h      휠  {steer}°      가속  {driver.Pedals.gas * 100:F0}%      제동  {pressure * 100:F0}%";
                playPause.text = Tape.Playing ? "일시 정지   Space" : "재생   Space";
                speedChoice.text = $"{Tape.Rate:0.##}배속";
                playPosition.text = $"{Tape.Time:F2}초   /   {length:F1}초";
                Set(triggerMark, Tape.HasEvent);
                Set(clearMark, Tape.BusClearAt >= 0 && Tape.BusClearAt <= length);
                Set(brakingMark, Tape.ResponseAt >= 0 && Tape.ResponseAt <= length);

                if (Tape.HasEvent)
                {
                    triggerMark.anchoredPosition = new Vector2(28 + Tape.Trigger / length * 1260, -56);
                    clearMark.anchoredPosition = new Vector2(28 + Tape.BusClearAt / length * 1260, -56);
                    brakingMark.anchoredPosition = new Vector2(28 + Tape.ResponseAt / length * 1260, -56);

                    string response = Tape.BrakeAt < 0 ? "제동 미입력" : $"제동 {Tape.BrakeAt:F2}초";

                    if (sim.Hazard.Kind == Incident.Passing)
                    {
                        response = Tape.ResponseAt < 0 ? "차선 유지" : $"차로 변경 {Tape.ResponseAt:F2}초";
                    }

                    string cue = $"상황 시작 {Tape.Trigger:F2}초";
                    string action = $"<color=#ff8177>{response}</color>";

                    if (Tape.BusClearAt >= 0)
                    {
                        string clear = $"<color=#91ccff>보행자 보임 {Tape.BusClearAt:F2}초</color>";
                        bool early = Tape.BrakeAt >= 0 && Tape.BrakeAt < Tape.BusClearAt;

                        action = early ? $"{action}      {clear}" : $"{clear}      {action}";
                    }

                    reviewMoments.text = $"{cue}      {action}";
                }
                else
                {
                    reviewMoments.text = "최근 주행 기록";
                }
            }
        }
    }
}
