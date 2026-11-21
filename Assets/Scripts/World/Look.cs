using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NukeCity.World
{
    /// <summary>
    /// Physically based materials for the game's look: plain colours with a
    /// roughness and metalness, emissive ones for signs and lamps, and the one
    /// for generated geometry coloured per vertex. URP's Lit shader takes
    /// smoothness, so these take Godot-style roughness and convert.
    /// </summary>
    public static class Look
    {
        static readonly Dictionary<(Color, float, float), Material> Plain = new();
        static readonly Dictionary<(Color, float), Material> Glowing = new();
        static Material _vertexColour;

        static Shader LitShader
        {
            get
            {
                RenderPipelineAsset rp = GraphicsSettings.currentRenderPipeline;
                Material fallback = rp != null ? rp.defaultMaterial : null;
                return fallback != null ? fallback.shader : Shader.Find("Universal Render Pipeline/Lit");
            }
        }

        /// <summary>A plain material in one colour (shared between callers asking for the same one).</summary>
        public static Material Material(Color color, float roughness = 0.8f, float metallic = 0f)
        {
            var key = (color, roughness, metallic);
            if (Plain.TryGetValue(key, out Material m) && m != null)
                return m;
            m = new Material(LitShader) { name = $"Plain {ColorUtility.ToHtmlStringRGB(color)}" };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", 1f - roughness);
            m.SetFloat("_Metallic", metallic);
            Plain[key] = m;
            return m;
        }

        /// <summary>Same, but glowing: signs, lamps, neon. Energy multiplies the colour (HDR, so bloom picks it up).</summary>
        public static Material Emissive(Color color, float energy = 2f)
        {
            var key = (color, energy);
            if (Glowing.TryGetValue(key, out Material m) && m != null)
                return m;
            m = new Material(LitShader) { name = $"Glow {ColorUtility.ToHtmlStringRGB(color)}" };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", 0.6f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color.linear * energy);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            Glowing[key] = m;
            return m;
        }

        /// <summary>Colour from the mesh's vertex colours, for generated geometry.</summary>
        public static Material VertexColour()
        {
            if (_vertexColour != null)
                return _vertexColour;
            _vertexColour = new Material(Shader.Find("NukeCity/Vertex Colour")) { name = "Vertex Colour" };
            _vertexColour.SetFloat("_Smoothness", 0.15f);
            return _vertexColour;
        }
    }
}
