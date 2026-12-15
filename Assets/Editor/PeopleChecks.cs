using System;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    static class PeopleChecks
    {
        static void TestStairStance(Clothing[] models, Action<bool, string> expect, Action<string> note)
        {
            const float cadence = Mathf.PI / StationStair.Tread;
            int contacts = 0;
            float worst = 0;
            float toeSlide = 0;
            var pose = new CommuterPose();

            foreach (var model in models)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    for (int tick = 0; tick < StationStair.Count * 24; tick++)
                    {
                        float distance = -tick * StationStair.Tread / 24f;
                        float phase = sign * distance * cadence;
                        var feet = new RiderStep(distance, sign);

                        pose.Solve(model, phase, true, false, cadence, 0, feet);

                        int ankle = Mathf.Repeat(phase / (2 * Mathf.PI), 1) < .5f ? 6 : 12;
                        Vector3 delta = pose.position[ankle] - model.anchors[ankle];
                        float onStep = distance + pose.position[ankle].z * sign;
                        float height = feet.height + delta.y;
                        float expected = StationStair.Height(onStep);
                        float fromCenter = Mathf.Repeat(onStep, StationStair.Tread) - StationStair.Tread * .5f;

                        worst = Mathf.Max(worst, Mathf.Abs(height - expected));
                        toeSlide = Mathf.Max(toeSlide, Mathf.Abs(fromCenter));
                        contacts++;
                    }
                }
            }

            expect(worst < .0001f && toeSlide < .0001f, "The supporting foot stays on its stair tread");
            note($"Stair gait {contacts} poses, vertical {worst * 1000:F3}mm, slip {toeSlide * 1000:F3}mm");
        }

        internal static void Run(Action<bool, string> expect, Action<string> note)
        {
            var closet = Clothing.Load(new Surfaces());
            var pose = new CommuterPose();
            float heelError = 0;
            float lengthError = 0;
            float stanceError = 0;
            int samples = 0;
            var curb = new RiderStep(Vector2.zero, Vector2.up, 0, true, 5, -.12f, 1);
            var exit = new RiderStep(Vector2.zero, Vector2.up, 0, true, 5, .12f, -1);

            TestStairStance(closet, expect, note);
            expect(curb.FootHeight(.3f) > .07f && exit.FootHeight(.3f) < -.07f,
                "Feet change level independently when stepping on and off the bus");

            foreach (var outfit in closet)
            {
                var bind = outfit.anchors;
                var previous = Vector3.zero;

                expect(outfit.near.vertexCount > 5000 && outfit.far.vertexCount < outfit.near.vertexCount / 2,
                    $"Two meshes share garment {outfit.style} and its skeleton");

                for (int step = 0; step <= 240; step++)
                {
                    float phase = Mathf.PI * step / 120;
                    const float cadence = 4.46f;

                    pose.Solve(outfit, phase, true, false, cadence, 0, default);

                    for (int hip = 4; hip <= 10; hip += 6)
                    {
                        int ankle = hip + 2;
                        Vector3 heel = pose.position[ankle];
                        float gap = heel.y - bind[ankle].y;
                        bool planted = hip == 4 ? step <= 120 : step >= 120;

                        if (planted)
                        {
                            heelError = Mathf.Max(heelError, Mathf.Abs(gap));
                        }

                        for (int bone = hip; bone < ankle; bone++)
                        {
                            var link = bind[bone + 1] - bind[bone];
                            var end = pose.position[bone] + pose.rotation[bone] * link;
                            float error = Vector3.Distance(end, pose.position[bone + 1]);

                            lengthError = Mathf.Max(lengthError, error);
                        }
                    }

                    Vector3 foot = pose.position[6] + Vector3.forward * (phase / cadence);

                    if (step > 0 && step <= 120)
                    {
                        stanceError = Mathf.Max(stanceError, (foot - previous).magnitude);
                    }

                    previous = foot;
                    samples++;
                }

                pose.Solve(outfit, 0, false, true, 4.46f, 0, default);

                expect(Mathf.Abs(pose.position[4].y - .61f) < .036f && pose.position[6].z > .32f,
                    "Seated passengers rest on the seat with their feet in front");
            }

            expect(heelError < .0001f && stanceError < .0002f && lengthError < .0002f,
                "Support foot stays planted without stretching the legs");
            note($"Rider poses {samples}, vertical error {heelError * 1000:F3}mm, " +
                $"planted slip {stanceError * 1000:F3}mm, leg error {lengthError * 1000:F3}mm");
        }
    }
}
