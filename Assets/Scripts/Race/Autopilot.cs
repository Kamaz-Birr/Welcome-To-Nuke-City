using System.Collections.Generic;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Race
{
    /// <summary>
    /// Drives a Vehicle round a Track: pure-pursuit steering on the racing line
    /// and a speed plan from its corners. Used by the lap test and the --demo
    /// mode, not as an opponent: it is deliberately tidy rather than fast.
    /// </summary>
    [DefaultExecutionOrder(-60)]   // sets the car's controls before the car reads them
    public class Autopilot : MonoBehaviour
    {
        public Track track;
        public Vehicle car;
        [Tooltip("Share of the tyres' grip it plans corners on, in g.")]
        public float cornerG = 0.7f;
        [Tooltip("m/s², what it assumes it can gain on the straights")]
        public float accel = 2.6f;
        [Tooltip("m/s²")]
        public float braking = 4.5f;
        [Tooltip("m/s")]
        public float topSpeed = 42f;
        public float wheelbase = 2.45f;
        [Tooltip("Stuck this long (spun into a barrier, say), it resets the car onto the line.")]
        public float stuckReset = 2.5f;

        public float[] plan;
        public float[] bend;            // curvature it planned each sample on, 1/m
        public int index = -1;
        public int resets;              // times it had to put the car back
        public readonly List<float> resetAt = new List<float>();   // where, in metres round the lap
        float _stuck;

        void Start()
        {
            PlanSpeeds();
        }

        void PlanSpeeds()
        {
            int n = track.Count;
            plan = new float[n];
            var curv = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 a = track.tangents[track.WrapIndex(i - 3)];
                Vector3 b = track.tangents[track.WrapIndex(i + 3)];
                float turn = Mathf.Abs(Vector2.SignedAngle(new Vector2(a.x, a.z), new Vector2(b.x, b.z))) * Mathf.Deg2Rad;
                curv[i] = turn / (6f * track.Step);
            }
            bend = new float[n];
            for (int i = 0; i < n; i++)
            {
                float k = 0f;
                for (int d = -4; d <= 4; d++)
                    k = Mathf.Max(k, curv[track.WrapIndex(i + d)]);
                bend[i] = k;
                plan[i] = Mathf.Min(topSpeed, Mathf.Sqrt(cornerG * 9.81f / Mathf.Max(k, 1e-4f)));
            }
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = n - 1; i >= 0; i--)      // brake in time for what comes next
                {
                    float next = plan[track.WrapIndex(i + 1)];
                    plan[i] = Mathf.Min(plan[i], Mathf.Sqrt(next * next + 2f * braking * track.Step));
                }
                for (int i = 0; i < n; i++)           // and only as fast as it can accelerate
                {
                    float prev = plan[track.WrapIndex(i - 1)];
                    plan[i] = Mathf.Min(plan[i], Mathf.Sqrt(prev * prev + 2f * accel * track.Step));
                }
            }
        }

        void FixedUpdate()
        {
            if (track == null || car == null || plan == null)
                return;
            float dt = Time.fixedDeltaTime;
            car.playerControlled = false;
            index = track.Nearest(car.Body.position, index);
            float speed = car.forwardSpeed;
            // Pure pursuit cuts inside a bend by about look² × curvature / 2: keep
            // that within the room the road leaves beside the car (narrow streets matter).
            float room = Mathf.Max(track.widths[index] * 0.5f - 1.3f, 0.3f);
            float k = bend[track.WrapIndex(index + Mathf.RoundToInt(8f / track.Step))];
            float look = Mathf.Clamp(Mathf.Min(6f + 0.5f * Mathf.Abs(speed), Mathf.Sqrt(2f * room / Mathf.Max(k, 1e-4f))), 4f, 30f);
            Vector3 target = track.points[track.WrapIndex(index + Mathf.RoundToInt(look / track.Step))];
            Vector3 local = Quaternion.Inverse(car.Body.rotation) * (target - car.Body.position);
            float alpha = Mathf.Atan2(local.x, local.z);
            float wb = car.Wheelbase > 0.5f ? car.Wheelbase : wheelbase;   // the car's own
            float wheel = Mathf.Atan(2f * wb * Mathf.Sin(alpha) / look);
            float lockRad = Mathf.Deg2Rad * Mathf.Lerp(car.maxSteerDeg, car.highSpeedSteerDeg, Mathf.Clamp01(Mathf.Abs(speed) / car.steerFalloffSpeed));
            car.steerInput = Mathf.Clamp(wheel / lockRad, -1f, 1f);
            float want = plan[track.WrapIndex(index + Mathf.RoundToInt(Mathf.Max(speed, 0f) * 0.6f / track.Step))];
            float err = want - speed;
            car.throttleInput = err > -0.5f ? Mathf.Clamp01(err * 0.45f + 0.15f) : 0f;
            car.brakeInput = err < -1f ? Mathf.Clamp01(-err * 0.3f) : 0f;
            car.handbrakeInput = 0f;
            // lift if the car starts to slide
            Vector3 v = car.Body.linearVelocity;
            Vector3 fwd = car.Body.rotation * Vector3.forward;
            if (v.magnitude > 5f)
            {
                float slip = Mathf.Abs(Vector2.Angle(new Vector2(fwd.x, fwd.z), new Vector2(v.x, v.z)));
                if (slip > 5f)
                    car.throttleInput *= Mathf.Clamp01(1f - (slip - 5f) / 4f);
            }
            _stuck = Mathf.Abs(speed) < 1f ? _stuck + dt : 0f;
            if (_stuck > stuckReset)
            {
                _stuck = 0f;
                resets++;
                resetAt.Add(index >= 0 ? track.distances[index] : -1f);
                car.ResetCar();
            }
        }
    }
}
