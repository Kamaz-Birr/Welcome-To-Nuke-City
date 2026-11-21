using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Input
{
    /// <summary>
    /// Drives the pad's two rumble motors from what the car is doing.
    ///
    /// An Xbox 360 pad has a heavy, low-frequency motor in the left grip
    /// ("strong") and a light, buzzy one in the right ("weak"). The heavy one
    /// carries locked wheels and impacts; the light one carries wheelspin,
    /// sliding past the limit of grip, ABS working and the rev limiter. Only
    /// the player's car should have one of these.
    /// </summary>
    public class PadRumble : MonoBehaviour
    {
        public Vehicle vehicle;
        [Tooltip("0..1 scale on everything; Controllers.rumbleEnabled turns it off outright.")]
        [Range(0f, 1f)] public float strength = 1f;

        [Header("Thresholds")]
        [Tooltip("Driven wheel slip ratio where wheelspin starts to buzz, and where it's flat out.")]
        public Vector2 spinSlip = new Vector2(0.12f, 0.6f);
        [Tooltip("Braked wheel slip ratio (as a positive number) for a lock-up.")]
        public Vector2 lockSlip = new Vector2(0.15f, 0.8f);
        [Tooltip("Slip angle in degrees where the tyres are past their peak and sliding.")]
        public Vector2 slideAngleDeg = new Vector2(8f, 22f);
        [Tooltip("Acceleration in g that counts as a knock, and as a big hit. Hard driving peaks around 1.3 g and free fall is 1 g, so anything above ~2.5 g is the car hitting something or landing.")]
        public Vector2 impactG = new Vector2(2.5f, 8f);
        [Tooltip("How fast an impact's thump dies away, per second.")]
        public float impactDecay = 5f;

        float _impact;

        void FixedUpdate()
        {
            Controllers pads = Controllers.Instance;
            if (pads == null)
                return;
            if (vehicle == null || !vehicle.playerControlled)
            {
                pads.Rumble(0f, 0f);
                return;
            }
            float dt = Time.fixedDeltaTime;
            Vehicle v = vehicle;
            float moving = Mathf.Clamp01(Mathf.Abs(v.forwardSpeed) / 6f);
            float spin = 0f;
            float lockUp = 0f;
            float slide = 0f;
            foreach (var w in v.wheels)
            {
                if (!w.grounded)
                    continue;
                if (w.slipRatio > 0f)
                {
                    if (w.driven)
                        spin = Mathf.Max(spin, Ramp(w.slipRatio, spinSlip));
                }
                else
                {
                    lockUp = Mathf.Max(lockUp, Ramp(-w.slipRatio, lockSlip));
                }
                slide = Mathf.Max(slide, Ramp(Mathf.Rad2Deg * Mathf.Abs(w.slipAngle), slideAngleDeg));
            }
            lockUp *= moving;
            slide *= moving;

            float absBuzz = 0f;
            if (v.AnyAbsActive)
            {
                // A 14 Hz flutter, about what you feel through a pedal.
                absBuzz = 0.5f + 0.5f * Mathf.Sin(Time.time * 2f * Mathf.PI * 14f);
            }
            float pedal = v.gear < 0 ? v.reverseInput : v.throttleInput;
            float limiter = v.engineRpm >= v.limiterRpm - 60f && pedal > 0.5f ? 1f : 0f;

            _impact = Mathf.Max(_impact - impactDecay * dt, Ramp(v.jolt / 9.81f, impactG));

            float weak = Mathf.Max(Mathf.Max(spin * 0.55f, slide * 0.35f), Mathf.Max(absBuzz * 0.45f, limiter * 0.25f));
            float strong = Mathf.Max(lockUp * 0.6f, _impact);
            pads.Rumble(weak * strength, strong * strength);
        }

        static float Ramp(float value, Vector2 range)
        {
            return Mathf.Clamp01(Mathf.InverseLerp(range.x, range.y, value));
        }
    }
}
