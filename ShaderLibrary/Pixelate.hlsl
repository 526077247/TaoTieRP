#ifndef TAOTIE_PIXELATE_INCLUDED
#define TAOTIE_PIXELATE_INCLUDED

#include "Common.hlsl"

TEXTURE2D(_PixelateSource);

float _PixelateCellSize;
float4 _PixelateTexelSize;

#include "PostFXVertex.hlsl"

float4 PixelateFragment(PostFXVaryings input) : SV_Target
{
    float2 uv = input.screenUV;

    float cellSize = max(_PixelateCellSize, 1.0);
    float2 pixels = _PixelateTexelSize.zw;
    float2 grid = pixels / cellSize;

    float2 cell = floor(uv * grid) / grid;
    float2 centerUV = (cell + 0.5 / grid);

    float4 source = SAMPLE_TEXTURE2D(_PixelateSource, sampler_point_clamp, centerUV);

    return source;
}

#endif
