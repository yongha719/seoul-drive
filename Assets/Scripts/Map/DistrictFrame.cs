using System;
using UnityEngine;

namespace SeoulDrive
{
    // EPSG:5186 east/north, metres. Never store a province-wide coordinate
    // in Vector2 before subtracting the local origin.
    internal readonly struct ProjectedPoint
    {
        internal readonly double East;
        internal readonly double North;

        internal ProjectedPoint(double east, double north)
        {
            East = east;
            North = north;
        }

        internal Vector2Int Cell(int width)
        {
            int x = checked((int)Math.Floor(East / width));
            int y = checked((int)Math.Floor(North / width));

            return new Vector2Int(x, y);
        }
    }

    internal readonly struct DistrictFrame
    {
        internal readonly double East;
        internal readonly double North;
        internal readonly double Angle;
        readonly double sin;
        readonly double cos;

        internal DistrictFrame(double east, double north, double radians)
        {
            East = east;
            North = north;
            Angle = radians;
            sin = Math.Sin(radians);
            cos = Math.Cos(radians);
        }

        internal ProjectedPoint Project(Vector2 point)
        {
            return new ProjectedPoint(
                East + point.x * sin + point.y * cos,
                North - point.x * cos + point.y * sin
            );
        }

        internal Vector2 Local(ProjectedPoint position)
        {
            double dx = position.East - East;
            double dy = position.North - North;

            return new Vector2((float)(dx * sin - dy * cos), (float)(dx * cos + dy * sin));
        }
    }
}
