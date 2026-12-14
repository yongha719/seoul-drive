using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Pedestrians
    {
        readonly Ground ground;
        readonly FootTraffic pedestrians;
        readonly Surfaces mats;
        readonly Transform group;
        readonly List<Figure>[] actors = new List<Figure>[12];
        readonly int[] used = new int[12];
        readonly Figure unexpected;

        public Pedestrians(
            Ground ground, Surfaces surfaces, Practice practice, Transform parent,
            List<(Vector2 center, Vector2 direction)> shelters)
        {
            this.ground = ground;
            pedestrians = new FootTraffic(ground, practice.Junctions);
            mats = surfaces;
            group = new GameObject("보행자").transform;
            group.SetParent(parent, false);
            unexpected = new Figure(group, surfaces, 3);
            stops = shelters;
            walkways = JsonUtility.FromJson<Walkways>(Resources.Load<TextAsset>("Route/Walkways").text);

            for (int i = 0; i < actors.Length; i++)
            {
                actors[i] = new List<Figure>();
            }
        }

        Figure Next(int style)
        {
            int slot = style % actors.Length;
            var pool = actors[slot];

            if (pool.Count == used[slot])
            {
                var created = pool.Count == 0 ? new Figure(group, mats, slot) : new Figure(group, pool[0]);

                pool.Add(created);
            }

            var person = pool[used[slot]++];

            person.Show(true);

            return person;
        }

        public void UpdateAt(DriverPose driver, Vector2 eye)
        {
            System.Array.Clear(used, 0, used.Length);

            pedestrians.UpdateAt(driver.Clock, eye, driver.SpecialCrossing);
            unexpected.Show(driver.PedestrianVisible);

            if (driver.PedestrianVisible)
            {
                unexpected.Pose(ground.At(driver.Person), Vector2.left,
                    (18.36f - driver.Person.x) * 4.14f, driver.Walking, radiansPerMetre: 4.14f);
            }

            foreach (var walker in pedestrians.Nearby)
            {
                if ((walker.Position - eye).sqrMagnitude > 148 * 148)
                {
                    continue;
                }

                var figure = Next(walker.style);
                figure.Pose(ground.At(walker.Position), walker.Forward, walker.Stride, walker.Moving);
            }

            Pavement(driver.Clock, eye);
            BusQueues(driver.Clock, eye);

            for (int i = 0; i < actors.Length; i++)
            {
                var pool = actors[i];

                for (int j = used[i]; j < pool.Count; j++)
                {
                    pool[j].Show(false);
                }
            }
        }

        sealed partial class Figure
        {
            static readonly int[] Jackets =
            {
                0x263143, 0xccc3ac, 0x788582, 0xe4a654, 0xa36354, 0x46474c, 0x506782, 0xebe7da,
                0x2c2e34, 0x636d8a, 0x495733, 0x9e8375,
            };
            readonly Transform pivot;
            readonly Transform torso;
            readonly Limb[] limbs = new Limb[2];
            readonly float height;

            struct Limb
            {
                public Transform thigh, calf, shoe, arm;
            }

            public Figure(Transform parent, Figure source)
            {
                height = source.height;
                pivot = Object.Instantiate(source.pivot, parent, false);
                torso = pivot.GetChild(source.torso.GetSiblingIndex());

                for (int i = 0; i < limbs.Length; i++)
                {
                    var origin = source.limbs[i];

                    limbs[i] = new Limb
                    {
                        thigh = pivot.GetChild(origin.thigh.GetSiblingIndex()),
                        calf = pivot.GetChild(origin.calf.GetSiblingIndex()),
                        shoe = pivot.GetChild(origin.shoe.GetSiblingIndex()),
                        arm = torso.GetChild(origin.arm.GetSiblingIndex()),
                    };
                }
            }

            public Figure(Transform parent, Surfaces mats, int style)
            {
                pivot = new GameObject("보행자").transform;
                pivot.SetParent(parent, false);
                height = .945f + style % 4 * .033f;
                pivot.localScale = one * height;

                var cloth = mats.Lit(Jackets[style % Jackets.Length], .16f);
                var skin = mats.Lit(style % 2 == 0 ? 0xcb9471 : 0xdca985, .28f);
                var hair = mats.Lit(0x282322, .16f);
                var trousers = mats.Lit(style % 4 == 0 ? 0x62616a : 0x283144, .16f);
                var body = new Geometry();

                Jacket(body, mats, cloth, trousers, style);
                Head(body, mats, skin, hair, style);

                torso = body.Finish("상체", pivot).transform;

                for (int i = 0; i < limbs.Length; i++)
                {
                    float side = i == 0 ? -1 : 1;
                    var arm = new Geometry();
                    var thigh = new Geometry();
                    var calf = new Geometry();
                    var shoe = new Geometry();

                    arm.Tube(cloth, up * .036f, down * .279f, .073f, 8, .053f);
                    arm.Tube(cloth, down * .27f, down * .527f + forward * .105f, .054f, 8, .041f);
                    arm.Tube(skin, down * .513f + forward * .107f, down * .61f + forward * .139f, .044f, 8, .035f);
                    thigh.Tube(trousers, up * .045f, down * .44f, .092f, 8, .062f);
                    calf.Tube(trousers, up * .042f, down * .423f, .07f, 8, .045f);
                    Trainer(shoe, style % 2 == 0 ? mats.white : trousers, mats.rubber);

                    limbs[i] = new Limb
                    {
                        thigh = thigh.Finish("허벅지", pivot).transform,
                        calf = calf.Finish("종아리", pivot).transform,
                        shoe = shoe.Finish("신발", pivot).transform,
                        arm = arm.Finish("팔", torso).transform,
                    };
                    limbs[i].arm.localPosition = right * (.193f * side) + up * 1.354f;
                }
            }

            public void Show(bool visible)
            {
                if (pivot.gameObject.activeSelf != visible)
                {
                    pivot.gameObject.SetActive(visible);
                }
            }

            public void Pose(
                Vector3 location, Vector2 direction, float phase,
                bool moving, bool seated = false, float radiansPerMetre = 4.46f)
            {
                pivot.SetPositionAndRotation(location, Quaternion.LookRotation(Plan.InSpace(direction)));

                float stride = moving ? Mathf.Cos(phase) : 0;
                float reachForward = Mathf.PI / (2 * height * radiansPerMetre);
                float dip = Mathf.Max(.032f, .831f - Mathf.Sqrt(.862f * .862f - reachForward * reachForward));
                float bob = moving ? -dip * stride * stride : .003f * Mathf.Sin(phase);

                if (seated)
                {
                    bob += .603f / height - .912f;
                }

                torso.localPosition = up * bob;
                torso.localRotation = Quaternion.Euler(seated ? 6.8f : 2.1f, stride * 6, 0);

                for (int i = 0; i < limbs.Length; i++)
                {
                    float side = i == 0 ? -1 : 1;
                    float footTravel = moving ? Mathf.Repeat(phase / (2 * Mathf.PI) + i * .5f, 1) : .25f;
                    float swing = Mathf.Clamp01(2 * footTravel - 1);
                    float lift = .115f * Mathf.Sin(swing * Mathf.PI);
                    float position = footTravel < .5f ? 1 - footTravel * 4 : Mathf.SmoothStep(-1, 1, swing);
                    float advance = position * reachForward;
                    var hip = new Vector3(.086f * side, .912f + bob, 0);
                    var ankle = new Vector3(.086f * side, .08f + lift, seated ? .457f : advance);
                    Vector3 leg = ankle - hip;
                    float reach = Mathf.Sqrt(Mathf.Max(0, .431f * .431f - leg.sqrMagnitude * .25f));
                    Vector3 knee = hip + leg * .5f + Vector3.Cross(leg.normalized, right) * reach;
                    ref var limb = ref limbs[i];

                    limb.thigh.localPosition = hip;
                    limb.thigh.localRotation = Quaternion.FromToRotation(down, knee - hip);
                    limb.calf.localPosition = knee;
                    limb.calf.localRotation = Quaternion.FromToRotation(down, ankle - knee);
                    limb.shoe.localPosition = ankle;
                    limb.shoe.localRotation = Quaternion.Euler(lift * 137f, 0, 0);
                    limb.arm.localRotation = Quaternion.Euler(seated ? -32 : -stride * side * 21, 0, side * 5);
                }
            }
        }
    }
}
