#ifndef TAOTIE_DEFERRED_GBUFFER_PASS_INCLUDED
#define TAOTIE_DEFERRED_GBUFFER_PASS_INCLUDED

#include "Common.hlsl"
#include "Surface.hlsl"
#include "Shadows.hlsl"
#include "Light.hlsl"
#include "BRDF.hlsl"
#include "GI.hlsl"
#include "GBuffer.hlsl"
#include "LitInput.hlsl"

#include "LitSurface.hlsl"

Varyings DeferredGBufferPassVertex(Attributes input) { return BuildLitVertex(input); }

GBufferOutput DeferredGBufferPassFragment (Varyings input) {
    UNITY_SETUP_INSTANCE_ID(input);
    InputConfig config;
    float4 base;
    Surface surface = BuildLitSurface(input, config, base);
    BRDF brdf = GetBRDF(surface);
    GI gi = GetGI(GI_FRAGMENT_DATA(input), surface, brdf);
    #if UNITY_COLORSPACE_GAMMA
        #ifndef LIGHTMAP_ON
            gi.diffuse = SRGBToLinear(gi.diffuse);
        #endif
    #endif

    // Reflection probes and material Fresnel are only available during the object draw.
    float3 indirect = IndirectBRDF(surface, brdf, gi.diffuse, gi.specular);
    float3 emission = GetEmission(config);
    #if UNITY_COLORSPACE_GAMMA
        emission = SRGBToLinear(emission);
    #endif

    GBufferOutput output;
    output.albedoAO = float4(base.rgb, surface.occlusion);
    output.normalMS = float4(EncodeNormal(surface.normal), surface.metallic, surface.smoothness);
    output.emission = PackGBufferEmission(emission + indirect, surface.renderingLayerMask);
    return output;
}

#endif
