using System.Collections.Generic;
using NukeCity.Audio;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Editor
{
    /// <summary>
    /// One car of the pool, as designed (GDDs/Car Pool.md). CarBuilder turns it
    /// into a prefab: the physics numbers that depend on the model (centre of
    /// mass, inertia, springs, brakes) are worked out from these and from the
    /// model's real size.
    /// </summary>
    public class CarSpec
    {
        public string id, name, blurb, sizedAfter, layoutText, engineText;
        public int powerHp;

        // chassis
        public float mass = 1200f;
        public float frontWeight = 0.55f;        // share of the weight on the front axle
        public float cgHeight = 0.36f;           // centre of mass height, share of the car's height
        public float yawInertia = 1f;            // 1 = mass spread like a front-engined car; less for mid-engined

        // suspension: ride frequencies (Hz), damping ratios, travel (m), roll bars as a share of the axle's springs
        public float freqFront = 1.5f, freqRear = 1.75f;
        public float dampBump = 0.28f, dampRebound = 0.45f;
        public float travelUp = 0.10f, travelDown = 0.10f;
        public float rollBarFront = 0.44f, rollBarRear = 0.25f;

        // tyres
        public Tyre front = new Tyre(), rear = new Tyre();

        // steering
        public float maxSteer = 32f, highSpeedSteer = 7f, steerFalloff = 45f, steerRate;

        // drivetrain
        public Vehicle.Drive drive = Vehicle.Drive.Rear;
        public float frontShare = 0.5f;
        public Vehicle.Differential diffFront = Open(), diffRear = Open(), diffCentre = Open();

        // engine
        public Vector2[] torque;
        public float idle = 900f, redline = 6800f, limiter = 7000f, launch = 3200f;
        public float engineBraking = 0.004f, engineInertia = 0.15f;
        public Vehicle.Induction induction = Vehicle.Induction.Natural;
        public float spoolStart = 2000f, fullBoost = 3000f, spoolTime = 0.4f, offBoost = 0.6f;

        // gearbox
        public float[] ratios;
        public float finalDrive = 4f, shiftTime = 0.22f, efficiency = 0.88f, reverseRatio = 3.3f;
        public float upshiftBelowRedline = 150f;

        // brakes (g they could pull with perfect tyres, front share), traction control
        public float brakeG = 1.35f, brakeBias = 0.62f, tractionSlip = 0.12f;
        public float stabilityAngle = 6f;        // deg the rears may slide wider than the fronts under power

        // aero, N per (m/s)²
        public float drag = 0.4f, downforceFront, downforceRear;

        // the cabin's collision box: length and centre as shares of the car's length
        public float cabinLength = 0.5f, cabinCentre = -0.05f;

        public EngineVoice voice = new EngineVoice();

        public static Vehicle.Differential Open() => new Vehicle.Differential { type = Vehicle.DiffType.Open };

        public static Vehicle.Differential Clutch(float preload, float power, float coast) =>
            new Vehicle.Differential { type = Vehicle.DiffType.Clutch, preload = preload, powerLock = power, coastLock = coast };

        public static Vehicle.Differential Viscous(float perRadPerSecond) =>
            new Vehicle.Differential { type = Vehicle.DiffType.Viscous, viscous = perRadPerSecond };
    }

    public class Tyre
    {
        public float grip = 1.1f;          // peak friction
        public float latB = 14f, latC = 1.4f, longB = 11f, longC = 1.6f;
        public float loadSensitivity = 0.08f;
    }

    /// <summary>The six cars (the Ekun S is left out for now). Figures from GDDs/Car Pool.md.</summary>
    public static class CarSpecs
    {
        static Vector2 P(float rpm, float nm) => new Vector2(rpm, nm);

        public static readonly List<CarSpec> All = new List<CarSpec>
        {
            new CarSpec
            {
                id = "NukeHatch", name = "Nuke Hatch",
                blurb = "The beginner's car. Forgiving: it pushes wide when overdriven, and lifting off tucks the nose in.",
                sizedAfter = "MINI John Cooper Works GP", layoutText = "Front engine, front-wheel drive",
                engineText = "2.0 turbo 4-cylinder", powerHp = 200,
                mass = 1180f, frontWeight = 0.61f, cgHeight = 0.36f,
                freqFront = 1.5f, freqRear = 1.76f, rollBarFront = 0.32f, rollBarRear = 0.55f,
                front = new Tyre { grip = 1.10f }, rear = new Tyre { grip = 1.10f },
                drive = Vehicle.Drive.Front,
                torque = new[] { P(1000, 150), P(1800, 280), P(5000, 280), P(6200, 240), P(6800, 205) },
                idle = 850f, redline = 6500f, limiter = 6800f, launch = 3500f, engineInertia = 0.13f,
                induction = Vehicle.Induction.Turbo, spoolStart = 1500f, fullBoost = 2200f, spoolTime = 0.3f, offBoost = 0.6f,
                ratios = new[] { 3.46f, 2.05f, 1.40f, 1.08f, 0.86f, 0.70f }, finalDrive = 3.9f, shiftTime = 0.22f,
                drag = 0.40f, downforceFront = 0.05f, downforceRear = 0.07f,
                cabinLength = 0.62f, cabinCentre = -0.06f,
                voice = new EngineVoice
                {
                    // a 4-2-1 header into a sporty back box; the JCW-style pops on the overrun
                    layout = EngineLayout.Inline4, headerLength = 0.55f, pipeLength = 2.4f, silencerHz = 1600f, silencerReflect = 0.55f,
                    rasp = 0.35f, drive = 0.25f, lope = 0.05f, intake = 0.25f, intakeHz = 420f, mechanical = 0.25f,
                    turbo = 0.35f, turboLowHz = 2800f, turboHighHz = 7000f, blowOff = 0.5f, crackle = 0.35f, shift = ShiftType.Manual, volume = 1.4f,
                },
            },
            new CarSpec
            {
                id = "LagoonRay", name = "Lagoon Ray",
                blurb = "The drift car. A big naturally aspirated V8, narrow tyres and a short wheelbase: it slides early and holds a slide. Highest top speed, but light at the front when flat out.",
                sizedAfter = "Chevrolet Corvette Sting Ray (C2, 1967)", layoutText = "Front engine, rear-wheel drive",
                engineText = "7.0 V8", powerHp = 550,
                mass = 1500f, frontWeight = 0.51f, cgHeight = 0.40f,
                freqFront = 1.35f, freqRear = 1.5f, travelUp = 0.12f, travelDown = 0.12f, rollBarFront = 0.5f, rollBarRear = 0.18f,
                // Fat rears, stiffer than the fronts: it slides when it's thrown
                // or provoked, but runs straight under power.
                front = new Tyre { grip = 0.98f, latB = 11f, latC = 1.35f, longB = 10f, longC = 1.5f },
                rear = new Tyre { grip = 1.0f, latB = 13f, latC = 1.35f, longB = 10f, longC = 1.5f },
                maxSteer = 30f, highSpeedSteer = 6f, steerRate = 5f,
                drive = Vehicle.Drive.Rear, diffRear = CarSpec.Clutch(120f, 0.35f, 0.15f),
                torque = new[] { P(800, 400), P(1500, 480), P(2500, 560), P(3500, 615), P(4600, 640), P(5500, 625), P(6400, 612), P(7000, 540) },
                idle = 750f, redline = 6800f, limiter = 7000f, launch = 2000f, engineInertia = 0.30f, engineBraking = 0.006f,
                ratios = new[] { 2.20f, 1.64f, 1.28f, 1.00f }, finalDrive = 3.55f, shiftTime = 0.30f, efficiency = 0.85f,
                brakeG = 1.25f, brakeBias = 0.60f, tractionSlip = 0.08f, stabilityAngle = 5f,
                drag = 0.48f, downforceFront = -0.08f, downforceRear = -0.02f,
                cabinLength = 0.42f, cabinCentre = -0.10f,
                voice = new EngineVoice
                {
                    // the L88's side pipes: short, barely silenced, one per bank, so each bank's uneven firing burbles;
                    // a big solid-lifter cam (lumpy idle, ticking valvetrain) and a four-barrel carb's roar
                    layout = EngineLayout.V8CrossPlane, headerLength = 0.75f, pipeLength = 1.6f, dualExhaust = true, silencerHz = 2200f, silencerReflect = 0.5f,
                    rasp = 0.35f, drive = 0.55f, lope = 0.55f, intake = 0.5f, intakeHz = 260f, mechanical = 0.35f,
                    crackle = 0.4f, shift = ShiftType.Manual, volume = 0.95f,
                },
            },
            new CarSpec
            {
                id = "HarmattanT2", name = "Harmattan T2",
                blurb = "The rocket. A mid-mounted twin-turbo V6 and all-wheel drive: the quickest off the line and out of slow corners, planted and hard to unsettle.",
                sizedAfter = "Citroën SM", layoutText = "Mid engine, all-wheel drive",
                engineText = "3.0 twin-turbo V6", powerHp = 400,
                mass = 1250f, frontWeight = 0.42f, cgHeight = 0.36f, yawInertia = 0.85f,
                freqFront = 1.8f, freqRear = 2.0f, travelUp = 0.09f, travelDown = 0.10f, rollBarFront = 0.45f, rollBarRear = 0.3f,
                front = new Tyre { grip = 1.12f }, rear = new Tyre { grip = 1.15f },
                drive = Vehicle.Drive.All, frontShare = 0.35f, diffCentre = CarSpec.Viscous(40f),
                diffFront = CarSpec.Clutch(60f, 0.25f, 0.1f), diffRear = CarSpec.Clutch(60f, 0.25f, 0.1f),
                torque = new[] { P(1000, 330), P(2000, 450), P(3000, 560), P(5500, 560), P(6800, 420), P(7400, 360) },
                idle = 900f, redline = 7200f, limiter = 7400f, launch = 4500f, engineInertia = 0.16f,
                induction = Vehicle.Induction.Turbo, spoolStart = 2000f, fullBoost = 3000f, spoolTime = 0.25f, offBoost = 0.55f,
                ratios = new[] { 3.30f, 2.13f, 1.55f, 1.21f, 0.98f, 0.82f }, finalDrive = 4.2f, shiftTime = 0.12f,
                brakeBias = 0.55f,
                drag = 0.44f, downforceFront = 0.08f, downforceRear = 0.12f,
                cabinLength = 0.5f, cabinCentre = 0f,
                voice = new EngineVoice
                {
                    // short headers, a turbo per bank, the banks joined behind; a straight-cut sequential box
                    layout = EngineLayout.V6, headerLength = 0.5f, pipeLength = 1.8f, silencerHz = 1800f, silencerReflect = 0.5f,
                    rasp = 0.4f, drive = 0.35f, lope = 0.08f, intake = 0.2f, intakeHz = 380f, mechanical = 0.25f, gearWhine = 0.5f,
                    turbo = 0.55f, turboLowHz = 3500f, turboHighHz = 9000f, blowOff = 0.8f, flutter = 0.8f, crackle = 0.35f, shift = ShiftType.Sequential, volume = 1.6f,
                },
            },
            new CarSpec
            {
                id = "IkoyiGT", name = "Ikoyi GT",
                blurb = "The heavyweight. A supercharged V8: instant torque and huge grip, but heavy into corners and long to stop. Rock-steady at top speed.",
                sizedAfter = "LADA 2107", layoutText = "Front engine, rear-wheel drive",
                engineText = "5.0 supercharged V8", powerHp = 430,
                mass = 1700f, frontWeight = 0.52f, cgHeight = 0.36f, yawInertia = 1.05f,
                freqFront = 1.5f, freqRear = 1.6f, rollBarFront = 0.5f, rollBarRear = 0.3f,
                front = new Tyre { grip = 1.15f, latB = 15f }, rear = new Tyre { grip = 1.17f, latB = 15f },
                maxSteer = 32f, highSpeedSteer = 6.5f,
                drive = Vehicle.Drive.Rear, diffRear = CarSpec.Clutch(100f, 0.4f, 0.2f),
                torque = new[] { P(800, 380), P(1500, 480), P(2500, 580), P(5000, 580), P(6500, 471), P(7000, 430) },
                idle = 700f, redline = 6800f, limiter = 7000f, launch = 2500f, engineInertia = 0.24f, engineBraking = 0.005f,
                induction = Vehicle.Induction.Supercharger,
                ratios = new[] { 4.71f, 3.14f, 2.11f, 1.67f, 1.29f, 1.00f, 0.84f, 0.67f }, finalDrive = 3.15f, shiftTime = 0.15f, efficiency = 0.86f,
                brakeG = 1.3f, brakeBias = 0.62f,
                drag = 0.52f, downforceFront = 0.06f, downforceRear = 0.10f,
                cabinLength = 0.52f, cabinCentre = -0.04f,
                voice = new EngineVoice
                {
                    // long dual pipes to big silencers (a deep, booming GT), a burbling V8 under a supercharger's whine
                    layout = EngineLayout.V8CrossPlane, headerLength = 0.8f, pipeLength = 3.2f, dualExhaust = true, silencerHz = 1200f, silencerReflect = 0.65f,
                    rasp = 0.2f, drive = 0.45f, lope = 0.2f, intake = 0.2f, intakeHz = 300f, mechanical = 0.15f,
                    supercharger = 0.5f, whinePerRpm = 0.32f, crackle = 0.3f, shift = ShiftType.Automatic, volume = 1f,
                },
            },
            new CarSpec
            {
                id = "SurulereTurbo", name = "Surulere Turbo",
                blurb = "The rough-road car. Soft, long-travel suspension shrugs off bumps and kerbs; one big turbo means a lag, then a surge. Pushes wide into corners.",
                sizedAfter = "Plymouth Barracuda (1970)", layoutText = "Front engine, all-wheel drive",
                engineText = "2.0 turbo 4-cylinder", powerHp = 390,
                mass = 1390f, frontWeight = 0.60f, cgHeight = 0.40f,
                freqFront = 1.25f, freqRear = 1.35f, dampBump = 0.3f, dampRebound = 0.5f, travelUp = 0.16f, travelDown = 0.16f,
                rollBarFront = 0.35f, rollBarRear = 0.2f,
                front = new Tyre { grip = 1.05f, latB = 12f, latC = 1.35f }, rear = new Tyre { grip = 1.05f, latB = 12f, latC = 1.35f },
                drive = Vehicle.Drive.All, frontShare = 0.45f, diffCentre = CarSpec.Viscous(30f), diffRear = CarSpec.Clutch(50f, 0.3f, 0.15f),
                torque = new[] { P(1000, 200), P(2000, 290), P(3000, 430), P(4000, 500), P(5500, 480), P(6500, 430), P(7200, 370) },
                idle = 900f, redline = 7000f, limiter = 7200f, launch = 4200f, engineInertia = 0.15f,
                induction = Vehicle.Induction.Turbo, spoolStart = 2500f, fullBoost = 3600f, spoolTime = 0.6f, offBoost = 0.5f,
                ratios = new[] { 3.08f, 1.95f, 1.37f, 1.03f, 0.80f }, finalDrive = 4.44f, shiftTime = 0.25f, efficiency = 0.85f,
                brakeBias = 0.64f,
                drag = 0.46f, downforceFront = 0.06f, downforceRear = 0.12f,
                cabinLength = 0.46f, cabinCentre = -0.05f,
                voice = new EngineVoice
                {
                    // a big-bore rally exhaust behind one big turbo: whoosh, a loud blow-off, anti-lag-style crackle
                    layout = EngineLayout.Inline4, headerLength = 0.6f, pipeLength = 2.8f, silencerHz = 2000f, silencerReflect = 0.5f,
                    rasp = 0.5f, drive = 0.35f, lope = 0.08f, intake = 0.15f, intakeHz = 400f, mechanical = 0.25f, gearWhine = 0.25f,
                    turbo = 0.65f, turboLowHz = 2200f, turboHighHz = 6500f, blowOff = 1f, flutter = 0.4f, crackle = 0.55f, shift = ShiftType.Manual, volume = 1.4f,
                },
            },
            new CarSpec
            {
                id = "OkadaR9", name = "Okada R9",
                blurb = "The scalpel. A featherweight with a 9,400 rpm V6 and all-wheel drive: it lives above 6,500 rpm, brakes latest, and wins on fast, flowing streets.",
                sizedAfter = "Aston Martin Vantage (2018)", layoutText = "Front-mid engine, all-wheel drive",
                engineText = "3.0 V6, 9,400 rpm", powerHp = 380,
                mass = 1050f, frontWeight = 0.48f, cgHeight = 0.33f, yawInertia = 0.92f,
                freqFront = 2.2f, freqRear = 2.4f, travelUp = 0.07f, travelDown = 0.08f, rollBarFront = 0.5f, rollBarRear = 0.35f,
                front = new Tyre { grip = 1.22f, latB = 18f, latC = 1.6f, longB = 13f, longC = 1.65f },
                rear = new Tyre { grip = 1.22f, latB = 18f, latC = 1.6f, longB = 13f, longC = 1.65f },
                maxSteer = 34f, highSpeedSteer = 8f,
                drive = Vehicle.Drive.All, frontShare = 0.25f, diffCentre = CarSpec.Clutch(0f, 0.5f, 0.1f), diffRear = CarSpec.Clutch(80f, 0.3f, 0.12f),
                torque = new[] { P(1000, 180), P(3000, 240), P(5000, 290), P(7000, 330), P(8800, 308), P(9400, 270) },
                idle = 1100f, redline = 9200f, limiter = 9400f, launch = 5500f, engineInertia = 0.09f, engineBraking = 0.003f,
                ratios = new[] { 2.92f, 2.18f, 1.73f, 1.42f, 1.20f, 1.04f }, finalDrive = 3.9f, shiftTime = 0.08f, efficiency = 0.9f,
                brakeG = 1.45f, brakeBias = 0.58f,
                drag = 0.55f, downforceFront = 0.16f, downforceRear = 0.22f,
                cabinLength = 0.42f, cabinCentre = -0.08f,
                voice = new EngineVoice
                {
                    // short equal-length headers into a straight-through race pipe, individual throttle bodies: a 9,400 rpm scream
                    layout = EngineLayout.V6, headerLength = 0.42f, pipeLength = 2.0f, silencerHz = 3500f, silencerReflect = 0.45f,
                    rasp = 0.45f, drive = 0.3f, lope = 0.03f, intake = 0.6f, intakeHz = 480f, mechanical = 0.3f, gearWhine = 0.6f,
                    crackle = 0.35f, shift = ShiftType.Sequential, volume = 1f,
                },
            },
        };
    }
}
