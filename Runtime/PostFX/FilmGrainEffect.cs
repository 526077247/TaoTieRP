using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class FilmGrainEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Film Grain");
        static readonly int
            grainSourceID = Shader.PropertyToID("_GrainSource"),
            grainIntensityID = Shader.PropertyToID("_GrainIntensity"),
            grainLumaResponseID = Shader.PropertyToID("_GrainLumaResponse"),
            grainTexelSizeID = Shader.PropertyToID("_GrainTexelSize");

        [HideInInspector] public Shader grainShader;

        [System.Serializable]
        public struct GrainSettings
        {
            public float intensity;
            public float lumaResponse;
        }

        [System.NonSerialized] public GrainSettings settings;

        public override string DisplayName => "Film Grain";
        public override string ShaderName => "Hidden/TaoTie RP/Film Grain";

        public override void EnsureShaderReference()
        {
            if (grainShader == null)
                grainShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<FilmGrainVolume>();
            if (vol == null) return source;
            settings = new GrainSettings
            {
                intensity = vol.intensity.value,
                lumaResponse = vol.lumaResponse.value
            };

            if (!IsEnabled || settings.intensity <= 0f) return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, grainShader, grainSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(grainIntensityID, p.intensity);
                    cmd.SetGlobalFloat(grainLumaResponseID, p.lumaResponse);
                    cmd.SetGlobalVector(grainTexelSizeID, texelSize);
                });
        }
    }
}
