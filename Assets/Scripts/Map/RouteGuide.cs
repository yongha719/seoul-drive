using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Preserve the original click and the chosen side of the road through
    // replanning. A snapped point can belong to both directions at a junction.
    internal readonly struct RouteTarget
    {
        internal readonly Vector2 Point;
        internal readonly ParkingSpace Bay;

        internal RouteTarget(Vector2 point)
        {
            Point = point;
            Bay = null;
        }

        internal RouteTarget(ParkingSpace bay)
        {
            Point = bay.Point;
            Bay = bay;
        }
    }

    public sealed class RouteGuide
    {
        readonly List<StreetGraph.Piece> pieces = new List<StreetGraph.Piece>(96);
        readonly List<float> remaining = new List<float>(96);
        Vector2[] path = System.Array.Empty<Vector2>();
        IStreetRouter graph;
        int segment;
        Vector2 lastTrack;
        Vector2 lastSearch;

        public IReadOnlyList<Vector2> Path => path;
        public int Segment => segment;
        public int Searches { get; private set; }
        public bool Active { get; private set; }
        public bool Reached { get; private set; }
        public bool OffPath { get; private set; }
        public float Remaining { get; private set; }
        public float UntilTurn { get; private set; } = float.PositiveInfinity;
        public int Turn { get; private set; }
        public string NextStreet { get; private set; }
        public Vector2 Goal { get; private set; }
        public string Destination { get; private set; }
        internal RouteTarget Target { get; private set; }

        public void Clear()
        {
            pieces.Clear();
            path = System.Array.Empty<Vector2>();
            remaining.Clear();
            Active = false;
            OffPath = false;
            Reached = false;
            Remaining = 0;
            UntilTurn = float.PositiveInfinity;
            Turn = 0;
            NextStreet = null;
            Destination = null;
            Target = default;
        }

        internal void UseAtlas(RouteAtlas atlas)
        {
            graph = atlas ?? throw new System.ArgumentNullException(nameof(atlas));
        }

        internal bool PlanRoute(Vehicle user, RouteTarget goal)
        {
            graph ??= new StreetGraph(DistrictNetwork.Load());
            Searches++;

            var direction = goal.Bay?.Axis ?? Vector2.zero;

            if (!graph.Find(user.Position, user.Forward, goal.Point, pieces, direction))
            {
                return false;
            }

            // Review poses keep the previous path. Only a new route allocates a trace.
            path = new Vector2[pieces.Count + 1];
            path[0] = pieces[0].start;
            remaining.Clear();

            for (int i = 0; i < pieces.Count; i++)
            {
                path[i + 1] = pieces[i].end;
                remaining.Add(0);
            }

            float total = 0;

            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                total += pieces[i].length;
                remaining[i] = total;
            }

            Goal = pieces[^1].end;
            Target = goal;
            Destination = goal.Bay != null ? goal.Bay.facility.name + " 주차장" : pieces[^1].name;
            segment = 0;
            lastSearch = user.Position;
            lastTrack = user.Position;
            Active = true;
            OffPath = false;
            Reached = false;
            Advance(0, 0);

            return true;
        }

        internal void Update(Vehicle user)
        {
            if (!Active || (lastTrack - user.Position).sqrMagnitude < .16f)
            {
                return;
            }

            lastTrack = user.Position;
            int closest = segment;
            float best = float.PositiveInfinity;
            float distance = float.PositiveInfinity;
            float along = 0;
            float scanned = 0;

            for (int i = segment; i < pieces.Count && scanned < 85; i++)
            {
                var part = pieces[i];
                float s = part.Along(user.Position);
                float separation = (part.start + s * part.direction - user.Position).magnitude;
                float heading = Vector2.Dot(user.Forward, part.direction);
                float score = separation + 5 * (1 - heading);

                if (score <= best)
                {
                    best = score;
                    distance = separation;
                    along = s;
                    closest = i;
                }

                scanned += part.length - (i == segment ? s : 0);
            }

            float error = pieces[closest].major ? 15 : 9;
            bool reversed = Vector2.Dot(user.Forward, pieces[closest].direction) < -.55f;

            OffPath = distance > error || reversed && !user.Reverse;

            if (OffPath)
            {
                if ((user.Position - lastSearch).sqrMagnitude > 10 * 10)
                {
                    lastSearch = user.Position;
                    PlanRoute(user, Target);
                }

                return;
            }

            Advance(closest, along);

            if (Remaining < 14 && (user.Position - Goal).sqrMagnitude < 16 * 16)
            {
                Reached = true;
                Active = false;
                Remaining = 0;
                UntilTurn = float.PositiveInfinity;
                Turn = 0;
            }
        }

        void Advance(int index, float along)
        {
            segment = index;
            Remaining = Mathf.Max(0, remaining[index] - along);
            UntilTurn = float.PositiveInfinity;
            NextStreet = Destination;
            Turn = 0;

            for (int i = index + 1; i < pieces.Count; i++)
            {
                var incoming = pieces[i - 1].direction;
                var next = pieces[i];

                if (Vector2.Dot(incoming, next.direction) >= .72f)
                {
                    continue;
                }

                UntilTurn = Mathf.Max(0, Remaining - remaining[i]);
                Turn = Vector2.Dot(Plan.Right(incoming), next.direction) > 0 ? 1 : -1;
                NextStreet = next.name;

                break;
            }
        }
    }
}
