using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static partial class CorridorChecks
    {
        static void TestEntryCalendar(Action<bool, string> expect)
        {
            var queue = new FlowCalendar<int>();
            var first = queue.AddLine();
            var second = queue.AddLine();
            var delayed = new[] { 40, 60, 10, 20, 50, 30, 70 };

            // Insert a faster trip ahead of a scheduled arrival, then
            // hold the front vehicle while another entrance remains open.
            queue.Schedule(first, 30, 6, 8);
            queue.Schedule(first, 10, 1, 7);
            queue.Schedule(first, 20, 1, 11);
            queue.Schedule(second, 40, 1, 10);
            queue.Schedule(second, 50, 5, 9);
            queue.Schedule(second, 60, 2, 5);

            bool ready = queue.Ready(1, out var head);
            bool correct = ready && head.driver == 10 && head.pace == 7;

            queue.Hold(3);
            queue.Schedule(first, 70, 9, 12);

            for (int i = 0; i < delayed.Length; i++)
            {
                double at = queue.Next;

                if (queue.Ready(at - .001, out _) ||
                    !queue.Ready(at, out var arrival) || arrival.driver != delayed[i])
                {
                    correct = false;

                    break;
                }

                queue.Release(at + 1);
            }

            expect(correct && queue.Active == 0 && queue.Pending == 0 && double.IsPositiveInfinity(queue.Next),
                "Respect both independent release times, simultaneous arrivals and submitted order");
            queue.Schedule(first, 3, 4, 5);
            expect(!queue.Ready(9.9, out _), "Remember minimum spacing when an approach empties");

            queue.Clear();
            queue.Schedule(first, 1, -20, 4);
            expect(queue.Pending == 1 && queue.Ready(-20, out var reset) && reset.driver == 1,
                "Reset includes waiting traffic and allows a negative warm-up clock");
        }

        static void TestUpstreamOrder(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 4083, TrafficDensity.Light);
            var lane = traffic.EastLane(1);
            var user = new Vehicle();
            int passed = 0;
            int clean = 0;
            int held = 0;

            for (int trial = 0; trial < 12; trial++)
            {
                traffic.ClearPopulation();
                user.Place(lane.At(lane.entryOffset + 1), 0);

                // Reverse storage order. Arrival times at the lane, not
                // object indices or the driver's throttle, give precedence.
                var inbound = new List<TrafficCar>();

                for (int i = 2; i >= 0; i--)
                {
                    var car = new TrafficCar(lane, BodyKind.Sedan, i, 12, new System.Random(22 + i));

                    car.Restore();
                    car.slot = i;
                    car.Locate(lane.entryOffset - 1 - 14 * i);
                    car.speed = 8;
                    car.cooldown = 60;
                    traffic.Cars.Add(car);
                    inbound.Add(car);
                }

                var order = new List<int>();
                int blocked = 610 + 11 * trial;
                bool visible = false;
                bool allQueued = false;

                for (int i = 0; i < blocked + 13 * 120; i++)
                {
                    if (i == blocked)
                    {
                        allQueued = traffic.UpstreamCount == 3;
                        user.Place(new Vector2(31, 1922), 0);
                    }

                    traffic.Step(user, 4 + i * Practice.StepSeconds, Practice.StepSeconds);

                    foreach (var car in inbound)
                    {
                        if (car.visible && !order.Contains(car.slot))
                        {
                            order.Add(car.slot);
                            visible |= i < blocked;
                        }
                    }
                }

                if (!visible && allQueued)
                {
                    held++;
                }

                if (order.Count == 3 && traffic.UpstreamCount == 0)
                {
                    passed++;

                    if (order[0] == 0 && order[1] == 1 && order[2] == 2)
                    {
                        clean++;
                    }
                }
            }

            expect(held == 12 && clean == 12 && passed == 12,
                $"Keep upstream queue order after a blockage, {held} held, {passed} released, {clean}/12 in order");
        }
    }
}
