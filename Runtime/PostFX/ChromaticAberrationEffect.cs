using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class ChromaticAberrationEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Chromatic Aberration");
        static readonly int
            caSourceID = Shader.PropertyToID("_CASource"),
            caIntensityID = Shader.PropertyToID("_CAIntensity"),
            caCenterID = Shader.PropertyToID("_CACenter");

        [HideInInspector] public Shader caShader;

        [System.Serializable]
        public struct CASettings
        {
            public float intensity;
            public Vector2 center;
        }

        [System.NonSerialized] public CASettings settings;

        public override string DisplayName => "Chromatic Aberration";
        public override string ShaderName => "Hidden/TaoTie RP/Chromatic Aberration";

        public override void EnsureShaderReference()
        {
            if (caShader == null)
                caShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<ChromaticAberrationVolume>();
            if (vol == null) return source;
            settings = new CASettings
            {
                intensity = vol.intensity.value,
                center = vol.center.value
            };

            if (!IsEnabled || settings.intensity <= 0f) return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, caShader, caSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(caIntensityID, p.intensity);
                    cmd.SetGlobalVector(caCenterID, p.center);
                });
        }
    }
}
