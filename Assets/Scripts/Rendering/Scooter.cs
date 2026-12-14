using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Coachwork
    {
        void Scooter()
        {
            var paint = mats.Lit(0x303c49, .77f, .45f);
            var panel = mats.Lit(0xe5e6e1, .69f, .23f);
            var bag = mats.Lit(0x314049, .28f);
            var reflector = mats.Lit(0xdacc7c, .55f);
            var fork = new Vector3(0, 1.037f, .45f);

            ScooterWheel(.71f);
            ScooterWheel(-.71f);
            body.Box(black, new Vector3(0, .246f, .027f), new Vector3(.446f, .133f, .863f));
            body.Beam(paint, back * .74f + up * .616f, up * .552f, .39f, .254f);
            body.Tube(black, up * .38f, up * .72f, .166f, 16, .205f);
            body.Tube(paint, up * .234f + forward * .343f, fork, .166f, 14, .125f);
            body.Tube(panel, up * .571f + forward * .562f, fork + forward * .14f, .198f, 14, .176f);
            body.Box(black, fork + up * .018f, new Vector3(.723f, .055f, .066f));
            body.Beam(mats.rubber, new Vector3(0, .738f, -.707f), new Vector3(0, .735f, .045f),
                .372f, .145f);
            body.Ellipsoid(paint, new Vector3(0, .621f, -.41f), new Vector3(.245f, .135f, .49f));
            body.Ellipsoid(mats.rubber, new Vector3(0, .722f, -.31f), new Vector3(.218f, .09f, .446f));
            body.Ellipsoid(panel, new Vector3(0, .738f, .513f), new Vector3(.235f, .31f, .235f));

            var topBox = new Vector3(0, 1.096f, -.623f);

            body.Box(bag, topBox, new Vector3(.635f, .536f, .62f));
            body.Box(black, topBox + up * .276f, new Vector3(.655f, .048f, .644f));
            body.Box(reflector, topBox + down * .163f, new Vector3(.64f, .05f, .63f));
            body.Box(mats.aluminium, topBox + back * .313f + up * .124f, new Vector3(.091f, .136f, .012f));
            body.Panel(tail, topBox + back * .314f, right * .542f, up * .048f, back);
            labels.Write(body, "서울", topBox + back * .317f - up * .075f, right, up, .45f, .103f);

            var plate = new Vector3(0, .557f, -1.015f);
            var light = new Vector3(0, .731f, -.931f);

            body.Box(panel, plate, new Vector3(.255f, .145f, .021f));
            labels.Write(body, "34 702", plate + back * .012f, right, up, .227f, .076f, 0x122e5a);
            body.Box(tail, light, new Vector3(.341f, .076f, .062f));
            brakes.Panel(stop, light + back * .034f, right * .32f, up * .069f, back);
            body.Beam(black, plate + forward * .035f, light, .145f, .047f);
            body.Box(paint, new Vector3(0, .812f, .74f), new Vector3(.322f, .126f, .107f));

            foreach (int side in new[] { -1, 1 })
            {
                Vector3 outwards = right * side;
                Vector3 mirror = fork + up * .233f + outwards * .364f;
                Vector3 suspension = new Vector3(.092f * side, .291f, .71f);
                Vector3 swingarm = new Vector3(.105f * side, .291f, -.71f);
                var flasher = side < 0 ? leftBlinker : rightBlinker;

                body.Tube(metal, suspension, fork + outwards * .092f, .03f, 9);
                body.Tube(mats.charcoal, suspension, Vector3.Lerp(suspension, fork, .36f), .049f, 9);
                body.Beam(mats.charcoal, swingarm, new Vector3(.136f * side, .367f, -.095f), .116f, .126f);
                body.Tube(metal, swingarm, new Vector3(.157f * side, .62f, -.43f), .032f, 7);
                body.Tube(black, mirror, fork + outwards * .251f, .012f, 7);
                body.Box(black, mirror, new Vector3(.132f, .096f, .045f));
                body.Ellipsoid(black, mirror, new Vector3(.079f, .055f, .033f));
                body.Panel(windows, mirror + back * .024f, right * .119f, up * .081f, back);
                body.Panel(strip, new Vector3(side * .077f, .815f, .797f), right * .133f, up * .062f, forward);
                body.Box(panel, topBox + outwards * .323f, new Vector3(.012f, .225f, .385f));
                labels.Write(body, "QUICK", topBox + outwards * .331f, forward * side, up, .314f, .096f, 0x164051);
                body.Beam(reflector, topBox + outwards * .326f + forward * .24f - up * .204f,
                    topBox + outwards * .326f + forward * .24f + up * .228f, .016f, .023f);
                body.Ellipsoid(paint, new Vector3(.189f * side, .547f, -.246f), new Vector3(.066f, .136f, .334f));
                body.Tube(black, swingarm, new Vector3(.122f * side, .57f, -.616f), .037f, 12);
                body.Tube(mats.post, KneeGuard(side, .63f), KneeGuard(side, .889f), .014f, 8);
                flasher.Disk(amber, light + outwards * .22f, back, .045f);
            }

            body.Tube(metal, new Vector3(.208f, .244f, -.277f), new Vector3(.208f, .41f, -.93f),
                .063f, 9, .081f);
            ScooterDriver();
        }

        static Vector3 KneeGuard(int side, float y)
        {
            return new Vector3(.19f * side, y, .545f);
        }

        void ScooterWheel(float z)
        {
            var wheel = new Geometry();
            var hub = new Vector3(0, .291f, z);
            int segments = detail ? 32 : 16;

            wheel.Ring(mats.rubber, zero, right, .225f, .066f, segments, 10);
            wheel.Ring(metal, zero, right, .172f, .015f, segments, 7);
            wheel.Tube(metal, left * .072f, right * .072f, .052f, 10);

            for (int i = 0; i < 6; i++)
            {
                float angle = Mathf.PI * i / 3;
                var radius = up * Mathf.Cos(angle) + forward * Mathf.Sin(angle);

                wheel.Beam(metal, zero, radius * .167f, .029f, .024f);
            }

            wheel.Finish("Rim", root).transform.localPosition = hub;

            if (z > 0)
            {
                body.Ring(black, hub, right, .342f, .047f, 20, 8, 211, 121);
            }
        }

        void ScooterDriver()
        {
            var jacket = mats.Lit(0xcc5a30, .24f);
            var jeans = mats.Lit(0x203349, .25f);
            var helmet = mats.Lit(0xe8e7dc, .76f, .27f);
            var hip = new Vector3(0, .845f, -.101f);
            var chest = new Vector3(0, 1.304f, .023f);
            var chin = new Vector3(0, 1.427f, .085f);
            var visor = new Vector3(0, 1.573f, .121f);

            body.Tube(jeans, hip + down * .051f, hip + up * .101f, .139f, 12, .16f);
            body.Tube(jacket, hip + up * .039f, chest, .165f, 12, .187f);
            body.Tube(jacket, chest, chin, .184f, 12, .093f);
            body.Tube(black, hip + up * .076f, hip + up * .114f, .17f, 12);
            body.Tube(black, chin, visor, .105f, 12, .142f);
            body.Ellipsoid(helmet, visor, new Vector3(.158f, .169f, .182f), 24, 15);
            body.Ellipsoid(helmet, visor - up * .085f + forward * .034f, new Vector3(.145f, .086f, .162f));
            body.Ellipsoid(windows, visor + forward * .087f, new Vector3(.168f, .092f, .134f), 22, 13);
            body.Ellipsoid(jacket, chest, new Vector3(.214f, .124f, .177f));
            body.Ellipsoid(jeans, hip, new Vector3(.193f, .137f, .177f));

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 outer = right * side;
                var shoulder = chest + outer * .167f;
                var elbow = new Vector3(side * .274f, 1.084f, .165f);
                var hand = new Vector3(side * .315f, 1.055f, .447f);
                var knee = new Vector3(side * .188f, .737f, .261f);
                var foot = new Vector3(side * .182f, .367f, .168f);

                body.Disk(mats.charcoal, visor + forward * .037f + outer * .161f, outer, .027f, 16);
                body.Disk(metal, visor + forward * .037f + outer * .164f, outer, .016f, 16);
                body.Ellipsoid(jacket, shoulder, new Vector3(.087f, .086f, .086f));
                body.Ellipsoid(jacket, elbow, new Vector3(.067f, .067f, .067f));
                body.Tube(jacket, shoulder, elbow, .086f, 10, .065f);
                body.Tube(jacket, elbow, hand, .071f, 10, .055f);
                body.Tube(mats.white, Vector3.Lerp(elbow, hand, .45f), Vector3.Lerp(elbow, hand, .57f), .067f, 10);
                body.Ellipsoid(black, hand, new Vector3(.069f, .06f, .074f));
                body.Ellipsoid(jeans, knee, new Vector3(.089f, .089f, .089f));
                body.Tube(black, hand - forward * .062f, hand + forward * .043f, .059f);
                body.Tube(jeans, hip + outer * .102f, knee, .111f, 11, .085f);
                body.Tube(jeans, knee, foot, .085f, 9, .055f);
                body.Ellipsoid(mats.rubber, foot + forward * .044f, new Vector3(.078f, .068f, .146f));
                body.Box(mats.white, foot + forward * .044f - up * .046f, new Vector3(.138f, .025f, .266f));
            }
        }
    }
}
