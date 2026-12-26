#ifndef TAOTIE_LIT_SURFACE_INCLUDED
#define TAOTIE_LIT_SURFACE_INCLUDED

struct Attributes {
	float3 positionOS : POSITION;
	float3 normalOS : NORMAL;
	float4 tangentOS : TANGENT;
	float2 baseUV : TEXCOORD0;
	GI_ATTRIBUTE_DATA
	UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings {
	float4 positionCS_SS : SV_POSITION;
	float3 positionWS : VAR_POSITION;
	float3 normalWS : VAR_NORMAL;
	#if defined(_NORMAL_MAP)
		float4 tangentWS : VAR_TANGENT;
	#endif
	float2 baseUV : VAR_BASE_UV;
	#if defined(_DETAIL_MAP)
		float2 detailUV : VAR_DETAIL_UV;
	#endif
	GI_VARYINGS_DATA
	#if defined(TAOTIE_LIT_FORWARD)
		float3 vertexLighting : VAR_VERTEX_LIGHTING;
	#endif
	UNITY_VERTEX_INPUT_INSTANCE_ID
};

Varyings BuildLitVertex (Attributes input) {
	Varyings output;
	UNITY_SETUP_INSTANCE_ID(input);
	UNITY_TRANSFER_INSTANCE_ID(input, output);
	TRANSFER_GI_DATA(input, output);
	output.positionWS = TransformObjectToWorld(input.positionOS);
	output.positionCS_SS = TransformWorldToHClip(output.positionWS);
	output.normalWS = TransformObjectToWorldNormal(input.normalOS);
	#if defined(_NORMAL_MAP)
		output.tangentWS = float4(
			TransformObjectToWorldDir(input.tangentOS.xyz), input.tangentOS.w
		);
	#endif
	output.baseUV = TransformBaseUV(input.baseUV);
	#if defined(_DETAIL_MAP)
		output.detailUV = TransformDetailUV(input.baseUV);
	#endif
	#if defined(TAOTIE_LIT_FORWARD)
		output.vertexLighting = GetVertexLighting(output.positionWS, output.normalWS);
	#endif
	return output;
}

Surface BuildLitSurface(Varyings input, out InputConfig config, out float4 base) {
	config = GetInputConfig(input.positionCS_SS, input.baseUV);
	ClipLOD(config.fragment, unity_LODFade.x);

	#if defined(_MASK_MAP)
		config.useMask = true;
	#endif
	#if defined(_DETAIL_MAP)
		config.detailUV = input.detailUV;
		config.useDetail = true;
	#endif

	base = GetBase(config);
	#if defined(_CLIPPING)
		clip(base.a - GetCutoff(config));
	#endif
	ClipByScreenMask(config.fragment);

	Surface surface;
	surface.position = input.positionWS;
	surface.screenUV = config.fragment.screenUV;
	#if defined(_NORMAL_MAP)
		surface.normal = NormalTangentToWorld(
			GetNormalTS(config), input.normalWS, input.tangentWS
		);
	#else
		surface.normal = normalize(input.normalWS);
	#endif
	surface.interpolatedNormal = surface.normal;
	surface.viewDirection = normalize(_WorldSpaceCameraPos - input.positionWS);
	surface.depth = -TransformWorldToView(input.positionWS).z;
	surface.color = base.rgb;
	#if UNITY_COLORSPACE_GAMMA
		surface.color = SRGBToLinear(surface.color);
	#endif
	#if defined(TAOTIE_LIT_FORWARD)
		surface.alpha = base.a;
	#else
		surface.alpha = 1.0;
	#endif
	surface.metallic = GetMetallic(config);
	surface.occlusion = GetOcclusion(config);
	#if defined(_SSAO_ENABLED)
		surface.occlusion *= SAMPLE_TEXTURE2D(_ScreenSpaceOcclusionTexture,
			sampler_ScreenSpaceOcclusionTexture, config.fragment.screenUV).r;
	#endif
	surface.smoothness = GetSmoothness(config);
	surface.fresnelStrength = GetFresnel(config);
	surface.dither = InterleavedGradientNoise(config.fragment.positionSS, 0);
	#ifndef SHADER_API_GLES
	surface.renderingLayerMask = asuint(unity_RenderingLayer.x);
	#endif
	surface.receiveShadows = INPUT_PROP(_ReceiveShadows) > 0.5;
	return surface;
}

#endif
