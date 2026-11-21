using NukeCity.Input;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.CameraRig
{
    /// <summary>
    /// Follows a Vehicle from behind.
    ///
    /// The camera's yaw follows the car's heading, swung partway toward the
    /// direction of travel when the car slides, so a drift reads as a drift.
    /// Only the yaw is smoothed; the distance to the car is fixed, so the camera
    /// never drops back at speed.
    ///
    /// The right stick swings the view around the car and springs back when let
    /// go; clicking it (or holding C) looks straight back.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class ChaseCamera : MonoBehaviour
    {
        public float distance = 5.8f;
        public float height = 1.8f;
        public float lookHeight = 0.9f;
        public float yawSharpness = 5f;
        [Tooltip("0 = locked to the car's nose, 1 = locked to its direction of travel.")]
        public float slideFollow = 0.4f;
        public float baseFov = 66f;
        public float topSpeedFov = 82f;
        [Tooltip("m/s")]
        public float fovFullSpeed = 70f;
        [Tooltip("How far a full right stick swings the view.")]
        public float lookMaxDeg = 120f;
        public float lookSharpness = 9f;

        [SerializeField] Vehicle _target;

        Camera _camera;
        float _yaw;
        bool _snap = true;
        float _look;          // radians, positive looks to the right
        bool _lookingBack;

        public Vehicle Target
        {
            get => _target;
            set
            {
                if (_target != null)
                    _target.WasReset -= Snap;
                _target = value;
                if (_target != null)
                    _target.WasReset += Snap;
                Snap();
            }
        }

        /// <summary>Where the view is pointing relative to the follow direction, in radians.</summary>
        public float LookAngle => _look;

        void Awake()
        {
            _camera = GetComponent<Camera>();
            if (_target != null)
                Target = _target;
        }

        /// <summary>Jump straight to the follow position on the next frame (after a reset).</summary>
        public void Snap()
        {
            _snap = true;
        }

        void LateUpdate()
        {
            if (_target == null)
                return;
            float dt = Time.deltaTime;
            Transform car = _target.transform;   // interpolated between physics steps
            Vector3 heading = car.forward;
            heading.y = 0f;
            float desiredYaw = heading.sqrMagnitude > 1e-4f ? Mathf.Atan2(heading.x, heading.z) : _yaw;
            Vector3 travel = _target.Body.linearVelocity;
            travel.y = 0f;
            if (travel.magnitude > 4f && Vector3.Dot(travel, heading) > 0f)
                desiredYaw = LerpAngle(desiredYaw, Mathf.Atan2(travel.x, travel.z), slideFollow);
            if (_snap)
            {
                _yaw = desiredYaw;
                _snap = false;
            }
            else
            {
                _yaw = LerpAngle(_yaw, desiredYaw, 1f - Mathf.Exp(-yawSharpness * dt));
            }
            UpdateLook(dt);
            float viewYaw = _yaw + _look;   // yaw grows to the right
            var dir = new Vector3(Mathf.Sin(viewYaw), 0f, Mathf.Cos(viewYaw));
            transform.position = car.position - dir * distance + Vector3.up * height;
            transform.LookAt(car.position + Vector3.up * lookHeight, Vector3.up);
            float speed = _target.Body.linearVelocity.magnitude;
            _camera.fieldOfView = Mathf.Lerp(baseFov, topSpeedFov, Mathf.Clamp01(speed / fovFullSpeed));
        }

        void UpdateLook(float dt)
        {
            bool back = DrivingActions.LookBack.IsPressed();
            float want = back ? Mathf.PI : DrivingActions.Look.ReadValue<float>() * lookMaxDeg * Mathf.Deg2Rad;
            if (back != _lookingBack)
            {
                // Looking back is a glance, so it cuts rather than swings.
                _lookingBack = back;
                _look = want;
            }
            else
            {
                _look = Mathf.Lerp(_look, want, 1f - Mathf.Exp(-lookSharpness * dt));
            }
        }

        /// <summary>Radians, the short way round.</summary>
        public static float LerpAngle(float from, float to, float t)
        {
            float diff = Mathf.Repeat(to - from + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
            return from + diff * t;
        }
    }
}
