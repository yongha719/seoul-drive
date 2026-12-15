using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        const double DepartureBudgetMs = 14;
        IEnumerator<float> departureSteps;
        RouteTarget? plannedDestination;
        int plannedPages;
        bool showCourses;
        int driveLayers;
        float readyFraction;

        void BeginDeparture(TrafficDensity density, DrivePlan plan)
        {
            var start = Departure.All[options.departure];

            plannedDestination = plan?.Target;
            showCourses = false;
            readyFraction = 0;
            departureSteps = sim.PrepareFree(density, options.departure, plan?.Seed);
            audioScene.SetState(sim, 0, true);

            // A keyboard shortcut can also start a trip from a moving car.
            // Release steering feedback before yielding to the loading screen.
            if (!validating && page == Page.Driving)
            {
                input.Poll(false, sim.User);
            }

            driveLayers = daylight.Eye.cullingMask;
            daylight.Eye.cullingMask = 1 << 5;
            SetPage(Page.Preparing);
            ui.ShowDeparture(start, density);
            ui.Refresh();

            scenery?.BeginDeparture(start.Position);
            plannedPages = scenery?.Pending ?? 0;
        }

        void ToggleAfterDeparture()
        {
            showCourses = !showCourses;
            ui.AfterDeparture(showCourses);
        }

        // Read scenery while the traffic simulation forms the queue. Only the
        // order of rendering and decompression can depend on wall-clock time.
        void AdvanceDeparture()
        {
            long startedAt = Stopwatch.GetTimestamp();
            bool progress = true;

            do
            {
                if (departureSteps != null)
                {
                    if (departureSteps.MoveNext())
                    {
                        readyFraction = departureSteps.Current;
                    }
                    else
                    {
                        departureSteps.Dispose();
                        departureSteps = null;
                    }
                }

                if (scenery != null && scenery.Pending > 0)
                {
                    int pending = scenery.Pending;

                    scenery.LoadDeparture(departureSteps == null ? 6 : 1.5);
                    progress = pending != scenery.Pending;
                }

                if (departureSteps == null)
                {
                    if (scenery == null || scenery.Pending == 0)
                    {
                        FinishDeparture();

                        return;
                    }

                    if (!progress)
                    {
                        break;
                    }
                }
            }
            while (Stopwatch.GetTimestamp() - startedAt < DepartureBudgetMs * Stopwatch.Frequency / 1000);

            float mapReady = plannedPages == 0 ? 1 : 1 - (float)scenery.Pending / plannedPages;

            ui.UpdateDeparture(Mathf.Min(readyFraction, mapReady));
            ui.Refresh();
        }

        void FinishDeparture()
        {
            bool guidanceFailed = plannedDestination.HasValue && !sim.Nav.Pin(sim.User, plannedDestination.Value);

            daylight.Eye.cullingMask = driveLayers;
            fleet.ResetCars();
            FreshStart();

            if (showCourses)
            {
                SetPage(Page.Courses);
            }

            if (guidanceFailed)
            {
                prompt = "경로를 열지 못했습니다. G로 지도를 열고 다시 선택하세요.";
            }
        }

        IEnumerator CheckDeparture(string shot = null)
        {
            if (page != Page.Preparing || departureSteps == null)
            {
                throw new InvalidOperationException("자유 주행이 준비 화면을 건너뛰었습니다.");
            }

            var costs = new List<double>();
            double total = 0;
            bool captured = false;
            bool toggled = false;

            while (page == Page.Preparing)
            {
                if (!toggled)
                {
                    ToggleAfterDeparture();
                    ToggleAfterDeparture();
                    toggled = true;
                }

                float previous = readyFraction;
                long startedAt = Stopwatch.GetTimestamp();

                AdvanceDeparture();

                double cost = (Stopwatch.GetTimestamp() - startedAt) * 1000d / Stopwatch.Frequency;

                total += cost;
                costs.Add(cost);

                if (sim.Duration > 0 || readyFraction < previous || costs.Count > 4000)
                {
                    throw new InvalidOperationException("출발 준비 진행률 또는 주행 시각 오류");
                }

                if (shot != null && !captured && readyFraction >= .65f && page == Page.Preparing)
                {
                    Canvas.ForceUpdateCanvases();

                    yield return Capture(shot);

                    captured = true;
                }

                yield return null;
            }

            // Pose enables the player's body in the chase view only. This
            // runs for the first time after the very first departure.
            int body = 1 << DriverView.OwnBody;
            int expectedLayers = view.Exterior ? driveLayers | body : driveLayers & ~body;

            if (page != Page.Ready || departureSteps != null || readyFraction != 1 ||
                costs.Count < 2 || shot != null && !captured || scenery?.Pending > 0 ||
                sim.User.Position != Departure.All[options.departure].Position ||
                daylight.Eye.cullingMask != expectedLayers)
            {
                throw new InvalidOperationException(
                    $"출발 상태 오류 {page}, iterator {departureSteps != null}, fraction {readyFraction}, " +
                    $"{costs.Count} frames, captured {captured}, pending {scenery?.Pending}, " +
                    $"spawn {sim.User.Position} vs {Departure.All[options.departure].Position}, " +
                    $"layers {daylight.Eye.cullingMask} vs {expectedLayers}");
            }

            double first = costs[0];
            double last = costs[costs.Count - 1];

            costs.Sort();
            Debug.Log($"Seoul Drive prepared {sim.Traffic.Density} {sim.Traffic.Cars.Count} cars " +
                $"{costs.Count} slices {plannedPages} pages, work {total:F1} ms, first {first:F2} ms, " +
                $"p95 {costs[costs.Count * 95 / 100]:F2} ms, last {last:F2} ms, peak {costs[costs.Count - 1]:F2} ms");
        }
    }
}
