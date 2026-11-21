// Generated concrete and asphalt (barriers, decks, pillars, the gantry): the
// vertex colour, broken up by world-space grain so big flat faces don't read
// as plastic.
Shader "NukeCity/Surface"
{
    Properties
    {
        _Roughness ("Roughness", Range(0, 1)) = 0.85
        _GrainScale ("Grain scale", Float) = 0.35
        _Bump ("Bump", Float) = 0.35
        [NoScaleOffset] _Grain ("Grain", 2D) = "white" {}
        [NoScaleOffset] _GrainNormal ("Grain normal", 2D) = "bump" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Assets/Shaders/Include/NukeSurface.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _Roughness;
            float _GrainScale;
            float _Bump;
        CBUFFER_END
        TEXTURE2D(_Grain); SAMPLER(sampler_Grain);
        TEXTURE2D(_GrainNormal); SAMPLER(sampler_GrainNormal);

        void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
        {
            float3 an = abs(i.normalWS);
            float3 axisU = float3(1, 0, 0);
            float3 axisV = float3(0, 0, 1);
            float2 p = i.positionWS.xz;
            if (an.y <= 0.7)
            {
                bool facesX = an.x > an.z;
                p = facesX ? i.positionWS.zy : i.positionWS.xy;
                axisU = facesX ? float3(0, 0, 1) : float3(1, 0, 0);
                axisV = float3(0, 1, 0);
            }
            float g = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, p * _GrainScale).r;
            float big = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, p * _GrainScale * 0.08).r;
            o.albedo = i.color.rgb * (0.82 + 0.22 * g) * (0.9 + 0.2 * big);
            o.smoothness = 1.0 - saturate(_Roughness + 0.12 * (g - 0.5));
            float3 bump = SAMPLE_TEXTURE2D(_GrainNormal, sampler_GrainNormal, p * _GrainScale * 2.0).rgb;
            o.normalWS = NukeBend(i.normalWS, bump, _Bump, axisU, axisV);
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
