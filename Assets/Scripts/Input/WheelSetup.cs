using System;
using UnityEngine;

namespace SeoulDrive
{
    public struct Controls
    {
        public float steer;
        public float gas;
        public float brake;
        public bool handbrake;
    }

    [Serializable]
    public sealed class WheelProfile
    {
        public int productId;
        public int steering = -1;
        public int gas = -1;
        public int brake = -1;
        public float center;
        public float left;
        public float right;
        public float idleGas;
        public float fullGas;
        public float idleBrake;
        public float fullBrake;
        public int range = 900;
        public float deadzone = .006f;
        public float brakePower = 1f;
        public int leftSignal = -1;
        public int rightSignal = -1;
        public int confirm = -1;
        public int lookLeft = -1;
        public int lookRight = -1;
        public int reset = -1;
        public int shift = -1;
        public int hazards = -1;

        public bool IsValid(int mask, int connectedId)
        {
            if (steering < 0 || gas < 0 || brake < 0 || steering > 7 || gas > 7 || brake > 7)
            {
                return false;
            }

            int expected = (1 << steering) | (1 << gas) | (1 << brake);

            return (mask & expected) == expected
                && connectedId == productId
                && steering != gas && steering != brake && brake != gas
                && (left - center) * (right - center) < 0
                && Mathf.Min(Mathf.Abs(left - center), Mathf.Abs(right - center)) >= .25f
                && Mathf.Abs(idleGas - fullGas) >= .25f
                && Mathf.Abs(idleBrake - fullBrake) >= .25f
                && range >= 180 && range <= 900
                && deadzone >= 0 && deadzone <= .05f
                && brakePower >= .5f && brakePower <= 2.1f;
        }

        public Controls Normalize(float[] input)
        {
            float value = input[steering] - center;
            bool toRight = value * (right - center) >= 0;
            float span = (toRight ? right : left) - center;
            float normalized = Mathf.InverseLerp(deadzone, 1f, value / span);
            float drive = Mathf.InverseLerp(idleGas, fullGas, input[gas]);
            float stop = Mathf.InverseLerp(idleBrake, fullBrake, input[brake]);

            return new Controls
            {
                steer = toRight ? normalized : -normalized,
                gas = Mathf.InverseLerp(.025f, .985f, drive),
                brake = Mathf.Pow(Mathf.InverseLerp(.025f, .985f, stop), brakePower),
            };
        }
    }

    public sealed class WheelSetup
    {
        public enum Stage
        {
            Neutral,
            FullLeft,
            FullRight,
            Gas,
            Brake,
            Check,
        }

        public Stage Current { get; private set; }
        public WheelProfile Profile { get; private set; } = new WheelProfile();
        public string Error { get; private set; } = "";
        readonly float[] rest = new float[8];

        public void Reset()
        {
            Current = Stage.Neutral;
            Profile = new WheelProfile();
            Error = "";
        }

        int Strongest(float[] values, int mask, int exclude = -1)
        {
            float bestMovement = .25f;
            int bestAxis = -1;

            for (int i = 0; i < 8; i++)
            {
                if ((mask & (1 << i)) == 0 || i == exclude)
                {
                    continue;
                }

                float movement = Mathf.Abs(values[i] - rest[i]);

                if (movement > bestMovement)
                {
                    bestMovement = movement;
                    bestAxis = i;
                }
            }

            return bestAxis;
        }

        bool Fail(string message)
        {
            Error = message;

            return false;
        }

        public bool Capture(float[] values, int mask, int productId)
        {
            if (Current != Stage.Neutral && Profile.productId != productId)
            {
                Reset();

                return Fail("장치가 바뀌었습니다. 중앙 위치부터 다시 맞춰 주세요.");
            }

            switch (Current)
            {
                case Stage.Neutral:
                    if (mask == 0)
                    {
                        return Fail("휠 연결 후 페달을 한 번씩 밟고 놓아 주세요.");
                    }

                    Array.Copy(values, rest, rest.Length);
                    Profile.productId = productId;
                    break;

                case Stage.FullLeft:
                    int wheel = Strongest(values, mask);

                    if (wheel < 0)
                    {
                        return Fail("조향 변화가 작습니다. 왼쪽 끝까지 돌린 채로 확인해 주세요.");
                    }

                    Profile.steering = wheel;
                    Profile.center = rest[wheel];
                    Profile.left = values[wheel];
                    break;

                case Stage.FullRight:
                    float right = values[Profile.steering];

                    if (Mathf.Abs(right - Profile.center) < .25f ||
                        (right - Profile.center) * (Profile.left - Profile.center) >= 0)
                    {
                        return Fail("같은 조향축의 반대쪽 끝까지 돌려 주세요.");
                    }

                    Profile.right = right;
                    break;

                case Stage.Gas:
                    int gas = Strongest(values, mask, Profile.steering);

                    if (gas < 0)
                    {
                        return Fail("가속 페달만 끝까지 밟은 상태에서 확인해 주세요.");
                    }

                    Profile.gas = gas;
                    Profile.idleGas = rest[gas];
                    Profile.fullGas = values[gas];
                    break;

                case Stage.Brake:
                    int brake = Strongest(values, mask, Profile.steering);

                    if (brake == Profile.gas)
                    {
                        return Fail("가속 페달을 놓고 브레이크만 밟으세요. 축이 겹치면 G HUB에서 페달 결합을 해제하세요.");
                    }

                    if (brake < 0)
                    {
                        return Fail("브레이크만 확실하게 밟은 상태에서 확인해 주세요.");
                    }

                    Profile.brake = brake;
                    Profile.idleBrake = rest[brake];
                    Profile.fullBrake = values[brake];
                    break;

                case Stage.Check:
                    return Profile.IsValid(mask, productId);
            }

            Current++;
            Error = "";

            return true;
        }
    }
}
