using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    internal sealed class ParkingSpace
    {
        public int lot;
        public float x, z;
        public float dx, dz;
        public float length, width;
        public int side;
        public bool reserved, first, last;

        [NonSerialized] internal int slot;
        [NonSerialized] internal int ordinal;
        [NonSerialized] internal int count;
        [NonSerialized] internal ParkingLot facility;

        internal Vector2 Point => new Vector2(x, z);
        internal Vector2 Axis => new Vector2(dx, dz);
        internal Vector2 Outward => Plan.Right(Axis) * side;

        internal bool Contains(Vehicle car)
        {
            var delta = car.Position - Point;
            float along = Mathf.Abs(Vector2.Dot(Axis, car.Forward));
            float across = Mathf.Abs(Plan.Cross(Axis, car.Forward));
            float longitudinal = Mathf.Abs(Vector2.Dot(Axis, delta));
            float lateral = Mathf.Abs(Plan.Cross(Axis, delta));

            return longitudinal + Vehicle.HalfLength * along + Vehicle.Width * .5f * across <= length * .5f &&
                lateral + Vehicle.HalfLength * across + Vehicle.Width * .5f * along <= width * .5f;
        }
    }

    [Serializable]
    internal sealed class ParkingLot
    {
        public int code;
        public string name;

        [NonSerialized] internal ParkingSpace[] row;
        [NonSerialized] internal Vector2 center;

        internal void Attach(ParkingSpace[] spaces)
        {
            row = Array.FindAll(spaces, bay => bay.lot == code);

            if (row.Length == 0 || !Array.Exists(row, bay => !bay.reserved))
            {
                throw new ArgumentException($"주차 구획을 찾지 못했습니다. {name}");
            }

            if (!row[0].first || !row[^1].last)
            {
                throw new ArgumentException($"주차 구획의 양 끝이 필요합니다. {name}");
            }

            center = Vector2.zero;

            foreach (var bay in row)
            {
                bay.facility = this;
                center += bay.Point;
            }

            center /= row.Length;
        }
    }

    // One table per road district. Empty bays need no actor. Only nearby
    // indices are visited by the renderer (once per frame) and by the car.
    internal sealed class ParkingSpaces
    {
        [Serializable]
        sealed class Source
        {
            public ParkingSpace[] spaces;
            public ParkingLot[] lots;
        }

        internal const int SlotBase = 1000000;
        internal const float Range = 178;
        internal readonly ParkingSpace[] Spaces;
        internal readonly ParkingLot[] Lots;

        readonly FacilityIndex<ParkingSpace> near = new FacilityIndex<ParkingSpace>(18);
        readonly FacilityIndex<ParkingSpace> display = new FacilityIndex<ParkingSpace>(160);

        internal ParkingSpaces()
        {
            var file = Resources.Load<TextAsset>("Route/Parking");
            var totals = new Dictionary<int, int>();

            var source = JsonUtility.FromJson<Source>(file.text);

            Spaces = source.spaces;
            Lots = source.lots;

            foreach (var lot in Lots)
            {
                lot.Attach(Spaces);
            }

            for (int i = 0; i < Spaces.Length; i++)
            {
                var space = Spaces[i];

                space.slot = SlotBase + i;
                near.Add(space, space.Point, space.Point, 7);
                display.Add(space, space.Point, space.Point, Range);

                if (!space.reserved)
                {
                    totals.TryGetValue(space.lot, out space.ordinal);
                    totals[space.lot] = space.ordinal + 1;
                }
            }

            foreach (var space in Spaces)
            {
                if (!space.reserved)
                {
                    space.count = totals[space.lot];
                }
            }
        }

        internal List<ParkingSpace> Visible(Vector2 eye) => display.At(eye);
        internal List<ParkingSpace> Near(Vector2 point) => near.At(point);
    }
}
