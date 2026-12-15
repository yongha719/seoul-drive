using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficPath
    {
        // The survey can mark an entire approach as turn-only. Keep the
        // continuation of the spline for constructing the arc, but do not
        // distribute initial cars along its unused far end.
        internal TurnLink approachOnly;
        internal TrafficPath mergeInto;
        internal TurnLink innerTurn;
        internal List<TurnLink> pockets;
        internal TrafficPath outside;
        internal readonly Dictionary<StopGate, TurnLink> turns =
            new Dictionary<StopGate, TurnLink>();

        // Demand and dispatch describe a complete corridor journey. Vehicles
        // leave this particular lane before the end of that journey.
        internal float CorridorLength => length - entryOffset;

        // A spline beyond this station exists for constructing a turn
        // and for shared longitudinal coordinates with the adjacent lane.
        internal float DrivingEnd => approachOnly?.begin ?? entry?.begin ?? length;

        internal float SpawnLength => approachOnly == null
            ? CorridorLength - (mergeInto == null ? 0 : 78)
            : Along(approachOnly.stop.point) - entryOffset - 8;
    }

    public sealed partial class TrafficCar
    {
        internal TurnLink choosingLane;
        internal TurnLink passedPocket;
        internal float nextGapCheck;

        internal void PlanTurn(TurnLink link)
        {
            choosingLane = null;
            request = null;
            through = null;
            preferred = null;
            turn = link;
            planned = link.stop;
            indicator = link.left ? -1 : 1;
        }
    }

    public sealed partial class Traffic
    {
        public int PreparedLaneChanges { get; private set; }

        // Some pockets start before a second signal. Select the lane at
        // its opening, but wait for that signal before planning the turn.
        void ChoosePocket(TrafficCar car)
        {
            var pockets = car.lane.pockets;

            if (pockets == null || car.turn != null || car.assigned || car.service != null ||
                car.destination != null)
            {
                return;
            }

            foreach (var link in pockets)
            {
                float approaching = link.from.taper - car.travel;

                if (link == car.passedPocket || approaching > 14 || approaching < 0)
                {
                    continue;
                }

                car.passedPocket = link;

                bool chosen = car.kind == BodyKind.Bus
                    ? car.transit?.turn?.from == link.from
                    : car.decisions.Turn() < Commute.TurnShare(Density, link);

                if (chosen)
                {
                    car.lane = link.from;
                    car.through = null;
                    car.indicator = link.left ? -1 : 1;
                    car.planned = null;
                }

                return;
            }
        }

        // Explicit choice from a few blocks back. Once inside the solid-line
        // section, follow the painted arrow instead of forcing a late merge.
        void ChooseApproach(TrafficCar car, TurnLink link, Vehicle driver, float time)
        {
            float distance = link.stop.Distance(car.pos);

            if (distance > 322 || car.destination != null)
            {
                return;
            }

            if (car.lane.innerTurn != null && car.decisions.Turn() < .54)
            {
                link = car.lane.innerTurn;
                car.lane = link.from;
            }

            if (car.lane.outside == null || distance < 84)
            {
                car.PlanApproach(link);

                return;
            }

            if (car.choosingLane != link)
            {
                float fraction = link.stop.node.Site switch
                {
                    2978 => .19f,
                    2214 => .24f,
                    _ => .32f,
                };

                bool continuing = car.preferred != null && car.travel < car.preferenceEnd;

                if (!continuing && car.decisions.Turn() < fraction)
                {
                    car.PlanApproach(link);

                    return;
                }

                car.choosingLane = link;
                car.nextGapCheck = time;
            }

            if (car.speed < .8f || time < car.nextGapCheck)
            {
                return;
            }

            car.nextGapCheck = time + .28f + .32f * car.patience;

            var outside = car.lane.outside;
            float duration = 2.82f + .84f * car.patience;
            float lead = car.request == outside ? .21f : .92f;

            if (outside == null || network.Closest(car.pos, 41) != null ||
                distance - (duration + lead) * Mathf.Max(7, car.speed) < 47 ||
                !CanCrossAt(car, outside))
            {
                return;
            }

            if (SpaceFor(car, outside, driver, 6.7f, 5.6f, out _))
            {
                car.Merge(outside, lead, duration);
                PreparedLaneChanges++;

                return;
            }

            if (distance < 176)
            {
                car.request = outside;
                car.requestUntil = time + 1.6f;
                car.indicator = link.left ? 1 : -1;
            }
        }

        internal static bool LeftPocketAhead(TrafficPath lane, Vector2 position)
        {
            var next = lane.NextGate(position);

            return next != null && next.Distance(position) < 243 &&
                lane.turns.TryGetValue(next, out var link) && link.exclusive;
        }
    }
}
