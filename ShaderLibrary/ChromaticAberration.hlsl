#ifndef TAOTIE_CHROMATIC_ABERRATION_INCLUDED
#define TAOTIE_CHROMATIC_ABERRATION_INCLUDED

#include "Common.hlsl"

TEXTURE2D(_CASource);

float _CAIntensity;
float2 _CACenter;

#include "PostFXVertex.hlsl"

float4 CAFragment(PostFXVaryings input) : SV_Target
{
    float2 uv = input.screenUV;

    float2 dir = uv - _CACenter;
    float dist = length(dir);
    float2 offset = normalize(dir) * dist * _CAIntensity;

    float r = SAMPLE_TEXTURE2D(_CASource, sampler_linear_clamp, uv + offset).r;
    float g = SAMPLE_TEXTURE2D(_CASource, sampler_linear_clamp, uv).g;
    float b = SAMPLE_TEXTURE2D(_CASource, sampler_linear_clamp, uv - offset).b;
    float a = SAMPLE_TEXTURE2D(_CASource, sampler_linear_clamp, uv).a;

    return float4(r, g, b, a);
}

#endif
