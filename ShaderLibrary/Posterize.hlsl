#ifndef TAOTIE_POSTERIZE_INCLUDED
#define TAOTIE_POSTERIZE_INCLUDED

#include "Common.hlsl"

TEXTURE2D(_PosterizeSource);

float _PosterizeLevels;

#include "PostFXVertex.hlsl"

float4 PosterizeFragment(PostFXVaryings input) : SV_Target
{
    float2 uv = input.screenUV;
    float4 source = SAMPLE_TEXTURE2D(_PosterizeSource, sampler_linear_clamp, uv);

    float levels = max(_PosterizeLevels, 2.0);
    float3 result = floor(source.rgb * levels) / (levels - 1.0);

    return float4(result, source.a);
}

#endif
