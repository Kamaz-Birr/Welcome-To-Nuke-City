// Buildings: plaster and concrete walls from the vertex colour, glass windows
// drawn from the wall coordinates (they reflect the sky and the street), and
// glass curtain walls on the towers.
//   uv.x   metres round the footprint    uv.y   metres up the wall
//   uv2.x  1 for towers (curtain walls)  uv2.y  the building's height
//   colour.a  1 on walls, 0 on roofs
Shader "NukeCity/Building"
{
    Properties
    {
        _Glass ("Glass (room behind)", Color) = (0.10, 0.13, 0.16, 1)
        _GlassSky ("Glass (sky in it)", Color) = (0.42, 0.52, 0.62, 1)
        _Blinds ("Blinds", Color) = (0.62, 0.60, 0.55, 1)
        _TowerGlass ("Tower glass", Color) = (0.24, 0.38, 0.42, 1)
        _Frame ("Window frame", Color) = (0.30, 0.30, 0.31, 1)
        [NoScaleOffset] _Grain ("Grain", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Assets/Shaders/Include/NukeSurface.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Glass;
            half4 _GlassSky;
            half4 _Blinds;
            half4 _TowerGlass;
            half4 _Frame;
        CBUFFER_END
        TEXTURE2D(_Grain); SAMPLER(sampler_Grain);

        void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
        {
            half3 col = i.color.rgb;
            float run = i.uv.x;
            float y = i.uv.y;
            bool tower = i.uv2.x > 0.5;
            float height = i.uv2.y;
            float g = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, float2(run, y) * 0.31).r;
            float rough = 0.86 + 0.08 * g;
            float metal = 0.0;
            if (i.color.a > 0.5)
            {
                col *= 0.9 + 0.16 * g;
                // weathering: rain streaks down from the roof line, grime near the street
                float streak = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, float2(run * 0.9, y * 0.02)).r;
                col *= 1.0 - 0.14 * smoothstep(0.45, 0.8, streak) * smoothstep(height, height - 8.0, y);
                col *= lerp(0.62, 1.0, smoothstep(0.0, 1.2, y));
                if (!tower && y > 3.2 && y < height - 0.9)                        // floor slabs
                    col *= 1.0 - 0.12 * step(frac(y / 3.2), 0.07);
                if (y > 0.0)
                {
                    float floorH = 3.2;
                    float bay = tower ? 1.6 : 2.8;
                    float fy = frac(y / floorH);
                    float fx = frac(run / bay);
                    float win;
                    float edge;
                    float coverage;
                    if (tower)
                    {
                        win = step(0.1, fy) * step(fy, 0.9) * step(0.04, fx) * step(fx, 0.96);
                        edge = 0.0;
                        coverage = 0.78;
                    }
                    else if (y < floorH)
                    {
                        win = step(0.08, fy) * step(fy, 0.78) * step(0.08, fx) * step(fx, 0.92);   // shop fronts
                        edge = step(0.06, fy) * step(fy, 0.8) * step(0.06, fx) * step(fx, 0.94);
                        coverage = 0.57;
                    }
                    else
                    {
                        win = step(0.36, fy) * step(fy, 0.8) * step(0.24, fx) * step(fx, 0.76);
                        edge = step(0.33, fy) * step(fy, 0.83) * step(0.21, fx) * step(fx, 0.79);
                        coverage = 0.24;
                    }
                    float belowParapet = step(y, height - 0.9);
                    win *= belowParapet;
                    edge *= belowParapet;
                    // far away the grid would shimmer, so it blends to its average
                    float blur = smoothstep(0.25, 0.6, max(fwidth(run / bay), fwidth(y / floorH)));
                    win = lerp(win, coverage * belowParapet, blur);
                    edge = lerp(edge, 0.0, blur);
                    float cell = frac(sin(dot(floor(float2(run / bay, y / floorH)), float2(12.9898, 78.233))) * 43758.5453);
                    half3 frameCol = lerp(col * 0.75, _Frame.rgb, 0.5);
                    col = lerp(col, frameCol, max(edge - win, 0.0));
                    // each pane: some sky in the glass, a dark room or drawn blinds
                    // behind it, brighter towards the top where it catches more sky
                    half3 room = cell > 0.82 ? _Blinds.rgb : _Glass.rgb * (0.7 + 0.6 * cell);
                    half3 pane = tower ? _TowerGlass.rgb * (0.85 + 0.3 * cell) : lerp(room, _GlassSky.rgb, 0.35 + 0.3 * fy);
                    col = tower ? lerp(col * 0.55, pane, win) : lerp(col, pane, win);   // spandrels between the tower glass
                    rough = lerp(rough, 0.04 + 0.05 * cell, win);
                    metal = lerp(metal, tower ? 0.55 : 0.0, win);
                }
            }
            else
            {
                col *= 0.88 + 0.2 * g;                                              // roofs
                rough = 0.7 + 0.2 * g;
            }
            o.albedo = col;
            o.smoothness = 1.0 - rough;
            o.metallic = metal;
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
