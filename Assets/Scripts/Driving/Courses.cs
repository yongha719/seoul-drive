using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public enum Route
    {
        East, West, Loop, Mixed, Emergency, Merge, Crosswalk, BlindSpot, Free,
    }

    public sealed class Course
    {
        public readonly Route Route;
        public readonly string Title;
        public readonly string Description;
        public readonly Vector2 Start;
        public readonly float Heading;
        public readonly Incident Event;
        public readonly bool Drill;

        public static readonly Course[] All =
        {
            new Course(Route.East, "테헤란로 동쪽", "강남역에서 역삼역과 선릉역을 지나 포스코사거리 방면", 10.25f, 168),
            new Course(Route.West, "테헤란로 서쪽", "포스코사거리 방면에서 선릉역과 역삼역을 지나 강남역 방면",
                -9.62f, 2540, Mathf.PI),
            new Course(Route.Loop, "선릉역 순환", "선릉로, 역삼로, 언주로를 따라 네 번의 우회전", 13.98f, 1550),
            new Course(Route.Mixed, "예고 없는 상황", "테헤란로 동쪽으로 달리며 한 가지 상황에 대응",
                10.25f, 168, incident: Incident.Mixed),
            new Course(Route.Emergency, "앞차 급제동", "앞차를 따라가며 제동등과 차간거리 확인",
                8.12f, 2108, incident: Incident.SuddenStop),
            new Course(Route.Merge, "옆 차 끼어들기", "현재 차로를 유지하며 옆 차의 방향지시등과 움직임 관찰",
                8.12f, 2108, incident: Incident.CutIn),
            new Course(Route.Crosswalk, "가려진 횡단보도", "오른쪽 버스와 횡단보도 사이의 사각지대 확인",
                11.45f, 2195, incident: Incident.Crossing),
            new Course(Route.BlindSpot, "사각지대와 이륜차", "뒤에서 오는 이륜차를 확인하고 왼쪽 한 차로 이동",
                11.45f, 2108, incident: Incident.Passing),
            new Course(Route.Free, "자유 주행", "목적지 없이 큰길과 골목을 자유롭게 주행", 7.21f, 168),
        };

        Course(Route route, string title, string description, float x, float z, float yaw = 0,
            Incident incident = Incident.None)
        {
            Route = route;
            Title = title;
            Description = description;
            Start = new Vector2(x, z);
            Heading = yaw;
            Event = incident;
            Drill = incident != Incident.None && incident != Incident.Mixed;
        }
    }

    public readonly struct Departure
    {
        public readonly string Title;
        public readonly string Road;
        public readonly Vector2 Position;
        public readonly float Heading;

        Departure(string title, string road, float x, float z, float heading)
        {
            Title = title;
            Road = road;
            Position = new Vector2(x, z);
            Heading = heading;
        }

        public static readonly Departure[] All =
        {
            new Departure("강남역", "테헤란로", 7.21f, 168, 0),
            new Departure("역삼역", "테헤란로", 10.62f, 972, 0),
            new Departure("선릉역", "테헤란로", -9.72f, 2147, Mathf.PI),
            new Departure("테헤란로64길", "테헤란로64길", 84, 2192.5f, -Mathf.PI / 2 + .016f),
            new Departure("신논현역", "봉은사로", -769.414f, 138, .00655f),
            new Departure("선정릉역", "선릉로", -606, 1814.833f, 1.42831f),
            new Departure("한티역", "도곡로", 972.909f, 1912, 3.1109f),
            new Departure("뱅뱅사거리", "강남대로", 899, 3.31f, -1.52915f),
        };
    }

    public sealed class Navigation
    {
        readonly StreetIndex streets;
        public readonly RouteGuide Guide = new RouteGuide();

        public bool Pin(Vehicle car, Vector2 point)
        {
            return Pin(car, new RouteTarget(point));
        }

        internal bool Pin(Vehicle car, RouteTarget target)
        {
            if (!Free || !Guide.PlanRoute(car, target))
            {
                return false;
            }

            Track(car);

            return true;
        }

        public void CancelPin()
        {
            Guide.Clear();
            Remaining = 0;
            UntilTurn = float.PositiveInfinity;
        }

        StreetMatch here;

        public Navigation(StreetIndex streets)
        {
            this.streets = streets;
        }

        public Course Course { get; private set; }
        public int Leg { get; private set; }
        public int Limit { get; private set; }
        public bool Lost { get; private set; }
        public bool WrongWay { get; private set; }
        public bool Arrived { get; private set; }
        public float Remaining { get; private set; }
        public float UntilTurn { get; private set; }
        public int Turn => Free ? Guide.Turn : Route == Route.Loop && Leg < 4 ? 1 : 0;
        public Route Route => Course.Route;
        public bool Free => Route == Route.Free;
        public bool Local => Free && here.local;
        public bool OneWay => Free && here.oneWay;
        public Vector2 TargetDirection => Free ? here.forward : LegDirection(Leg);
        public bool Turning => Turn != 0 && UntilTurn < 44;
        public bool ShowTurn => Turn != 0 && UntilTurn < 190;
        public string DisplayStreet => Free && ShowTurn && Guide.Active ? Guide.NextStreet ?? Road : Road;
        public string Road => Free ? here.name : Leg switch
        {
            1 => "선릉로",
            2 => "역삼로",
            3 => "언주로",
            _ => "테헤란로",
        };
        public string Destination => Free ? "자유 주행" : Leg switch
        {
            1 => "도성초교사거리",
            2 => "개나리아파트",
            3 => "르네상스사거리",
            4 => "출발 지점",
            _ => Route switch
            {
                Route.West => "강남역",
                Route.Loop => "선릉역",
                _ => "포스코사거리 방면",
            },
        };

        static readonly Vector2[] LoopTargets =
        {
            new Vector2(14, 2014),
            new Vector2(467, 2014),
            new Vector2(479, 1436),
            new Vector2(14, 1436),
            new Vector2(14, 1550),
        };

        static readonly Vector2[] LoopTrail =
        {
            Course.All[(int)Route.Loop].Start,
            LoopTargets[0], LoopTargets[1], LoopTargets[2], LoopTargets[3], LoopTargets[4],
        };

        static readonly Vector2[] EastTrail =
        {
            Course.All[(int)Route.East].Start,
            new Vector2(10, 2640),
        };

        static readonly Vector2[] WestTrail =
        {
            Course.All[(int)Route.West].Start,
            new Vector2(-10, 135),
        };

        internal int TrailSegment => Free ? Guide.Segment : Leg;

        internal IReadOnlyList<Vector2> Trail => Route switch
        {
            Route.Free => Guide.Active ? Guide.Path : null,
            Route.Loop => LoopTrail,
            Route.West => WestTrail,
            _ => EastTrail,
        };

        public void Reset(Course chosen, int savedLeg = 0)
        {
            CancelPin();
            Course = chosen;
            Leg = savedLeg;
            Lost = false;
            Arrived = false;
        }

        Vector2 LegDirection(int leg)
        {
            if (Route == Route.West)
            {
                return Vector2.down;
            }

            return leg switch
            {
                1 => Vector2.right,
                2 => Vector2.down,
                3 => Vector2.left,
                _ => Vector2.up,
            };
        }

        public void Track(Vehicle user)
        {
            Vector2 position = user.Position;

            here = streets.Find(position, user.Forward);
            Limit = here.limit;

            if (Free)
            {
                WrongWay = here.wrongWay;
                Guide.Update(user);
                Remaining = Guide.Remaining;
                UntilTurn = Guide.OffPath ? float.PositiveInfinity : Guide.UntilTurn;

                return;
            }

            if (Route == Route.Loop)
            {
                TrackLoop(user);
            }
            else
            {
                Remaining = Route == Route.West ? position.y - 135 : 2640 - position.y;
                Lost = Mathf.Abs(position.x) > 39 || position.y < 45 || position.y > 2780;
                UntilTurn = float.PositiveInfinity;
                Arrived = !Lost && Remaining <= 0 && !Course.Drill;
            }

            WrongWay = Vector2.Dot(user.Forward, TargetDirection) < -.42f;
        }

        void TrackLoop(Vehicle user)
        {
            Vector2 pos = user.Position;
            Vector2 next = LoopTargets[Leg];

            if (Leg < 4 && (pos - next).sqrMagnitude < 45 * 45 &&
                Vector2.Dot(user.Forward, LegDirection(Leg + 1)) > .75f)
            {
                Leg++;
                next = LoopTargets[Leg];
            }

            Vector2 diff = next - pos;
            float distance = Vector2.Dot(diff, TargetDirection);
            float lateral = Mathf.Abs(Vector2.Dot(diff, Plan.Right(TargetDirection)));

            Lost = distance < -41 || lateral > 45 || distance > 680;
            UntilTurn = Leg < 4 ? Mathf.Max(0, distance) : float.PositiveInfinity;
            Remaining = Mathf.Max(0, distance);
            Arrived = Leg == 4 && distance <= 0 && !Lost;

            for (int i = Leg + 1; i < LoopTargets.Length; i++)
            {
                Remaining += Vector2.Distance(LoopTargets[i - 1], LoopTargets[i]);
            }
        }
    }
}
