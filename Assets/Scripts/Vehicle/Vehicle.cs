using System;
using System.Collections.Generic;
using NukeCity.Input;
using UnityEngine;

namespace NukeCity.Vehicles
{
    /// <summary>
    /// A car: raycast suspension, magic-formula tyres, an engine with a
    /// slipping launch clutch, and an automatic gearbox.
    ///
    /// Forward is +Z. The wheels are found by name (Wheel_FL, Wheel_FR,
    /// Wheel_RL, Wheel_RR) under the "Model" child, and their modelled
    /// positions and size become the suspension geometry. The Blender script
    /// decides where the wheels are; the numbers below decide how the car
    /// behaves.
    ///
    /// Everything physical happens in FixedUpdate at the project's fixed step
    /// (1/120 s), on the Rigidbody's own pose rather than the interpolated
    /// transform.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [DefaultExecutionOrder(-50)]
    public class Vehicle : MonoBehaviour
    {
        public enum Drive { Front, Rear, All }

        static readonly string[] WheelNames = { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" };
        const float RadPerSecToRpm = 60f / (2f * Mathf.PI);
        const float BumpStop = 250000f;   // N/m once the suspension runs out of travel
        /// <summary>
        /// A bump stop is a rubber block: it pushes back hard going in but gives
        /// little of that back coming out, so a heavy landing is soaked up rather
        /// than returned as a bounce. This is the share it gives back.
        /// </summary>
        const float BumpStopRebound = 0.25f;

        /// <summary>Raised after <see cref="ResetCar"/> has put the car back.</summary>
        public event Action WasReset;

        [Tooltip("When off the car ignores the keyboard and pad, and whatever sets the *Input fields drives it (tests, replays, AI).")]
        public bool playerControlled = true;

        [Header("Chassis")]
        public Vector3 centreOfMass = new Vector3(0f, 0.52f, 0.12f);
        [Tooltip("Principal moments in kg·m² about the car's X (pitch), Y (yaw) and Z (roll) axes.")]
        public Vector3 bodyInertia = new Vector3(1420f, 1560f, 350f);

        [Header("Suspension")]
        public float travelUp = 0.10f;
        public float travelDown = 0.10f;
        public float springFront = 32000f;
        public float springRear = 28000f;
        public float bumpFront = 1900f;
        public float reboundFront = 2900f;
        public float bumpRear = 1600f;
        public float reboundRear = 2500f;
        public float antiRollFront = 14000f;
        public float antiRollRear = 7000f;

        [Header("Tyres")]
        public TireModel tire = new TireModel();
        public float wheelInertia = 1.1f;
        public float drivenWheelInertia = 1.6f;

        [Header("Steering")]
        public float maxSteerDeg = 32f;
        public float highSpeedSteerDeg = 7f;
        [Tooltip("m/s at which lock is down to highSpeedSteerDeg")]
        public float steerFalloffSpeed = 45f;

        [Header("Engine")]
        public Drive drive = Drive.Rear;
        [Tooltip("(rpm, N·m) points, linearly interpolated.")]
        public Vector2[] torqueCurve =
        {
            new Vector2(800, 95), new Vector2(1500, 118), new Vector2(2500, 140), new Vector2(3500, 156),
            new Vector2(4500, 165), new Vector2(5500, 160), new Vector2(6500, 146), new Vector2(7200, 125),
        };
        public float idleRpm = 900f;
        public float redlineRpm = 6800f;
        public float limiterRpm = 7200f;
        [Tooltip("Pulling away, the clutch slips and the engine holds this speed (at full throttle).")]
        public float launchRpm = 3200f;
        [Tooltip("N·m per rpm with the throttle shut")]
        public float engineBraking = 0.004f;

        [Header("Gearbox")]
        public float[] gearRatios = { 3.45f, 2.10f, 1.45f, 1.10f, 0.88f };
        public float reverseRatio = 3.30f;
        [Tooltip("m/s. Reverse (or first, coming out of it) only goes in below this, so the clutch can take up a slow roll the wrong way; any faster, the driver has to brake first.")]
        public float directionChangeSpeed = 2f;
        public float finalDrive = 4.06f;
        public float efficiency = 0.88f;
        public float shiftTime = 0.22f;
        public float upshiftRpm = 6500f;

        [Header("Brakes")]
        public float brakeTorqueFront = 1600f;
        public float brakeTorqueRear = 950f;
        public float handbrakeTorque = 2200f;

        [Header("Assists")]
        public bool absEnabled = true;
        public bool tractionControl = true;
        public float tractionSlip = 0.12f;

        [Header("Aero")]
        [Tooltip("½·ρ·Cd·A, N per (m/s)²")]
        public float drag = 0.40f;
        [Tooltip("N per (m/s)²")]
        public float downforce = 0.12f;
        public float rollingResistance = 0.013f;

        // Controls, 0..1 (steer -1..1, positive is right).
        [NonSerialized] public float throttleInput;
        [NonSerialized] public float brakeInput;
        [NonSerialized] public float reverseInput;   // drives the car backwards; the brake only brakes
        [NonSerialized] public float steerInput;
        [NonSerialized] public float handbrakeInput;
        /// <summary>Keyboard and pad shaping for the fields above (only used when playerControlled).</summary>
        public readonly DriverInput controls = new DriverInput();
        /// <summary>Held on the brakes whatever the controls say: on the grid before the start.</summary>
        [NonSerialized] public bool held;

        // Telemetry, read-only from outside.
        public readonly List<Wheel> wheels = new List<Wheel>();
        [NonSerialized] public float engineRpm;
        [NonSerialized] public int gear = 1;              // -1 reverse, 1.. forward
        [NonSerialized] public float forwardSpeed;        // m/s along the car's heading
        [NonSerialized] public Vector3 acceleration;      // smoothed, car space, m/s²
        [NonSerialized] public float tractionCut;         // how much throttle traction control is taking away
        [NonSerialized] public float jolt;                // unsmoothed acceleration this tick, m/s² (bumps and crashes)

        /// <summary>
        /// Where <see cref="ResetCar"/> puts the car, given where it is now. Unset,
        /// it stands the car back on its wheels where it is, a metre up; a
        /// circuit sets it to put the car back on the racing line, facing the
        /// right way.
        /// </summary>
        public Func<Pose, Pose> resetTarget;

        public Rigidbody Body { get; private set; }

        float _wheelbase = 2.45f;
        float _track = 1.56f;
        float _driveRadius = 0.33f;
        float _shiftTimer;
        Vector3 _lastVelocity;
        bool _resetRequested;

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            tire.Prepare();
            Body.centerOfMass = centreOfMass;
            Body.inertiaTensor = bodyInertia;
            Body.inertiaTensorRotation = Quaternion.identity;
            Body.sleepThreshold = 0f;
            Body.linearDamping = 0f;
            Body.angularDamping = 0f;
            Body.maxAngularVelocity = 100f;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            engineRpm = idleRpm;
            BuildWheels();
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (playerControlled)
                ReadPlayerInput(dt);
            if (held)
            {
                throttleInput = 0f;
                reverseInput = 0f;
                brakeInput = 1f;
                handbrakeInput = 1f;
            }
            UpdateSteering();
            if (wheels.Count != 4)
                return;
            if (_resetRequested)
            {
                ApplyReset();
                return;
            }

            Quaternion rot = Body.rotation;
            Vector3 up = rot * Vector3.up;
            Vector3 v = Body.linearVelocity;
            forwardSpeed = Vector3.Dot(v, rot * Vector3.forward);
            Vector3 accel = Quaternion.Inverse(rot) * ((v - _lastVelocity) / dt);
            acceleration = Vector3.Lerp(acceleration, accel, 0.1f);
            jolt = accel.magnitude;
            _lastVelocity = v;

            SenseGround(rot, up);
            ApplySuspension(up, dt);
            UpdatePowertrain(dt);
            ApplyTires(rot, up, dt);

            Body.AddForce(-v * v.magnitude * drag);
            Body.AddForce(-up * downforce * forwardSpeed * forwardSpeed);
        }

        void Update()
        {
            if (playerControlled)
                controls.Sample();
            UpdateWheelVisuals(Time.deltaTime);
        }

        /// <summary>
        /// Puts the car back on its wheels on the next physics step (see
        /// <see cref="resetTarget"/>). Not called Reset: Unity sends that
        /// message to components in the Editor.
        /// </summary>
        public void ResetCar()
        {
            _resetRequested = true;
        }

        public float SpeedKmh => Body.linearVelocity.magnitude * 3.6f;

        public string GearLabel => gear < 0 ? "R" : gear == 0 ? "N" : gear.ToString();

        public float LateralG => acceleration.x / 9.81f;

        public float LongitudinalG => acceleration.z / 9.81f;

        public bool AnyAbsActive
        {
            get
            {
                foreach (var w in wheels)
                    if (w.absActive)
                        return true;
                return false;
            }
        }

        // ------------------------------------------------------------------
        // Setup

        void BuildWheels()
        {
            Transform model = transform.Find("Model");
            if (model == null)
            {
                Debug.LogError($"{name}: no child named Model holding the wheels", this);
                return;
            }
            Matrix4x4 worldToCar = transform.worldToLocalMatrix;
            foreach (string wheelName in WheelNames)
            {
                Transform node = FindDeep(model, wheelName);
                if (node == null)
                {
                    Debug.LogError($"{name}: model has no {wheelName}", this);
                    wheels.Clear();
                    return;
                }
                var w = new Wheel
                {
                    name = wheelName,
                    isFront = wheelName.EndsWith("FL") || wheelName.EndsWith("FR"),
                    isLeft = wheelName.EndsWith("L"),
                };
                w.driven = drive == Drive.All || (drive == Drive.Front) == w.isFront;
                w.visual = node;
                w.carToParent = (worldToCar * node.parent.localToWorldMatrix).inverse;
                Matrix4x4 rest = worldToCar * node.localToWorldMatrix;
                w.restPosition = rest.GetPosition();
                w.restRotation = rest.rotation;
                var mf = node.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Vector3 size = mf.sharedMesh.bounds.size;
                    w.radius = Mathf.Max(size.y, size.z) * 0.5f;
                }
                w.spring = w.isFront ? springFront : springRear;
                w.bump = w.isFront ? bumpFront : bumpRear;
                w.rebound = w.isFront ? reboundFront : reboundRear;
                w.travelUp = travelUp;
                w.travelDown = travelDown;
                w.inertia = w.driven ? drivenWheelInertia : wheelInertia;
                wheels.Add(w);
            }

            _wheelbase = Mathf.Abs(wheels[0].restPosition.z - wheels[2].restPosition.z);
            _track = Mathf.Abs(wheels[0].restPosition.x - wheels[1].restPosition.x);
            float radii = 0f;
            int count = 0;
            foreach (var w in wheels)
            {
                if (!w.driven)
                    continue;
                radii += w.radius;
                count++;
            }
            _driveRadius = radii / count;
        }

        static Transform FindDeep(Transform parent, string childName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == childName)
                    return child;
                Transform found = FindDeep(child, childName);
                if (found != null)
                    return found;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Input and steering

        void ReadPlayerInput(float dt)
        {
            controls.Update(dt, Controllers.UsingPad);
            throttleInput = controls.throttle;
            brakeInput = controls.brake;
            reverseInput = controls.reverse;
            steerInput = controls.steer;
            handbrakeInput = controls.handbrake;
            if (controls.resetPressed)
                ResetCar();
        }

        void UpdateSteering()
        {
            if (wheels.Count != 4)
                return;
            float speed = Mathf.Abs(forwardSpeed);
            float lockRad = Mathf.Deg2Rad * Mathf.Lerp(maxSteerDeg, highSpeedSteerDeg, Mathf.Clamp01(speed / steerFalloffSpeed));
            float angle = -steerInput * lockRad;   // positive turns left
            Wheel fl = wheels[0];
            Wheel fr = wheels[1];
            if (Mathf.Abs(angle) < 1e-4f)
            {
                fl.steer = 0f;
                fr.steer = 0f;
                return;
            }
            // Ackermann: the inside wheel turns tighter than the outside one, so
            // both roll around the same centre instead of scrubbing.
            float turnRadius = _wheelbase / Mathf.Tan(Mathf.Abs(angle));
            float inner = Mathf.Atan(_wheelbase / (turnRadius - _track * 0.5f));
            float outer = Mathf.Atan(_wheelbase / (turnRadius + _track * 0.5f));
            if (angle > 0f)
            {
                fl.steer = inner;
                fr.steer = outer;
            }
            else
            {
                fl.steer = -outer;
                fr.steer = -inner;
            }
        }

        // ------------------------------------------------------------------
        // Suspension

        void SenseGround(Quaternion rot, Vector3 up)
        {
            Vector3 pos = Body.position;
            foreach (var w in wheels)
            {
                Vector3 mount = pos + rot * (w.restPosition + Vector3.up * w.travelUp);
                bool wasGrounded = w.grounded;
                w.lastCompression = wasGrounded ? w.compression : -1f;
                w.grounded = Physics.Raycast(mount, -up, out RaycastHit hit, w.Reach, Layers.WorldMask, QueryTriggerInteraction.Ignore);
                if (w.grounded)
                {
                    w.compression = w.Reach - hit.distance;
                    w.contactPoint = hit.point;
                    w.contactNormal = hit.normal;
                }
                else
                {
                    w.compression = 0f;
                }
            }
        }

        void ApplySuspension(Vector3 up, float dt)
        {
            for (int axle = 0; axle < 4; axle += 2)
            {
                Wheel left = wheels[axle];
                Wheel right = wheels[axle + 1];
                float bar = left.isFront ? antiRollFront : antiRollRear;
                float roll = (left.compression - right.compression) * bar;
                Suspend(up, dt, left, roll);
                Suspend(up, dt, right, -roll);
            }
        }

        void Suspend(Vector3 up, float dt, Wheel w, float antiRoll)
        {
            if (!w.grounded)
            {
                w.normalLoad = 0f;
                return;
            }
            // Compression rate from the change since last step, which sees bumps
            // in the road as well as body motion. On the step a wheel lands there
            // is no history, so fall back to the body's own velocity.
            float rate = w.lastCompression >= 0f
                ? (w.compression - w.lastCompression) / dt
                : -Vector3.Dot(Body.GetPointVelocity(w.contactPoint), up);
            rate = Mathf.Clamp(rate, -5f, 5f);
            float damping = (rate > 0f ? w.bump : w.rebound) * rate;
            float force = w.spring * w.compression + damping + antiRoll;
            float over = w.compression - w.MaxCompression;
            if (over > 0f)
                force += BumpStop * over * (rate < 0f ? BumpStopRebound : 1f);
            force = Mathf.Max(force, 0f);
            w.normalLoad = force;
            // The ground can only push back along its own normal; the suspension
            // links carry the rest. Pushing along the car's up axis instead would
            // tip a little of the car's weight into a forward shove whenever it
            // sits nose-down, and the car would creep away on a flat floor.
            Vector3 pushDir = Vector3.Dot(w.contactNormal, up) > 0.5f ? w.contactNormal : up;
            Body.AddForceAtPosition(pushDir * force, w.contactPoint);
        }

        // ------------------------------------------------------------------
        // Engine, clutch and gearbox

        void UpdatePowertrain(float dt)
        {
            UpdateDirection();
            // Throttle drives forwards, reverse drives backwards, and the brake
            // brakes whichever way the car is going.
            float driveCmd = gear < 0 ? reverseInput : throttleInput;
            float brakeCmd = brakeInput;
            UpdateGear(dt, driveCmd);
            driveCmd *= 1f - TractionControl(dt);

            float ratio = TotalRatio();
            float engineTorque = 0f;
            float wheelRpm = DrivenOmega() * ratio * RadPerSecToRpm;
            if (_shiftTimer > 0f)
            {
                // Clutch open mid-shift: no drive, revs fall toward the new gear.
                engineRpm = Mathf.MoveTowards(engineRpm, Mathf.Max(wheelRpm, idleRpm), dt * 20000f);
            }
            else
            {
                float slipTarget = Mathf.Lerp(idleRpm + 300f, launchRpm, driveCmd);
                if (driveCmd > 0.01f && wheelRpm < slipTarget)
                {
                    // Pulling away: the clutch slips, the engine holds launch revs
                    // and its torque goes straight through to the wheels.
                    engineRpm = Mathf.MoveTowards(engineRpm, slipTarget, dt * 12000f);
                    engineTorque = TorqueAt(engineRpm) * driveCmd;
                }
                else if (wheelRpm < idleRpm)
                {
                    // Rolling slower than idle with the throttle shut: clutch
                    // open, so the car neither creeps away on its own nor stalls.
                    engineRpm = Mathf.MoveTowards(engineRpm, idleRpm, dt * 6000f);
                }
                else
                {
                    // Clutch locked: the engine turns with the wheels. Wheelspin
                    // drives the revs up into the limiter, as it would for real.
                    engineRpm = wheelRpm;
                    float open = engineRpm < limiterRpm ? driveCmd : 0f;
                    engineTorque = TorqueAt(engineRpm) * open - engineBraking * engineRpm * (1f - open);
                }
            }

            int drivenCount = 0;
            foreach (var w in wheels)
                if (w.driven)
                    drivenCount++;
            float perWheel = engineTorque * ratio * efficiency / drivenCount;
            foreach (var w in wheels)
            {
                w.driveTorque = w.driven ? perWheel : 0f;
                w.brakeTorque = brakeCmd * (w.isFront ? brakeTorqueFront : brakeTorqueRear);
                w.handbrakeTorque = w.isFront ? 0f : handbrakeInput * handbrakeTorque;
                w.absEnabled = absEnabled;
            }
        }

        /// <summary>
        /// Reverse puts the box in R and the throttle puts it back in first,
        /// each only once the car is slower than directionChangeSpeed the other way.
        /// </summary>
        void UpdateDirection()
        {
            if (gear > 0 && reverseInput > 0.5f && throttleInput < 0.1f && forwardSpeed < directionChangeSpeed)
            {
                gear = -1;
                _shiftTimer = 0f;
            }
            else if (gear < 0 && throttleInput > 0.5f && reverseInput < 0.1f && forwardSpeed > -directionChangeSpeed)
            {
                gear = 1;
                _shiftTimer = 0f;
            }
        }

        void UpdateGear(float dt, float driveCmd)
        {
            _shiftTimer = Mathf.Max(_shiftTimer - dt, 0f);
            if (gear < 1 || _shiftTimer > 0f)
                return;
            if (Mathf.Abs(forwardSpeed) < 2f && gear > 1)
            {
                gear = 1;
                return;
            }
            // Shift points use the revs implied by road speed rather than wheel
            // speed, so a burst of wheelspin never triggers a false upshift.
            float rpm = RoadRpm(gear);
            if (gear < gearRatios.Length && rpm > upshiftRpm)
            {
                gear++;
                _shiftTimer = shiftTime;
            }
            else if (gear > 1)
            {
                float downshiftAt = Mathf.Lerp(2200f, 3800f, driveCmd);
                if (rpm < downshiftAt && RoadRpm(gear - 1) < upshiftRpm - 500f)
                {
                    gear--;
                    _shiftTimer = shiftTime * 0.6f;
                }
            }
        }

        float TractionControl(float dt)
        {
            float target = 0f;
            if (tractionControl)
            {
                float direction = gear < 0 ? -1f : 1f;
                foreach (var w in wheels)
                {
                    if (!(w.driven && w.grounded))
                        continue;
                    float slip = w.slipRatio * direction;
                    if (slip > tractionSlip)
                        target = Mathf.Max(target, Mathf.Clamp((slip - tractionSlip) / 0.10f, 0f, 0.9f));
                }
            }
            // Cut quickly, give it back gently.
            float rate = target > tractionCut ? 12f : 3f;
            tractionCut = Mathf.MoveTowards(tractionCut, target, dt * rate);
            return tractionCut;
        }

        float TotalRatio()
        {
            if (gear < 0)
                return -reverseRatio * finalDrive;
            if (gear == 0)
                return 0f;
            return gearRatios[gear - 1] * finalDrive;
        }

        float RoadRpm(int g)
        {
            return Mathf.Abs(forwardSpeed) / _driveRadius * gearRatios[g - 1] * finalDrive * RadPerSecToRpm;
        }

        float DrivenOmega()
        {
            float total = 0f;
            int count = 0;
            foreach (var w in wheels)
            {
                if (!w.driven)
                    continue;
                total += w.omega;
                count++;
            }
            return total / count;
        }

        float TorqueAt(float rpm)
        {
            Vector2[] pts = torqueCurve;
            if (rpm <= pts[0].x)
                return pts[0].y;
            for (int i = 1; i < pts.Length; i++)
                if (rpm <= pts[i].x)
                    return Mathf.Lerp(pts[i - 1].y, pts[i].y, (rpm - pts[i - 1].x) / (pts[i].x - pts[i - 1].x));
            return pts[pts.Length - 1].y;
        }

        // ------------------------------------------------------------------
        // Tyres

        void ApplyTires(Quaternion rot, Vector3 up, float dt)
        {
            Vector3 forward = rot * Vector3.forward;
            foreach (var w in wheels)
            {
                if (!w.grounded)
                {
                    w.StepTire(tire, 0f, 0f, dt);
                    continue;
                }
                // steer is positive to the left; Unity's rotations about up turn right.
                Vector3 heading = w.steer != 0f ? Quaternion.AngleAxis(-w.steer * Mathf.Rad2Deg, up) * forward : forward;
                Vector3 n = w.contactNormal;
                Vector3 longDir = (heading - n * Vector3.Dot(heading, n)).normalized;
                Vector3 latDir = Vector3.Cross(n, longDir);   // to the wheel's right
                Vector3 vel = Body.GetPointVelocity(w.contactPoint);
                float vLong = Vector3.Dot(vel, longDir);
                w.StepTire(tire, vLong, Vector3.Dot(vel, latDir), dt);
                float resist = -rollingResistance * w.normalLoad * Mathf.Clamp(vLong, -1f, 1f);
                Body.AddForceAtPosition(longDir * (w.forceLong + resist) + latDir * w.forceLat, w.contactPoint);
            }
        }

        // ------------------------------------------------------------------
        // Visuals and reset

        void UpdateWheelVisuals(float dt)
        {
            foreach (var w in wheels)
            {
                w.spinAngle = Mathf.Repeat(w.spinAngle + w.omega * dt, 2f * Mathf.PI);
                float droop = w.grounded ? w.compression - w.travelDown : -w.travelDown;
                Vector3 centre = w.restPosition + Vector3.up * droop;
                // Spin about the axle first, then steer, then the model's own orientation.
                Quaternion facing = Quaternion.AngleAxis(-w.steer * Mathf.Rad2Deg, Vector3.up)
                    * Quaternion.AngleAxis(w.spinAngle * Mathf.Rad2Deg, Vector3.right)
                    * w.restRotation;
                Matrix4x4 local = w.carToParent * Matrix4x4.TRS(centre, facing, Vector3.one);
                w.visual.SetLocalPositionAndRotation(local.GetPosition(), local.rotation);
            }
        }

        void ApplyReset()
        {
            _resetRequested = false;
            var now = new Pose(Body.position, Body.rotation);
            Pose to;
            if (resetTarget != null)
            {
                to = resetTarget(now);
            }
            else
            {
                Vector3 heading = now.rotation * Vector3.forward;
                heading.y = 0f;
                if (heading.sqrMagnitude < 0.01f)
                    heading = Vector3.forward;
                to = new Pose(now.position + Vector3.up, Quaternion.LookRotation(heading.normalized, Vector3.up));
            }
            Body.position = to.position;
            Body.rotation = to.rotation;
            transform.SetPositionAndRotation(to.position, to.rotation);
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            _lastVelocity = Vector3.zero;
            jolt = 0f;
            foreach (var w in wheels)
            {
                w.omega = 0f;
                w.grounded = false;
            }
            gear = 1;
            WasReset?.Invoke();
        }
    }
}
