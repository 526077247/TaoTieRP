using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class VignetteEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Vignette");
        static readonly int
            vignetteSourceID = Shader.PropertyToID("_VignetteSource"),
            vignetteIntensityID = Shader.PropertyToID("_VignetteIntensity"),
            vignetteSmoothnessID = Shader.PropertyToID("_VignetteSmoothness"),
            vignetteCenterID = Shader.PropertyToID("_VignetteCenter"),
            vignetteRoundnessID = Shader.PropertyToID("_VignetteRoundness"),
            vignetteColorID = Shader.PropertyToID("_VignetteColor");

        [HideInInspector] public Shader vignetteShader;

        [System.Serializable]
        public struct VignetteSettings
        {
            public float intensity;
            public float smoothness;
            public Vector2 center;
            public float roundness;
            [ColorUsage(false)] public Color color;
        }

        [System.NonSerialized] public VignetteSettings settings;
        public override string DisplayName => "Vignette";
        public override string ShaderName => "Hidden/TaoTie RP/Vignette";

        public override void EnsureShaderReference()
        {
            if (vignetteShader == null)
                vignetteShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<VignetteVolume>();
            if (vol == null) return source;
            settings = new VignetteSettings
            {
                intensity = vol.intensity.value,
                smoothness = vol.smoothness.value,
                center = vol.center.value,
                roundness = vol.roundness.value,
                color = vol.color.value
            };
            if (!IsEnabled) return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, vignetteShader, vignetteSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(vignetteIntensityID, p.intensity);
                    cmd.SetGlobalFloat(vignetteSmoothnessID, p.smoothness);
                    cmd.SetGlobalVector(vignetteCenterID, p.center);
                    cmd.SetGlobalFloat(vignetteRoundnessID, p.roundness);
                    cmd.SetGlobalColor(vignetteColorID, p.color);
                });
        }
    }
}
