using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SeoulDrive
{
    // Page identities can change while the number of resident pages stays
    // the same. Notify the light selector even during a stationary reload.
    internal sealed class StreetLighting
    {
        readonly List<StreetEmitter[]> pages = new List<StreetEmitter[]>();

        internal int Version { get; private set; }

        internal void Add(StreetEmitter[] lights)
        {
            pages.Add(lights);
            Version++;
        }

        internal void Remove(StreetEmitter[] lights)
        {
            if (pages.Remove(lights))
            {
                Version++;
            }
        }

        internal void Clear()
        {
            pages.Clear();
            Version++;
        }

        public List<StreetEmitter[]>.Enumerator GetEnumerator() => pages.GetEnumerator();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct StreetEmitter
    {
        internal readonly Vector3 position;
        internal readonly Vector3 facing;
        readonly int kind;

        internal bool IsShop => kind >= 0;
        internal bool Median => kind == -2;
        internal bool Alley => kind == -3;
        internal bool NightShop => kind == 6;
        internal bool Warm => kind == 0 || kind == 2 || kind == 5;
        internal bool Valid => kind >= -3 && kind < 8 && position.sqrMagnitude < 1e10f &&
            Mathf.Abs(facing.sqrMagnitude - 1) < .02f && Mathf.Abs(facing.y) < .04f;

        StreetEmitter(Vector3 position, Vector3 facing, int kind)
        {
            this.position = position;
            this.facing = facing;
            this.kind = kind;
        }

        internal static StreetEmitter Shop(Vector3 position, Vector3 facing, int shop)
        {
            return new StreetEmitter(position, facing, shop);
        }

        internal static StreetEmitter Local(Vector3 position, Vector3 direction)
        {
            return new StreetEmitter(position, direction, -3);
        }

        internal static StreetEmitter Pole(Vector3 position, Vector3 direction, bool median)
        {
            return new StreetEmitter(position, direction, median ? -2 : -1);
        }
    }
}
