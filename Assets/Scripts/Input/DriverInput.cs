using UnityEngine;

namespace NukeCity.Input
{
    /// <summary>
    /// Turns the input actions into pedal and steering positions for a Vehicle.
    ///
    /// Keys are on or off, so they're ramped in, to feel like a foot and a wheel
    /// rather than a switch. A pad's stick and triggers are already analog, so
    /// they're passed through almost directly: the stick gets a curve for finer
    /// control near the centre, and a rate limit stands in for the time it
    /// takes to turn a real steering wheel.
    /// </summary>
    public class DriverInput
    {
        /// <summary>Stick to steering curve. 1 is linear; higher gives finer control around the centre and still reaches full lock at the edge of the stick's travel.</summary>
        public float steerExponent = 1.5f;
        /// <summary>Analog steering, full lock per second: lock to lock takes 2 / this.</summary>
        public float padSteerRate = 8f;
        /// <summary>Analog pedals, full travel per second.</summary>
        public float padPedalRate = 20f;
        public float keySteerOnRate = 3.5f;
        public float keySteerOffRate = 6f;
        public float keyThrottleRate = 6f;
        public float keyBrakeRate = 8f;

        public float throttle;
        public float brake;
        public float reverse;     // backs the car up; the brake only ever brakes
        public float steer;       // -1..1, positive is right
        public float handbrake;
        /// <summary>Reset was pressed since the last update.</summary>
        public bool resetPressed;

        int _resetsSeen = -1;
        float _wantThrottle;
        float _wantBrake;
        float _wantReverse;
        float _wantSteer;
        float _wantHandbrake;

        /// <summary>
        /// Reads the controls. Call once a frame from Update: the Input System
        /// processes input per frame, and its values are only reliable read
        /// there, not between physics steps.
        /// </summary>
        public void Sample()
        {
            _wantThrottle = DrivingActions.Throttle.ReadValue<float>();
            _wantBrake = DrivingActions.Brake.ReadValue<float>();
            _wantReverse = DrivingActions.Reverse.ReadValue<float>();
            _wantSteer = DrivingActions.Steer.ReadValue<float>();
            _wantHandbrake = DrivingActions.Handbrake.ReadValue<float>();
        }

        /// <summary>Moves the pedals and wheel toward the last sampled controls over one physics step.</summary>
        /// <param name="analog">The player is on a pad (see <see cref="Controllers"/>), so the values are already stick and trigger positions.</param>
        public void Update(float dt, bool analog)
        {
            float wantThrottle = _wantThrottle;
            float wantBrake = _wantBrake;
            float wantReverse = _wantReverse;
            float wantSteer = _wantSteer;
            if (analog)
            {
                wantSteer = Mathf.Sign(wantSteer) * Mathf.Pow(Mathf.Abs(wantSteer), steerExponent);
                steer = Mathf.MoveTowards(steer, wantSteer, dt * padSteerRate);
                throttle = Mathf.MoveTowards(throttle, wantThrottle, dt * padPedalRate);
                brake = Mathf.MoveTowards(brake, wantBrake, dt * padPedalRate);
                reverse = Mathf.MoveTowards(reverse, wantReverse, dt * padPedalRate);
            }
            else
            {
                // Wind the lock on gently and let it come back faster.
                float rate = Mathf.Abs(wantSteer) > Mathf.Abs(steer) ? keySteerOnRate : keySteerOffRate;
                steer = Mathf.MoveTowards(steer, wantSteer, dt * rate);
                throttle = Mathf.MoveTowards(throttle, wantThrottle, dt * keyThrottleRate);
                brake = Mathf.MoveTowards(brake, wantBrake, dt * keyBrakeRate);
                reverse = Mathf.MoveTowards(reverse, wantReverse, dt * keyThrottleRate);
            }
            handbrake = _wantHandbrake;

            int presses = DrivingActions.ResetPresses;
            resetPressed = _resetsSeen >= 0 && presses != _resetsSeen;
            _resetsSeen = presses;
        }
    }
}
