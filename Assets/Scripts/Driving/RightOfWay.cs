using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficCar
    {
        float stoppedSince = float.NaN;
        internal bool LeavingOnRed { get; private set; }

        internal void ResetRightTurn()
        {
            stoppedSince = float.NaN;
            LeavingOnRed = false;
        }

        internal bool HasStoppedAtBar(float time, float distance)
        {
            if (LeavingOnRed)
            {
                return true;
            }

            if (distance < 0 || distance > 3.4f || speed > .06f)
            {
                stoppedSince = float.NaN;

                return false;
            }

            if (float.IsNaN(stoppedSince))
            {
                stoppedSince = time;
            }

            return time - stoppedSince >= .78f + patience * .76f;
        }

        internal void BeginRightTurn()
        {
            LeavingOnRed = true;
        }
    }

    public sealed partial class Traffic
    {
        static bool CanReachExit(TrafficCar other, TurnLink turn, float time, float horizon)
        {
            bool inLane = other.AheadOn(turn.to, turn.exit) || other.destination == turn.to;
            bool turningIn = other.turn?.to == turn.to;

            if (!inLane && !turningIn)
            {
                return false;
            }

            float progress = turn.to.Along(other.pos) - turn.exit;

            if (progress > 20 + other.halfLength)
            {
                return false;
            }

            float speed = Mathf.Max(4, other.speed);
            float reach = speed * horizon + 1.1f * horizon * horizon;

            if (-progress > reach + other.halfLength + 6)
            {
                return false;
            }

            if (other.Bending || other.lane.entry != null || other.destination == turn.to)
            {
                return true;
            }

            var front = other.pos + other.direction * other.halfLength;
            var bar = other.lane.NextGate(front);

            if (bar == null || bar.node != turn.stop.node)
            {
                return true;
            }

            // A driver already braking for the crossing can still have priority
            // if its phase returns while the turning vehicle is accelerating.
            float gap = bar.Distance(front);
            float braking = other.speed * .45f + other.speed * other.speed / 7;

            if (gap < braking || bar == other.committed)
            {
                return true;
            }

            for (float t = time; t <= time + horizon; t += 1)
            {
                bool active = other.turn?.left == true ? bar.LeftAt(t) : bar.At(t) == LightState.Green;

                if (active)
                {
                    return true;
                }
            }

            return false;
        }

        static bool UserAtExit(Vehicle driver, TurnLink turn, float horizon)
        {
            Vector2 relative = driver.Position - turn.to.At(turn.exit);
            float reach = driver.Speed * horizon + 12;

            if (relative.sqrMagnitude > reach * reach && relative.sqrMagnitude > 400)
            {
                return false;
            }

            float left = Mathf.Abs(Vector2.Dot(relative, turn.to.right));
            float forward = Vector2.Dot(relative, turn.to.axis);

            return forward < 20 && forward > -reach && left < 6;
        }

        static bool LeftExitFull(TrafficCar car, float time)
        {
            var turn = car.turn;
            var gate = turn.stop;
            var walk = gate.node.WalkAt(gate.IncomingZebra, time);
            float needed = 2 * car.halfLength + car.standstillGap + 1;
            float space = float.PositiveInfinity;
            float clearance = turn.EntryZebra + 2.4f + 2 * car.halfLength + car.standstillGap;

            // Cars already on the same arc have the first claim to the
            // queueing space beyond the exit, even when not yet in that lane.
            foreach (var other in car.neighbors)
            {
                if (!other.visible || other == car)
                {
                    continue;
                }

                if (other.turn == turn && other.travel > car.travel)
                {
                    // In a slow left-turn queue the preceding rear bumper
                    // limits how far our front can advance before people step
                    // off the kerb. Our free approach speed is optimistic.
                    if (walk.nextIn > 0 && walk.nextIn < 8 && other.speed < 5.5f &&
                        other.acceleration < .25f)
                    {
                        float progress = other.speed * Mathf.Max(0, walk.nextIn - .82f);
                        float rearAtWalk = other.travel - other.halfLength + progress;

                        if (rearAtWalk < clearance + car.headway * other.speed)
                        {
                            return true;
                        }
                    }

                    needed += 2 * other.halfLength + other.standstillGap;

                    continue;
                }

                if (other.lane != turn.to && other.destination != turn.to)
                {
                    continue;
                }

                float along = other.travel - turn.exit;

                if (along < -other.halfLength || along > 90 || other.InBay)
                {
                    continue;
                }

                float rear = along - other.halfLength;

                if (other.acceleration < -1.3f && other.speed < 10)
                {
                    float braking = Mathf.Min(4.3f, -other.acceleration);

                    rear += other.speed * other.speed / (2 * braking);
                }
                else if (other.speed > 1.3f || other.acceleration > .21f)
                {
                    continue;
                }

                space = Mathf.Min(space, rear);
            }

            return space < needed;
        }

        static bool WaitForTurnCrossings(TrafficCar car, float time, float remaining)
        {
            // Do not strand the rear of a right-turning vehicle on its
            // entrance zebra while waiting for people on the exit zebra.
            var turn = car.turn;
            var gate = turn.stop;
            var entry = gate.node.WalkAt(gate.IncomingZebra, time);
            var exit = gate.node.WalkAt(gate.approach, time);
            float braking = car.speed * .32f + car.speed * car.speed / 8;

            if (remaining < braking && car.speed > 1.4f)
            {
                return false;
            }

            float distance = turn.begin + turn.length - car.travel + car.halfLength;
            float duration = Mathf.Clamp(distance / Mathf.Max(3.6f, turn.cornerSpeed) + 1.8f, 4, 11);

            bool fits = turn.HoldLength > 2 * car.halfLength + .8f;
            bool entryBusy = entry.Active || entry.nextIn > 0 && entry.nextIn < duration;
            bool exitBusy = exit.Active || exit.nextIn > 0 && exit.nextIn < duration;

            return entryBusy || !fits && exitBusy;
        }

        bool MayTurnAfterStop(TrafficCar car, Vehicle driver, float distance, float time)
        {
            if (!car.HasStoppedAtBar(time, distance))
            {
                return false;
            }

            var turn = car.turn;
            var gate = turn.stop;
            int exit = gate.approach;
            float remaining = turn.begin + turn.length - car.travel;
            const float speed = 3.55f;
            float horizon = Mathf.Clamp(remaining / 3.7f + 2.4f, 4.5f, 12);

            // Diagonal zebras leave no refuge along the arc. Include the
            // reaction delay, acceleration from rest and the rear overhang.
            if (turn.HoldLength <= car.halfLength * 2 + .8f)
            {
                float gain = Mathf.Max(0, speed - car.speed);
                float start = gain * gain / (2 * car.pullAway * speed);
                float duration = (remaining + car.halfLength + 2.8f) / speed;
                float response = car.LeavingOnRed ? 0 : car.reaction;

                horizon = Mathf.Max(horizon, duration + start + response + .85f);
            }

            var entranceWalk = gate.node.WalkAt(gate.IncomingZebra, time);
            var exitWalk = gate.node.WalkAt(exit, time);

            if (entranceWalk.Active || exitWalk.Active ||
                entranceWalk.nextIn > 0 && entranceWalk.nextIn < 5 ||
                exitWalk.nextIn > 0 && exitWalk.nextIn < horizon)
            {
                return false;
            }

            if (Walkers != null && Walkers.InPath(car.pos, car.direction, 19))
            {
                return false;
            }

            if (UserAtExit(driver, turn, horizon))
            {
                return false;
            }

            foreach (var other in car.neighbors)
            {
                if (other != car && other.visible && CanReachExit(other, turn, time, horizon))
                {
                    return false;
                }
            }

            car.BeginRightTurn();

            return true;
        }
    }
}
