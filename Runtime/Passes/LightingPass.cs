using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TaoTie.RenderPipelines
{
	public class LightingPass
	{
		static readonly ProfilingSampler sampler = new("Lighting");
		private const int maxDirLightCount = 4;

		private static int maxOtherLightCount = SystemInfo.graphicsDeviceType switch
		{
			GraphicsDeviceType.OpenGLES2 => 8,
			GraphicsDeviceType.OpenGLES3 => 32,
			_ => 256,
		};

		static int effectiveWordsPerTile => math.max(1, ((notOpenGLES ? s_otherLightCount : maxOtherLightCount) + 31) >> 5);

		private static readonly bool notOpenGLES = SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES2 &&
		                                           SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES3 &&
		                                           SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLCore;
		

		private static readonly int
			dirLightCountId = Shader.PropertyToID("_DirectionalLightCount"),
			dirLightColorsId = Shader.PropertyToID("_DirectionalLightColors"),
			dirLightDirectionsAndMasksId = Shader.PropertyToID("_DirectionalLightDirectionsAndMasks"),
			dirLightShadowDataId = Shader.PropertyToID("_DirectionalLightShadowData"),
			tileBitmaskTexId = Shader.PropertyToID("_ForwardPlusTileBitmaskTex"),
			tileBitmaskBufId = Shader.PropertyToID("_ForwardPlusTileBitmaskBuf"),
			zBinTexId = Shader.PropertyToID("_ForwardPlusZBinTex"),
			zBinBufId = Shader.PropertyToID("_ForwardPlusZBinBuf"),
			tileSettingsId = Shader.PropertyToID("_ForwardPlusTileSettings"),
			dataSizeId = Shader.PropertyToID("_ForwardPlusDataSize"),
			zBinParamsId = Shader.PropertyToID("_ZBinParams"),
			depthTexID = Shader.PropertyToID("_CameraDepthTexture");

		static readonly Vector4[]
			dirLightColors = new Vector4[maxDirLightCount],
			dirLightDirectionsAndMasks = new Vector4[maxDirLightCount],
			dirLightShadowData = new Vector4[maxDirLightCount];

		static readonly int
			otherLightCountId = Shader.PropertyToID("_OtherLightCount"),
			otherLightColorsId = Shader.PropertyToID("_OtherLightColors"),
			otherLightPositionsId = Shader.PropertyToID("_OtherLightPositions"),
			otherLightDirectionsAndMasksId =
				Shader.PropertyToID("_OtherLightDirectionsAndMasks"),
			otherLightSpotAnglesId = Shader.PropertyToID("_OtherLightSpotAngles"),
			otherLightShadowDataId = Shader.PropertyToID("_OtherLightShadowData");

		static Vector4[]
			otherLightColors = new Vector4[maxOtherLightCount],
			otherLightPositions = new Vector4[maxOtherLightCount],
			otherLightDirectionsAndMasks = new Vector4[maxOtherLightCount],
			otherLightSpotAngles = new Vector4[maxOtherLightCount],
			otherLightShadowData = new Vector4[maxOtherLightCount];

		// _VertexLightCount = total (pixel + vertex) lights in shared _OtherLight arrays
		static int totalLightCount;
		static readonly int vertexLightCountId = Shader.PropertyToID("_VertexLightCount");

		// Candidate classification arrays (reused per frame)
		static int[] s_pixelCandidates, s_vertexCandidates;
		static float[] s_pixelScores, s_vertexScores;
		static int s_pixelCandidateCount, s_vertexCandidateCount;

		static readonly int
			dirCookieMatrixId = Shader.PropertyToID("_DirLightCookieMatrix"),
			otherCookieMatrixId = Shader.PropertyToID("_OtherLightCookieMatrix"),
			dirCookieEnabledId = Shader.PropertyToID("_DirLightCookieEnabled"),
			otherCookieEnabledId = Shader.PropertyToID("_OtherLightCookieEnabled");

		const int maxCookieOtherLightCount = 8;

		static readonly Matrix4x4[]
			dirCookieMatrices = new Matrix4x4[maxDirLightCount],
			otherCookieMatrices = new Matrix4x4[maxCookieOtherLightCount];

		static readonly float[]
			dirCookieEnabled = new float[maxDirLightCount],
			otherCookieEnabled = new float[maxCookieOtherLightCount];

		static readonly int[] dirCookieTexIDs =
		{
			Shader.PropertyToID("_DirLightCookie0"),
			Shader.PropertyToID("_DirLightCookie1"),
			Shader.PropertyToID("_DirLightCookie2"),
			Shader.PropertyToID("_DirLightCookie3"),
		};

		static readonly int[] otherCookieTexIDs =
		{
			Shader.PropertyToID("_OtherLightCookie0"),
			Shader.PropertyToID("_OtherLightCookie1"),
			Shader.PropertyToID("_OtherLightCookie2"),
			Shader.PropertyToID("_OtherLightCookie3"),
			Shader.PropertyToID("_OtherLightCookie4"),
			Shader.PropertyToID("_OtherLightCookie5"),
			Shader.PropertyToID("_OtherLightCookie6"),
			Shader.PropertyToID("_OtherLightCookie7"),
		};
		
		static int activeCookieCount;
		static readonly Texture[] dirCookieTextures = new Texture[maxDirLightCount];
		static readonly Texture[] otherCookieTextures = new Texture[maxCookieOtherLightCount];

		static float RenderLayerMaskToFloat(int mask)
		{
			// 0x7FFFFFFF (Everything) = NaN as asfloat → GPU undefined.
			// Use 0x00FFFFFF sentinel; HLSL treats it as all-layers-match.
			// All other values use (float) value cast — produces normal (non-denorm)
			// floats that survive CBUFFER without flushing. Powers of 2 (single layers)
			// are always exact in float32.
			if (mask == 0x7FFFFFFF)
				return (float)0x00FFFFFF;
			return (float)mask;
		}

		CullingResults cullingResults;
		readonly Shadows shadows = new();

		int dirLightCount, otherLightCount;

		// Static tile state 閳?accessible from ForwardPlusCullPass
		static Vector2 s_screenUVToTileCoords;
		static Vector2Int s_tileCount;
		static Vector2Int s_tileDataTexSize;
		static int s_otherLightCount;
		static int s_zBinCount;
		static int s_maxLightsPerTile;
		static float s_cameraNear, s_cameraFar;
		static bool s_useForwardPlus;
		static bool s_useDeferred;
		static bool s_useDepth25D;
		static Vector2Int s_screenSize;
		static int TileCount => s_tileCount.x * s_tileCount.y;

		static Vector4[] lightBounds = new Vector4[maxOtherLightCount];

		// Static arrays for light priority selection (avoid per-frame allocation)
		static NativeArray<int4> tileBounds;
		static JobHandle tileJob;
		static NativeArray<uint> tileBitmaskArray;
		private static Texture2D tileBitmaskTexture;
		private static ComputeBuffer tileBitmaskBuffer;

		static NativeArray<uint> zBinData;
		private static Texture2D zBinTexture;
		private static ComputeBuffer zBinBuffer;

		static NativeArray<float2> lightZRangesNative;
		static ComputeBuffer lightZRangesBuffer;

		public static ComputeShader CullComputeShader { get; set; }
		static int cullKernel = -1, clearKernel = -1;
		static bool cullKernelChecked = false;
		static ComputeBuffer lightBoundsBuffer;

		static Texture2D dummyTexture;

		static void EnsureDummyTexture()
		{
			if (dummyTexture == null)
			{
				dummyTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
				dummyTexture.SetPixel(0, 0, Color.white);
				dummyTexture.Apply(false);
				dummyTexture.filterMode = FilterMode.Point;
				dummyTexture.wrapMode = TextureWrapMode.Clamp;
				dummyTexture.name = "Dummy";
			}
		}

		static bool tileDataDirty = true;

		Vector3 cameraPosition;

		public void Setup(
			CullingResults cullingResults, Vector2Int attachmentSize,
			ShadowSettings shadowSettings, int renderingLayerMask, bool useForwardPlus, bool useDeferred,
			bool useDepth25D, Camera camera)
		{
			this.cullingResults = cullingResults;
			shadows.Setup(cullingResults, shadowSettings, camera);
			s_useForwardPlus = useForwardPlus;
			s_useDeferred = useDeferred;
			s_useDepth25D = useDepth25D;
			if (useForwardPlus)
			{
				s_maxLightsPerTile = shadowSettings.other.maxLightsPerTile;
				s_zBinCount = shadowSettings.other.zBinCount;
				s_viewMatrix = camera.worldToCameraMatrix;
				s_cameraNear = camera.nearClipPlane;
				s_cameraFar = camera.farClipPlane;
				cameraPosition = camera.transform.position;
				s_screenSize = new Vector2Int(attachmentSize.x, attachmentSize.y);
				float tileScreenPixelSize = (float) ShadowSettings.Other.TileSize.Off;
				if (s_maxLightsPerTile > 0)
				{
					tileScreenPixelSize =
						shadowSettings.other.tileSize <= 0 ? 32f : (float) shadowSettings.other.tileSize;
#if UNITY_WEBGL && !UNITY_EDITOR
					tileScreenPixelSize = Mathf.Max(32f, tileScreenPixelSize);
#else
					if (!notOpenGLES) tileScreenPixelSize = Mathf.Max(32f, tileScreenPixelSize);
#endif
				}

				// Bitmask makes memory cost fixed (wordsPerTile * sizeof(uint) per tile),
				// so smaller tiles give tighter culling without memory penalty.
				// Auto-scale down for high resolutions but cap at user tile size (no upscale).
				float scaleFactor = Mathf.Pow(2,
					Mathf.FloorToInt(Mathf.Sqrt((attachmentSize.x / 1366f) * (attachmentSize.y / 768f)) - 0.1f));
				tileScreenPixelSize = Mathf.Max(tileScreenPixelSize, tileScreenPixelSize / scaleFactor);
				s_screenUVToTileCoords.x = attachmentSize.x / tileScreenPixelSize;
				s_screenUVToTileCoords.y = attachmentSize.y / tileScreenPixelSize;
				s_tileCount.x = Mathf.CeilToInt(s_screenUVToTileCoords.x);
				s_tileCount.y = Mathf.CeilToInt(s_screenUVToTileCoords.y);
			}

			SetupLights(renderingLayerMask, shadowSettings);
		}

		// Strict comparison and swaps preserve tie order, including shadow and cookie indices.
		static void SelectLights(float[] scores, int[] indices, int count, int limit)
		{
			for (int a = 0; a < limit; a++)
			{
				int best = a;
				for (int b = a + 1; b < count; b++)
					if (scores[b] > scores[best]) best = b;
				if (best == a) continue;
				(scores[a], scores[best]) = (scores[best], scores[a]);
				(indices[a], indices[best]) = (indices[best], indices[a]);
			}
		}

		void SetupLights(int renderingLayerMask, ShadowSettings shadowSettings)
		{
			NativeArray<VisibleLight> visibleLights = cullingResults.visibleLights;
			int i;
			dirLightCount = otherLightCount = 0;
			totalLightCount = 0;
			activeCookieCount = 0;
			s_otherLightCount = 0;
			s_pixelCandidateCount = 0;
			s_vertexCandidateCount = 0;

			// Ensure candidate arrays
			int visCount = visibleLights.Length;
			if (s_pixelCandidates == null || s_pixelCandidates.Length < visCount)
			{

				s_pixelCandidates = new int[visCount];
				s_pixelScores = new float[visCount];
				s_vertexCandidates = new int[visCount];
				s_vertexScores = new float[visCount];
			}

			// First pass: process Directional lights + collect Other light candidates
			// Classified by Light.renderMode: Important→pixel, NotImportant→vertex, Auto→pixel
			for (i = 0; i < visibleLights.Length; i++)
			{
				VisibleLight visibleLight = visibleLights[i];
				Light light = visibleLight.light;
				if ((light.renderingLayerMask & renderingLayerMask) != 0)
				{
					switch (visibleLight.lightType)
					{
						case LightType.Directional:
							if (dirLightCount < maxDirLightCount &&
							    dirLightCount < shadowSettings.directional.maxLightCount)
							{
								SetupDirectionalLight(
									dirLightCount++, i, ref visibleLight, light);
							}

							break;
						case LightType.Point:
						case LightType.Spot:
							Color c = visibleLight.finalColor;
							float brightness = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
							Rect r = visibleLight.screenRect;
							float screenArea = r.width * r.height;
							Vector4 lightPos4 = visibleLight.localToWorldMatrix.GetColumn(3);
							Vector3 lightPos = new(lightPos4.x, lightPos4.y, lightPos4.z);
							float distSqr = Vector3.SqrMagnitude(lightPos - cameraPosition);
							float score = brightness * screenArea / Mathf.Max(distSqr, 1f);

							// Deferred: all lights go to pixel path (no vertex lights)
							if (s_useDeferred)
							{
								s_pixelCandidates[s_pixelCandidateCount] = i;
								s_pixelScores[s_pixelCandidateCount] = score;
								s_pixelCandidateCount++;
							}
							else if (light.renderMode == LightRenderMode.ForceVertex)
							{
								s_vertexCandidates[s_vertexCandidateCount] = i;
								s_vertexScores[s_vertexCandidateCount] = score;
								s_vertexCandidateCount++;
							}
							else
							{
								// ForcePixel and Auto both start as pixel candidates
								s_pixelCandidates[s_pixelCandidateCount] = i;
								s_pixelScores[s_pixelCandidateCount] = score;
								// Boost ForcePixel lights so they sort higher and are never demoted
								if (light.renderMode == LightRenderMode.ForcePixel)
									s_pixelScores[s_pixelCandidateCount] += 1e9f;
								s_pixelCandidateCount++;
							}
							break;
					}
				}
			}

			int limit = s_useForwardPlus ? s_maxLightsPerTile * TileCount :
				s_useDeferred ? s_pixelCandidateCount : shadowSettings.maxOtherLights;
			int max = Mathf.Min(limit, maxOtherLightCount);

			// Sort pixel candidates by score (descending)
			int pixelLimit = Mathf.Min(s_pixelCandidateCount, max);
			if (s_pixelCandidateCount > max)
			{
				SelectLights(s_pixelScores, s_pixelCandidates, s_pixelCandidateCount, max);

				// Preserve the original demotion order and priority.
				if (!s_useDeferred)
				{
					for (int a = pixelLimit; a < s_pixelCandidateCount; a++)
					{
						s_vertexCandidates[s_vertexCandidateCount] = s_pixelCandidates[a];
						// Boost demoted pixel lights above ForceVertex: ForcePixel (+2e9f) > Auto (+1e9f) > ForceVertex (0)
						s_vertexScores[s_vertexCandidateCount] = s_pixelScores[a] % 1e9f + 1e9f;
						s_vertexCandidateCount++;
					}
				}
			}

			s_otherLightCount = otherLightCount = pixelLimit;
			int vertexCount = Mathf.Min(s_vertexCandidateCount, maxOtherLightCount - pixelLimit);
			SelectLights(s_vertexScores, s_vertexCandidates, s_vertexCandidateCount, vertexCount);
			totalLightCount = pixelLimit + vertexCount;
			for (i = 0; i < totalLightCount; i++)
			{
				bool vertex = i >= pixelLimit;
				int vi = vertex ? s_vertexCandidates[i - pixelLimit] : s_pixelCandidates[i];
				var visible = visibleLights[vi];
				if (s_useForwardPlus && !vertex)
				{
					var r = visible.screenRect;
					lightBounds[i] = new Vector4(r.xMin, r.yMin, r.xMax, r.yMax);
				}
				SetupOtherLight(i, vi, ref visible, vertex);
			}

			if (s_useForwardPlus)
			{
				tileJob.Complete();
				EnsureComputeKernel();
				EnsureTileBuffers(s_tileCount);

				EnsureLightZRangesNative();
				ComputeLightZRanges();
				BuildZBinData();
				bool useGpuCompute = notOpenGLES && CullComputeShader != null && cullKernel >= 0;
				if (!useGpuCompute)
					BuildTileBitmaskJob();
				tileDataDirty = true;
			}
		}

		static void ComputeLightZRanges()
		{
			for (int i = 0; i < s_otherLightCount; i++)
			{
				Vector3 lightWorldPos = new(
					otherLightPositions[i].x,
					otherLightPositions[i].y,
					otherLightPositions[i].z);
				Vector3 camPos = s_viewMatrix.MultiplyPoint(lightWorldPos);
				float centerZ = -camPos.z;
				float range = Mathf.Sqrt(1f / Mathf.Max(otherLightPositions[i].w, 0.00001f));
				lightZRangesNative[i] = new float2(
					Mathf.Max(centerZ - range, s_cameraNear),
					Mathf.Min(centerZ + range, s_cameraFar));
			}
		}

		static Matrix4x4 s_viewMatrix;

		void BuildZBinData()
		{
			int wpt = effectiveWordsPerTile;
			int zBinTotal = s_zBinCount * wpt;
			if (!zBinData.IsCreated || zBinData.Length < zBinTotal)
			{
				if (zBinData.IsCreated) zBinData.Dispose();
				zBinData = new NativeArray<uint>(zBinTotal, Allocator.Persistent);
			}
			unsafe
			{
				UnsafeUtility.MemSet(zBinData.GetUnsafePtr(), 0, zBinTotal * sizeof(uint));
			}
			float invDepthRange = 1f / Mathf.Max(s_cameraFar - s_cameraNear, 0.0001f);
			for (int i = 0; i < s_otherLightCount; i++)
			{
				int binMin = Mathf.Clamp(
					Mathf.FloorToInt((lightZRangesNative[i].x - s_cameraNear) * invDepthRange * s_zBinCount),
					0, s_zBinCount - 1);
				int binMax = Mathf.Clamp(
					Mathf.CeilToInt((lightZRangesNative[i].y - s_cameraNear) * invDepthRange * s_zBinCount),
					0, s_zBinCount - 1);
				int wordIdx = i / 32;
				uint bitMask = 1u << (i % 32);
				for (int b = binMin; b <= binMax; b++)
					zBinData[b * wpt + wordIdx] |= bitMask;
			}
		}

		void Render(RenderGraphContext context)
		{
			CommandBuffer buffer = context.cmd;
			buffer.SetGlobalFloat(dirLightCountId, dirLightCount);
			if (dirLightCount > 0)
			{
				buffer.SetGlobalVectorArray(dirLightColorsId, dirLightColors);
				buffer.SetGlobalVectorArray(
					dirLightDirectionsAndMasksId, dirLightDirectionsAndMasks);
				buffer.SetGlobalVectorArray(
					dirLightShadowDataId, dirLightShadowData);
			}

			buffer.SetGlobalFloat(otherLightCountId, otherLightCount);
			buffer.SetGlobalFloat(vertexLightCountId, totalLightCount);
			if (totalLightCount > 0)
			{
				buffer.SetGlobalVectorArray(otherLightColorsId, otherLightColors);
				buffer.SetGlobalVectorArray(
					otherLightPositionsId, otherLightPositions);
				buffer.SetGlobalVectorArray(
					otherLightDirectionsAndMasksId, otherLightDirectionsAndMasks);
				buffer.SetGlobalVectorArray(
					otherLightSpotAnglesId, otherLightSpotAngles);
				buffer.SetGlobalVectorArray(
					otherLightShadowDataId, otherLightShadowData);
			}

			if (activeCookieCount > 0)
			{
				EnsureDummyTexture();
				buffer.SetGlobalMatrixArray(dirCookieMatrixId, dirCookieMatrices);
				buffer.SetGlobalFloatArray(dirCookieEnabledId, dirCookieEnabled);
				for (int ci = 0; ci < maxDirLightCount; ci++)
					buffer.SetGlobalTexture(dirCookieTexIDs[ci],
						dirCookieTextures[ci] != null ? dirCookieTextures[ci] : dummyTexture);
				buffer.SetGlobalMatrixArray(otherCookieMatrixId, otherCookieMatrices);
				buffer.SetGlobalFloatArray(otherCookieEnabledId, otherCookieEnabled);
				for (int ci = 0; ci < otherCookieTexIDs.Length; ci++)
				{
					buffer.SetGlobalTexture(otherCookieTexIDs[ci],
						otherCookieTextures[ci] != null ? otherCookieTextures[ci] : dummyTexture);
				}
			}

			shadows.Render(context);
			if (!s_useForwardPlus)
				buffer.SetGlobalVector(tileSettingsId, new Vector4(0f, 0f, 0f, 0f));
			context.renderContext.ExecuteCommandBuffer(buffer);
			buffer.Clear();
		}

		/// <summary>
		/// Dispatch Forward+ compute culling and set global tile/ZBin buffers.
		/// Called by ForwardPlusCullPass after depth texture is available.
		/// Compute shader reads _CameraDepthTexture global (set by DepthPrePass).
		/// </summary>
		public static void RenderForwardPlusCull(CommandBuffer buffer)
		{
			if (!s_useForwardPlus) return;
			bool canUseBuffer = notOpenGLES && tileBitmaskBuffer != null;
			bool useGpuCompute = canUseBuffer && CullComputeShader != null && cullKernel >= 0;
			if (tileDataDirty)
			{
				if (!useGpuCompute) tileJob.Complete();
				if (useGpuCompute)
				{
					if (s_otherLightCount > 0) lightBoundsBuffer.SetData(lightBounds, 0, 0, s_otherLightCount);
					if (s_useDepth25D && s_otherLightCount > 0) lightZRangesBuffer.SetData(lightZRangesNative, 0, 0, s_otherLightCount);
					CullComputeShader.SetBuffer(cullKernel, "_LightBounds", lightBoundsBuffer);
					CullComputeShader.SetBuffer(cullKernel, "_LightZRanges", lightZRangesBuffer);
					CullComputeShader.SetBuffer(cullKernel, "_TileBitmask", tileBitmaskBuffer);
					CullComputeShader.SetInt("_LightCount", s_otherLightCount);
					CullComputeShader.SetVector("_TileCount", new Vector4(
						s_tileCount.x, s_tileCount.y, s_tileDataTexSize.x, effectiveWordsPerTile));
					CullComputeShader.SetVector("_ScreenUVToTileCoords", s_screenUVToTileCoords);
					CullComputeShader.SetVector("_ScreenSize", new Vector2(s_screenSize.x, s_screenSize.y));
					// Set depth texture for 2.5D culling (only when DepthPrePass is available)
					CullComputeShader.SetInt("_UseDepth25D", s_useDepth25D ? 1 : 0);
					
					Texture depthTex = Shader.GetGlobalTexture(depthTexID);
					if (depthTex == null)
					{
						EnsureDummyTexture();
						depthTex = dummyTexture;
					}
					CullComputeShader.SetTexture(cullKernel, "_DepthTexture", depthTex);
					float n = s_cameraNear;
					float f = s_cameraFar;
					float fn = f * n;
					float range = f - n;
					Vector4 zBufferParams = SystemInfo.usesReversedZBuffer
						? new Vector4(-1 + f / n, 1, range / fn, 1 / f)
						: new Vector4(1 - f / n, f / n, -range / fn, 1 / n);
					CullComputeShader.SetVector("_DepthZBufferParams", zBufferParams);
					CullComputeShader.SetBuffer(clearKernel, "_TileBitmask", tileBitmaskBuffer);
					buffer.DispatchCompute(CullComputeShader, clearKernel, (s_tileCount.x + 7) / 8, (s_tileCount.y + 7) / 8, 1);
					if (s_otherLightCount > 0)
						buffer.DispatchCompute(CullComputeShader, cullKernel, s_otherLightCount, 1, 1);
				}
				else if (canUseBuffer)
				{
					tileBitmaskBuffer.SetData(tileBitmaskArray, 0, 0, TileCount * effectiveWordsPerTile);
				}
				else
				{
					tileBitmaskTexture.SetPixelData(tileBitmaskArray.Reinterpret<float>(), 0);
					tileBitmaskTexture.Apply(false);
				}

				if (canUseBuffer && zBinBuffer != null)
					zBinBuffer.SetData(zBinData, 0, 0, s_zBinCount * effectiveWordsPerTile);
				else if (zBinTexture != null)
				{
					zBinTexture.SetPixelData(zBinData.Reinterpret<float>(), 0);
					zBinTexture.Apply(false);
				}

				tileDataDirty = false;
			}

			if (canUseBuffer)
			{
				buffer.SetGlobalBuffer(tileBitmaskBufId, tileBitmaskBuffer);
				buffer.SetGlobalBuffer(zBinBufId, zBinBuffer);
			}
			else
			{
				buffer.SetGlobalTexture(tileBitmaskTexId, tileBitmaskTexture);
				buffer.SetGlobalTexture(zBinTexId, zBinTexture);
			}

			buffer.SetGlobalVector(dataSizeId, new Vector4(
				s_tileDataTexSize.x, s_zBinCount, effectiveWordsPerTile, 0));
			buffer.SetGlobalVector(zBinParamsId, new Vector4(
				s_zBinCount, s_cameraNear,
				1f / Mathf.Max(s_cameraFar - s_cameraNear, 0.0001f),
				s_cameraFar));
			buffer.SetGlobalVector(tileSettingsId, new Vector4(
				s_screenUVToTileCoords.x, s_screenUVToTileCoords.y,
				s_tileCount.x,
				effectiveWordsPerTile));
		}

		static Color GetFinalColor(ref VisibleLight visibleLight)
		{
			Color color = visibleLight.finalColor;
			if (QualitySettings.activeColorSpace == ColorSpace.Gamma)
				color = color.linear;
			return color;
		}

		void SetupDirectionalLight(
			int index, int visibleIndex, ref VisibleLight visibleLight, Light light)
		{
			dirLightColors[index] = GetFinalColor(ref visibleLight);
			Vector4 dirAndMask = -visibleLight.localToWorldMatrix.GetColumn(2);
			dirAndMask.w = RenderLayerMaskToFloat(light.renderingLayerMask);
			dirLightDirectionsAndMasks[index] = dirAndMask;
			dirLightShadowData[index] =
				shadows.ReserveDirectionalShadows(light, visibleIndex);
			if (light.cookie != null)
			{
				Matrix4x4 worldToLight = visibleLight.localToWorldMatrix.inverse;
				float cookieSize = light.cookieSize;
				if (cookieSize <= 0f) cookieSize = 1f;
				float scale = 1f / cookieSize;
				Matrix4x4 ortho = Matrix4x4.Ortho(-0.5f, 0.5f, -0.5f, 0.5f, -0.5f, 0.5f);
				Matrix4x4 scaleM = Matrix4x4.Scale(new Vector3(scale, scale, 1));
				dirCookieMatrices[index] = ortho * scaleM * worldToLight;
				dirCookieEnabled[index] = 1f;
				activeCookieCount++;
				dirCookieTextures[index] = light.cookie;
			}
			else
			{
				dirCookieEnabled[index] = 0f;
				dirCookieTextures[index] = null;
			}
		}

		void SetupOtherLight(int index, int visibleIndex, ref VisibleLight visibleLight, bool vertex)
		{
			Light light = visibleLight.light;
			bool spot = visibleLight.lightType == LightType.Spot;
			var position = visibleLight.localToWorldMatrix.GetColumn(3);
			position.w = 1f / Mathf.Max(visibleLight.range * visibleLight.range, 0.00001f);
			var direction = spot ? -visibleLight.localToWorldMatrix.GetColumn(2) : Vector4.zero;
			if (spot || !vertex) direction.w = RenderLayerMaskToFloat(light.renderingLayerMask);
			otherLightColors[index] = GetFinalColor(ref visibleLight);
			otherLightPositions[index] = position;
			otherLightDirectionsAndMasks[index] = direction;
			otherLightShadowData[index] = vertex ? Vector4.zero : shadows.ReserveOtherShadows(light, visibleIndex);
			if (!spot)
			{
				otherLightSpotAngles[index] = new Vector4(0f, 1f);
				return;
			}

			float inner = Mathf.Cos(Mathf.Deg2Rad * 0.5f * light.innerSpotAngle);
			float outer = Mathf.Cos(Mathf.Deg2Rad * 0.5f * visibleLight.spotAngle);
			float inv = 1f / Mathf.Max(inner - outer, 0.001f);
			otherLightSpotAngles[index] = new Vector4(inv, -outer * inv);
			if (vertex) return;

			Texture cookie = light.cookie;
			if (cookie) activeCookieCount++;
			if (index >= maxCookieOtherLightCount) return;
			otherCookieTextures[index] = cookie;
			otherCookieEnabled[index] = cookie ? 1f : 0f;
			var matrix = Matrix4x4.identity;
			if (cookie)
			{
				var projection = Matrix4x4.Perspective(visibleLight.spotAngle, 1f, 0.001f, visibleLight.range);
				projection.m22 = -projection.m22;
				matrix = projection * visibleLight.localToWorldMatrix.inverse;
			}
			otherCookieMatrices[index] = matrix;
		}

		public static void Dispose()
		{
			Shadows.ReleaseAtlas();
			tileJob.Complete();
			if (tileBitmaskArray.IsCreated) tileBitmaskArray.Dispose();
			if (zBinData.IsCreated) zBinData.Dispose();
			if (tileBounds.IsCreated) tileBounds.Dispose();
			if (lightZRangesNative.IsCreated) lightZRangesNative.Dispose();
			if (tileBitmaskTexture != null) Object.DestroyImmediate(tileBitmaskTexture);
			if (zBinTexture != null) Object.DestroyImmediate(zBinTexture);
			if (dummyTexture != null) Object.DestroyImmediate(dummyTexture);
			tileBitmaskBuffer?.Release();
			zBinBuffer?.Release();
			lightBoundsBuffer?.Release();
			lightZRangesBuffer?.Release();

			cullKernel = -1;
			cullKernelChecked = false;
		}

		public static ShadowTextures Record(
			RenderGraph renderGraph,
			CullingResults cullingResults, Vector2Int attachmentSize, ShadowSettings shadowSettings,
			int renderingLayerMask, bool useForwardPlus, bool useDeferred, bool useDepth25D, Camera camera)
		{
			using RenderGraphBuilder builder = renderGraph.AddRenderPass(
				sampler.name, out LightingPass pass, sampler);
			builder.SetRenderFunc<LightingPass>(
				static (pass, context) => pass.Render(context));
			pass.Setup(cullingResults, attachmentSize, shadowSettings,
				renderingLayerMask, useForwardPlus,useDeferred, useDepth25D, camera);
			builder.AllowPassCulling(false);
			return pass.shadows.GetRenderTextures(renderGraph, builder);
		}

		static readonly TextureFormat rFormat = GetSupportedSingleChannelFormat();

		static TextureFormat GetSupportedSingleChannelFormat()
		{
			if (SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, FormatUsage.Sample))
				return TextureFormat.RFloat;
			if (SystemInfo.IsFormatSupported(GraphicsFormat.R16_SFloat, FormatUsage.Sample))
				return TextureFormat.RHalf;
			if (SystemInfo.IsFormatSupported(GraphicsFormat.R16_UNorm, FormatUsage.Sample))
				return TextureFormat.R16;
			return TextureFormat.R8;
		}

		void EnsureComputeKernel()
		{
			if (cullKernelChecked) return;
			cullKernelChecked = true;
#if !UNITY_WEBGL || UNITY_EDITOR
			if (CullComputeShader != null && SystemInfo.supportsComputeShaders &&
			    CullComputeShader.HasKernel("CullLights") && CullComputeShader.HasKernel("ClearTiles"))
			{
				cullKernel = CullComputeShader.FindKernel("CullLights");
				clearKernel = CullComputeShader.FindKernel("ClearTiles");
			}
#endif
		}

		void EnsureLightZRangesNative()
		{
			int size = maxOtherLightCount;
			if (!lightZRangesNative.IsCreated || lightZRangesNative.Length < size)
			{
				if (lightZRangesNative.IsCreated) lightZRangesNative.Dispose();
				lightZRangesNative = new NativeArray<float2>(size, Allocator.Persistent);
			}
		}

		static void BuildTileBitmaskJob()
		{
			if (!tileBounds.IsCreated)
				tileBounds = new NativeArray<int4>(maxOtherLightCount, Allocator.Persistent);
			for (int i = 0; i < s_otherLightCount; i++)
			{
				Vector4 b = lightBounds[i];
				tileBounds[i] = new int4(
					math.max(0, (int)math.ceil(b.x * s_screenUVToTileCoords.x) - 1),
					math.max(0, (int)math.ceil(b.y * s_screenUVToTileCoords.y) - 1),
					math.min(s_tileCount.x - 1, (int)math.floor(b.z * s_screenUVToTileCoords.x)),
					math.min(s_tileCount.y - 1, (int)math.floor(b.w * s_screenUVToTileCoords.y)));
			}
			tileJob = new TileCullJob
			{
				bounds = tileBounds, lightCount = s_otherLightCount,
				stride = s_tileDataTexSize.x, wordsPerTile = effectiveWordsPerTile,
				masks = tileBitmaskArray
			}.Schedule(s_tileCount.y, 2);
		}

		static void EnsureBuffer(ref ComputeBuffer buffer, int count, int stride)
		{
			if (buffer != null && buffer.IsValid() && buffer.count >= count) return;
			buffer?.Release();
			buffer = new ComputeBuffer(count, stride);
		}

		static void EnsureMap(ref Texture2D map, int width, int height)
		{
			if (map && map.width >= width && map.height >= height) return;
			CoreUtils.Destroy(map);
			map = new Texture2D(width, height, rFormat, false)
			{
				filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
			};
		}

		static void EnsureTileBuffers(Vector2Int size)
		{
			int words = effectiveWordsPerTile;
			s_tileDataTexSize = size;
#if !UNITY_WEBGL || UNITY_EDITOR
			if (notOpenGLES)
			{
				EnsureBuffer(ref tileBitmaskBuffer, TileCount * words, sizeof(uint));
				EnsureBuffer(ref zBinBuffer, s_zBinCount * words, sizeof(uint));
				if (CullComputeShader != null && cullKernel >= 0)
				{
					EnsureBuffer(ref lightBoundsBuffer, maxOtherLightCount, 16);
					EnsureBuffer(ref lightZRangesBuffer, maxOtherLightCount, 8);
					return;
				}
			}
			else
#endif
			{
				EnsureMap(ref tileBitmaskTexture, size.x * words, size.y);
				EnsureMap(ref zBinTexture, words, s_zBinCount);
				s_tileDataTexSize = new Vector2Int(tileBitmaskTexture.width / words, tileBitmaskTexture.height);
			}
			int count = s_tileDataTexSize.x * s_tileDataTexSize.y * words;
			if (tileBitmaskArray.IsCreated && tileBitmaskArray.Length >= count) return;
			if (tileBitmaskArray.IsCreated) tileBitmaskArray.Dispose();
			tileBitmaskArray = new NativeArray<uint>(count, Allocator.Persistent);
		}
	}
}
