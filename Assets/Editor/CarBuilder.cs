using System.IO;
using NukeCity.Audio;
using NukeCity.Vehicles;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace NukeCity.Editor
{
    /// <summary>
    /// Builds a prefab for every car in <see cref="CarSpecs"/> from its model
    /// (Assets/Models/Cars/&lt;Id&gt;/&lt;Id&gt;.glb, made by blender/prepare_cars.py),
    /// and the catalog the menu and the races choose from.
    ///
    /// On each prefab: the Rigidbody, the Vehicle with the spec's numbers and the
    /// ones worked out from the model (centre of mass, inertia, springs, brakes,
    /// tyre loads), two box colliders sized from the body, and the CarAudio
    /// voice. The model keeps the materials glTFast made from it.
    ///
    /// glTF faces +Z and is right-handed; glTFast mirrors X to bring it into
    /// Unity, which leaves these cars (modelled facing glTF -Z) facing -Z. The
    /// Model child's 180° turn puts the nose on +Z and the left wheels on -X.
    /// </summary>
    public static class CarBuilder
    {
        public const string PrefabDir = "Assets/Prefabs/Cars";
        /// <summary>The default car: the scenes' and the tests'.</summary>
        public const string PrefabPath = PrefabDir + "/" + CarCatalog.DefaultId + ".prefab";
        public const string CatalogPath = PrefabDir + "/Cars.asset";
        const string ModelDir = "Assets/Models/Cars";
        const string PictureDir = "Assets/UI/Menu/Cars";
        const string BodyMaterialPath = "Assets/Physics/CarBody.physicMaterial";

        [MenuItem("Nuke City/Build Car Prefabs")]
        public static void Build()
        {
            Directory.CreateDirectory(PrefabDir);
            Directory.CreateDirectory("Assets/Physics");
            var catalog = AssetDatabase.LoadAssetAtPath<CarCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<CarCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.cars.Clear();
            foreach (CarSpec spec in CarSpecs.All)
            {
                CarCatalog.Entry entry = BuildCar(spec);
                if (entry != null)
                    catalog.cars.Add(entry);
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CarBuilder] {catalog.cars.Count} cars in {CatalogPath}");
        }

        static CarCatalog.Entry BuildCar(CarSpec spec)
        {
            string modelPath = $"{ModelDir}/{spec.id}/{spec.id}.glb";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
            {
                Debug.LogError("[CarBuilder] Missing " + modelPath);
                return null;
            }

            var root = new GameObject(spec.id) { layer = Layers.Vehicles };
            try
            {
                var body = root.AddComponent<Rigidbody>();
                body.mass = spec.mass;
                var car = root.AddComponent<Vehicle>();
                car.carId = spec.id;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
                instance.name = "Model";
                instance.transform.SetParent(root.transform, false);
                instance.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                SetLayerRecursively(instance, Layers.Vehicles);
                CarMaterials.Apply(instance, $"{ModelDir}/{spec.id}/Materials");
                foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>())
                    renderer.shadowCastingMode = ShadowCastingMode.On;

                // the model's real size, in the car's own space (the root sits at the origin)
                Bounds b = BodyBounds(instance);
                float radiusFront = WheelRadius(instance, "Wheel_FL");
                float radiusRear = WheelRadius(instance, "Wheel_RL");
                float frontZ = WheelZ(instance, "Wheel_FL");
                float rearZ = WheelZ(instance, "Wheel_RL");
                float wheelbase = frontZ - rearZ;
                float length = b.size.z, width = b.size.x, height = b.max.y;

                Configure(car, spec, length, width, height, frontZ, rearZ, wheelbase, radiusFront, radiusRear);

                PhysicsMaterial panels = BodyMaterial();
                float bottom = Mathf.Max(0.28f, 0.9f * Mathf.Min(radiusFront, radiusRear));
                float belt = 0.6f * height;
                AddBox(root, "LowerBody", new Vector3(0f, (bottom + belt) * 0.5f, b.center.z),
                    new Vector3(0.96f * width, belt - bottom, 0.97f * length), panels);
                float roof = 0.97f * height;
                AddBox(root, "Cabin", new Vector3(0f, (belt + roof) * 0.5f, b.center.z + spec.cabinCentre * length),
                    new Vector3(0.8f * width, roof - belt, spec.cabinLength * length), panels);

                var source = root.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 1f;
                var audio = root.AddComponent<CarAudio>();
                audio.voice = spec.voice;

                string path = $"{PrefabDir}/{spec.id}.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                float top = TopSpeed(spec, spec.drive == Vehicle.Drive.Front ? radiusFront : radiusRear);
                Debug.Log($"[CarBuilder] {spec.name}: {length:F2} x {width:F2} x {height:F2} m, wheelbase {wheelbase:F2} m, " +
                          $"wheels {2 * radiusFront:F2}/{2 * radiusRear:F2} m, {spec.mass:F0} kg, top speed about {top * 3.6f:F0} km/h");
                return new CarCatalog.Entry
                {
                    id = spec.id,
                    displayName = spec.name,
                    prefab = prefab,
                    blurb = spec.blurb,
                    layout = spec.layoutText,
                    engine = spec.engineText,
                    powerHp = spec.powerHp,
                    weightKg = Mathf.RoundToInt(spec.mass),
                    topSpeedKmh = Mathf.RoundToInt(top * 3.6f / 5f) * 5,
                    sizedAfter = spec.sizedAfter,
                    // rendered in Blender (blender/car_pictures.py)
                    picture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PictureDir}/{spec.id}.png"),
                };
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>The spec's numbers on the Vehicle, plus the ones that come from the model.</summary>
        static void Configure(Vehicle car, CarSpec s, float length, float width, float height,
            float frontZ, float rearZ, float wheelbase, float radiusFront, float radiusRear)
        {
            float m = s.mass;
            car.centreOfMass = new Vector3(0f, s.cgHeight * height, rearZ + s.frontWeight * wheelbase);
            car.bodyInertia = new Vector3(
                0.74f * m * (length * length + height * height) / 12f,
                0.77f * m * (length * length + width * width) / 12f * s.yawInertia,
                0.63f * m * (width * width + height * height) / 12f);

            // springs from ride frequency, dampers from damping ratio, roll bars from the springs
            float cornerFront = m * s.frontWeight * 0.5f;
            float cornerRear = m * (1f - s.frontWeight) * 0.5f;
            car.springFront = cornerFront * Sq(2f * Mathf.PI * s.freqFront);
            car.springRear = cornerRear * Sq(2f * Mathf.PI * s.freqRear);
            float critFront = 2f * Mathf.Sqrt(car.springFront * cornerFront);
            float critRear = 2f * Mathf.Sqrt(car.springRear * cornerRear);
            car.bumpFront = s.dampBump * critFront;
            car.reboundFront = s.dampRebound * critFront;
            car.bumpRear = s.dampBump * critRear;
            car.reboundRear = s.dampRebound * critRear;
            car.antiRollFront = s.rollBarFront * car.springFront;
            car.antiRollRear = s.rollBarRear * car.springRear;
            car.travelUp = s.travelUp;
            // The springs push from full droop, so at rest they're squeezed by
            // g/ω². Droop that far below the modelled wheel position and the car
            // sits at the ride height it was modelled at.
            float staticFront = 9.81f / Sq(2f * Mathf.PI * s.freqFront);
            float staticRear = 9.81f / Sq(2f * Mathf.PI * s.freqRear);
            car.travelDown = s.frontWeight * staticFront + (1f - s.frontWeight) * staticRear;

            float corner = m * 9.81f * 0.25f;
            car.tireFront = Tire(s.front, corner);
            car.tireRear = Tire(s.rear, corner);
            float r = 0.5f * (radiusFront + radiusRear);
            car.wheelInertia = 1.1f * Sq(r / 0.33f);
            car.drivenWheelInertia = car.wheelInertia + 0.25f;

            car.maxSteerDeg = s.maxSteer;
            car.highSpeedSteerDeg = s.highSpeedSteer;
            car.steerFalloffSpeed = s.steerFalloff;
            car.steerRate = s.steerRate;

            car.drive = s.drive;
            car.frontTorqueShare = s.frontShare;
            car.diffFront = s.diffFront;
            car.diffRear = s.diffRear;
            car.diffCentre = s.diffCentre;
            car.torqueCurve = s.torque;
            car.idleRpm = s.idle;
            car.redlineRpm = s.redline;
            car.limiterRpm = s.limiter;
            car.launchRpm = s.launch;
            car.engineBraking = s.engineBraking;
            car.engineInertia = s.engineInertia;
            car.induction = s.induction;
            car.spoolStartRpm = s.spoolStart;
            car.fullBoostRpm = s.fullBoost;
            car.spoolTime = s.spoolTime;
            car.offBoostTorque = s.offBoost;

            car.gearRatios = s.ratios;
            car.finalDrive = s.finalDrive;
            car.reverseRatio = s.reverseRatio;
            car.efficiency = s.efficiency;
            car.shiftTime = s.shiftTime;
            car.upshiftRpm = s.redline - s.upshiftBelowRedline;

            // brakes: the torque that would stop the car at brakeG, split by the bias
            float stop = m * 9.81f * s.brakeG;
            car.brakeTorqueFront = stop * s.brakeBias * 0.5f * radiusFront;
            car.brakeTorqueRear = stop * (1f - s.brakeBias) * 0.5f * radiusRear;
            car.handbrakeTorque = 2200f * (m / 1180f) * (radiusRear / 0.33f);
            car.tractionSlip = s.tractionSlip;
            car.stabilityAngle = s.stabilityAngle;

            car.drag = s.drag;
            car.downforceFront = s.downforceFront;
            car.downforceRear = s.downforceRear;
        }

        static TireModel Tire(Tyre t, float nominalLoad)
        {
            return new TireModel
            {
                peakFriction = t.grip,
                loadSensitivity = t.loadSensitivity,
                nominalLoad = nominalLoad,
                longStiffness = t.longB,
                longShape = t.longC,
                latStiffness = t.latB,
                latShape = t.latC,
            };
        }

        /// <summary>Roughly the car's top speed, m/s: drag against peak power, or the limiter in top gear.</summary>
        public static float TopSpeed(CarSpec s, float driveRadius)
        {
            const float RadPerSecToRpm = 60f / (2f * Mathf.PI);
            float geared = s.limiter / RadPerSecToRpm / (s.ratios[s.ratios.Length - 1] * s.finalDrive) * driveRadius;
            float power = 0f;
            foreach (Vector2 p in s.torque)
                power = Mathf.Max(power, p.x / RadPerSecToRpm * p.y);
            power *= s.efficiency;
            float v = 30f;
            for (int i = 0; i < 30; i++)
                v = Mathf.Pow(Mathf.Max(power - 0.013f * s.mass * 9.81f * v, 0f) / s.drag, 1f / 3f);
            return Mathf.Min(geared, v);
        }

        static float Sq(float x) => x * x;

        static Bounds BodyBounds(GameObject model)
        {
            Transform body = FindDeep(model.transform, "Body");
            Renderer r = body != null ? body.GetComponent<Renderer>() : null;
            if (r != null)
                return r.bounds;
            var all = model.GetComponentsInChildren<Renderer>();
            Bounds b = all[0].bounds;
            foreach (Renderer x in all)
                b.Encapsulate(x.bounds);
            return b;
        }

        static float WheelRadius(GameObject model, string wheel)
        {
            Transform t = FindDeep(model.transform, wheel);
            var mf = t.GetComponent<MeshFilter>();
            Vector3 size = mf.sharedMesh.bounds.size;
            return Mathf.Max(size.y, size.z) * 0.5f;
        }

        static float WheelZ(GameObject model, string wheel) => FindDeep(model.transform, wheel).position.z;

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

        static void AddBox(GameObject root, string name, Vector3 centre, Vector3 size, PhysicsMaterial material)
        {
            var go = new GameObject(name) { layer = Layers.Vehicles };
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = centre;
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.sharedMaterial = material;
        }

        /// <summary>
        /// Body panels on concrete: a car that touches a wall scrapes along it
        /// instead of sticking. The tyres don't use this; they're raycasts.
        /// </summary>
        static PhysicsMaterial BodyMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(BodyMaterialPath);
            if (m == null)
            {
                m = new PhysicsMaterial("CarBody");
                AssetDatabase.CreateAsset(m, BodyMaterialPath);
            }
            m.dynamicFriction = 0.25f;
            m.staticFriction = 0.25f;
            m.bounciness = 0.05f;
            m.frictionCombine = PhysicsMaterialCombine.Minimum;
            m.bounceCombine = PhysicsMaterialCombine.Minimum;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursively(child.gameObject, layer);
        }
    }
}
