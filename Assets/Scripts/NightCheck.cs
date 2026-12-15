using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        void CheckLightTransition()
        {
            // Keep the same neighbourhood resident. Slowly enter from the
            // arterial, stop by the bays and return. Compare each fixture's
            // output by world position, not by its changing pool slot.
            const int moving = 760;
            const int stopped = 512;
            const int total = moving * 2 + stopped;
            var previous = new Dictionary<Vector3, float>(80);
            var next = new Dictionary<Vector3, float>(80);
            var driveCost = new double[moving * 2];
            var waitCost = new double[stopped];
            double frequency = System.Diagnostics.Stopwatch.Frequency;
            float maxChange = 0;
            int initialUpdates = lights.FixedUpdates;
            int updatesAtStop = 0;
            int minCount = int.MaxValue;
            int maxCount = 0;
            int maxAlleys = 0;
            int fewestAlleys = int.MaxValue;

            scenery.Focus(new Vector2(74, 756), true);

            for (int i = -1; i < total; i++)
            {
                bool waiting = i >= moving && i < moving + stopped;
                int step = i < moving ? i : waiting ? moving - 1 : total - i - 1;
                var eye = new Vector2(8 + Mathf.Max(0, step) * .175f, 756.33f);
                int revisions = lights.FixedUpdates;
                long start = System.Diagnostics.Stopwatch.GetTimestamp();

                lights.StreetView(daylight, true, eye);

                double elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1e6 / frequency;

                next.Clear();
                lights.SampleFixed(next);

                if (i >= 0)
                {
                    if (waiting)
                    {
                        waitCost[i - moving] = elapsed;
                        updatesAtStop += lights.FixedUpdates - revisions;
                    }
                    else
                    {
                        driveCost[i < moving ? i : i - stopped] = elapsed;
                    }

                    foreach (var point in next)
                    {
                        previous.TryGetValue(point.Key, out float before);
                        maxChange = Mathf.Max(maxChange, Mathf.Abs(point.Value - before));
                    }

                    foreach (var point in previous)
                    {
                        if (!next.ContainsKey(point.Key))
                        {
                            maxChange = Mathf.Max(maxChange, point.Value);
                        }
                    }
                }

                minCount = Mathf.Min(minCount, lights.FixedCount);
                maxCount = Mathf.Max(maxCount, lights.FixedCount);
                maxAlleys = Mathf.Max(maxAlleys, lights.AlleyCount);
                fewestAlleys = Mathf.Min(fewestAlleys, lights.AlleyCount);
                (previous, next) = (next, previous);
            }

            Array.Sort(driveCost);
            Array.Sort(waitCost);
            Debug.Log($"Seoul Drive lighting transition {total} samples, lights {minCount}-{maxCount}, " +
                $"updates {lights.FixedUpdates - initialUpdates} with {updatesAtStop} while stopped, " +
                $"alley {fewestAlleys}-{maxAlleys}, peak change {maxChange:F4}, " +
                $"moving us {driveCost[moving]:F2} / {driveCost[moving * 19 / 10]:F2}, " +
                $"stopped us {waitCost[stopped / 2]:F2} / {waitCost[stopped * 95 / 100]:F2}");

            if (minCount < 8 || maxCount > CityLights.MaxStatic || fewestAlleys == maxAlleys ||
                updatesAtStop != 0 || maxChange > .05f)
            {
                throw new InvalidOperationException("대로에서 이면도로로 이동할 때 조명 전환이 불연속입니다.");
            }
        }

        IEnumerator CheckNight()
        {
            float clock = sim.Clock;
            Vector2 position = sim.User.Position;
            var expected = new[] { CitySky.Predawn, CitySky.Day, CitySky.Evening };
            var densities = new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy };

            for (int i = 0; i < densities.Length; i++)
            {
                if (Daylight.Select(densities[i], CitySky.Automatic) != expected[i])
                {
                    throw new InvalidOperationException("교통량에 맞는 시각대 선택 오류");
                }
            }

            if (DippedBeam.Sample(.32f, .14f) >= DippedBeam.Sample(0, .03f) ||
                DippedBeam.Sample(-.52f, .08f) >= DippedBeam.Sample(.52f, .08f) ||
                DippedBeam.Sample(.2f, .38f) >= .01f)
            {
                throw new InvalidOperationException("전조등의 상단 경계와 좌우 광량 확인 실패");
            }

            options.lighting = CitySky.Evening;
            SetPage(Page.Driving);

            yield return DriverCapture("night", View.Cabin);

            if (!daylight.Night || lights.FixedCount < 6 || lights.DriverCount != 2 ||
                lights.FixedCount > CityLights.MaxStatic || lights.TrafficCount > CityLights.MaxMoving)
            {
                throw new InvalidOperationException($"시가지 야간 조명 수 오류 {lights.FixedCount} {lights.DriverCount}");
            }

            Debug.Log($"Seoul Drive night fixtures {lights.FixedCount}, moving {lights.TrafficCount}, " +
                $"dipped beams {lights.DriverCount}, lamps in district view {lights.Available}");

            yield return DriverCapture("night-chase", View.Chase);
            yield return DriverCapture("night-road", View.Hood);

            options.lighting = CitySky.Predawn;

            yield return DriverCapture("predawn", View.Cabin);

            options.lighting = CitySky.Sunset;

            yield return DriverCapture("low-sun", View.Cabin);

            if (lights.FixedCount != 0 || lights.TrafficCount != 0 || lights.DriverCount != 0)
            {
                throw new InvalidOperationException("낮에 야간 조명이 남았습니다.");
            }

            options.lighting = CitySky.Evening;
            ui.Hide();

            yield return CaptureRoad("night-corner", new Vector2(11.52f, 327), 1.41f, 39, -3);
            yield return CaptureRoad("night-alley", new Vector2(100.6f, 756.33f), 1.31f, -78, 3);
            if (lights.AlleyCount == 0 || lights.FixedCount > CityLights.MaxStatic)
            {
                throw new InvalidOperationException("이면도로 조명으로 전환되지 않았습니다.");
            }

            Debug.Log($"Seoul Drive alley {lights.AlleyCount} of {lights.FixedCount} fixed lights");
            CheckLightTransition();

            yield return CaptureRoad("night-towers", new Vector2(-53, 1830), 45, 20, 22);
            yield return CaptureRoad("night-queue", new Vector2(-7.45f, 2063), 1.34f, 180, 3);

            if (lights.DriverCount != 0 || lights.FixedCount == 0 || lights.TrafficCount == 0)
            {
                throw new InvalidOperationException("다른 도로로 이동했을 때 차량 등화 오류");
            }

            options.high = false;
            Configure();

            yield return CaptureRoad("night-economy", new Vector2(-7.45f, 2063), 1.34f, 180, 3);

            if (lights.FixedCount > CityLights.LowStatic || lights.TrafficCount > CityLights.LowMoving ||
                clock != sim.Clock || sim.User.Position != position)
            {
                throw new InvalidOperationException("조명 전환 중 차량, 시계 또는 표시 수 오류");
            }

            options.high = true;
            options.lighting = CitySky.Automatic;
            Configure();
            SetPage(Page.Driving);
            RenderTraffic(0, true);
        }
    }
}
