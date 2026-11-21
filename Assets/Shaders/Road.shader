// Road surfaces: asphalt with aggregate grain, rubbered-in wheel tracks and
// lane lines; on the circuit also kerbs, the start/finish line and the grid.
//   uv.x   metres right of the centre line     uv.y   metres from the line
//   uv2.x  half the road's width (the surface runs on past it, under the barriers)
//   uv2.y  lane count
//   colour r = kerb on the left, g = kerb on the right
Shader "NukeCity/Road"
{
    Properties
    {
        _LapLength ("Lap length (m)", Float) = 9000
        [Toggle] _Circuit ("Circuit (kerbs, line, grid)", Float) = 1
        _Asphalt ("Asphalt", Color) = (0.20, 0.20, 0.21, 1)
        _Paint ("Paint", Color) = (0.86, 0.85, 0.82, 1)
        _KerbRed ("Kerb red", Color) = (0.70, 0.07, 0.08, 1)
        _Gutter ("Gutter", Color) = (0.52, 0.51, 0.48, 1)
        [NoScaleOffset] _Grain ("Grain", 2D) = "white" {}
        [NoScaleOffset] _GrainNormal ("Grain normal", 2D) = "bump" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Assets/Shaders/Include/NukeSurface.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _LapLength;
            float _Circuit;
            half4 _Asphalt;
            half4 _Paint;
            half4 _KerbRed;
            half4 _Gutter;
        CBUFFER_END
        TEXTURE2D(_Grain); SAMPLER(sampler_Grain);
        TEXTURE2D(_GrainNormal); SAMPLER(sampler_GrainNormal);

        float Stripe(float d, float halfWidth, float aa)
        {
            return 1.0 - smoothstep(halfWidth - aa, halfWidth + aa, abs(d));
        }

        void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
        {
            float u = i.uv.x;
            float s = i.uv.y;
            float hw = i.uv2.x;
            // a whole number of lanes: interpolated across a triangle, 3 can come
            // out a hair over, and "k < lanes" then speckled a fourth line in
            float lanes = floor(i.uv2.y + 0.5);
            bool circuit = _Circuit > 0.5;
            float aa = max(fwidth(u), 0.01);
            float aas = max(fwidth(s), 0.01);
            float2 w = i.positionWS.xz;

            float blotch = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, w * 0.045).r;
            float fine = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, w * 0.9).r;
            half3 col = _Asphalt.rgb * (0.9 + 0.14 * blotch) * (0.94 + 0.1 * fine);
            float rough = 0.84 + 0.1 * fine;

            // rubber laid down in each lane's wheel tracks: darker, a touch smoother
            float laneW = min(3.5, (2.0 * hw - 0.8) / max(lanes, 1.0));
            float used = laneW * lanes;
            float lanePos = frac((u + used * 0.5) / laneW) * laneW - laneW * 0.5;
            float tracks = smoothstep(0.55, 0.1, abs(abs(lanePos) - 0.85));
            col *= 1.0 - 0.22 * tracks * step(abs(u), used * 0.5);
            rough -= 0.08 * tracks;

            float m = Stripe(abs(u) - (hw - 0.4), 0.075, aa);                  // edge lines
            for (int k = 1; k < 4; k++)                                        // dashed lane lines
            {
                if ((float)k < lanes)
                {
                    float x = -used * 0.5 + k * laneW;
                    m = max(m, Stripe(u - x, 0.07, aa) * step(frac(s / 9.0), 0.34));
                }
            }
            float paintWear = 0.85 + 0.15 * fine;
            col = lerp(col, _Paint.rgb * paintWear, m);
            rough = lerp(rough, 0.6, m);
            float normalDepth = lerp(0.3, 0.15, m);

            float kerb = i.color.r * step(u, -hw + 1.1) + i.color.g * step(hw - 1.1, u);
            if (circuit && kerb > 0.5)
            {
                col = lerp(_KerbRed.rgb, _Paint.rgb, step(0.5, frac(s / 2.4))) * paintWear;
                rough = 0.5;
                normalDepth = 0.3;
            }

            if (circuit && s < 1.6)                                            // chequered line
            {
                float checker = frac((floor(u / 0.8) + floor(s / 0.8)) * 0.5) * 2.0;
                col = lerp(half3(0.03, 0.03, 0.03), _Paint.rgb, checker) * paintWear;
                rough = 0.55;
            }

            float back = _LapLength - s;                                       // the grid, behind it
            if (circuit && back > 4.0 && back < 60.0)
            {
                float slot = floor((back - 4.0) / 8.0);
                float cx = (frac(slot * 0.5) < 0.25 ? 1.0 : -1.0) * hw * 0.45;
                float db = back - (4.0 + slot * 8.0);
                float bar = Stripe(db, 0.08, aas) * step(abs(u - cx), 1.25);
                float sides = Stripe(abs(u - cx) - 1.25, 0.07, aa) * step(0.0, db) * step(db, 3.0);
                col = lerp(col, _Paint.rgb * paintWear, max(bar, sides));
            }

            if (abs(u) > hw)                                                   // the strip under the barrier
            {
                col = _Gutter.rgb * (0.85 + 0.25 * fine);
                rough = 0.9;
            }

            o.albedo = col;
            o.smoothness = 1.0 - saturate(rough);
            float3 bump = SAMPLE_TEXTURE2D(_GrainNormal, sampler_GrainNormal, w * 1.6).rgb;
            o.normalWS = NukeBend(i.normalWS, bump, normalDepth, float3(1, 0, 0), float3(0, 0, 1));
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
