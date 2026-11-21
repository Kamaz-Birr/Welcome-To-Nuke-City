#ifndef NUKE_PASSES_INCLUDED
#define NUKE_PASSES_INCLUDED

// Vertex and fragment entry points for every pass of a NukeSurface shader.
// Include after NukeSurface.hlsl, the material CBUFFER and NukeSurface().

struct NukeAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
    float2 uv2        : TEXCOORD1;
    half4 color       : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct NukeVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float4 uv         : TEXCOORD2;   // xy: uv, zw: uv2
    half4 color       : TEXCOORD3;
    half fogFactor    : TEXCOORD4;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

NukeVaryings NukeVertex(NukeAttributes input)
{
    NukeVaryings o = (NukeVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
    o.positionCS = p.positionCS;
    o.positionWS = p.positionWS;
    o.normalWS = TransformObjectToWorldNormal(input.normalOS);
    o.uv = float4(input.uv, input.uv2);
    o.color = input.color;
    o.fogFactor = ComputeFogFactor(p.positionCS.z);
    return o;
}

NukeSurfaceOutput NukeEvaluate(NukeVaryings input, bool frontFace)
{
    NukeSurfaceInput si;
    si.positionWS = input.positionWS;
    si.normalWS = normalize(input.normalWS) * (frontFace ? 1.0 : -1.0);
    si.uv = input.uv.xy;
    si.uv2 = input.uv.zw;
    si.color = input.color;
    si.viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
    si.frontFace = frontFace;
    NukeSurfaceOutput so = NukeDefaultSurface(si);
    NukeSurface(si, so);
    return so;
}

// ---------------------------------------------------------------------------
// Forward

half4 NukeForwardFragment(NukeVaryings input, bool frontFace : SV_IsFrontFace) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    NukeSurfaceOutput so = NukeEvaluate(input, frontFace);

    InputData d = (InputData)0;
    d.positionWS = input.positionWS;
    d.positionCS = input.positionCS;
    d.normalWS = NormalizeNormalPerPixel(so.normalWS);
    d.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    d.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
#else
    d.shadowCoord = float4(0, 0, 0, 0);
#endif
    d.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
    d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
#if defined(_SCREEN_SPACE_IRRADIANCE)
    d.bakedGI = SAMPLE_GI(_ScreenSpaceIrradiance, input.positionCS.xy, d.normalWS);
#else
    d.bakedGI = SampleSH(d.normalWS);
#endif
    d.shadowMask = half4(1, 1, 1, 1);

    SurfaceData s = (SurfaceData)0;
    s.albedo = so.albedo;
    s.metallic = so.metallic;
    s.smoothness = so.smoothness;
    s.occlusion = so.occlusion;
    s.emission = so.emission;
    s.alpha = 1.0;
    s.normalTS = half3(0, 0, 1);

    half4 c = UniversalFragmentPBR(d, s);
    c.rgb = MixFog(c.rgb, d.fogCoord);
    c.a = 1.0;
    return c;
}

// ---------------------------------------------------------------------------
// Shadow caster

float3 _LightDirection;
float3 _LightPosition;

float4 NukeShadowVertex(NukeAttributes input) : SV_POSITION
{
    UNITY_SETUP_INSTANCE_ID(input);
    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
    float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 lightDir = normalize(_LightPosition - positionWS);
#else
    float3 lightDir = _LightDirection;
#endif
    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
#if UNITY_REVERSED_Z
    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
#else
    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
#endif
    return positionCS;
}

half4 NukeShadowFragment() : SV_Target
{
    return 0;
}

// ---------------------------------------------------------------------------
// Depth only

float4 NukeDepthVertex(NukeAttributes input) : SV_POSITION
{
    UNITY_SETUP_INSTANCE_ID(input);
    return TransformObjectToHClip(input.positionOS.xyz);
}

half NukeDepthFragment() : SV_Target
{
    return 0;
}

// ---------------------------------------------------------------------------
// Depth and normals, for SSAO and screen-space reflections

half4 NukeDepthNormalsFragment(NukeVaryings input, bool frontFace : SV_IsFrontFace) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    NukeSurfaceOutput so = NukeEvaluate(input, frontFace);
    float3 normalWS = NormalizeNormalPerPixel(so.normalWS);
#if defined(_GBUFFER_NORMALS_OCT)
    float2 oct = PackNormalOctQuadEncode(normalWS);
    half4 outNormal = half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
#else
    half4 outNormal = half4(normalWS, 0.0);
#endif
#if defined(_WRITE_SMOOTHNESS)
    outNormal.a = so.smoothness;
#endif
    return outNormal;
}

#endif
