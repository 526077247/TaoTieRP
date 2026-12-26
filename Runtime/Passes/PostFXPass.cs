using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
	public class PostFXPass
	{
		static readonly ProfilingSampler
			groupSampler = new("Post FX"),
			finalSampler = new("Final Post FX");

		/// <summary>Zero-GC comparison: reads the raw m_Value from TextureHandle's internal ResourceHandle.</summary>
		static unsafe int GetHandleIndex(ref TextureHandle handle)
		{
			// TextureHandle contains ResourceHandle which starts with uint m_Value
			fixed (TextureHandle* p = &handle)
				return *(int*)p;
		}


		static GraphicsFormat colorFormat => PostFXEffect.ColorFormatFor(true);
		static readonly GraphicsFormat smaaEdgeFormat = GraphicsFormat.R8G8_UNorm;

		private static readonly int
			_SMAAAreaTexId = Shader.PropertyToID("_SMAAAreaTex"),
			_SMAASearchTexId = Shader.PropertyToID("_SMAASearchTex");

		PostFXStack stack;

		int colorLUTResolution;

		enum ScaleMode
		{
			None,
			Linear,
			Bicubic
		}

		ScaleMode scaleMode;

		TextureHandle colorSource, colorGradingResult, scaledResult;
		TextureHandle smaaEdges, smaaWeights, smaaResult;

		void Render(RenderGraphContext context)
		{
			CommandBuffer buffer = context.cmd;
			buffer.SetGlobalFloat(PostFXStack.finalSrcBlendId, 1f);
			buffer.SetGlobalFloat(PostFXStack.finalDstBlendId, 0f);
			stack.SourceSize = stack.BufferSize;

			var postProcessAA = stack.BufferSettings.postProcessAA;
			int colorPass = stack.GetPassIndex(colorLUTResolution > 0
				? PostFXPassNames.ApplyColorGrading : PostFXPassNames.Copy);

			RenderTargetIdentifier finalSource;
			int finalPass;
			if (postProcessAA == CameraBufferSettings.PostProcessAA.FXAA ||
			    (postProcessAA == CameraBufferSettings.PostProcessAA.SMAA && !SMAATextures.Available))
			{
				finalSource = colorGradingResult;
				finalPass = stack.GetPassIndex(PostFXPassNames.FXAA);
				stack.Draw(buffer, colorSource, finalSource, colorPass);
			}
			else if (postProcessAA == CameraBufferSettings.PostProcessAA.SMAA)
			{
				// Ensure lookup textures are created
				SMAATextures.EnsureCreated();
				buffer.SetGlobalTexture(_SMAAAreaTexId, SMAATextures.AreaTex);
				buffer.SetGlobalTexture(_SMAASearchTexId, SMAATextures.SearchTex);

				// Apply color grading first into colorGradingResult
				stack.Draw(buffer, colorSource, colorGradingResult, colorPass);

				// SMAA Pass 1: Edge Detection (color -> edges)
				stack.Draw(buffer, colorGradingResult, smaaEdges, stack.GetPassIndex(PostFXPassNames.SMAAEdgeDetection));

				// SMAA Pass 2: Blend Weight Calculation (edges -> weights)
				stack.Draw(buffer, smaaEdges, smaaWeights, stack.GetPassIndex(PostFXPassNames.SMAABlendWeightCalculation));

				// SMAA Pass 3: Neighborhood Blending (color + weights -> smaaResult)
				buffer.SetGlobalTexture(PostFXStack.fxSource2Id, smaaWeights);
				stack.Draw(buffer, colorGradingResult, smaaResult, stack.GetPassIndex(PostFXPassNames.SMAANeighborhoodBlending));

				finalSource = smaaResult;
				finalPass = stack.GetPassIndex(PostFXPassNames.Copy);
			}
			else
			{
				finalSource = colorSource;
				finalPass = colorPass;
			}

			if (scaleMode == ScaleMode.None)
			{
				stack.DrawFinal(buffer, finalSource, finalPass);
			}
			else
			{
				stack.Draw(buffer, finalSource, scaledResult, finalPass);
				stack.DrawFinal(buffer, scaledResult,
					scaleMode == ScaleMode.Bicubic
						? stack.GetPassIndex(PostFXPassNames.FinalRescale)
						: stack.GetPassIndex(PostFXPassNames.Copy));
			}

			context.renderContext.ExecuteCommandBuffer(buffer);
			buffer.Clear();
		}

		public static bool Record(
			RenderGraph renderGraph,
			PostFXStack stack,
			int colorLUTResolution,
			in CameraRendererTextures textures)
		{
			using var _ = new RenderGraphProfilingScope(renderGraph, groupSampler);

			stack.ColorLUTResolution = colorLUTResolution;

			TextureHandle source = textures.resolvedColorAttachment;
			TextureHandle colorLUT = default;
			bool hasColorGrading = false;
			bool anyEffectRan = false;

			// Iterate over PostFXSettings effects list (in serialized order)
			var effects = stack.Settings.Effects;
			int effectCount = effects.Count;
			for (int i = 0; i < effectCount; i++)
			{
				var effect = effects[i];
				if (effect == null) continue;
				// Track whether this effect changed source (zero-GC: compare raw struct bytes)
				int prevIdx = GetHandleIndex(ref source);
				source = effect.Execute(renderGraph, stack, source, textures);
				int curIdx = GetHandleIndex(ref source);
				if (curIdx != prevIdx)
					anyEffectRan = true;

				if (effect is ColorGradingEffect cgEffect)
				{
					hasColorGrading = cgEffect.IsEnabled;
					colorLUT = cgEffect.ColorGradingLUT;
				}
			}

			if (!anyEffectRan && !hasColorGrading)
				return false;

			int effectiveLUTResolution = (hasColorGrading && colorLUT.IsValid() && colorLUTResolution > 0)
				? colorLUTResolution : 0;

			using RenderGraphBuilder builder = renderGraph.AddRenderPass(
				finalSampler.name, out PostFXPass pass, finalSampler);
			pass.stack = stack;
			pass.colorSource = builder.ReadTexture(source);
			pass.colorLUTResolution = effectiveLUTResolution;
			if (effectiveLUTResolution > 0)
			{
				builder.ReadTexture(colorLUT);
			}

			if (stack.BufferSize.x == stack.Camera.pixelWidth)
			{
				pass.scaleMode = ScaleMode.None;
			}
			else
			{
				pass.scaleMode =
					stack.BufferSettings.bicubicRescaling ==
					CameraBufferSettings.BicubicRescalingMode.UpAndDown ||
					stack.BufferSettings.bicubicRescaling ==
					CameraBufferSettings.BicubicRescalingMode.UpOnly &&
					stack.BufferSize.x < stack.Camera.pixelWidth
						? ScaleMode.Bicubic
						: ScaleMode.Linear;
			}
			var aa = stack.BufferSettings.postProcessAA;
			var desc = new TextureDesc(stack.BufferSize.x, stack.BufferSize.y) { colorFormat = colorFormat };
			if (aa != CameraBufferSettings.PostProcessAA.Off)
			{
				desc.name = "Color Grading Result";
				pass.colorGradingResult = builder.CreateTransientTexture(desc);
			}
			if (pass.scaleMode != ScaleMode.None)
			{
				desc.name = "Scaled Result";
				pass.scaledResult = builder.CreateTransientTexture(desc);
			}
			if (aa == CameraBufferSettings.PostProcessAA.SMAA && SMAATextures.Available)
			{
				desc.name = "SMAA Weights";
				pass.smaaWeights = builder.CreateTransientTexture(desc);
				desc.name = "SMAA Result";
				pass.smaaResult = builder.CreateTransientTexture(desc);
				desc.name = "SMAA Edges";
				desc.colorFormat = smaaEdgeFormat;
				pass.smaaEdges = builder.CreateTransientTexture(desc);
			}
			builder.SetRenderFunc<PostFXPass>(
				static (pass, context) => pass.Render(context));

			return true;
		}
	}
}
