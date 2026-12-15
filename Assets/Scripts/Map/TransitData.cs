using System;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public sealed class BusDemand
    {
        public int hour;
        public int buses;
        public int board;
        public int monthBuses;
        public int alight;

        // Only boardings have the day-level breakdown. Do not mix denominators.
        public bool Operating => buses > 0 && monthBuses > 0;
        public float On => Operating ? (float)board / buses : 0;
        public float Off => Operating ? (float)alight / monthBuses : 0;
    }

    [Serializable]
    public sealed class BusLine
    {
        public int number;
        public int sequence;
        public BusDemand[] hours;

        public BusDemand At(TrafficDensity density)
        {
            int hour = Commute.Hour(density);

            foreach (var profile in hours)
            {
                if (profile.hour == hour)
                {
                    return profile;
                }
            }

            throw new InvalidOperationException($"노선 {number}의 {hour}시 운행 자료가 없습니다.");
        }
    }

    [Serializable]
    public sealed class BusStation
    {
        public int id;
        public string name;
        public string lane;
        public float x;
        public float z;
        public BusLine[] lines;

        public Vector2 Forward => lane[lane.Length - 1] switch
        {
            'S' => Vector2.right,
            'N' => Vector2.left,
            'E' => Vector2.up,
            'W' => Vector2.down,
            _ => throw new InvalidOperationException(lane),
        };
        public Vector2 Right => Plan.Right(Forward);
        public bool Median { get; private set; }
        public float Footway { get; private set; }
        public Vector2 Shelter { get; private set; }
        public Vector2 Curb { get; private set; }

        internal const float SignBehind = 3.88f;
        internal float BoardWidth => lines.Length > 5 ? .977f : .61f;
        internal Vector2 SignPost => Shelter - Forward * SignBehind + Right * .33f;

        float queueLength;

        internal float QueueLength => queueLength;
        internal float? BusReach { get; private set; }

        internal Vector2 LabelOffset(int index)
        {
            int columns = lines.Length > 5 ? 2 : 1;
            int rows = (lines.Length + columns - 1) / columns;
            int col = index / rows;
            int row = index % rows;
            float spacing = 1.09f / rows;
            float x = columns == 1 ? 0 : col == 0 ? -.236f : .236f;

            return new Vector2(x, .235f - spacing * (row + .5f));
        }

        internal bool LinePosition(float rank, int rider, out Vector2 point)
        {
            float along = .36f + rank * .44f;
            float across = Footway < 3
                ? .51f + rider % 2 * .52f
                : .69f + rider % 2 * .72f;

            point = Curb + Forward * along + Right * across;

            return along < queueLength;
        }

        internal BusLine Find(int route)
        {
            foreach (var line in lines)
            {
                if (line.number == route)
                {
                    return line;
                }
            }

            return null;
        }

        internal void Place(Ground ground)
        {
            Median = ground.Guides.Median(lane);

            if (ground.Layout != null)
            {
                var platform = ground.Layout.Stop(id);

                Curb = platform.curb;
                Footway = platform.width;
                queueLength = platform.queue;
                BusReach = platform.reach;
                SetShelter();

                return;
            }

            // The stop pin can be on a roof, a pavement or the carriageway.
            // Preserve the along-road station, then align to the modelled kerb.
            Vector2 point = ground.Guides.Position(lane, new Vector2(x, z));

            for (int i = 0; i < 300 && ground.Paved(point); i++)
            {
                point += Right * .04f;
            }

            if (ground.Paved(point) || !ground.Paved(point - Right * .12f))
            {
                throw new InvalidOperationException($"정류장 {id}의 연석을 찾지 못했습니다.");
            }

            Curb = point;
            Footway = 0;

            while (Footway < 4 && !ground.Paved(point + Right * (Footway + .07f)))
            {
                Footway += .07f;
            }

            SetShelter();

            // The pavement may end at a side street before the end of a
            // long queue. Draw riders only on its continuous, usable portion.
            queueLength = 0;

            while (queueLength < 22)
            {
                var at = Curb + Forward * (queueLength + .32f);

                if (ground.Paved(at + Right * .44f) || ground.Paved(at + Right * 1.73f))
                {
                    break;
                }

                queueLength += .18f;
            }
        }

        void SetShelter()
        {
            float inset = Mathf.Min(2.08f, Footway - .97f);

            Shelter = Curb + Right * inset - Forward * 1.12f;
        }
    }

    [Serializable]
    public sealed class BusTrip
    {
        public int number;
        public string via;
        public string origin;
        public int[] calls;
        public int after;
        public int site;
        public string incoming;
        public string outgoing;
    }

    [Serializable]
    public sealed class TransitData
    {
        public string period;
        public int weekdays;
        public int days;
        public BusStation[] stops;
        public BusTrip[] trips;

        internal BusStation Stop(int id)
        {
            return Array.Find(stops, item => item.id == id);
        }

        public static int Variant(int number)
        {
            int index = Array.IndexOf(numbers, number);

            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(number));
            }

            return index;
        }

        // Stable vehicle variants are also the IDs in replay and renderer caches.
        static readonly int[] numbers =
        {
            146, 341, 360, 740,
            140, 400, 402, 420, 421, 440, 441, 452, 470, 741,
        };

        public static int Line(int variant)
        {
            return numbers[variant];
        }

        internal BusStation ReferenceStop(TrafficPath road)
        {
            // Sample each entering stream at one station. Adding all stop
            // counts would dispatch the same bus several times.
            int id = road.main
                ? (road.axis.y > 0 ? 23259 : 23218)
                : (road.axis.x > 0 ? 22011 : 22008);

            return Array.Find(stops, item => item.id == id);
        }

        internal int CoachCount(TrafficPath road, TrafficDensity density)
        {
            var station = ReferenceStop(road);
            int visits = 0;

            foreach (var line in station.lines)
            {
                visits += line.At(density).buses;
            }

            // Approximate time in motion plus signal delay and stop dwell.
            // The median has three calls. Street services cross the district
            // first and some continue their trip on another thoroughfare.
            bool early = density == TrafficDensity.Light;
            float meanSpeed = early ? 4.15f : 3.45f;

            if (road.main)
            {
                meanSpeed = road.axis.y > 0
                    ? (early ? 4.05f : 2.95f)
                    : (early ? 3.23f : 2.75f);
            }

            float estimated = road.CorridorLength / meanSpeed;
            float rate = visits / (weekdays * 3600f);

            return Mathf.Max(1, Mathf.RoundToInt(estimated * rate));
        }

        internal int Variant(TrafficPath path, TrafficDensity density, float fraction)
        {
            var station = ReferenceStop(path);
            int count = 0;

            foreach (var line in station.lines)
            {
                count += line.At(density).buses;
            }

            int draw = Mathf.FloorToInt(fraction * count);

            foreach (var line in station.lines)
            {
                draw -= line.At(density).buses;

                if (draw < 0)
                {
                    return Variant(line.number);
                }
            }

            throw new InvalidOperationException($"No active service at stop {station.id}");
        }

        internal static TransitData Read(Ground ground)
        {
            var asset = Resources.Load<TextAsset>("Route/Transit");
            var data = JsonUtility.FromJson<TransitData>(asset.text);

            foreach (BusStation station in data.stops)
            {
                station.Place(ground);
            }

            return data;
        }
    }
}
