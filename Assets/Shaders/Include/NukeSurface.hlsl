#ifndef NUKE_SURFACE_INCLUDED
#define NUKE_SURFACE_INCLUDED

// The game's own surface shaders (procedural ground, roads, buildings and
// boards) are lit by URP like any Lit material, but work out their colour in
// code. Each one is a .shader file whose HLSLINCLUDE block includes this file,
// declares its UnityPerMaterial CBUFFER and defines
//
//     void NukeSurface(NukeSurfaceInput i, inout NukeSurfaceOutput o)
//
// then includes NukePasses.hlsl. Every pass (forward, shadow caster, depth,
// depth-normals) shares that function, so SSAO and screen-space reflections
// see the same normals and smoothness the lighting does.

// Fog per pixel rather than per vertex: the ground is a few huge triangles,
// and fog worked out at their far corners would wash over the whole lot.
#define _FOG_FRAGMENT 1

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

struct NukeSurfaceInput
{
    float3 positionWS;
    float3 normalWS;     // the mesh's, normalised, facing the viewer on a back face
    float2 uv;
    float2 uv2;
    half4 color;         // vertex colour (white when the mesh has none)
    float3 viewDirWS;
    bool frontFace;
};

struct NukeSurfaceOutput
{
    half3 albedo;
    half metallic;
    half smoothness;     // 1 - Godot's roughness
    half occlusion;
    half3 emission;
    float3 normalWS;     // the surface's own normal, if it bends it
};

NukeSurfaceOutput NukeDefaultSurface(NukeSurfaceInput i)
{
    NukeSurfaceOutput o;
    o.albedo = i.color.rgb;
    o.metallic = 0.0;
    o.smoothness = 0.2;
    o.occlusion = 1.0;
    o.emission = 0.0;
    o.normalWS = i.normalWS;
    return o;
}

// 1 inside a band of half-width w around d = 0, antialiased over a pixel.
float NukeBand(float d, float w)
{
    float aa = fwidth(d);
    return 1.0 - smoothstep(w - aa, w + aa, abs(d));
}

// Tilts a world normal by a tangent-space normal map sample (0..1 colour, as
// stored), along two world axes lying in the surface: Godot's NORMAL_MAP with
// NORMAL_MAP_DEPTH. The grain is fine enough that the exact frame doesn't show.
float3 NukeBend(float3 normalWS, float3 mapSample, float depth, float3 axisU, float3 axisV)
{
    float2 t = (mapSample.xy * 2.0 - 1.0) * depth;
    return normalize(normalWS + axisU * t.x + axisV * t.y);
}

// Small hash for per-cell variation.
float NukeHash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

#endif
