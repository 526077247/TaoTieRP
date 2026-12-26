#ifndef TAOTIE_LIT_PASS_INCLUDED
#define TAOTIE_LIT_PASS_INCLUDED

#include "Surface.hlsl"
#include "Shadows.hlsl"
#include "Light.hlsl"
#include "BRDF.hlsl"
#include "GI.hlsl"
#include "Lighting.hlsl"
#include "GBuffer.hlsl"

#define TAOTIE_LIT_FORWARD
#include "LitSurface.hlsl"

Varyings LitPassVertex(Attributes input) { return BuildLitVertex(input); }

float4 LitPassFragment (Varyings input) : SV_TARGET {
	UNITY_SETUP_INSTANCE_ID(input);
	InputConfig config;
	float4 base;
	Surface surface = BuildLitSurface(input, config, base);
	#if defined(_PREMULTIPLY_ALPHA)
		BRDF brdf = GetBRDF(surface, true);
	#else
		BRDF brdf = GetBRDF(surface);
	#endif
	GI gi = GetGI(GI_FRAGMENT_DATA(input), surface, brdf);
	#if UNITY_COLORSPACE_GAMMA
		#ifndef LIGHTMAP_ON
			gi.diffuse = SRGBToLinear(gi.diffuse);
		#endif
	#endif
	float3 color = GetLighting(config.fragment, surface, brdf, gi);
	color += input.vertexLighting * brdf.diffuse * surface.occlusion;
	#if UNITY_COLORSPACE_GAMMA
		color += SRGBToLinear(GetEmission(config));
		color = LinearToSRGB(color);
	#else
		color += GetEmission(config);
	#endif

	// DEBUG: 0=off, 1=worldPos, 2=viewDir, 3=normal, 4=albedo, 5=GI diffuse, 6=direct light only, 7=GetLighting only, 8=dir shadow only
	#define DEBUG_STAGE 0
	#if DEBUG_STAGE == 1
		return float4(frac(surface.position * 0.5), 1.0);
	#elif DEBUG_STAGE == 2
		return float4(surface.viewDirection * 0.5 + 0.5, 1.0);
	#elif DEBUG_STAGE == 3
		return float4(surface.normal * 0.5 + 0.5, 1.0);
	#elif DEBUG_STAGE == 4
		return float4(surface.color, 1.0);
	#elif DEBUG_STAGE == 5
		return float4(gi.diffuse, 1.0);
	#elif DEBUG_STAGE == 6
		float3 indirect = IndirectBRDF(surface, brdf, gi.diffuse, gi.specular);
		return float4(color - indirect, 1.0);
	#elif DEBUG_STAGE == 7
		return float4(GetLighting(config.fragment, surface, brdf, gi), 1.0);
	#elif DEBUG_STAGE == 8
	{
		ShadowData sd = GetShadowData(surface);
		DirectionalShadowData dsd = GetDirectionalShadowData(0, sd);
		float atten = GetDirectionalShadowAttenuation(dsd, sd, surface);
		return float4(atten, atten, atten, 1.0);
	}
	#elif DEBUG_STAGE == 9
		return float4(surface.interpolatedNormal * 0.5 + 0.5, 1.0);
	#endif

	return float4(color, GetFinalAlpha(surface.alpha));
}

#endif