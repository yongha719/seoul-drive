using UnityEngine;

namespace SeoulDrive
{
    public enum TowerStyle
    {
        None,
        Finance,
        Posco,
        Centerfield,
        Dongbu,
        Gs,
        DepartmentStore,
        Annexe,
    }

    // Used by the offline baker. A missing height is estimated independently
    // of storefront or foliage variation so that neighbouring tiles agree.
    public readonly struct BuildingProfile
    {
        public readonly int Storeys;
        public readonly float Metres;
        public readonly bool Homes;
        public readonly bool Shops;
        public readonly bool Office;
        public readonly float Plinth;
        public readonly TowerStyle Landmark;

        public BuildingProfile(Building b)
        {
            Landmark = b.id switch
            {
                117823787 => TowerStyle.Finance,
                466291216 => TowerStyle.Posco,
                836753661 or 836753662 => TowerStyle.Centerfield,
                1078788202 => TowerStyle.Dongbu,
                562011101 => TowerStyle.Gs,
                474638406 => TowerStyle.DepartmentStore,
                1422991805 => TowerStyle.Annexe,
                _ => TowerStyle.None,
            };

            Homes = b.use is "house" or "apartments" or "residential";
            Office = Landmark != TowerStyle.None || b.use is "office" or "hotel" ||
                b.use == "yes" && (b.area > 730 || b.levels >= 12);
            Shops = Landmark == TowerStyle.None && (
                b.use is "commercial" or "retail" or "상업" ||
                b.use == "yes" && !Office && b.near < 21 && b.id % 3 == 0
            );

            float pitch = Homes ? 2.96f : Office ? 4.03f : 3.49f;
            Storeys = b.levels > 0 ? Mathf.RoundToInt(b.levels) : Estimate(b, pitch);
            Metres = b.height > 1 ? b.height : Storeys * pitch + .75f;

            if (Landmark == TowerStyle.Posco)
            {
                // One OSM outline covers both halls. The building register lists
                // the maximum elevation. The floor counts describe occupied floors.
                Storeys = 30;
                Metres = 135.6f;
            }

            // The annex shares the main parcel. The city register's second
            // title agrees with the seven above-ground levels in the filing.
            if (Landmark == TowerStyle.Annexe)
            {
                Storeys = 7;
                Metres = 28.34f;
            }

            Metres = Mathf.Clamp(Metres, 3.2f, 275);
            Plinth = 0;

            if (b.near <= 40 && Storeys > 1 && Metres >= 6)
            {
                float design = Homes ? 2.82f : Office ? 5.35f : 4.15f;
                Plinth = Mathf.Min(design, Metres - 2.5f);
            }
        }

        static int Estimate(Building b, float pitch)
        {
            if (b.height > 1)
            {
                return Mathf.Max(1, Mathf.RoundToInt(b.height / pitch));
            }

            var random = new System.Random(unchecked((int)b.id));

            if (b.area < 80)
            {
                return random.Next(1, 4);
            }

            if (b.near < 24 && b.area > 700 && b.use != "apartments")
            {
                return random.Next(9, 18);
            }

            if (b.area > 520 || b.use == "apartments")
            {
                return random.Next(6, 14);
            }

            return random.Next(3, 7);
        }
    }
}
