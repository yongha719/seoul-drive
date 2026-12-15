using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // Input to the scenery bake. The player reads only the nearby,
    // already triangulated pages. Driving rules come from the street index.
    [Serializable]
    internal sealed class RoadSymbol
    {
        public string id;
        public string layer;
        public int k;
        public string name;
        public float angle;
        public float x;
        public float z;
        public float width;
        public float length;
        public bool school;

        internal Vector2 Centre => new Vector2(x, z);
        internal Vector2 Forward => Plan.Forward(angle * Mathf.Deg2Rad);

        internal bool Matches(StreetIndex roads)
        {
            if (layer != "text")
            {
                return true;
            }

            if (int.TryParse(name, out int speed))
            {
                return speed == roads.Find(Centre, Forward).limit;
            }

            bool entrance = name == "진입금지" || name == "진입" || name == "금지";
            bool oneWay = name == "일방통행" || name == "일방" || name == "통행";

            if (!entrance && !oneWay)
            {
                return true;
            }

            var street = roads.Find(Centre, Forward);

            return street.oneWay && street.wrongWay == entrance;
        }
    }

    [Serializable]
    internal sealed class PaintCut
    {
        public string id;
        public int index;
        public float first;
        public float last;

        // The array is ordered by record and arc length. Advance across
        // hidden parts before calculating the phase of the next dash.
        internal static float VisibleEnd(
            PaintCut[] cuts, int line, ref int cursor,
            float travelled, ref float from, float length)
        {
            while (cursor < cuts.Length)
            {
                var cut = cuts[cursor];

                if (cut.index > line)
                {
                    break;
                }

                if (cut.index < line || cut.last - travelled <= from)
                {
                    cursor++;

                    continue;
                }

                float start = cut.first - travelled;

                if (start > from)
                {
                    return Mathf.Min(start, length);
                }

                from = Mathf.Min(cut.last - travelled, length);

                if (from >= length)
                {
                    break;
                }

                cursor++;
            }

            return length;
        }
    }

    [Serializable]
    internal sealed class SymbolSheet
    {
        public RoadSymbol[] symbols;
        public PaintCut[] cuts;

        internal static SymbolSheet Read()
        {
            const string path = "Assets/Editor/GeometrySource/Symbols.json";

            return JsonUtility.FromJson<SymbolSheet>(File.ReadAllText(path));
        }
    }
}
