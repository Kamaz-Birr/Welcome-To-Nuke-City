using UnityEngine;

namespace NukeCity.Vehicles
{
    /// <summary>
    /// One raycast wheel: its suspension geometry, spin, and tyre slip.
    ///
    /// Owned and stepped by <see cref="Vehicle"/>. Positions with "rest" in the
    /// name are in the vehicle's local space; contact data is in world space.
    /// </summary>
    public class Wheel
    {
        public string name = "";
        public bool isFront;
        public bool isLeft;
        public bool driven;

        // Geometry, read from the model.
        public float radius = 0.33f;
        public Vector3 restPosition;                    // wheel centre at modelled ride height
        public Quaternion restRotation = Quaternion.identity;
        public Transform visual;
        public Matrix4x4 carToParent = Matrix4x4.identity;  // car space to the visual's parent
        public Transform caliper;                           // optional: steers and rides, doesn't spin
        public Matrix4x4 caliperCarToParent = Matrix4x4.identity;
        public Quaternion caliperRestRotation = Quaternion.identity;
        public Vector3 caliperOffset;                       // from the wheel centre, car space

        // Suspension.
        public float spring = 30000f;
        public float bump = 1800f;
        public float rebound = 2800f;
        public float travelUp = 0.10f;
        public float travelDown = 0.10f;

        public float inertia = 1.1f;    // kg·m², including whatever drivetrain spins with it

        // Inputs, set by the vehicle every step.
        public float steer;             // radians, positive turns toward the car's left
        public float driveTorque;       // N·m
        public float brakeTorque;       // N·m from the foot brake (ABS may modulate it)
        public float handbrakeTorque;   // N·m, never modulated
        public bool absEnabled;

        // State.
        public float omega;             // rad/s, positive rolls forward
        public float spinAngle;         // radians, for the model
        public bool grounded;
        public float compression;       // metres, 0 = fully extended
        public float lastCompression;
        public Vector3 contactPoint;
        public Vector3 contactNormal = Vector3.up;
        public float normalLoad;        // N
        public float slipRatio;
        public float slipAngle;         // radians
        public bool absActive;
        public float forceLong;         // N, along the wheel's heading
        public float forceLat;          // N, to the wheel's right

        public float Reach => travelUp + travelDown + radius;
        public float MaxCompression => travelUp + travelDown;

        /// <summary>
        /// Advance the wheel's spin over dt and work out the tyre forces.
        /// vLong and vLat are the contact patch velocity along the wheel's
        /// heading and to its right.
        /// </summary>
        public void StepTire(TireModel tire, float vLong, float vLat, float dt)
        {
            slipAngle = Mathf.Atan2(vLat, Mathf.Max(Mathf.Abs(vLong), tire.latSpeedFloor));
            if (!grounded || normalLoad <= 0f)
            {
                forceLong = 0f;
                forceLat = 0f;
                slipRatio = 0f;
                absActive = false;
                SpinInAir(dt);
                return;
            }

            float denom = Mathf.Max(Mathf.Abs(vLong), tire.longSpeedFloor);
            // Wheel spin is stiff: a tiny change in omega makes a big change in
            // tyre force, and a light wheel reacts fast. Substep so explicit
            // integration stays stable even at walking pace, where it is stiffest.
            float stiffness = radius * radius * tire.LongSlope(normalLoad) / (inertia * denom);
            int steps = Mathf.Clamp(Mathf.CeilToInt(stiffness * dt / 0.5f), 1, 48);
            float h = dt / steps;
            Vector2 sum = Vector2.zero;
            absActive = false;
            for (int i = 0; i < steps; i++)
            {
                slipRatio = (omega * radius - vLong) / denom;
                Vector2 f = tire.Forces(slipRatio, slipAngle, normalLoad);
                float foot = brakeTorque;
                if (absEnabled && Mathf.Abs(vLong) > 3f && slipRatio < -0.10f)
                {
                    foot *= Mathf.Clamp01(1f - (-slipRatio - 0.10f) / 0.06f);
                    absActive = true;
                }
                omega = ApplyBrake(omega + h / inertia * (driveTorque - f.x * radius), h, foot + handbrakeTorque);
                sum += f;
            }
            forceLong = sum.x / steps;
            forceLat = sum.y / steps;
        }

        void SpinInAir(float dt)
        {
            float w = omega + dt / inertia * driveTorque;
            omega = Mathf.Clamp(ApplyBrake(w, dt, brakeTorque + handbrakeTorque + 2f), -400f, 400f);
        }

        /// <summary>Brake torque only ever slows the wheel; if it would reverse it, the wheel locks.</summary>
        float ApplyBrake(float w, float h, float torque)
        {
            float dw = h / inertia * torque;
            if (Mathf.Abs(w) <= dw)
                return 0f;
            return w - Mathf.Sign(w) * dw;
        }
    }
}
