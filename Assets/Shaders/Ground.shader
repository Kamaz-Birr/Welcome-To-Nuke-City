// The ground: colours from the ground map (land use, parks, pitches) with
// grain, and the lagoon wherever the map's alpha is 0: murky, glassy water
// with drifting ripples that pick up the sky and the city.
Shader "NukeCity/Ground"
{
    Properties
    {
        [NoScaleOffset] _GroundMap ("Ground map (alpha 0 = water)", 2D) = "white" {}
        [Toggle] _AllWater ("All water (the sea past the map)", Float) = 0
        _WaterColour ("Water", Color) = (0.16, 0.25, 0.22, 1)
        [NoScaleOffset] _Grain ("Grain", 2D) = "white" {}
        [NoScaleOffset] _GrainNormal ("Grain normal", 2D) = "bump" {}
        [NoScaleOffset] _Ripples ("Ripples", 2D) = "bump" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Assets/Shaders/Include/NukeSurface.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _AllWater;
            half4 _WaterColour;
        CBUFFER_END
        TEXTURE2D(_Grain); SAMPLER(sampler_Grain);
        TEXTURE2D(_GrainNormal); SAMPLER(sampler_GrainNormal);
        TEXTURE2D(_GroundMap); SAMPLER(sampler_GroundMap);
        TEXTURE2D(_Ripples); SAMPLER(sampler_Ripples);

        void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
        {
            bool allWater = _AllWater > 0.5;
            float2 w = i.positionWS.xz;
            half4 g = allWater ? half4(0, 0, 0, 0) : SAMPLE_TEXTURE2D(_GroundMap, sampler_GroundMap, i.uv);
            float water = allWater ? 1.0 : 1.0 - smoothstep(0.35, 0.65, g.a);
            float fine = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, w * 0.5).r;
            float big = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, w * 0.02).r;
            half3 land = g.rgb * (0.82 + 0.2 * fine) * (0.88 + 0.24 * big);

            float t = _Time.y;
            float3 waveA = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, w * 0.018 + float2(0.011, 0.006) * t).rgb;
            float3 waveB = SAMPLE_TEXTURE2D(_Ripples, sampler_Ripples, w * 0.047 + float2(-0.007, 0.009) * t).rgb;
            float3 wave = normalize((waveA + waveB) - 1.0) * 0.5 + 0.5;
            float shore = allWater ? 0.0 : smoothstep(0.1, 0.45, g.a) * (1.0 - smoothstep(0.55, 0.9, g.a));
            half3 wcol = _WaterColour.rgb * (0.9 + 0.2 * big);
            wcol = lerp(wcol, half3(0.42, 0.40, 0.36), shore * 0.6);             // wet mud along the edge

            o.albedo = lerp(land, wcol, water);
            o.smoothness = 1.0 - lerp(0.92 + 0.06 * fine, 0.06, water);
            float3 grainBump = SAMPLE_TEXTURE2D(_GrainNormal, sampler_GrainNormal, w * 0.35).rgb;
            o.normalWS = NukeBend(i.normalWS, lerp(grainBump, wave, water), lerp(0.4, 0.9, water), float3(1, 0, 0), float3(0, 0, 1));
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
