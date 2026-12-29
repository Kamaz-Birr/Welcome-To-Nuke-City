using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace NukeCity.Editor
{
    /// <summary>
    /// Swaps the materials glTFast made for a car for URP ones, with the
    /// models' texture maps read as paint where they meant paint.
    ///
    /// The models' metallic maps mark most of each body as bare metal over a
    /// dark base colour. A metal has no colour of its own: it shows what it
    /// reflects, tinted by its base colour, so dark metal is a black mirror and
    /// the cars came out near-black in the city. Real metal (chrome, polished
    /// alloy) reflects half or more of the light that hits it, and it's grey,
    /// so only bright, grey texels stay metal here. Dark or coloured "metal" is
    /// read as paint: the base colour under a glossy clear coat (URP Complex
    /// Lit), with a little metallic left for the flake.
    ///
    /// Run by <see cref="CarBuilder"/>; the new maps and materials go in
    /// Assets/Models/Cars/&lt;Id&gt;/Materials.
    /// </summary>
    static class CarMaterials
    {
        /// <summary>How much of a paint texel's metallic is kept: metallic paint's flake.</summary>
        const float FlakeShare = 0.2f;
        /// <summary>The clear coat's gloss.</summary>
        const float CoatSmoothness = 0.9f;

        public static void Apply(GameObject model, string dir)
        {
            Directory.CreateDirectory(dir);
            var made = new Dictionary<Material, Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material source = mats[i];
                    if (source == null)
                        continue;
                    if (!made.TryGetValue(source, out Material urp))
                    {
                        urp = Convert(source, dir, paint: r.name == "Body" && i == 0);
                        made[source] = urp;
                    }
                    mats[i] = urp;
                }
                r.sharedMaterials = mats;
            }
        }

        static Material Convert(Material gltf, string dir, bool paint)
        {
            string file = Safe(gltf.name);
            string path = $"{dir}/{file}.mat";
            Shader shader = Shader.Find(paint ? "Universal Render Pipeline/Complex Lit" : "Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.shaderKeywords = new string[0];
            if (gltf.renderQueue >= 2450)
                Debug.LogWarning($"[CarMaterials] {gltf.name} is cut out or transparent in the model; it is made opaque here");

            Color baseFactor = Get(gltf, "baseColorFactor", Color.white);
            Texture baseTex = Tex(gltf, "baseColorTexture");
            mat.SetColor("_BaseColor", baseFactor);
            mat.SetTexture("_BaseMap", baseTex);

            Texture normal = Tex(gltf, "normalTexture");
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", Get(gltf, "normalTexture_scale", 1f));
                mat.EnableKeyword("_NORMALMAP");
            }

            float metalFactor = Get(gltf, "metallicFactor", 1f);
            float roughFactor = Get(gltf, "roughnessFactor", 1f);
            Texture mr = Tex(gltf, "metallicRoughnessTexture");
            if (mr != null)
            {
                Maps maps = MakeMaps(baseTex, baseFactor, mr, metalFactor, roughFactor, paint);
                mat.SetTexture("_MetallicGlossMap", Save(maps.metal, $"{dir}/{file}_Metal.png"));
                mat.SetFloat("_Smoothness", 1f);
                mat.SetFloat("_SmoothnessTextureChannel", 0f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                if (paint)
                {
                    mat.SetTexture("_ClearCoatMap", Save(maps.coat, $"{dir}/{file}_Coat.png"));
                    mat.EnableKeyword("_CLEARCOATMAP");
                }
                Object.DestroyImmediate(maps.metal);
                if (maps.coat != null)
                    Object.DestroyImmediate(maps.coat);
            }
            else
            {
                mat.SetFloat("_Metallic", metalFactor * MetalKept(baseFactor.linear));
                mat.SetFloat("_Smoothness", 1f - roughFactor);
            }
            if (paint)
            {
                mat.SetFloat("_ClearCoat", 1f);
                mat.SetFloat("_ClearCoatMask", 1f);
                mat.SetFloat("_ClearCoatSmoothness", CoatSmoothness);
                mat.EnableKeyword("_CLEARCOAT");
            }

            Color emissive = Get(gltf, "emissiveFactor", Color.black);
            Texture emissiveTex = Tex(gltf, "emissiveTexture");
            if (emissive.maxColorComponent > 0.001f)
            {
                mat.SetColor("_EmissionColor", emissive);
                mat.SetTexture("_EmissionMap", emissiveTex);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        struct Maps
        {
            public Texture2D metal;   // R metallic, A smoothness (URP's metallic map)
            public Texture2D coat;    // R clear coat mask, G its smoothness
        }

        static Maps MakeMaps(Texture baseTex, Color baseFactor, Texture mr, float metalFactor, float roughFactor, bool paint)
        {
            int w = mr.width, h = mr.height;
            Color[] albedo = baseTex != null ? ReadLinear(baseTex, w, h) : null;
            Color[] mrPx = ReadLinear(mr, w, h);
            Color tint = baseFactor.linear;
            var metal = new Color32[w * h];
            var coat = paint ? new Color32[w * h] : null;
            for (int i = 0; i < mrPx.Length; i++)
            {
                Color a = albedo != null ? albedo[i] * tint : tint;
                float m = mrPx[i].b * metalFactor * MetalKept(a);
                float rough = mrPx[i].g * roughFactor;
                metal[i] = new Color32(To8(m), 0, 0, To8(1f - rough));
                if (paint)
                {
                    // paint and glass get the coat; rubber and rough plastic don't
                    float coated = 1f - Smooth(0.45f, 0.8f, rough);
                    coat[i] = new Color32(To8(coated), 255, 0, 255);
                }
            }
            var maps = new Maps { metal = Pack(metal, w, h) };
            if (paint)
                maps.coat = Pack(coat, w, h);
            return maps;
        }

        /// <summary>The share of a texel's metallic that's kept: all of it for bright grey (real metal), a little for paint.</summary>
        static float MetalKept(Color linear)
        {
            float max = linear.maxColorComponent;
            float min = Mathf.Min(linear.r, Mathf.Min(linear.g, linear.b));
            float lum = 0.2126f * linear.r + 0.7152f * linear.g + 0.0722f * linear.b;
            float saturation = max > 1e-4f ? (max - min) / max : 0f;
            float metalLike = Smooth(0.22f, 0.45f, lum) * (1f - Smooth(0.2f, 0.5f, saturation));
            return Mathf.Lerp(FlakeShare, 1f, metalLike);
        }

        /// <summary>A texture's texels in linear colour, resampled to w x h on the GPU (imported textures aren't readable).</summary>
        static Color[] ReadLinear(Texture tex, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
            read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            read.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            Color[] px = read.GetPixels();
            Object.DestroyImmediate(read);
            return px;
        }

        static Texture2D Pack(Color32[] px, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        /// <summary>Writes the map as a linear PNG (only if it changed) and returns the imported texture.</summary>
        static Texture2D Save(Texture2D map, string path)
        {
            byte[] png = map.EncodeToPNG();
            bool same = File.Exists(path) && new FileInfo(path).Length == png.Length && System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), png);
            if (!same)
            {
                File.WriteAllBytes(path, png);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer.sRGBTexture || importer.alphaSource != TextureImporterAlphaSource.FromInput || importer.alphaIsTransparency || importer.maxTextureSize != 2048)
            {
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Compressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Texture Tex(Material m, string property) => m.HasProperty(property) ? m.GetTexture(property) : null;

        static Color Get(Material m, string property, Color fallback) => m.HasProperty(property) ? m.GetColor(property) : fallback;

        static float Get(Material m, string property, float fallback) => m.HasProperty(property) ? m.GetFloat(property) : fallback;

        static byte To8(float x) => (byte)Mathf.RoundToInt(Mathf.Clamp01(x) * 255f);

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Trim();
        }
    }
}
