using UnityEngine;

namespace SeoulDrive
{
    // Local metres sampled from successive sections of the Seoul paint layer.
    // Follow the same pair of through lanes across turn pockets and gaps in the stripes.
    // Positive X is south on the cross streets. Positive Z is east on Yeoksam-ro.
    internal sealed class LaneGuide
    {
        readonly struct Section
        {
            public readonly float at;
            readonly Vector4 offsets;

            public Section(float position, float positive, float negative, float outerPositive = 0, float outerNegative = 0)
            {
                at = position;
                offsets = new Vector4(positive, negative, outerPositive, outerNegative);
            }

            public float Offset(int lane)
            {
                return offsets[lane];
            }
        }

        readonly Section[] samples;

        LaneGuide(params Section[] samples)
        {
            this.samples = samples;
        }

        public float Sample(float station, int lane)
        {
            for (int i = 1; i < samples.Length; i++)
            {
                var end = samples[i];

                if (station <= end.at)
                {
                    var start = samples[i - 1];
                    float t = Mathf.InverseLerp(start.at, end.at, station);

                    return Mathf.Lerp(start.Offset(lane), end.Offset(lane), t);
                }
            }

            return samples[^1].Offset(lane);
        }

        // Each cross street stores offsets along Z relative to its junction.
        public static readonly LaneGuide Gukgiwon = new LaneGuide(
            new Section(-100, -1.46f, 1.95f),
            new Section(-24, -1.81f, 1.78f),
            new Section(35, -3.32f, 2.13f),
            new Section(93, -2.85f, 1.04f)
        );

        public static readonly LaneGuide YeoksamStation = new LaneGuide(
            new Section(-151, -1.64f, 7.6f, -4.76f, 10.35f),
            new Section(-118, -2.15f, 6.96f, -5.34f, 9.82f),
            new Section(-45, -3.52f, 5.40f, -6.53f, 8.47f),
            new Section(45, -4.72f, 3.53f, -8.29f, 6.30f),
            new Section(103, -4.39f, 3.99f, -7.21f, 6.86f),
            new Section(180, -4.01f, 4.38f, -6.64f, 7.31f)
        );

        public static readonly LaneGuide Posco = new LaneGuide(
            new Section(-187, -9.86f, 3.18f),
            new Section(-117, -7.49f, 4.34f),
            new Section(-40, -5.91f, 6.82f),
            new Section(33, -5.46f, 5.65f),
            new Section(100, -1.58f, 8.33f),
            new Section(186, 3.16f, 11.30f)
        );

        public static readonly LaneGuide Eonju = new LaneGuide(
            new Section(-129, -7.21f, 8.36f, -10.34f, 11.40f),
            new Section(-41, -8.91f, 6.48f, -11.81f, 9.51f),
            new Section(45, -5.58f, 6.86f, -8.64f, 9.91f),
            new Section(116, -6.25f, 6.06f, -9.41f, 9.14f),
            new Section(148, -6.69f, 5.68f, -9.83f, 8.76f),
            new Section(234, -7.93f, 4.60f, -11.01f, 7.64f),
            new Section(306, -8.52f, 4.03f, -11.69f, 7.07f),
            new Section(388, -8.94f, 3.55f, -12.08f, 6.55f),
            new Section(402, -9.16f, 3.51f, -12.42f, 6.54f),
            new Section(428, -12.19f, 3.41f, -15.48f, 6.45f),
            new Section(446, -12.38f, 3.39f, -15.61f, 6.37f),
            new Section(518, -12.24f, 3.33f, -15.34f, 6.34f),
            new Section(617, -13.41f, 2.23f, -16.46f, 5.21f)
        );

        public static readonly LaneGuide Seolleung = new LaneGuide(
            new Section(-128, .88f, 4.63f, -3.15f, 8.4f),
            new Section(-38, .2f, 3.89f, -3.91f, 7.62f),
            new Section(36, -.33f, 3.17f, -3.71f, 6.90f),
            new Section(75, -1.12f, 2.74f, -4.35f, 6.68f),
            new Section(117, -2.54f, 3.29f, -5.46f, 6.78f),
            new Section(172, -3.18f, 3.48f, -6.24f, 6.61f),
            new Section(222, -3.24f, 3.64f, -6.36f, 6.80f),
            new Section(299, -3.65f, 3.09f, -6.99f, 6.22f),
            new Section(445, -4.61f, 1.83f, -7.97f, 5.07f),
            new Section(520, -4.86f, 1.26f, -8.20f, 4.30f),
            new Section(615, -5.15f, 1.02f, -8.72f, 4.35f)
        );

        // On longitudinal roads X is measured from the local east-west baseline.
        public static readonly LaneGuide Yeoksam = new LaneGuide(
            new Section(1280, 29.4f, 26.0f, 32.94f, 22.75f),
            new Section(1310, 23.55f, 20.20f, 27.09f, 16.96f),
            new Section(1355, 15.10f, 11.73f, 18.75f, 8.72f),
            new Section(1400, 6.72f, 3.27f, 10.30f, -.02f),
            new Section(1432, 2.89f, -1.8f, 6.36f, -5.17f),
            new Section(1467, 1.05f, -5.56f, 4.29f, -8.69f),
            new Section(1488, .51f, -6.02f, 3.74f, -9.18f),
            new Section(1564, -1.41f, -7.94f, 1.80f, -11.0f),
            new Section(1615, -2.59f, -9.14f, .82f, -12.19f),
            new Section(1644, -3.10f, -9.59f, .18f, -12.69f),
            new Section(1676, -3.65f, -7.04f, -.54f, -10.22f),
            new Section(1696, -4.12f, -7.51f, -.98f, -10.87f),
            new Section(1800, -6.66f, -10.00f, -3.43f, -13.31f),
            new Section(1905, -9.28f, -12.62f, -6.07f, -16.0f),
            new Section(1984, -11.11f, -14.34f, -8.0f, -17.61f),
            new Section(2060, -12.63f, -16.06f, -9.36f, -19.60f),
            new Section(2140, -14.52f, -17.94f, -11.06f, -21.4f)
        );

        public static readonly LaneGuide Jinseon = new LaneGuide(
            new Section(1947, -.09f, -4.08f),
            new Section(2003, .54f, -3.77f),
            new Section(2046, -.79f, -3.65f),
            new Section(2091, -1.71f, -5.56f),
            new Section(2120, -2.11f, -6.4f)
        );
    }
}
