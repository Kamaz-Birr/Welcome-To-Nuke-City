using System;
using UnityEngine;

namespace NukeCity.Vehicles
{
    /// <summary>
    /// Simplified Pacejka "magic formula" tyre.
    ///
    /// Longitudinal force comes from slip ratio, lateral force from slip angle.
    /// The two are combined by normalising each slip by its own peak and
    /// evaluating both curves at the combined slip. The effect is the one that
    /// matters for driving: braking or wheelspin eats into the grip left for
    /// cornering, the way it does on a real tyre.
    ///
    /// This is the one place the character of the grip lives.
    /// </summary>
    [Serializable]
    public class TireModel
    {
        public float peakFriction = 1.1f;
        [Tooltip("Fraction of friction lost per multiple of nominal load. This is what makes weight transfer matter: a heavily loaded tyre grips less per newton.")]
        public float loadSensitivity = 0.08f;
        public float nominalLoad = 3000f;

        [Header("Longitudinal")]
        public float longStiffness = 11f;   // B
        public float longShape = 1.6f;      // C
        public float longCurvature = 0f;    // E

        [Header("Lateral")]
        public float latStiffness = 14f;
        public float latShape = 1.4f;
        public float latCurvature = 0f;

        [Header("Low speed")]
        [Tooltip("Below these speeds (m/s) slip is measured against the floor rather than the real speed. Instead of dividing by almost zero, the tyre becomes a strong damper, which is what lets the car sit still.")]
        public float longSpeedFloor = 2.5f;
        public float latSpeedFloor = 3f;

        [NonSerialized] float _peakSlipRatio;
        [NonSerialized] float _peakSlipAngle;

        public static float Magic(float x, float b, float c, float e)
        {
            float bx = b * x;
            return Mathf.Sin(c * Mathf.Atan(bx - e * (bx - Mathf.Atan(bx))));
        }

        public void Prepare()
        {
            _peakSlipRatio = FindPeak(longStiffness, longShape, longCurvature);
            _peakSlipAngle = FindPeak(latStiffness, latShape, latCurvature);
        }

        public float PeakSlipRatio
        {
            get { if (_peakSlipRatio == 0f) Prepare(); return _peakSlipRatio; }
        }

        public float PeakSlipAngle
        {
            get { if (_peakSlipAngle == 0f) Prepare(); return _peakSlipAngle; }
        }

        public float FrictionAt(float fz)
        {
            return peakFriction * Mathf.Clamp(1f - loadSensitivity * (fz / nominalLoad - 1f), 0.5f, 1.3f);
        }

        /// <summary>Slope of longitudinal force against slip ratio at zero slip (N per unit slip).</summary>
        public float LongSlope(float fz)
        {
            return longStiffness * longShape * FrictionAt(fz) * fz;
        }

        /// <summary>
        /// Tyre force for a slip state, as (longitudinal, lateral) in newtons.
        /// Positive slip ratio pushes forward; lateral force opposes the slip angle.
        /// </summary>
        public Vector2 Forces(float slipRatio, float slipAngle, float fz)
        {
            if (fz <= 0f)
                return Vector2.zero;
            float kp = PeakSlipRatio;
            float ap = PeakSlipAngle;
            float kn = slipRatio / kp;
            float an = slipAngle / ap;
            float combined = Mathf.Sqrt(kn * kn + an * an);
            if (combined < 1e-6f)
                return Vector2.zero;
            float grip = FrictionAt(fz) * fz;
            float fx = grip * Magic(combined * kp, longStiffness, longShape, longCurvature) * kn / combined;
            float fy = -grip * Magic(combined * ap, latStiffness, latShape, latCurvature) * an / combined;
            return new Vector2(fx, fy);
        }

        static float FindPeak(float b, float c, float e)
        {
            float bestX = 0f;
            float best = float.NegativeInfinity;
            for (int i = 1; i <= 400; i++)
            {
                float x = i * 0.0025f;
                float v = Magic(x, b, c, e);
                if (v > best)
                {
                    best = v;
                    bestX = x;
                }
            }
            return bestX;
        }
    }
}
