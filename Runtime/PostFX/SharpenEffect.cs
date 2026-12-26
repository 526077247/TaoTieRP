using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class SharpenEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Sharpen");
        static readonly int
            sharpenSourceID = Shader.PropertyToID("_SharpenSource"),
            sharpenIntensityID = Shader.PropertyToID("_SharpenIntensity"),
            sharpenRadiusID = Shader.PropertyToID("_SharpenRadius"),
            sharpenTexelSizeID = Shader.PropertyToID("_SharpenTexelSize");

        [HideInInspector] public Shader sharpenShader;

        [System.Serializable]
        public struct SharpenSettings
        {
            public float intensity;
            public float radius;
        }

        [System.NonSerialized] public SharpenSettings settings;

        public override string DisplayName => "Sharpen";

        public override string ShaderName => "Hidden/TaoTie RP/Sharpen";

        public override void EnsureShaderReference()
        {
            if (sharpenShader == null)
                sharpenShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<SharpenVolume>();
            if (vol == null) return source;
            settings = new SharpenSettings
            {
                intensity = vol.intensity.value,
                radius = vol.radius.value
            };

            if (!IsEnabled || settings.intensity <= 0f) return source;

            Camera camera = stack.Camera;
            if (camera.cameraType == CameraType.SceneView ||
                camera.cameraType == CameraType.Preview)
                return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, sharpenShader, sharpenSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(sharpenIntensityID, p.intensity);
                    cmd.SetGlobalFloat(sharpenRadiusID, p.radius);
                    cmd.SetGlobalVector(sharpenTexelSizeID, texelSize);
                });
        }
    }
}
