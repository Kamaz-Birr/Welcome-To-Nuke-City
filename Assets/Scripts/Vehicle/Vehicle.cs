using System;
using System.Collections.Generic;
using NukeCity.Input;
using UnityEngine;
using UnityEngine.Serialization;

namespace NukeCity.Vehicles
{
    /// <summary>
    /// A car: raycast suspension, magic-formula tyres on each axle, an engine
    /// (naturally aspirated, turbocharged or supercharged) with a slipping
    /// launch clutch, an automatic gearbox, and differentials that share the
    /// drive between the wheels.
    ///
    /// Forward is +Z. The wheels are found by name (Wheel_FL, Wheel_FR,
    /// Wheel_RL, Wheel_RR) under the "Model" child, and their modelled
    /// positions and size become the suspension geometry; brake calipers
    /// (Caliper_FL and so on), if the model has them, steer and ride with the
    /// wheels without spinning. The model decides where the wheels are; the
    /// numbers below decide how the car behaves. Each car in the pool sets
    /// them from its own spec (Assets/Editor/CarSpecs.cs).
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
        public enum Induction { Natural, Turbo, Supercharger }
        public enum DiffType { Open, Clutch, Viscous }

        /// <summary>
        /// A differential: shares drive between two outputs (two wheels, or two
        /// axles), and how hard it resists them turning at different speeds.
        /// Open: an even split whatever happens, so drive leaks out of a spinning
        /// wheel. Clutch (a limited-slip, like Chevrolet's Positraction): clutch
        /// packs that lock in proportion to the drive going through. Viscous:
        /// locks in proportion to the difference in speed.
        /// </summary>
        [Serializable]
        public class Differential
        {
            public DiffType type = DiffType.Open;
            [Tooltip("Clutch: locking torque with no drive at all, N·m")]
            public float preload;
            [Tooltip("Clutch: locking torque as a share of the drive, on the throttle")]
            public float powerLock;
            [Tooltip("Clutch: the same on the overrun")]
            public float coastLock;
            [Tooltip("Viscous: N·m per rad/s of speed difference")]
            public float viscous;

            public float Capacity(float torqueIn, float speedDifference)
            {
                switch (type)
                {
                    case DiffType.Clutch:
                        return preload + (torqueIn >= 0f ? powerLock : coastLock) * Mathf.Abs(torqueIn);
                    case DiffType.Viscous:
                        return viscous * Mathf.Abs(speedDifference);
                    default:
                        return 0f;
                }
            }
        }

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
        [Tooltip("Which car of the pool this is (CarCatalog id).")]
        public string carId = "";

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
        [FormerlySerializedAs("tire")]
        public TireModel tireFront = new TireModel();
        public TireModel tireRear = new TireModel();
        public float wheelInertia = 1.1f;
        [Tooltip("A driven wheel with its share of the driveshafts; the engine's own inertia comes on top while the clutch is in.")]
        public float drivenWheelInertia = 1.6f;

        [Header("Steering")]
        public float maxSteerDeg = 32f;
        public float highSpeedSteerDeg = 7f;
        [Tooltip("m/s at which lock is down to highSpeedSteerDeg")]
        public float steerFalloffSpeed = 45f;
        [Tooltip("How fast the front wheels follow the steering, full lock per second; 0 is at once. A slow rack feels heavy.")]
        public float steerRate = 0f;

        [Header("Engine")]
        public Drive drive = Drive.Rear;
        [Tooltip("All-wheel drive: the share of the drive the front axle gets before the centre differential locks.")]
        [Range(0f, 1f)] public float frontTorqueShare = 0.5f;
        public Differential diffFront = new Differential();
        public Differential diffRear = new Differential();
        public Differential diffCentre = new Differential();
        [Tooltip("Flywheel, crank and clutch, kg·m². A light one revs up and down fast; a heavy one slows the wheels' spin-up in low gears.")]
        public float engineInertia = 0.15f;
        public Induction induction = Induction.Natural;
        [Tooltip("Turbo: boost starts to build from here")]
        public float spoolStartRpm = 2000f;
        [Tooltip("Turbo: full boost from here")]
        public float fullBoostRpm = 3000f;
        [Tooltip("Turbo: seconds for the boost to build once the revs are there (lag)")]
        public float spoolTime = 0.4f;
        [Tooltip("Turbo: torque off boost, as a share of the torque curve (which is at full boost)")]
        [Range(0f, 1f)] public float offBoostTorque = 0.6f;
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
        [Tooltip("m/s. In reverse the drive is cut above this (about 32 km/h), as on most road cars.")]
        public float reverseMaxSpeed = 9f;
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
        [Tooltip("Traction control also eases the drive when the rear tyres slide this many degrees more than the fronts: the tail stepping out under power. 0 leaves it to the driver.")]
        public float stabilityAngle = 6f;

        [Header("Aero")]
        [Tooltip("½·ρ·Cd·A, N per (m/s)²")]
        public float drag = 0.40f;
        [Tooltip("Pressing the front axle down, N per (m/s)²; negative lifts it")]
        public float downforceFront = 0.05f;
        [Tooltip("Pressing the rear axle down, N per (m/s)²; negative lifts it")]
        public float downforceRear = 0.07f;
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
        [NonSerialized] public float boost;               // 0..1: turbo boost, or supercharger load
        [NonSerialized] public float engineLoad;          // engine torque as a share of its peak; negative on the overrun
        [NonSerialized] public float throttleApplied;     // the throttle the engine is getting, after traction control

        /// <summary>The throttle shut on a boosted turbo: the blow-off valve vents.</summary>
        public event Action BlowOff;
        /// <summary>A gear change has started (old gear, new gear).</summary>
        public event Action<int, int> GearChanged;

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
        float _frontAxleZ = 1.22f;
        float _rearAxleZ = -1.23f;
        float _shiftTimer;
        float _steer;
        float _peakTorque = 1f;
        bool _blowOffArmed;
        Vector3 _lastVelocity;
        bool _resetRequested;

        /// <summary>Distance between the axles, m (from the model).</summary>
        public float Wheelbase => _wheelbase;
        /// <summary>Bumper to bumper, m (from the body's collision boxes).</summary>
        public float Length { get; private set; } = 4.2f;
        /// <summary>The driven wheels' rolling radius, m (from the model).</summary>
        public float DriveRadius => _driveRadius;
        /// <summary>The weaker axle's tyre grip, as a friction coefficient.</summary>
        public float PeakGrip => Mathf.Min(tireFront.peakFriction, tireRear.peakFriction);
        /// <summary>Mid-shift, the clutch open.</summary>
        public bool Shifting => _shiftTimer > 0f;
        /// <summary>At the rev limiter with the throttle open: the fuel is being cut.</summary>
        public bool OnLimiter => engineRpm >= limiterRpm - 40f && throttleApplied > 0.3f;

        /// <summary>
        /// Roughly how fast the car goes flat out on the level, m/s: where drag and
        /// rolling resistance use up all the power, or the limiter in top gear,
        /// whichever comes first.
        /// </summary>
        public float TopSpeedEstimate
        {
            get
            {
                float geared = limiterRpm / RadPerSecToRpm / (gearRatios[gearRatios.Length - 1] * finalDrive) * _driveRadius;
                float power = 0f;
                foreach (Vector2 p in torqueCurve)
                    power = Mathf.Max(power, p.x / RadPerSecToRpm * p.y);
                power *= efficiency;
                float weight = (Body != null ? Body.mass : GetComponent<Rigidbody>().mass) * 9.81f;
                float v = 30f;
                for (int i = 0; i < 30; i++)
                    v = Mathf.Pow(Mathf.Max(power - rollingResistance * weight * v, 0f) / Mathf.Max(drag, 0.01f), 1f / 3f);
                return Mathf.Min(geared, v);
            }
        }

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            tireFront.Prepare();
            tireRear.Prepare();
            foreach (Vector2 p in torqueCurve)
                _peakTorque = Mathf.Max(_peakTorque, p.y);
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
            float length = 0f;
            foreach (BoxCollider box in GetComponentsInChildren<BoxCollider>())
                length = Mathf.Max(length, box.size.z * box.transform.lossyScale.z);
            if (length > 1f)
                Length = length / 0.97f;   // the boxes stop just short of the bumpers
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
            // Downforce (or lift) on each axle, at the centre of mass's height so it
            // only shifts load between the axles rather than pitching the car.
            float v2 = forwardSpeed * forwardSpeed;
            Vector3 pos = Body.position;
            Body.AddForceAtPosition(-up * downforceFront * v2, pos + rot * new Vector3(0f, centreOfMass.y, _frontAxleZ));
            Body.AddForceAtPosition(-up * downforceRear * v2, pos + rot * new Vector3(0f, centreOfMass.y, _rearAxleZ));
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
                Transform caliper = FindDeep(model, "Caliper_" + wheelName.Substring(6));
                if (caliper != null)
                {
                    w.caliper = caliper;
                    w.caliperCarToParent = (worldToCar * caliper.parent.localToWorldMatrix).inverse;
                    Matrix4x4 caliperRest = worldToCar * caliper.localToWorldMatrix;
                    w.caliperRestRotation = caliperRest.rotation;
                    w.caliperOffset = caliperRest.GetPosition() - w.restPosition;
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
            _frontAxleZ = (wheels[0].restPosition.z + wheels[1].restPosition.z) * 0.5f;
            _rearAxleZ = (wheels[2].restPosition.z + wheels[3].restPosition.z) * 0.5f;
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
            _steer = steerRate > 0f ? Mathf.MoveTowards(_steer, steerInput, steerRate * Time.fixedDeltaTime) : steerInput;
            float speed = Mathf.Abs(forwardSpeed);
            float lockRad = Mathf.Deg2Rad * Mathf.Lerp(maxSteerDeg, highSpeedSteerDeg, Mathf.Clamp01(speed / steerFalloffSpeed));
            float angle = -_steer * lockRad;   // positive turns left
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
            if (gear < 0)
                driveCmd *= Mathf.Clamp01((reverseMaxSpeed + forwardSpeed) / 1.5f);   // eases off over the last 1.5 m/s
            float brakeCmd = brakeInput;
            UpdateGear(dt, driveCmd);
            driveCmd *= 1f - TractionControl(dt);

            throttleApplied = driveCmd;
            UpdateBoost(driveCmd, dt);
            float boosted = induction == Induction.Turbo ? Mathf.Lerp(offBoostTorque, 1f, boost) : 1f;

            float ratio = TotalRatio();
            float engineTorque = 0f;
            bool clutchIn = false;
            float wheelRpm = DrivenOmega() * ratio * RadPerSecToRpm;
            // How fast the revs can move on their own (clutch open), against the
            // flywheel: a light one flares and falls fast, a heavy one lazily.
            float revRate = 0.15f / Mathf.Max(engineInertia, 0.02f);
            if (_shiftTimer > 0f)
            {
                // Clutch open mid-shift: no drive, revs fall toward the new gear.
                engineRpm = Mathf.MoveTowards(engineRpm, Mathf.Max(wheelRpm, idleRpm), dt * 20000f * revRate);
            }
            else
            {
                float slipTarget = Mathf.Lerp(idleRpm + 300f, launchRpm, driveCmd);
                if (driveCmd > 0.01f && wheelRpm < slipTarget)
                {
                    // Pulling away: the clutch slips, the engine holds launch revs
                    // and its torque goes straight through to the wheels.
                    engineRpm = Mathf.MoveTowards(engineRpm, slipTarget, dt * 12000f * revRate);
                    engineTorque = TorqueAt(engineRpm) * boosted * driveCmd;
                }
                else if (wheelRpm < idleRpm)
                {
                    // Rolling slower than idle with the throttle shut: clutch
                    // open, so the car neither creeps away on its own nor stalls.
                    engineRpm = Mathf.MoveTowards(engineRpm, idleRpm, dt * 6000f * revRate);
                }
                else
                {
                    // Clutch locked: the engine turns with the wheels. Wheelspin
                    // drives the revs up into the limiter, as it would for real.
                    clutchIn = true;
                    engineRpm = wheelRpm;
                    float open = engineRpm < limiterRpm ? driveCmd : 0f;
                    engineTorque = TorqueAt(engineRpm) * boosted * open - engineBraking * engineRpm * (1f - open);
                }
            }
            engineLoad = engineTorque / _peakTorque;

            // With the clutch in, the engine's own inertia spins with the driven
            // wheels, multiplied by the square of the gearing: in first it is
            // most of what they have to spin up.
            float reflected = clutchIn ? engineInertia * ratio * ratio : 0f;
            foreach (var w in wheels)
                w.inertia = w.driven ? drivenWheelInertia + reflected * DriveShare(w) : wheelInertia;

            SplitDrive(engineTorque * ratio * efficiency, dt);
            foreach (var w in wheels)
            {
                w.brakeTorque = brakeCmd * (w.isFront ? brakeTorqueFront : brakeTorqueRear);
                w.handbrakeTorque = w.isFront ? 0f : handbrakeInput * handbrakeTorque;
                w.absEnabled = absEnabled;
            }
        }

        /// <summary>
        /// A turbo's boost builds with the revs, then with time (the lag), and
        /// dumps when the throttle shuts; a supercharger's follows the throttle.
        /// </summary>
        void UpdateBoost(float driveCmd, float dt)
        {
            float target = 0f;
            float tau = 0.12f;
            if (induction == Induction.Turbo)
            {
                target = driveCmd * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(spoolStartRpm, fullBoostRpm, engineRpm));
                if (target > boost)
                    tau = Mathf.Max(spoolTime, 0.02f);
                if (driveCmd > 0.6f)
                    _blowOffArmed = true;
                if (_blowOffArmed && driveCmd < 0.15f && boost > 0.45f)
                {
                    _blowOffArmed = false;
                    BlowOff?.Invoke();
                }
            }
            else if (induction == Induction.Supercharger)
            {
                target = driveCmd;
                tau = 0.05f;
            }
            boost += (target - boost) * (1f - Mathf.Exp(-dt / tau));
        }

        /// <summary>This wheel's share of the engine's drive with the differentials open.</summary>
        float DriveShare(Wheel w)
        {
            if (!w.driven)
                return 0f;
            if (drive != Drive.All)
                return 0.5f;
            return 0.5f * (w.isFront ? frontTorqueShare : 1f - frontTorqueShare);
        }

        /// <summary>Shares the drive at the wheels (N·m in all) out through the differentials.</summary>
        void SplitDrive(float total, float dt)
        {
            foreach (var w in wheels)
                w.driveTorque = 0f;
            if (drive == Drive.All)
            {
                float front = total * frontTorqueShare;
                float rear = total - front;
                float frontOmega = (wheels[0].omega + wheels[1].omega) * 0.5f;
                float rearOmega = (wheels[2].omega + wheels[3].omega) * 0.5f;
                // the centre differential moves drive from the faster axle to the slower
                float lockTorque = Lock(diffCentre, total, frontOmega - rearOmega,
                    wheels[0].inertia + wheels[1].inertia, wheels[2].inertia + wheels[3].inertia, dt);
                AxleDrive(0, front - lockTorque * 0.5f, diffFront, dt);
                AxleDrive(2, rear + lockTorque * 0.5f, diffRear, dt);
            }
            else if (drive == Drive.Front)
            {
                AxleDrive(0, total, diffFront, dt);
            }
            else
            {
                AxleDrive(2, total, diffRear, dt);
            }
        }

        void AxleDrive(int left, float torque, Differential diff, float dt)
        {
            Wheel l = wheels[left];
            Wheel r = wheels[left + 1];
            float lockTorque = Lock(diff, torque, l.omega - r.omega, l.inertia, r.inertia, dt);
            l.driveTorque = (torque - lockTorque) * 0.5f;
            r.driveTorque = (torque + lockTorque) * 0.5f;
        }

        /// <summary>
        /// The torque a differential takes from its faster output and gives to the
        /// slower one (signed like speedDifference = a - b): up to what its locking
        /// can hold, and never more than would bring the two to the same speed in
        /// a step (half of it, so it settles rather than overshoots).
        /// </summary>
        static float Lock(Differential diff, float torqueIn, float speedDifference, float inertiaA, float inertiaB, float dt)
        {
            if (diff.type == DiffType.Open || Mathf.Abs(speedDifference) < 1e-4f)
                return 0f;
            float capacity = diff.Capacity(torqueIn, speedDifference);
            float needed = 2f * Mathf.Abs(speedDifference) / (dt * (1f / inertiaA + 1f / inertiaB));
            return Mathf.Sign(speedDifference) * Mathf.Min(capacity, 0.5f * needed);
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
                GearChanged?.Invoke(gear - 1, gear);
            }
            else if (gear > 1)
            {
                // a third to a half of the redline: a high-revving engine is kept high
                float downshiftAt = Mathf.Lerp(0.32f, 0.56f, driveCmd) * redlineRpm;
                if (rpm < downshiftAt && RoadRpm(gear - 1) < upshiftRpm - 500f)
                {
                    gear--;
                    _shiftTimer = shiftTime * 0.6f;
                    GearChanged?.Invoke(gear + 1, gear);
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
                // Power oversteer: the driven rears sliding wider than the fronts
                // means the drive is pushing the tail round. Ease it, so a twitch
                // on a straight doesn't become a spin; a slide held on the
                // throttle out of a corner still gets most of it.
                if (stabilityAngle > 0f && drive != Drive.Front && gear > 0 && forwardSpeed > 5f)
                {
                    float front = (Mathf.Abs(wheels[0].slipAngle) + Mathf.Abs(wheels[1].slipAngle)) * 0.5f;
                    float rear = (Mathf.Abs(wheels[2].slipAngle) + Mathf.Abs(wheels[3].slipAngle)) * 0.5f;
                    float over = (rear - front) * Mathf.Rad2Deg - stabilityAngle;
                    if (over > 0f)
                        target = Mathf.Max(target, Mathf.Clamp(over / 6f, 0f, 0.9f));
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

        /// <summary>
        /// The speed the differentials turn the gearbox at: the average of each
        /// axle's wheels, and for all-wheel drive the axles weighted as the
        /// centre differential splits them.
        /// </summary>
        float DrivenOmega()
        {
            float front = (wheels[0].omega + wheels[1].omega) * 0.5f;
            float rear = (wheels[2].omega + wheels[3].omega) * 0.5f;
            switch (drive)
            {
                case Drive.Front: return front;
                case Drive.Rear: return rear;
                default: return front * frontTorqueShare + rear * (1f - frontTorqueShare);
            }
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
                TireModel tire = w.isFront ? tireFront : tireRear;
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
                if (w.caliper != null)
                {
                    // steers and rides with the wheel, but doesn't spin
                    Quaternion steer = Quaternion.AngleAxis(-w.steer * Mathf.Rad2Deg, Vector3.up);
                    Matrix4x4 c = w.caliperCarToParent * Matrix4x4.TRS(centre + steer * w.caliperOffset, steer * w.caliperRestRotation, Vector3.one);
                    w.caliper.SetLocalPositionAndRotation(c.GetPosition(), c.rotation);
                }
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
