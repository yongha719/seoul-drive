using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        // A repeatable low speed check in the installed player. Only the
        // initial pose is placed directly. After that, use the usual pedals,
        // wheel, traffic and contact checks. The two equal reverse arcs are
        // sized to clear a pair of occupied spaces on Teheran-ro 78-gil.
        static Vector2 ParkStart(ParkingSpace space)
        {
            return space.Point + space.Axis * 5.84f - space.Outward * 2.496f;
        }

        static IEnumerable<Controls> ParkInputs(Vehicle car)
        {
            float wheel = 0;

            for (int stage = 0; stage < 3; stage++)
            {
                float desired = stage == 0 ? 1 : stage == 1 ? -1 : 0;
                int ticks = stage == 1 ? 212 : 112;

                for (int i = 1; i <= ticks; i++)
                {
                    float steering = Mathf.SmoothStep(wheel, desired, i / (float)ticks);

                    yield return new Controls { steer = steering, brake = .33f };
                }

                wheel = desired;

                if (stage == 2)
                {
                    break;
                }

                float target = (stage + 1) * 3.458f;

                for (int tick = 0; tick < 900; tick++)
                {
                    float speed = Mathf.Abs(car.Speed);
                    float distance = target - car.Odometer;
                    float pace = Mathf.Clamp((distance - .018f) * 1.62f, .102f, 1.07f);
                    float gas = Mathf.Clamp((pace - speed) * .24f, 0, .11f);
                    float brake = Mathf.Clamp((speed - pace) * .73f + .108f * (1 - pace), 0, .45f);

                    if (distance < .022f || car.Holding && tick > 30 && distance < .15f)
                    {
                        break;
                    }

                    yield return new Controls { steer = wheel, gas = gas, brake = brake };
                }

                for (int tick = 0; tick < 35; tick++)
                {
                    yield return new Controls { steer = wheel, brake = .37f };
                }
            }

            for (int tick = 0; tick < 100; tick++)
            {
                yield return new Controls { brake = .33f };
            }
        }

        ParkingSpace BeginParkingCheck()
        {
            sim.StartRecorded(Route.Free, TrafficDensity.Busy, 3, 260633);

            var bays = ground.Parking.Spaces;
            int index = Array.FindIndex(bays, b => b.lot == 78 && Mathf.Abs(b.x - 65.85f) < .05f);
            var session = sim.Traffic.Parking;

            if (index < 1 || index + 1 >= bays.Length || session.Occupied(bays[index], out _) ||
                !session.Occupied(bays[index - 1], out _) || !session.Occupied(bays[index + 1], out _))
            {
                throw new InvalidOperationException("테헤란로78길의 앞뒤 주차 차량을 확인하세요.");
            }

            var bay = bays[index];

            sim.User.Place(ParkStart(bay), Plan.Heading(bay.Axis), true);
            sim.Nav.Track(sim.User);
            sim.Shift();
            fleet.ResetCars();
            tape.Clear();
            view.Mode = View.Cabin;
            view.Look = 0;
            SetPage(Page.Driving);

            return bay;
        }

        IEnumerator CheckParkingManeuver()
        {
            var bay = BeginParkingCheck();
            var user = sim.User;
            int frames = 0;

            foreach (var sample in ParkInputs(user))
            {
                sim.Step(sample, 900);
                tape.Record();
                frames++;

                if (sim.Done)
                {
                    throw new InvalidOperationException($"주차 중 접촉 {sim.Result} {user.Odometer:F3} m");
                }

                if (frames == 132 || frames == 1280)
                {
                    yield return DriverCapture(frames == 132 ? "reverse-right" : "reverse-left", View.Cabin);

                    if (!view.RearCamera)
                    {
                        throw new InvalidOperationException("후진 화면이 켜지지 않았습니다.");
                    }
                }
            }

            bool parked = sim.Traffic.Parking.InSpace(user) == bay;

            if (!parked || !user.Holding || sim.Advice != "주차선 안에 정차했습니다")
            {
                throw new InvalidOperationException($"주차 완료 판정 오류 {user.Position} {sim.Advice}");
            }

            var rear = sim.Rear;

            if (rear.SoundLevel != 2 || Mathf.Abs(rear.Nearest - .677f) > .065f)
            {
                throw new InvalidOperationException($"후방 거리 {rear.Nearest:F3} m, {rear.SoundLevel}단계");
            }

            Debug.Log($"Seoul Drive parallel park {frames} steps, {user.Odometer:F3} m, rear {rear.Nearest:F3} m, " +
                $"offset {Vector2.Dot(user.Position - bay.Point, bay.Outward):F3} m");
            yield return DriverCapture("reverse-stop", View.Cabin);
            yield return DriverCapture("parked", View.Chase);

            if (view.RearCamera)
            {
                throw new InvalidOperationException("외부 시점이 후진 카메라를 계속 그리고 있습니다.");
            }

            sim.Shift();
            yield return DriverCapture("park-drive", View.Cabin);

            if (view.RearCamera || sim.Rear.SoundLevel != 0)
            {
                throw new InvalidOperationException("전진 기어에서 후진 보조가 켜져 있습니다.");
            }

            tape.Begin();
            tape.Seek(tape.Length);

            if (tape.Current.Driver.Rear.Pattern != rear.Pattern)
            {
                throw new InvalidOperationException("정차 직전의 후방 거리 표시가 다릅니다.");
            }

            tape.Seek(tape.Length - 5);
            SetPage(Page.Review);
            yield return DriverCapture("parking-review", View.Cabin);

            if (!view.RearCamera || !tape.Current.Driver.Reverse || tape.Current.Parking != sim.Traffic.Parking)
            {
                throw new InvalidOperationException("주차 당시 후진 시야 또는 차량 배치가 다릅니다.");
            }

            SetPage(Page.Driving);
        }
    }
}
