using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class PaniniProjectionEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Panini Projection");
        static readonly int
            ppSourceID = Shader.PropertyToID("_PPSource"),
            ppDistanceID = Shader.PropertyToID("_PPDistance"),
            ppCropToFitID = Shader.PropertyToID("_PPCropToFit");

        [HideInInspector] public Shader ppShader;

        [System.Serializable]
        public struct PPSettings
        {
            public float distance;
            public float cropToFit;
        }

        [System.NonSerialized] public PPSettings settings;
        public override string DisplayName => "Panini Projection";

        public override string ShaderName => "Hidden/TaoTie RP/Panini Projection";

        public override void EnsureShaderReference()
        {
            if (ppShader == null)
                ppShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<PaniniProjectionVolume>();
            if (vol == null) return source;
            settings = new PPSettings
            {
                distance = vol.distance.value,
                cropToFit = vol.cropToFit.value
            };

            if (!IsEnabled || settings.distance <= 0f) return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, ppShader, ppSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(ppDistanceID, p.distance);
                    cmd.SetGlobalFloat(ppCropToFitID, p.cropToFit);
                });
        }
    }
}
