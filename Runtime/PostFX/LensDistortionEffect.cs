using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class LensDistortionEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Lens Distortion");
        static readonly int
            ldSourceID = Shader.PropertyToID("_LDSource"),
            ldIntensityID = Shader.PropertyToID("_LDIntensity"),
            ldCenterID = Shader.PropertyToID("_LDCenter"),
            ldScaleID = Shader.PropertyToID("_LDScale");

        [HideInInspector] public Shader ldShader;

        [System.Serializable]
        public struct LDSettings
        {
            public float intensity;
            public Vector2 center;
            public float scale;
        }

        [System.NonSerialized] public LDSettings settings;
        public override string DisplayName => "Lens Distortion";

        public override string ShaderName => "Hidden/TaoTie RP/Lens Distortion";

        public override void EnsureShaderReference()
        {
            if (ldShader == null)
                ldShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<LensDistortionVolume>();
            if (vol == null) return source;
            settings = new LDSettings
            {
                intensity = vol.intensity.value,
                center = vol.center.value,
                scale = vol.scale.value
            };

            if (!IsEnabled || Mathf.Abs(settings.intensity) < 0.001f) return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, ldShader, ldSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(ldIntensityID, p.intensity);
                    cmd.SetGlobalVector(ldCenterID, p.center);
                    cmd.SetGlobalFloat(ldScaleID, Mathf.Max(p.scale, 0.001f));
                });
        }
    }
}
