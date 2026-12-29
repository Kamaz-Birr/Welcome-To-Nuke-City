using System.Collections.Generic;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Race
{
    /// <summary>
    /// An AI opponent. It drives the same car and physics as the player: pure
    /// pursuit steering on a line across the road, and a speed plan from the
    /// corners ahead, braking and cornering near the tyres' limit. It keeps a
    /// lane of its own, moves across to pass a slower car where the road has
    /// room, and backs off behind one where it hasn't.
    ///
    /// The Autopilot is the tidy test driver; this one races.
    /// </summary>
    [DefaultExecutionOrder(-60)]   // sets the car's controls before the car reads them
    public class RaceDriver : MonoBehaviour
    {
        public Track track;
        public Vehicle car;
        [Tooltip("The other cars on the circuit, to pass or follow.")]
        public List<Vehicle> field = new List<Vehicle>();

        [Header("Pace")]
        [Tooltip("Share of the car's grip it corners on, in g (the car manages about 1 g).")]
        public float cornerG = 0.9f;
        [Tooltip("m/s² it brakes at (the car stops at about 1 g).")]
        public float braking = 7f;
        [Tooltip("m/s² it plans to gain on the straights.")]
        public float accel = 3.2f;
        [Tooltip("m/s")]
        public float topSpeed = 60f;
        public float wheelbase = 2.45f;

        [Header("Racecraft")]
        [Tooltip("Where across the road it likes to drive, metres right of centre.")]
        public float lane;
        [Tooltip("How far ahead it looks for a car to pass or follow, metres.")]
        public float lookAhead = 30f;
        [Tooltip("Stuck this long (spun into a barrier, say), it resets the car onto the line.")]
        public float stuckReset = 3f;
        [Tooltip("Slower than this share of its pace: after the flag, cruising home.")]
        public float paceScale = 1f;

        /// <summary>Extra steering for the tyres' slip angle, radians per m/s² of cornering.</summary>
        public const float Understeer = 0.006f;
        /// <summary>How hard it steers back to its line, per metre off it (divided by speed).</summary>
        public const float CrossTrackGain = 2.5f;
        /// <summary>Share of its cornering pace it keeps on a 5 m street (full pace from 9 m up).</summary>
        public const float NarrowGrip = 0.8f;

        [System.NonSerialized] public float[] plan;
        float[] _turn;      // signed curvature, 1/m, positive turning left
        [System.NonSerialized] public int index = -1;
        [System.NonSerialized] public int resets;
        public readonly List<float> resetAt = new List<float>();   // where, in metres round the lap
        [System.NonSerialized] public float offset;       // where across the road it is aiming now
        float _blockGap = float.MaxValue;   // bumper gap to the nearest car right in our path, m
        float _blockClosing;                 // how fast we're closing on it, m/s
        float[] _bend;
        float _stuck;
        float _target;

        void Start()
        {
            offset = _target = lane;
            PlanSpeeds();
        }

        public void PlanSpeeds()
        {
            int n = track.Count;
            plan = new float[n];
            var curv = new float[n];
            _turn = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 a = track.tangents[track.WrapIndex(i - 3)];
                Vector3 b = track.tangents[track.WrapIndex(i + 3)];
                // signed: positive turning left (x right, z forward, seen from above)
                float signed = Vector2.SignedAngle(new Vector2(a.x, a.z), new Vector2(b.x, b.z)) * Mathf.Deg2Rad / (6f * track.Step);
                _turn[i] = signed;
                curv[i] = Mathf.Abs(signed);
            }
            _bend = new float[n];
            for (int i = 0; i < n; i++)
            {
                float k = 0f;
                for (int d = -4; d <= 4; d++)
                    k = Mathf.Max(k, curv[track.WrapIndex(i + d)]);
                _bend[i] = k;
                // a narrow street leaves no room for a slide: corner below the limit there
                float w = track.widths[i];
                float margin = Mathf.Lerp(NarrowGrip, 1f, Mathf.InverseLerp(5f, 9f, w));
                plan[i] = Mathf.Min(topSpeed, Mathf.Sqrt(cornerG * margin * 9.81f / Mathf.Max(k, 1e-4f)));
            }
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = n - 1; i >= 0; i--)
                    plan[i] = Mathf.Min(plan[i], Mathf.Sqrt(Sq(plan[track.WrapIndex(i + 1)]) + 2f * braking * track.Step));
                for (int i = 0; i < n; i++)
                    plan[i] = Mathf.Min(plan[i], Mathf.Sqrt(Sq(plan[track.WrapIndex(i - 1)]) + 2f * accel * track.Step));
            }
        }

        static float Sq(float v) => v * v;

        void FixedUpdate()
        {
            if (track == null || car == null || plan == null)
                return;
            float dt = Time.fixedDeltaTime;
            car.playerControlled = false;
            index = track.Nearest(car.Body.position, index);
            float speed = car.forwardSpeed;
            // How far off centre the car's middle may go: the narrowest the road
            // gets over the next three seconds or so, so a driver out wide to pass
            // is back in the middle before the road funnels into a slip road.
            float room = RoomAhead(Mathf.Max(40f, Mathf.Max(speed, 0f) * 3f));

            float want = plan[track.WrapIndex(index + Mathf.RoundToInt(Mathf.Max(speed, 0f) * 0.6f / track.Step))] * paceScale;
            want = Traffic(speed, room, want);

            // ease towards the chosen line, quicker when passing or when the road closes in
            float goal = Mathf.Clamp(_target, -room, room);
            float rate = Mathf.Abs(offset) > room + 0.1f ? 3.5f : Mathf.Abs(goal - offset) > 1f ? 2.2f : 0.8f;
            offset = Mathf.MoveTowards(offset, goal, rate * dt);

            car.steerInput = Steer(speed);

            float err = want - speed;
            car.throttleInput = err > -0.3f ? Mathf.Clamp01(err * 0.6f + 0.25f) : 0f;
            car.brakeInput = err < -0.8f ? Mathf.Clamp01(-err * 0.35f) : 0f;
            car.handbrakeInput = 0f;
            car.reverseInput = 0f;
            // A slower car right in our path: brake as hard as it takes to not hit
            // it. The cars differ in pace, launch and braking, so the speed plan
            // alone can't keep them apart.
            if (_blockClosing > 0.3f && _blockGap < 30f)
            {
                float need = _blockClosing * _blockClosing / (2f * Mathf.Max(_blockGap - 1.5f, 0.3f));
                if (need > 1.2f)
                {
                    car.throttleInput = 0f;
                    car.brakeInput = Mathf.Max(car.brakeInput, Mathf.Clamp01(need / (car.PeakGrip * 9.81f * 0.9f)));
                }
            }
            // lift if the car starts to slide
            Vector3 v = car.Body.linearVelocity;
            Vector3 fwd = car.Body.rotation * Vector3.forward;
            if (v.magnitude > 5f)
            {
                float slip = Vector2.Angle(new Vector2(fwd.x, fwd.z), new Vector2(v.x, v.z));
                if (slip > 6f)
                    car.throttleInput *= Mathf.Clamp01(1f - (slip - 6f) / 5f);
            }

            _stuck = !car.held && Mathf.Abs(speed) < 1f ? _stuck + dt : 0f;
            if (_stuck > stuckReset)
            {
                _stuck = 0f;
                resets++;
                resetAt.Add(track.distances[index]);
                car.ResetCar();
                offset = _target = 0f;
            }
        }

        /// <summary>
        /// Steering to hold the line `offset` metres right of centre, by the front
        /// axle (the Stanley method used by self-driving cars): the curvature just
        /// ahead, plus the tyres' slip angle for it; the car's heading against the
        /// road's; and its distance off the line, softened with speed. Unlike
        /// aiming at a point ahead, it doesn't cut inside long bends at speed.
        /// Returns the steering input, -1..1, positive right.
        /// </summary>
        float Steer(float speed)
        {
            float v = Mathf.Max(speed, 0f);
            Vector3 fwd = car.Body.rotation * Vector3.forward;
            float wb = car.Wheelbase > 0.5f ? car.Wheelbase : wheelbase;   // the car's own
            Vector3 front = car.Body.position + fwd * (wb * 0.5f);
            int fi = track.Nearest(front, index);
            // where the line is going: curvature a little ahead, for the steering's lag
            float kAhead = _turn[track.WrapIndex(fi + Mathf.RoundToInt(v * 0.15f / track.Step))];
            // left curvature is positive, left steer negative
            float wheel = -Mathf.Atan(wb * kAhead) - Understeer * v * v * kAhead;
            // heading: how far the road turns away from where the car points
            Vector3 t = track.tangents[fi];
            float headErr = Vector2.SignedAngle(new Vector2(fwd.x, fwd.z), new Vector2(t.x, t.z)) * Mathf.Deg2Rad;   // + road is to the left
            wheel -= headErr;
            // distance off the line, measured at the front axle
            float half = Mathf.Max(track.widths[fi] * 0.5f - 1.3f, 0f);
            float aim = Mathf.Clamp(offset, -half, half);
            float err = track.LateralOffset(front, fi) - aim;                                                         // + car is right of it
            wheel -= Mathf.Atan(CrossTrackGain * err / (v + 2f));
            float lockRad = Mathf.Deg2Rad * Mathf.Lerp(car.maxSteerDeg, car.highSpeedSteerDeg, Mathf.Clamp01(Mathf.Abs(speed) / car.steerFalloffSpeed));
            return Mathf.Clamp(wheel / lockRad, -1f, 1f);
        }

        /// <summary>Half the narrowest road over the next `metres`, less half a car and a margin.</summary>
        float RoomAhead(float metres)
        {
            int samples = Mathf.CeilToInt(metres / track.Step);
            float half = float.MaxValue;
            for (int s = 0; s <= samples; s += 2)
                half = Mathf.Min(half, track.widths[track.WrapIndex(index + s)] * 0.5f);
            return Mathf.Max(half - 1.3f, 0f);
        }

        /// <summary>
        /// The car ahead, if any, within lookAhead and near our line: pass it on
        /// the side with more road, or sit behind it if neither side has room.
        /// Returns the speed to aim for.
        /// </summary>
        float Traffic(float speed, float room, float want)
        {
            Vehicle ahead = null;
            float gap = float.MaxValue, aheadLat = 0f, aheadSpeed = 0f;
            bool alongsideLeft = false, alongsideRight = false;
            float myLat = track.LateralOffset(car.Body.position, index);
            _blockGap = float.MaxValue;
            _blockClosing = 0f;
            foreach (Vehicle other in field)
            {
                if (other == null || other == car)
                    continue;
                Vector3 rel = other.Body.position - car.Body.position;
                if (rel.sqrMagnitude > (lookAhead + 10f) * (lookAhead + 10f))
                    continue;
                float along = Vector3.Dot(rel, track.tangents[index]);
                float lat = track.LateralOffset(other.Body.position, index);
                // bumper to bumper, with each car's own length
                float bumper = along - 0.5f * (car.Length + other.Length);
                if (along > 0f && Mathf.Abs(lat - myLat) < 1.9f && bumper < _blockGap)
                {
                    _blockGap = bumper;
                    _blockClosing = speed - other.forwardSpeed;
                }
                if (Mathf.Abs(along) < 0.5f * (car.Length + other.Length) + 0.3f)
                {
                    // alongside: keep a car's width away
                    if (lat < myLat && myLat - lat < 2.4f) alongsideLeft = true;
                    if (lat > myLat && lat - myLat < 2.4f) alongsideRight = true;
                    continue;
                }
                if (along <= 0f || along > lookAhead)
                    continue;
                if (Mathf.Abs(lat - offset) > 2.2f)
                    continue;
                if (along < gap)
                {
                    gap = along;
                    ahead = other;
                    aheadLat = lat;
                    aheadSpeed = other.forwardSpeed;
                }
            }

            if (alongsideLeft && !alongsideRight)
                _target = Mathf.Max(_target, myLat + 0.6f);
            else if (alongsideRight && !alongsideLeft)
                _target = Mathf.Min(_target, myLat - 0.6f);

            if (ahead == null)
            {
                if (!alongsideLeft && !alongsideRight)
                    _target = Mathf.MoveTowards(_target, lane, 0.5f * Time.fixedDeltaTime);
                return want;
            }
            // the gap bumper to bumper, and the gap worth keeping at this speed
            float bumperGap = gap - 0.5f * (car.Length + ahead.Length);
            float keep = 3f + 0.45f * Mathf.Max(speed, 0f);
            bool closing = speed > aheadSpeed + 0.5f || bumperGap < keep;
            if (!closing)
                return want;
            // Pass on whichever side leaves more road, if it leaves enough.
            float leftRoom = aheadLat - 2.6f + room;     // how far the car could move left of it
            float rightRoom = room - (aheadLat + 2.6f);
            if (rightRoom >= 0f && (rightRoom >= leftRoom || leftRoom < 0f))
                _target = aheadLat + 2.6f;
            else if (leftRoom >= 0f)
                _target = aheadLat - 2.6f;
            else
            {
                // no room to pass: follow at a safe gap
                float follow = aheadSpeed + Mathf.Clamp((bumperGap - keep) * 0.5f, -6f, 3f);
                return Mathf.Min(want, Mathf.Max(follow, 0f));
            }
            // until the line is clear of it, don't run into the back of it
            if (Mathf.Abs(offset - aheadLat) < 1.9f && bumperGap < keep)
                return Mathf.Min(want, aheadSpeed);
            return want;
        }
    }
}
