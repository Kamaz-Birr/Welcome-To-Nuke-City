using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Audio
{
    /// <summary>
    /// A car's sound in the world: feeds <see cref="CarSoundSynth"/> the car's
    /// state every frame and plays what it makes from the car's position
    /// (Unity pans and fades it with distance; the synth delays it by the
    /// distance, which is what makes a passing car's pitch bend, and dulls
    /// it with the air).
    ///
    /// The AudioSource plays a silent loop of ones that the synth multiplies
    /// into, so its output comes out spatialised whichever side of Unity's
    /// panning the filter sits.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class CarAudio : MonoBehaviour
    {

        public EngineVoice voice = new EngineVoice();
        [Tooltip("Further than this from the listener the car is silent and costs nothing")]
        public float audibleDistance = 260f;
        [Tooltip("Other people's cars, mixed a little under your own (as an on-board mix is), so a full grid at the start doesn't clip")]
        public float opponentVolume = 0.7f;

        Vehicle _car;
        AudioSource _source;
        CarSoundSynth _synth;
        CarSoundSynth.Inputs _inputs;
        int _rate;
        volatile bool _audible;
        bool _wasAudible;
        float _scrape;
        float _staticLoad = 3000f;
        AudioListener _listener;
        static AudioClip _ones;
        static int _made;
        static long _renderTicks, _loadSince;

        /// <summary>
        /// The audio thread's time spent making car sound since the last call,
        /// as a share of the time that passed (0.1: a tenth of one core), all
        /// cars together. For checking the cost in a real race.
        /// </summary>
        public static float TakeAudioLoad()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long ticks = System.Threading.Interlocked.Exchange(ref _renderTicks, 0);
            long since = _loadSince;
            _loadSince = now;
            return since == 0 || now <= since ? 0f : (float)(ticks / (double)(now - since));
        }

        void Awake()
        {
            _car = GetComponent<Vehicle>();
            _source = GetComponent<AudioSource>();
            _rate = AudioSettings.outputSampleRate;
            _synth = new CarSoundSynth(voice, ++_made * 7919 + name.Length);   // every engine a little different
            _source.clip = Ones();
            _source.loop = true;
            _source.playOnAwake = false;
            _source.spatialBlend = 1f;
            _source.dopplerLevel = 0f;
            _source.rolloffMode = AudioRolloffMode.Logarithmic;
            _source.minDistance = 7f;
            _source.maxDistance = 400f;
            _source.Play();
            if (_car != null)
            {
                _car.BlowOff += OnBlowOff;
                _car.GearChanged += OnGearChanged;
                var body = _car.GetComponent<Rigidbody>();
                _staticLoad = body.mass * 9.81f / 4f;
            }
        }

        void OnDestroy()
        {
            if (_car != null)
            {
                _car.BlowOff -= OnBlowOff;
                _car.GearChanged -= OnGearChanged;
            }
        }

        void OnBlowOff() => _inputs.blowOffs++;

        void OnGearChanged(int from, int to) => _inputs.shifts++;

        static AudioClip Ones()
        {
            if (_ones == null)
            {
                const int n = 4096;
                var data = new float[n];
                for (int i = 0; i < n; i++)
                    data[i] = 1f;
                _ones = AudioClip.Create("CarAudioCarrier", n, 1, AudioSettings.outputSampleRate, false);
                _ones.SetData(data, 0);
            }
            return _ones;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _ones = null;
            _made = 0;
            _renderTicks = 0;
            _loadSince = 0;
        }

        void Update()
        {
            if (_car == null)
                return;
            if (_listener == null || !_listener.isActiveAndEnabled)
                _listener = FindAnyObjectByType<AudioListener>();
            float distance = 0f;
            bool audible = true;
            if (_listener != null)
            {
                distance = Vector3.Distance(_listener.transform.position, transform.position);
                audible = distance < audibleDistance;
            }
            _audible = audible;
            // read every frame: the races hand cars to their drivers after they're made
            _source.volume = _car.playerControlled ? 1f : opponentVolume;

            float squeal = 0f, scrub = 0f;
            foreach (Wheel w in _car.wheels)
            {
                if (!w.grounded || _car.Body.linearVelocity.sqrMagnitude < 4f)
                    continue;
                float load = Mathf.Clamp(w.normalLoad / _staticLoad, 0f, 1.6f);
                float beyond = Mathf.Max(Mathf.Abs(w.slipAngle) - 0.09f, 0f) * 8f + Mathf.Max(Mathf.Abs(w.slipRatio) - 0.10f, 0f) * 5f;
                squeal += beyond * load;
                scrub += Mathf.Max(Mathf.Abs(w.slipAngle) - 0.25f, 0f) * load;
            }
            _scrape = Mathf.MoveTowards(_scrape, 0f, Time.deltaTime * 30f);

            _inputs.rpm = _car.engineRpm;
            _inputs.idleRpm = _car.idleRpm;
            _inputs.redlineRpm = _car.redlineRpm;
            _inputs.load = _car.engineLoad;
            _inputs.throttle = _car.throttleApplied;
            _inputs.boost = _car.boost;
            _inputs.limiter = _car.OnLimiter;
            _inputs.speed = _car.Body.linearVelocity.magnitude;
            _inputs.squeal = squeal * 0.5f;
            _inputs.scrub = scrub;
            _inputs.scrape = _scrape;
            _inputs.distance = distance;
        }

        void OnCollisionEnter(Collision collision)
        {
            if (_car == null)
                return;
            float dv = collision.impulse.magnitude / _car.Body.mass;   // m/s of speed lost or gained
            if (dv < 0.4f)
                return;
            _inputs.impactStrength = Mathf.Clamp01(dv / 8f);
            _inputs.impacts++;
        }

        void OnCollisionStay(Collision collision)
        {
            if (_car == null || collision.contactCount == 0)
                return;
            ContactPoint contact = collision.GetContact(0);
            Vector3 v = collision.relativeVelocity;
            float sliding = (v - contact.normal * Vector3.Dot(v, contact.normal)).magnitude;
            _scrape = Mathf.Max(_scrape, sliding);
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (_synth == null || !_audible)
            {
                System.Array.Clear(data, 0, data.Length);
                if (_wasAudible && _synth != null)
                    _synth.Silence();
                _wasAudible = false;
                return;
            }
            _wasAudible = true;
            CarSoundSynth.Inputs now = _inputs;   // a copy: the game thread keeps writing
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            _synth.Render(data, channels, _rate, now);
            System.Threading.Interlocked.Add(ref _renderTicks, System.Diagnostics.Stopwatch.GetTimestamp() - start);
        }
    }
}
