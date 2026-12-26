#ifndef TAOTIE_POSTFX_VERTEX_INCLUDED
#define TAOTIE_POSTFX_VERTEX_INCLUDED

struct PostFXVaryings
{
    float4 positionCS : SV_POSITION;
    float2 screenUV : TEXCOORD0;
};

PostFXVaryings PostFXVertex(float3 positionOS : POSITION, float2 uv : TEXCOORD0)
{
    PostFXVaryings output;
    output.positionCS = float4(positionOS.xy, 0.0, 1.0);
    output.screenUV = uv;
    if (_ProjectionParams.x < 0.0)
        output.screenUV.y = 1.0 - output.screenUV.y;
    return output;
}

#endif
