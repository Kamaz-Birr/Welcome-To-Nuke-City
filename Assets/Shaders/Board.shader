// Arrow boards at the corners: white chevrons on red, pointing the way the
// circuit turns (+u on the panel; the left-pointing board's mesh is mapped the
// other way round). The back of the panel is plain grey metal.
Shader "NukeCity/Board"
{
    Properties
    {
        _BackColour ("Board", Color) = (0.70, 0.05, 0.07, 1)
        _MarkColour ("Chevrons", Color) = (0.94, 0.94, 0.91, 1)
        _RearColour ("Rear", Color) = (0.42, 0.43, 0.45, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off

        HLSLINCLUDE
        #include "Assets/Shaders/Include/NukeSurface.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BackColour;
            half4 _MarkColour;
            half4 _RearColour;
        CBUFFER_END

        void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
        {
            if (!i.frontFace)
            {
                o.albedo = _RearColour.rgb;
                o.smoothness = 0.4;
                o.metallic = 0.5;
                return;
            }
            float2 uv = i.uv;
            float x = frac(uv.x * 2.0);
            float d = abs(uv.y - 0.5);
            float centre = 0.62 - 0.62 * d;                  // a ">" with its tip to +u
            float aa = fwidth(x) * 1.5;
            float c = 1.0 - smoothstep(0.13 - aa, 0.13 + aa, abs(x - centre));
            c *= step(0.08, uv.y) * step(uv.y, 0.92);
            float frame = 1.0 - step(0.035, uv.y) * step(uv.y, 0.965) * step(0.018, uv.x) * step(uv.x, 0.982);
            half3 col = lerp(_BackColour.rgb, _MarkColour.rgb, max(c, frame));
            o.albedo = col;
            o.smoothness = 0.6;
            o.emission = col * 0.05;   // retro-reflective, a little
        }

        #include "Assets/Shaders/Include/NukePasses.hlsl"
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex NukeVertex
            #pragma fragment NukeForwardFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex NukeShadowVertex
            #pragma fragment NukeShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex NukeDepthVertex
            #pragma fragment NukeDepthFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex NukeVertex
            #pragma fragment NukeDepthNormalsFragment
            #pragma multi_compile _ _WRITE_SMOOTHNESS
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
