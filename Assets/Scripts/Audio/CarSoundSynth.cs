using System;
using UnityEngine;

namespace NukeCity.Audio
{
    public enum EngineLayout
    {
        /// <summary>Four in a row, firing every 180° into one collector: even and buzzy.</summary>
        Inline4,
        /// <summary>A V6, firing every 120°, banks alternating: smooth, with a wail up high.</summary>
        V6,
        /// <summary>A cross-plane V8: even at the crank, uneven on each bank, so each exhaust burbles.</summary>
        V8CrossPlane,
        /// <summary>A boxer four with unequal headers: its pulses arrive late in pairs, the classic rumble.</summary>
        Flat4,
    }

    public enum ShiftType { Manual, Sequential, Automatic }

    /// <summary>What one engine sounds like: its exhaust, intake and character. Set per car (Assets/Editor/CarSpecs.cs).</summary>
    [Serializable]
    public class EngineVoice
    {
        public EngineLayout layout = EngineLayout.Inline4;

        [Header("Exhaust")]
        [Tooltip("Each cylinder's header pipe, valve to collector, m")]
        public float headerLength = 0.6f;
        [Tooltip("Collector to silencer, m")]
        public float pipeLength = 2.4f;
        [Tooltip("V engines: each bank keeps its own pipe to its own tailpipe. Otherwise the banks join in a Y-pipe.")]
        public bool dualExhaust;
        [Tooltip("The silencer's top end, Hz: about 1,000 for a quiet road car, 4,000 for a straight-through race pipe")]
        public float silencerHz = 1500f;
        [Tooltip("How much of each pulse the silencer throws back up the pipe: the pipe's resonance, its boom")]
        [Range(0f, 0.9f)] public float silencerReflect = 0.55f;
        [Tooltip("Gas noise riding on each pulse: rasp")]
        [Range(0f, 1f)] public float rasp = 0.3f;
        [Tooltip("Pulses crowding the collector squash each other: bark, and a cross-plane V8's burble")]
        [Range(0f, 1f)] public float drive = 0.3f;
        [Tooltip("Cam lope: a lumpy idle, firing to firing and cylinder to cylinder")]
        [Range(0f, 1f)] public float lope = 0.1f;

        [Header("Intake and engine")]
        [Tooltip("Induction roar under throttle")]
        [Range(0f, 1f)] public float intake = 0.3f;
        [Tooltip("The airbox's resonance, Hz")]
        public float intakeHz = 350f;
        [Tooltip("Valvetrain tick and clatter")]
        [Range(0f, 1f)] public float mechanical = 0.2f;
        [Tooltip("Straight-cut gears whining with the revs")]
        [Range(0f, 1f)] public float gearWhine;

        [Header("Forced induction")]
        [Tooltip("Turbo whistle, and how much the turbine smothers the exhaust")]
        [Range(0f, 1f)] public float turbo;
        public float turboLowHz = 3000f;
        public float turboHighHz = 8000f;
        [Tooltip("Blow-off valve when the throttle shuts on boost")]
        [Range(0f, 1f)] public float blowOff;
        [Tooltip("Compressor chatter after the blow-off")]
        [Range(0f, 1f)] public float flutter;
        [Tooltip("Supercharger whine")]
        [Range(0f, 1f)] public float supercharger;
        public float whinePerRpm = 0.3f;

        [Header("Character")]
        [Tooltip("Pops and crackles on the overrun")]
        [Range(0f, 1f)] public float crackle = 0.2f;
        public ShiftType shift = ShiftType.Manual;
        public float volume = 1f;
    }

    /// <summary>
    /// A car's sound, made sample by sample from a model of its engine: each
    /// cylinder's exhaust pulse runs down its own header into a collector and
    /// on down the pipe, bouncing between the collector, the silencer and the
    /// valves (digital waveguides, sound in hot gas at 500 m/s), so every car
    /// has the resonances of its own exhaust and its firing order comes
    /// through it: a cross-plane V8 burbles, a V6 wails, a four buzzes. On top:
    /// gas noise on each pulse, firing-to-firing variation, the intake, the
    /// valvetrain, the turbine or blower, gear whine, overrun pops, tyres,
    /// wind, knocks. No recordings, and the sound follows the physics exactly
    /// (revs, load, boost, slip).
    ///
    /// The result goes through a delay line as long as the sound takes to reach
    /// the listener, so the Doppler shift of a passing car is real, and air
    /// takes the top off at a distance.
    ///
    /// Plain C#, run on the audio thread by <see cref="CarAudio"/>, and offline
    /// by the preview renderer. Nothing is allocated while rendering.
    /// </summary>
    public sealed class CarSoundSynth
    {
        /// <summary>The state the sound follows, written from the game thread.</summary>
        public struct Inputs
        {
            public float rpm;
            public float idleRpm;
            public float redlineRpm;
            public float load;          // engine torque / peak, negative on the overrun
            public float throttle;      // 0..1
            public float boost;         // 0..1
            public bool limiter;
            public float speed;         // m/s
            public float squeal;        // tyre slip beyond grip, summed over the wheels
            public float scrub;         // sideways sliding
            public float scrape;        // body sliding along a wall, m/s
            public float distance;      // m to the listener: delay (Doppler) and air absorption
            public int blowOffs;        // counters: a change means a new event
            public int shifts;
            public int impacts;
            public float impactStrength;
        }

        const float GasSoundSpeed = 500f;   // hot exhaust, m/s
        const float AirSoundSpeed = 343f;
        const float ExhaustValveOpens = 130f;   // crank degrees after firing
        const float IntakeValveOpens = 350f;
        const float PulseSpan = 240f;           // the exhaust valve's open period, degrees
        const float ValveReflect = 0.7f;        // a wave back up the header meets the valve (mostly shut)
        const int DelaySize = 1 << 16;          // 1.4 s at 48 kHz: further than any car is heard
        const int DelayMask = DelaySize - 1;
        /// <summary>Overall level, set so a car at full throttle near the redline peaks a few dB under full scale.</summary>
        const float EngineGain = 5f;

        // pulse shapes, tabulated: the audio thread can't afford Exp and Sin per cylinder per sample
        const int BlowSteps = 64;          // table entries per unit of u
        const float BlowEnd = 16f;
        static readonly float[] Blowdown = Table((int)(BlowEnd * BlowSteps) + 2, i => { float u = i / (float)BlowSteps; return u * Mathf.Exp(1f - u); });
        static readonly float[] Push = Table((int)PulseSpan + 2, i => 0.22f * Mathf.Sin(Mathf.PI * Mathf.Min(i, PulseSpan) / PulseSpan));
        static readonly float[] Gulp = Table(IntakeSpan + 2, i => Mathf.Sin(Mathf.PI * Mathf.Min(i, IntakeSpan) / IntakeSpan));
        const int IntakeSpan = 200;

        static float[] Table(int n, Func<int, float> f)
        {
            var t = new float[n];
            for (int i = 0; i < n; i++)
                t[i] = f(i);
            return t;
        }

        static float Lookup(float[] table, float x)
        {
            int i = (int)x;
            float frac = x - i;
            return table[i] + (table[i + 1] - table[i]) * frac;
        }

        readonly EngineVoice _v;
        uint _rng;

        // the engine
        readonly int _n;
        readonly float[] _fire;        // firing angle in the 720° cycle
        readonly float[] _cylGain;     // fixed imbalance per cylinder
        readonly float[] _amp;         // this firing's strength
        readonly float[] _lastAlpha;
        readonly float[] _src;
        readonly int[] _bankOf;
        readonly float[] _headerScale; // per-cylinder header length (a boxer's are unequal)
        readonly int _banks;
        double _theta;                 // crank angle, degrees, 0..720
        float _lopePhase;

        // the exhaust: headers into a collector per bank, a pipe per bank, a Y-pipe tail if they join
        Pipe[] _headers;
        Pipe[] _bankPipe;
        Pipe _tail;
        readonly float[] _toPipe = new float[2];
        readonly float[] _turbineLp = new float[2];
        float _popEnv, _popSign;
        int _rate;

        // smoothed inputs (per sample, across each buffer)
        float _rpm = -1f, _load, _throttle, _boost, _distance = -1f;
        bool _overrun;
        float _liftTime;

        // the rest of the car
        Biquad _silencer1, _silencer2, _plenum, _snorkel, _intakeNoise, _tick, _whistle, _whoosh, _blowBp;
        Biquad _sq1, _sq2, _scrubBp, _scrapeBp, _hit1, _hit2;
        float _radLp, _intakeSum, _tickEnv, _hpX, _hpY, _flowLp;
        double _whistlePhase, _whinePhase, _gearPhase, _clunkPhase;
        float _blowEnv, _flutterT, _clunkEnv, _clickEnv, _hitEnv, _hitLp;
        float _squealSmooth, _scrapeSmooth, _sqWobble, _sqAm, _rollLp, _windLp, _airLp;
        int _seenBlowOffs, _seenShifts, _seenImpacts;
        readonly float[] _delay = new float[DelaySize];
        int _write;
        float _dcX, _dcY;
        int _phase, _retune;
        float _out, _lastOut;

        public CarSoundSynth(EngineVoice voice, int seed)
        {
            _v = voice;
            _rng = (uint)(seed * 2654435761u) | 1u;
            switch (voice.layout)
            {
                case EngineLayout.V8CrossPlane:
                    // GM's 1-8-4-3-6-5-7-2 every 90°, odd cylinders on the left bank:
                    // the banks fire L R R L R L L R, so each bank's pulses come
                    // unevenly (270°, 180°, 90°, 180° apart).
                    int[] order = { 1, 8, 4, 3, 6, 5, 7, 2 };
                    _n = 8;
                    _banks = 2;
                    _fire = new float[_n];
                    _bankOf = new int[_n];
                    for (int k = 0; k < _n; k++)
                    {
                        _fire[k] = k * 90f;
                        _bankOf[k] = order[k] % 2 == 1 ? 0 : 1;
                    }
                    break;
                case EngineLayout.V6:
                    _n = 6;
                    _banks = 2;
                    _fire = new float[_n];
                    _bankOf = new int[_n];
                    for (int k = 0; k < _n; k++)
                    {
                        _fire[k] = k * 120f;
                        _bankOf[k] = k % 2;
                    }
                    break;
                default:
                    _n = 4;
                    _banks = 1;
                    _fire = new float[_n];
                    _bankOf = new int[_n];
                    for (int k = 0; k < _n; k++)
                        _fire[k] = k * 180f;
                    break;
            }
            _cylGain = new float[_n];
            _amp = new float[_n];
            _lastAlpha = new float[_n];
            _src = new float[_n];
            _headerScale = new float[_n];
            for (int k = 0; k < _n; k++)
            {
                _cylGain[k] = 1f + Noise() * (0.08f + 0.12f * voice.lope);
                _lastAlpha[k] = 1000f;
                // headers are never quite equal; a boxer's are very unequal
                _headerScale[k] = 1f + 0.06f * Noise();
                if (voice.layout == EngineLayout.Flat4 && (k == 1 || k == 3))
                    _headerScale[k] = 1.55f;
            }
            _lopePhase = (Noise() * 0.5f + 0.5f) * 6.28f;
        }

        float Noise()
        {
            _rng ^= _rng << 13;
            _rng ^= _rng >> 17;
            _rng ^= _rng << 5;
            return (_rng & 0xFFFFFF) / 8388608f - 1f;
        }

        float Uniform() => Noise() * 0.5f + 0.5f;

        /// <summary>Roughly normal, mean 0, deviation 1.</summary>
        float Gauss() => (Noise() + Noise() + Noise()) * 1f;

        void Build(int rate)
        {
            _rate = rate;
            _headers = new Pipe[_n];
            for (int k = 0; k < _n; k++)
                _headers[k] = new Pipe(_v.headerLength * _headerScale[k], rate, 7000f, 0.99f);
            bool join = _banks == 2 && !_v.dualExhaust;
            _bankPipe = new Pipe[_banks];
            for (int b = 0; b < _banks; b++)
            {
                // a dual system runs the whole length per bank, the far one a little longer;
                // a joined one has short legs to the Y
                float length = join ? 0.6f + 0.15f * b : _v.pipeLength * (1f + 0.12f * b);
                _bankPipe[b] = new Pipe(length, rate, 5000f, 0.985f);
            }
            _tail = join ? new Pipe(_v.pipeLength, rate, 5000f, 0.985f) : null;

            _silencer1.Lowpass(_v.silencerHz, 0.75f, rate);
            _silencer2.Lowpass(_v.silencerHz * 1.6f, 0.6f, rate);
            _plenum.Bandpass(_v.intakeHz, 2.2f, rate);
            _snorkel.Bandpass(_v.intakeHz * 2.7f, 3f, rate);
            _intakeNoise.Bandpass(1400f, 0.9f, rate);
            _tick.Bandpass(3600f, 1.3f, rate);
            _blowBp.Bandpass(2200f, 1.1f, rate);
            _scrubBp.Bandpass(1100f, 0.8f, rate);
            _scrapeBp.Bandpass(2700f, 1.4f, rate);
            _hit1.Bandpass(1900f, 7f, rate);
            _hit2.Bandpass(3100f, 9f, rate);
        }

        /// <summary>Fills an interleaved buffer (every channel the same, mono): multiplies into what's there.</summary>
        public void Render(float[] data, int channels, int rate, in Inputs inp)
        {
            // Everything here lives below 10 kHz, so it's made at half the output
            // rate and stretched back up: half the work for the audio thread.
            int factor = rate >= 44100 ? 2 : 1;
            int irate = rate / factor;
            if (irate != _rate)
                Build(irate);
            int frames = data.Length / channels;
            int steps = factor == 1 ? frames : (_phase == 0 ? (frames + 1) / 2 : frames / 2);
            if (steps < 1)
                steps = 1;
            float dt = 1f / irate;
            float seconds = frames / (float)rate;

            // inputs: ramp across the buffer rather than step, so nothing zips
            float rpmTo = Mathf.Max(inp.rpm, 100f);
            if (_rpm < 0f)
                _rpm = rpmTo;
            float rpmStep = (rpmTo - _rpm) / steps;
            float distTo = Mathf.Max(inp.distance, 0f);
            if (_distance < 0f || Mathf.Abs(distTo - _distance) > 40f)
                _distance = distTo;   // first buffer, or the car was put somewhere else
            float distStep = (distTo - _distance) / steps;
            float loadTo = Mathf.Clamp01(inp.load);
            float boostTo = Mathf.Clamp01(inp.boost);
            float smooth = 1f - Mathf.Exp(-dt / 0.008f);

            float redline = Mathf.Max(inp.redlineRpm, 2000f);
            float idle = Mathf.Max(inp.idleRpm, 500f);
            float throttleNow = Mathf.Clamp01(inp.throttle);
            _overrun = throttleNow < 0.06f && rpmTo > idle + 450f;
            _liftTime = throttleNow < 0.06f ? _liftTime + seconds : 0f;
            bool crackling = _v.crackle > 0f && _overrun && rpmTo > 0.4f * redline && _liftTime < 2.2f;
            float popRate = (crackling ? _v.crackle * 16f : 0f) + (inp.limiter ? 6f + 20f * _v.crackle : 0f);

            // events from the game thread
            if (inp.blowOffs != _seenBlowOffs)
            {
                _seenBlowOffs = inp.blowOffs;
                _blowEnv = 1f;
                _flutterT = 0f;
            }
            if (inp.shifts != _seenShifts)
            {
                _seenShifts = inp.shifts;
                _clunkEnv = 1f;
                _clickEnv = 1f;
                _clunkPhase = 0;
            }
            if (inp.impacts != _seenImpacts)
            {
                _seenImpacts = inp.impacts;
                _hitEnv = Mathf.Clamp01(inp.impactStrength);
            }

            // buffer-rate settings
            float revs = Mathf.Clamp01(_rpm / redline);
            float idleness = 1f - Mathf.Clamp01((_rpm - idle) / 1200f);
            // a big cam makes the idle hunt
            float lope = 1f + 0.03f * _v.lope * idleness * Mathf.Sin(_lopePhase);
            _lopePhase += 2f * Mathf.PI * 1.1f * seconds;
            if (_lopePhase > 6.2831853f)
                _lopePhase -= 6.2831853f;
            bool turbo = _v.turbo > 0f;
            float turbineCut = 1f - Mathf.Exp(-2f * Mathf.PI * Mathf.Lerp(2600f, 900f, _boost) * dt);
            float turbineGain = turbo ? Mathf.Lerp(0.95f, 0.75f, _boost) : 1f;
            float turbineBack = turbo ? 0.45f : 1f;
            float squash = 3f * _v.drive;
            float raspAmt = 1.4f * _v.rasp;
            float radCut = 1f - Mathf.Exp(-2f * Mathf.PI * 160f * dt);
            float rasHpCut = 1f - Mathf.Exp(-2f * Mathf.PI * 900f * dt);
            float reflect = -_v.silencerReflect;
            float transmit = 1f - _v.silencerReflect;
            float aPipe = _n / (float)_banks * 0.55f;   // the collector's outlet against one header
            const float aTail = 1.5f;
            float intakeFlow = _v.intake * Mathf.Pow(throttleNow, 0.7f) * (0.3f + 0.7f * revs) * (1f - 0.65f * _boost * (turbo ? 1f : 0f));
            float tickGain = 0.05f * _v.mechanical * (0.45f + 0.55f * revs);
            float decayTick = Mathf.Exp(-dt / 0.0006f);

            float whistleHz = Mathf.Lerp(_v.turboLowHz, _v.turboHighHz, _boost);
            _whistle.Bandpass(whistleHz, 22f, irate);
            _whoosh.Bandpass(whistleHz * 0.38f, 0.8f, irate);
            float whistleGain = turbo ? 0.9f * _v.turbo * _boost * _boost * (0.3f + 0.7f * throttleNow) : 0f;
            float whooshGain = turbo ? 0.06f * _v.turbo * _boost * throttleNow : 0f;
            float whineGain = 0.035f * _v.supercharger * (0.25f + 0.75f * throttleNow) * (0.3f + 0.7f * revs);
            float gearGain = 0.012f * _v.gearWhine * (0.25f + 0.75f * Mathf.Clamp01(Mathf.Abs(inp.load))) * revs;
            float decayBlow = Mathf.Exp(-dt / 0.3f);
            float decayClunk = Mathf.Exp(-dt / 0.05f);
            float decayClick = Mathf.Exp(-dt / 0.004f);
            float decayHit = Mathf.Exp(-dt / 0.16f);
            float decayPop = Mathf.Exp(-dt / 0.0035f);
            float shiftGain = _v.shift == ShiftType.Automatic ? 0.15f : _v.shift == ShiftType.Sequential ? 0.6f : 1f;
            float clunkHz = _v.shift == ShiftType.Sequential ? 150f : 80f;

            // tyres, road, wind
            float sq = Mathf.Clamp(inp.squeal, 0f, 3f);
            float targetSqueal = Mathf.Clamp01(sq * 0.6f);
            float targetScrape = Mathf.Clamp01(inp.scrape / 10f);
            float scrubGain = 0.08f * Mathf.Clamp01(inp.scrub * 0.4f);
            float speed = Mathf.Max(inp.speed, 0f);
            float rollCut = 1f - Mathf.Exp(-2f * Mathf.PI * (250f + 8f * speed) * dt);
            float windCut = 1f - Mathf.Exp(-2f * Mathf.PI * (150f + 25f * speed) * dt);
            float rollGain = 0.05f * Mathf.Pow(Mathf.Clamp01(speed / 60f), 1.4f);
            float airCut = 1f - Mathf.Exp(-2f * Mathf.PI * (18000f / (1f + distTo / 35f)) * dt);
            float windGain = 0.06f * Mathf.Clamp01(speed / 80f) * Mathf.Clamp01(speed / 80f);

            for (int i = 0; i < data.Length; i += channels)
            {
                if (_phase == 0)
                {
                    _rpm += rpmStep;
                    _distance += distStep;
                    _load += (loadTo - _load) * smooth;
                    _throttle += (throttleNow - _throttle) * smooth;
                    _boost += (boostTo - _boost) * smooth;

                    // the crank
                    float degPerSample = _rpm * lope * 6f * dt;   // rpm × 360 / 60
                    _theta += degPerSample;
                    if (_theta >= 720.0)
                        _theta -= 720.0;
                    float theta = (float)_theta;
                    // blowdown's width: a fixed share of the crank, but never under 0.3 ms
                    float blowScale = BlowSteps / Mathf.Max(24f, 0.0003f * _rpm * 6f);

                    // each cylinder's exhaust pulse at the valve, and its intake gulp
                    _intakeSum = 0f;
                    for (int k = 0; k < _n; k++)
                    {
                        float alpha = theta - _fire[k] - ExhaustValveOpens;
                        if (alpha < 0f)
                            alpha += 720f;
                        if (alpha < 0f)
                            alpha += 720f;
                        if (alpha < _lastAlpha[k])
                        {
                            _amp[k] = Firing(k, inp.limiter, idleness);
                            _tickEnv = 1f;
                        }
                        _lastAlpha[k] = alpha;
                        float s = 0f;
                        if (alpha < PulseSpan)
                        {
                            float u = alpha * blowScale;
                            float blow = u < BlowEnd * BlowSteps ? Lookup(Blowdown, u) : 0f;
                            s = _amp[k] * (blow + Lookup(Push, alpha));
                        }
                        _src[k] = s;

                        float beta = theta - _fire[k] - IntakeValveOpens;
                        if (beta < 0f)
                            beta += 720f;
                        if (beta < 0f)
                            beta += 720f;
                        if (beta < IntakeSpan)
                            _intakeSum -= Lookup(Gulp, beta);
                    }

                    // the flow's own noise, shaped toward the top: the rasp
                    float white = Noise();
                    _flowLp += (white - _flowLp) * rasHpCut;
                    float flowNoise = (white - _flowLp) * raspAmt;

                    // overrun pops: fuel lighting in the pipe, so they ring with it
                    if (popRate > 0f && Uniform() < popRate * dt)
                    {
                        _popEnv = 0.2f + 0.45f * Uniform();
                        _popSign = Noise() > 0f ? 1f : -1f;
                    }
                    float pop = _popEnv * (0.5f * _popSign + Noise());
                    _popEnv *= decayPop;
                    if (_popEnv < 1e-4f)
                        _popEnv = 0f;

                    // exhaust: headers into each bank's collector
                    float radiated = 0f;
                    for (int b = 0; b < _banks; b++)
                    {
                        Pipe pipe = _bankPipe[b];
                        pipe.Read();
                        float sum = 0f;
                        int count = 0;
                        for (int k = 0; k < _n; k++)
                        {
                            if (_bankOf[k] != b)
                                continue;
                            Pipe h = _headers[k];
                            h.Read();
                            sum += h.AtEnd;
                            count++;
                        }
                        float fromPipe = pipe.AtStart * turbineBack;
                        float junction = 2f * (sum + aPipe * fromPipe) / (count + aPipe);
                        // crowded pulses squash: soft saturation
                        junction /= 1f + squash * Mathf.Abs(junction);
                        for (int k = 0; k < _n; k++)
                        {
                            if (_bankOf[k] != b)
                                continue;
                            Pipe h = _headers[k];
                            float valveOut = ValveReflect * h.AtStart + _src[k] * (1f + flowNoise);
                            h.Write(valveOut, junction - h.AtEnd);
                        }
                        float into = junction - fromPipe;
                        if (turbo)
                        {
                            _turbineLp[b] += (into - _turbineLp[b]) * turbineCut;
                            into = Mathf.Lerp(into, _turbineLp[b], 0.5f) * turbineGain;
                        }
                        _toPipe[b] = into + pop * 0.5f;
                        if (_tail == null)
                        {
                            float back = reflect * pipe.AtEnd;
                            radiated += transmit * pipe.AtEnd;
                            pipe.Write(_toPipe[b], back);
                        }
                    }
                    if (_tail != null)
                    {
                        // the Y-pipe: both banks' legs into the one tail pipe
                        Pipe tail = _tail;
                        tail.Read();
                        float sumY = aTail * tail.AtStart;
                        for (int b = 0; b < _banks; b++)
                            sumY += _bankPipe[b].AtEnd;
                        float y = 2f * sumY / (_banks + aTail);
                        for (int b = 0; b < _banks; b++)
                            _bankPipe[b].Write(_toPipe[b], y - _bankPipe[b].AtEnd);
                        float back = reflect * tail.AtEnd;
                        radiated += transmit * tail.AtEnd;
                        tail.Write(y - tail.AtStart, back);
                    }

                    // the silencer, then the tailpipe radiating (less bass than the pipe holds)
                    float exhaust = _silencer2.Process(_silencer1.Process(radiated));
                    _radLp += (exhaust - _radLp) * radCut;
                    exhaust -= 0.55f * _radLp;

                    // the intake: gulps through the plenum and snorkel, plus the rush of air
                    float intake = 0f;
                    if (intakeFlow > 0.0005f)
                    {
                        float gulp = _intakeSum * 0.5f;
                        intake = intakeFlow * (0.6f * _plenum.Process(gulp) + 0.35f * _snorkel.Process(gulp) +
                                               0.25f * revs * _intakeNoise.Process(Noise()));
                    }

                    // valvetrain: a tick each firing
                    float mech = 0f;
                    if (tickGain > 0f)
                    {
                        mech = tickGain * _tickEnv * _tick.Process(Noise());
                        _tickEnv *= decayTick;
                    }

                    float engine = (exhaust * 0.9f + intake) * EngineGain + mech;

                    // forced induction
                    float extra = 0f;
                    if (whistleGain > 0.0001f)
                    {
                        _whistlePhase += whistleHz * dt;
                        if (_whistlePhase > 1.0)
                            _whistlePhase -= 1.0;
                        float tone = _whistle.Process(Noise()) * 2.5f + 0.25f * Mathf.Sin(2f * Mathf.PI * (float)_whistlePhase);
                        extra += 0.04f * whistleGain * tone + whooshGain * _whoosh.Process(Noise());
                    }
                    if (whineGain > 0.0001f)
                    {
                        _whinePhase += _v.whinePerRpm * _rpm * dt;
                        if (_whinePhase > 1.0)
                            _whinePhase -= 1.0;
                        float ph = 2f * Mathf.PI * (float)_whinePhase;
                        extra += whineGain * (Mathf.Sin(ph) + 0.35f * Mathf.Sin(2f * ph) + 0.12f * Mathf.Sin(3f * ph)) * (1f + 0.15f * Noise());
                    }
                    if (gearGain > 0.0001f)
                    {
                        _gearPhase += _rpm / 60f * 23f * dt;   // a 23-tooth input gear
                        if (_gearPhase > 1.0)
                            _gearPhase -= 1.0;
                        extra += gearGain * Mathf.Sin(2f * Mathf.PI * (float)_gearPhase);
                    }
                    if (_blowEnv > 0.001f)
                    {
                        _flutterT += dt;
                        float chatter = 1f;
                        if (_v.flutter > 0f)
                        {
                            // the compressor surging: chu-tu-tu, slowing as it winds down
                            float surge = Mathf.Lerp(16f, 7f, Mathf.Clamp01(_flutterT / 0.4f));
                            chatter = 1f - _v.flutter * 0.85f * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * surge * _flutterT));
                        }
                        extra += 0.3f * _v.blowOff * _blowEnv * chatter * _blowBp.Process(Noise());
                        _blowEnv *= decayBlow;
                    }
                    else
                    {
                        _blowEnv = 0f;
                    }
                    if (_clunkEnv > 0.001f)
                    {
                        _clunkPhase += clunkHz * dt;
                        extra += shiftGain * (0.12f * _clunkEnv * Mathf.Sin(2f * Mathf.PI * (float)_clunkPhase) + 0.08f * _clickEnv * Noise());
                        _clunkEnv *= decayClunk;
                        _clickEnv *= decayClick;
                    }
                    else
                    {
                        _clunkEnv = 0f;
                    }

                    // tyres, road and wind
                    float noise = Noise();
                    float tyres = 0f;
                    _squealSmooth += (targetSqueal - _squealSmooth) * 0.002f;
                    if (_squealSmooth > 0.003f)
                    {
                        // stick-slip: a tone that wanders a little, and flutters
                        _sqWobble += (Noise() - _sqWobble) * 0.0015f;
                        _sqAm += (Noise() - _sqAm) * 0.004f;
                        if ((++_retune & 31) == 0)
                        {
                            float f = (820f + 220f * sq) * (1f + 0.25f * _sqWobble);
                            _sq1.Bandpass(f, 40f, irate);
                            _sq2.Bandpass(f * 2.02f, 30f, irate);
                        }
                        tyres += _squealSmooth * (1f + 0.6f * _sqAm) * (1.1f * _sq1.Process(noise) + 0.45f * _sq2.Process(noise)) * 3f;
                    }
                    if (scrubGain > 0.0005f)
                        tyres += scrubGain * _scrubBp.Process(noise);
                    _rollLp += (noise - _rollLp) * rollCut;
                    _windLp += (Noise() - _windLp) * windCut;
                    tyres += rollGain * _rollLp * 2.5f + windGain * _windLp * 2f;
                    _scrapeSmooth += (targetScrape - _scrapeSmooth) * 0.002f;
                    if (_scrapeSmooth > 0.002f)
                        tyres += 0.3f * _scrapeSmooth * _scrapeBp.Process(noise) * (1f + 0.8f * Noise());
                    if (_hitEnv > 0.001f)
                    {
                        _hitLp += (noise - _hitLp) * 0.08f;
                        tyres += _hitEnv * (0.9f * _hitLp + 0.25f * (_hit1.Process(noise) + _hit2.Process(noise)));
                        _hitEnv *= decayHit;
                    }
                    else
                    {
                        _hitEnv = 0f;
                    }

                    float mix = (engine + extra) * _v.volume + tyres;

                    // to the listener: as late as the sound takes to get there (the
                    // delay changing is the Doppler shift), and duller with distance
                    _delay[_write] = mix;
                    float lag = _distance / AirSoundSpeed * irate;
                    float readAt = _write - lag;
                    int r0 = Mathf.FloorToInt(readAt);
                    float frac = readAt - r0;
                    float heard = _delay[r0 & DelayMask] * (1f - frac) + _delay[(r0 + 1) & DelayMask] * frac;
                    _write = (_write + 1) & DelayMask;
                    _airLp += (heard - _airLp) * airCut;

                    // DC block and a soft limit
                    _dcY = _airLp - _dcX + 0.9985f * _dcY;
                    _dcX = _airLp;
                    _lastOut = _out;
                    _out = Soft(_dcY);
                }
                // back up to the output rate: halfway between the last two, then the latest
                float o = factor == 2 && _phase == 0 ? 0.5f * (_lastOut + _out) : _out;
                for (int ch = 0; ch < channels; ch++)
                    data[i + ch] *= o;
                _phase = (_phase + 1) % factor;
            }
            _rpm = rpmTo;
            _distance = distTo;
        }

        /// <summary>
        /// The car has been out of earshot: forget what was in flight to the
        /// listener, so it isn't heard late when it comes back.
        /// </summary>
        public void Silence()
        {
            Array.Clear(_delay, 0, _delay.Length);
            _distance = -1f;
            _airLp = 0f;
        }

        /// <summary>How hard this cylinder fires this time round.</summary>
        float Firing(int k, bool limiter, float idleness)
        {
            float a;
            float spread;
            if (limiter && Uniform() < 0.5f)
            {
                a = 0.03f;   // the limiter cut its fuel
                spread = 0.3f;
            }
            else if (_overrun)
            {
                // throttle shut above idle: thin, ragged pulses, the odd one missing: the burble
                a = 0.07f + 0.05f * Uniform();
                if (Uniform() < 0.12f + 0.2f * _v.lope)
                    a *= 0.25f;
                spread = 0.35f;
            }
            else
            {
                a = 0.2f + 0.8f * Mathf.Pow(Mathf.Max(_load, 0f), 0.8f) + 0.12f * _throttle;
                spread = 0.04f + 0.06f * idleness + _v.lope * 0.16f * idleness;
            }
            return a * _cylGain[k] * Mathf.Max(0.05f, 1f + spread * Gauss());
        }

        static float Soft(float x)
        {
            if (x > 1.5f)
                return 1f;
            if (x < -1.5f)
                return -1f;
            return x - x * x * x * (4f / 27f);
        }

        /// <summary>
        /// A length of pipe: two delay lines, one each way, losing a little and
        /// some of its top end on the way along.
        /// </summary>
        sealed class Pipe
        {
            readonly float[] _fwd;
            readonly float[] _back;
            readonly int _len;
            readonly float _cut;
            readonly float _gain;
            int _i;
            float _lpF, _lpB;
            /// <summary>The waves arriving at the far end and at the near end this sample (after <see cref="Read"/>).</summary>
            public float AtEnd, AtStart;

            public Pipe(float metres, int rate, float lossHz, float gain)
            {
                _len = Math.Max(2, (int)Math.Round(metres / GasSoundSpeed * rate));
                _fwd = new float[_len];
                _back = new float[_len];
                _cut = 1f - Mathf.Exp(-2f * Mathf.PI * lossHz / rate);
                _gain = gain;
            }

            public void Read()
            {
                _lpF += (_fwd[_i] - _lpF) * _cut;
                _lpB += (_back[_i] - _lpB) * _cut;
                AtEnd = _lpF * _gain;
                AtStart = _lpB * _gain;
            }

            /// <summary>The waves leaving the near end (going along) and the far end (coming back).</summary>
            public void Write(float fromStart, float fromEnd)
            {
                _fwd[_i] = fromStart;
                _back[_i] = fromEnd;
                if (++_i == _len)
                    _i = 0;
            }
        }

        /// <summary>RBJ biquads, direct form 1.</summary>
        struct Biquad
        {
            float _b0, _b1, _b2, _a1, _a2;
            float _x1, _x2, _y1, _y2;

            /// <summary>Band-pass, 0 dB at the peak.</summary>
            public void Bandpass(float hz, float q, int rate)
            {
                float w0 = 2f * Mathf.PI * Mathf.Clamp(hz, 20f, rate * 0.45f) / rate;
                float alpha = Mathf.Sin(w0) / (2f * q);
                float a0 = 1f + alpha;
                _b0 = alpha / a0;
                _b1 = 0f;
                _b2 = -alpha / a0;
                _a1 = -2f * Mathf.Cos(w0) / a0;
                _a2 = (1f - alpha) / a0;
            }

            public void Lowpass(float hz, float q, int rate)
            {
                float w0 = 2f * Mathf.PI * Mathf.Clamp(hz, 20f, rate * 0.45f) / rate;
                float alpha = Mathf.Sin(w0) / (2f * q);
                float cos = Mathf.Cos(w0);
                float a0 = 1f + alpha;
                _b0 = (1f - cos) * 0.5f / a0;
                _b1 = (1f - cos) / a0;
                _b2 = _b0;
                _a1 = -2f * cos / a0;
                _a2 = (1f - alpha) / a0;
            }

            public float Process(float x)
            {
                float y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
                _x2 = _x1;
                _x1 = x;
                _y2 = _y1;
                _y1 = y;
                return y;
            }
        }
    }
}
