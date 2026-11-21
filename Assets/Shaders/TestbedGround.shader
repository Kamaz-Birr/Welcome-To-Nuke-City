// Testbed ground: red laterite earth in a big checker (so speed reads from the
// chase camera), a painted straight running away from the spawn, and a skidpad.
// World space: the car spawns at the origin facing +Z, and the straight runs
// from behind it (z = -40) to z = 1100.
Shader "NukeCity/Testbed Ground"
{
    Properties
    {
        _Earth ("Earth", Color) = (0.66, 0.44, 0.31, 1)
        _EarthAlt ("Earth (alternate squares)", Color) = (0.61, 0.40, 0.28, 1)
        _Asphalt ("Asphalt", Color) = (0.23, 0.23, 0.26, 1)
        _PaintWhite ("White paint", Color) = (0.93, 0.92, 0.88, 1)
        _PaintYellow ("Yellow paint", Color) = (1.0, 0.76, 0.0, 1)
        _RoadHalfWidth ("Road half width", Float) = 10
        _RoadStart ("Road start (z)", Float) = -40
        _RoadEnd ("Road end (z)", Float) = 1100
        _StartLine ("Start line (z)", Float) = 8
        _SkidpadCentre ("Skidpad centre (x, z)", Vector) = (-80, 220, 0, 0)
        _SkidpadRadius ("Skidpad radius", Float) = 40
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Assets/Shaders/Include/NukeSurface.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Earth;
            half4 _EarthAlt;
            half4 _Asphalt;
            half4 _PaintWhite;
            half4 _PaintYellow;
            float _RoadHalfWidth;
            float _RoadStart;
            float _RoadEnd;
            float _StartLine;
            float4 _SkidpadCentre;
            float _SkidpadRadius;
        CBUFFER_END

        void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
        {
            float2 p = i.positionWS.xz;

            float2 cell = floor(p / 20.0);
            half3 col = frac((cell.x + cell.y) * 0.5) < 0.25 ? _Earth.rgb : _EarthAlt.rgb;
            float2 g = abs(frac(p / 10.0 + 0.5) - 0.5) * 10.0;
            col = lerp(col, col * 0.85, max(NukeBand(g.x, 0.06), NukeBand(g.y, 0.06)));

            if (abs(p.x) < _RoadHalfWidth && p.y > _RoadStart && p.y < _RoadEnd)
            {
                col = _Asphalt.rgb;
                float edge = NukeBand(abs(p.x) - (_RoadHalfWidth - 0.6), 0.15);
                float centre = NukeBand(p.x, 0.12) * step(0.5, frac(p.y / 12.0));
                float along = p.y - _StartLine;
                float markers = NukeBand((frac(along / 100.0 + 0.5) - 0.5) * 100.0, 0.3) * step(0.0, along);
                float paint = max(max(edge, centre), max(markers * 0.6, NukeBand(along, 0.5)));
                col = lerp(col, _PaintWhite.rgb, paint);
            }

            float r = length(p - _SkidpadCentre.xy);
            if (r < _SkidpadRadius + 10.0)
                col = lerp(_Asphalt.rgb, _PaintYellow.rgb, NukeBand(r - _SkidpadRadius, 0.25));

            o.albedo = col;
            o.smoothness = 0.05;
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
