using System.Collections.Generic;
using System.IO;
using NukeCity.Vehicles;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace NukeCity.Editor
{
    /// <summary>
    /// Builds Assets/Prefabs/NukeHatch.prefab from the Blender export
    /// (Assets/Models/NukeHatch/nuke_hatch.glb): the Rigidbody and Vehicle on
    /// the root, the model turned to face +Z, two box colliders for the body,
    /// and URP materials made from the glTF ones by name (clear-coated paint,
    /// glass, chrome, rubber).
    ///
    /// glTF faces +Z and is right-handed; glTFast mirrors X to bring it into
    /// Unity, which leaves this car (modelled facing glTF -Z) facing -Z. The
    /// Model child's 180° turn puts its nose on +Z and its left wheels on -X.
    /// </summary>
    public static class CarBuilder
    {
        public const string PrefabPath = "Assets/Prefabs/NukeHatch.prefab";
        const string ModelPath = "Assets/Models/NukeHatch/nuke_hatch.glb";
        const string MaterialDir = "Assets/Models/NukeHatch/Materials";
        const string BodyMaterialPath = "Assets/Physics/CarBody.physicMaterial";

        [MenuItem("Nuke City/Build Car Prefab")]
        public static void Build()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null)
            {
                Debug.LogError("[CarBuilder] Missing " + ModelPath);
                return;
            }
            Directory.CreateDirectory("Assets/Prefabs");
            Directory.CreateDirectory("Assets/Physics");
            Directory.CreateDirectory(MaterialDir);

            var root = new GameObject("NukeHatch") { layer = Layers.Vehicles };
            var body = root.AddComponent<Rigidbody>();
            body.mass = 1180f;
            root.AddComponent<Vehicle>();

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.name = "Model";
            instance.transform.SetParent(root.transform, false);
            instance.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            SetLayerRecursively(instance, Layers.Vehicles);
            var made = new Dictionary<Material, Material>();
            foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>())
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null)
                        continue;
                    if (!made.TryGetValue(mats[i], out Material urp))
                        made[mats[i]] = urp = CarMaterial(mats[i]);
                    mats[i] = urp;
                }
                renderer.sharedMaterials = mats;
                renderer.shadowCastingMode = ShadowCastingMode.On;
            }

            PhysicsMaterial panels = BodyMaterial();
            AddBox(root, "LowerBody", new Vector3(0f, 0.68f, 0.05f), new Vector3(1.66f, 0.62f, 3.9f), panels);
            AddBox(root, "Cabin", new Vector3(0f, 1.2f, -0.48f), new Vector3(1.4f, 0.46f, 2.6f), panels);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            Debug.Log("[CarBuilder] Saved " + PrefabPath);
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

        /// <summary>A URP material standing in for a glTF one, tuned by name (the Blender script names them).</summary>
        static Material CarMaterial(Material source)
        {
            string name = source.name;
            bool coated = name is "Paint" or "Glass" or "Headlight" or "Taillight";
            Shader shader = Shader.Find(coated ? "Universal Render Pipeline/Complex Lit" : "Universal Render Pipeline/Lit");
            string path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;

            Color colour = source.HasProperty("baseColorFactor") ? source.GetColor("baseColorFactor") : source.color;
            float roughness = source.HasProperty("roughnessFactor") ? source.GetFloat("roughnessFactor") : 0.5f;
            float metallic = source.HasProperty("metallicFactor") ? source.GetFloat("metallicFactor") : 0f;
            Texture texture = source.HasProperty("baseColorTexture") ? source.GetTexture("baseColorTexture") : null;
            Color emission = source.HasProperty("emissiveFactor") ? source.GetColor("emissiveFactor") : Color.black;

            m.SetColor("_BaseColor", colour);
            m.SetTexture("_BaseMap", texture);
            m.SetFloat("_Smoothness", 1f - roughness);
            m.SetFloat("_Metallic", metallic);
            switch (name)
            {
                case "Paint":
                    m.SetFloat("_Smoothness", 0.7f);
                    m.SetFloat("_Metallic", 0f);
                    ClearCoat(m, 0.95f);
                    break;
                case "Glass":
                    m.SetColor("_BaseColor", new Color32(0x1a, 0x22, 0x2c, 0xff));
                    m.SetFloat("_Smoothness", 0.97f);
                    m.SetFloat("_Metallic", 0f);
                    ClearCoat(m, 0.98f);   // a second reflective layer, so the glass reads as glass in shade
                    break;
                case "Chrome":
                    m.SetFloat("_Metallic", 1f);
                    m.SetFloat("_Smoothness", 0.92f);
                    break;
                case "Rim":
                    m.SetFloat("_Metallic", 0.85f);
                    m.SetFloat("_Smoothness", 0.72f);
                    break;
                case "Tire":
                    m.SetFloat("_Smoothness", 0.08f);
                    m.SetFloat("_Metallic", 0f);
                    break;
                case "Trim":
                    m.SetFloat("_Smoothness", 0.45f);
                    break;
                case "Headlight":
                case "Taillight":
                    m.SetFloat("_Smoothness", 0.88f);
                    ClearCoat(m, 0.9f);
                    break;
            }
            if (emission.maxColorComponent > 0.001f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static void ClearCoat(Material m, float smoothness)
        {
            m.EnableKeyword("_CLEARCOAT");
            m.SetFloat("_ClearCoat", 1f);
            m.SetFloat("_ClearCoatMask", 1f);
            m.SetFloat("_ClearCoatSmoothness", smoothness);
        }

        static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursively(child.gameObject, layer);
        }
    }
}
