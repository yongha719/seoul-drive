using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Pedestrians
    {
        readonly Ground ground;
        readonly FootTraffic pedestrians;
        readonly Clothing[] models;
        readonly CommuterPose shared = new CommuterPose();
        Vector2 camera;
        readonly Transform group;
        readonly List<Figure>[] actors = new List<Figure>[Clothing.Styles * 2];
        readonly int[] used = new int[Clothing.Styles * 2];
        readonly Figure unexpected;

        internal Pedestrians(
            Ground ground, Surfaces surfaces, Practice practice, Transform parent,
            List<ShelterStamp> shelters)
        {
            this.ground = ground;
            pedestrians = new FootTraffic(ground, practice.Junctions);
            materials = surfaces;
            models = Clothing.Load(surfaces);
            group = new GameObject("보행자").transform;
            group.SetParent(parent, false);
            unexpected = new Figure(group, models[3], shared, true);
            stops = shelters;

            for (int i = 0; i < actors.Length; i++)
            {
                actors[i] = new List<Figure>();
            }
        }

        Figure Next(int style, Vector2 point)
        {
            // Keep a renderer bound to a single vertex layout for its entire
            // lifetime. A pooled actor may be replaced even within one frame.
            bool close = (camera - point).sqrMagnitude < 40 * 40;
            int outfit = style % Clothing.Styles;
            int slot = close ? outfit : outfit + Clothing.Styles;
            var pool = actors[slot];

            if (pool.Count == used[slot])
            {
                pool.Add(new Figure(group, models[outfit], shared, close));
            }

            var person = pool[used[slot]++];

            person.Show(true);

            return person;
        }

        public void UpdateAt(ScenePose frame, Vector2 eye)
        {
            DriverPose driver = frame.Driver;

            camera = eye;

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

                var figure = Next(walker.style, walker.Position);
                figure.Pose(ground.At(walker.Position), walker.Facing, walker.Stride, walker.Moving);
            }

            foreach (var passenger in frame.Passengers)
            {
                if ((passenger.waiting - eye).sqrMagnitude > 135 * 135)
                {
                    continue;
                }

                float progress = passenger.approaching;
                float sitting = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.485f, .884f, progress));
                var point = Vector2.Lerp(passenger.waiting, passenger.seat, progress);
                float height = Mathf.Lerp(.145f, 0, Mathf.Clamp01(progress * 2.4f));
                var figure = Next(passenger.style, point);
                var seated = passenger.forward;
                float turnTime = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.673f, 1, progress));
                var turn = Vector2.Lerp(passenger.facing, seated, turnTime);

                float phase = passenger.alighting ? 1 - progress : progress;
                bool walking = progress > 0 && progress < .69f || passenger.walking > 0;

                figure.Pose(
                    ground.At(point, height), turn.normalized,
                    phase * 7.8f + passenger.walking * 4.14f,
                    walking, entering: sitting
                );
            }

            StationCommuters(driver.Clock, driver.Density, eye);
            Pavement(driver.Clock, driver.Density, eye);
            BusQueues(frame, eye);
            SortParcels(frame, eye);

            for (int i = 0; i < actors.Length; i++)
            {
                var pool = actors[i];

                for (int j = used[i]; j < pool.Count; j++)
                {
                    pool[j].Show(false);
                }
            }
        }

        sealed class Figure
        {
            readonly Clothing model;
            readonly CommuterPose pose;
            readonly Transform pivot;
            readonly Transform[] bones = new Transform[Clothing.Joints];
            readonly SkinnedMeshRenderer body;

            internal Figure(Transform parent, Clothing model, CommuterPose pose, bool close)
            {
                this.model = model;
                this.pose = pose;
                pivot = new GameObject(model.near.name).transform;
                pivot.SetParent(parent, false);

                for (int i = 0; i < bones.Length; i++)
                {
                    var joint = new GameObject("관절").transform;

                    joint.SetParent(pivot, false);
                    joint.localPosition = model.anchors[i];
                    bones[i] = joint;
                }

                body = pivot.gameObject.AddComponent<SkinnedMeshRenderer>();
                body.sharedMesh = close ? model.near : model.far;
                body.sharedMaterial = model.textile;
                body.bones = bones;
                body.rootBone = pivot;
                body.skinnedMotionVectors = false;
                body.quality = close ? SkinQuality.Bone4 : SkinQuality.Bone2;
                body.localBounds = new Bounds(up * .93f, new Vector3(1.45f, 2.18f, 1.96f));
            }

            internal void Show(bool visible)
            {
                if (pivot.gameObject.activeSelf != visible)
                {
                    pivot.gameObject.SetActive(visible);
                }
            }

            internal void Pose(
                Vector3 location, Vector2 direction, float phase,
                bool moving, bool seated = false, float radiansPerMetre = 4.46f,
                float entering = 0, RiderStep step = default, ParcelStep parcel = default)
            {
                pivot.SetPositionAndRotation(location, Quaternion.LookRotation(Plan.InSpace(direction)));
                pose.Solve(model, phase, moving, seated, radiansPerMetre, entering, step, parcel);

                for (int i = 0; i < bones.Length; i++)
                {
                    bones[i].SetLocalPositionAndRotation(pose.position[i], pose.rotation[i]);
                }
            }
        }
    }
}
