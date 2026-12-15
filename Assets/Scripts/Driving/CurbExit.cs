using UnityEngine;

namespace SeoulDrive
{
    internal static class CurbExit
    {
        const float MergeMargin = .6f;

        internal static bool OffersRoom(
            TrafficCar vehicle, TrafficCar follower, float time, float departure)
        {
            if (time < departure - 1.45f || follower.assigned)
            {
                return false;
            }

            // A driver alongside finishes passing. A following driver can
            // brake for the indicator before the vehicle takes the actual gap.
            float wait = time - departure;
            float willingness = wait > 4 ? .08f : .34f;
            float distance = Vector2.Dot(vehicle.pos - follower.pos, vehicle.lane.axis)
                - vehicle.halfLength - follower.halfLength;
            float speed = follower.speed;
            float braking = speed * .44f + speed * speed / 5.2f;

            // Never ask someone to stop inside the exclusion zone checked by
            // RoomToRejoin. That driver has to pass first even at walking speed.
            bool holding = follower.SavingSpace(vehicle, time);
            bool canBrake = distance > braking + MergeMargin + .25f;

            if (distance <= MergeMargin || distance > 65 ||
                !holding && (!canBrake || follower.patience <= willingness))
            {
                return false;
            }

            // Re-evaluating the initial stopping distance each frame makes
            // a driver give up as the brakes first come on. Once committed,
            // the driver follows the same stop target as the rest of the queue.
            follower.SaveSpace(vehicle, time);

            return true;
        }

        internal static bool RoomToRejoin(
            TrafficCar vehicle, Vehicle user, float shift, bool recessed)
        {
            if (user != null)
            {
                Vector2 delta = user.Position - vehicle.lane.At(vehicle.travel);
                float lateral = Vector2.Dot(delta, vehicle.lane.right);
                float ahead = Vector2.Dot(delta, vehicle.lane.axis);
                float closing = Mathf.Max(0, Vector2.Dot(user.Forward, vehicle.lane.axis) * user.Speed);

                if (lateral > -2.43f && lateral < shift + 2.4f &&
                    ahead < vehicle.halfLength + 3.67f &&
                    ahead > -vehicle.halfLength - 3.07f - closing * 1.85f)
                {
                    return false;
                }
            }

            if (!recessed || vehicle.neighbors == null)
            {
                return true;
            }

            foreach (TrafficCar other in vehicle.neighbors)
            {
                if (other == vehicle || !other.visible ||
                    !vehicle.lane.OccupiedBy(other) && other.Joining != vehicle.lane)
                {
                    continue;
                }

                float ahead = Vector2.Dot(other.pos - vehicle.pos, vehicle.lane.axis);
                float extent = vehicle.halfLength + other.halfLength + MergeMargin;

                if (ahead < extent && ahead > -extent - other.speed * 1.85f)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
