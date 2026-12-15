using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficCar
    {
        // Reserve enough forward travel to put the nose beside the obstruction.
        // The lateral blend is distance-limited below 4 m/s. A driver who has
        // already spent time indicating needs less space than a late arrival.
        internal bool CanPassCurb(float signal, float seconds)
        {
            float lead = Mathf.Max(0, lastLeadSpeed);
            float moving = Mathf.Min(lead / 3.6f, signal + .55f * seconds);
            float rollingRoom = moving * (lead - 1.8f * moving);
            float preparation = signal * speed * .88f;
            float mean = Mathf.Max(4, (speed + 4) * .5f);
            float sweep = .62f * seconds * mean;

            return clearRoad + rollingRoom >= preparation + sweep + 1.82f;
        }

        internal bool BesideStop(TrafficCar other, float separation)
        {
            if (abort || Progress < .35f || destination != lane.towardMedian ||
                other.lane != lane || other.destination != null || other.Bending)
            {
                return false;
            }

            var along = lane.Direction(travel);
            var across = Plan.Right(along);
            float track = Vector2.Dot(lane.At(travel) - pos, across);
            float curb = Vector2.Dot(other.pos - lane.At(other.travel), across);
            float swing = -Vector2.Dot(direction, across) * halfLength;
            float projection = Mathf.Abs(Vector2.Dot(direction, along)) * halfWidth;
            float room = track + curb - other.halfWidth - projection;

            // With longitudinal overlap, require the trailing corner to
            // clear as well. Before that, only the advancing nose can meet
            // the tail and the lateral gap is still growing.
            if (room - Mathf.Abs(swing) > .36f)
            {
                return true;
            }

            return separation > .5f && swing > 0 && room + swing > .61f;
        }
    }
}
