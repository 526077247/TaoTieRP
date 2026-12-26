using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class PosterizeEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Posterize");
        static readonly int
            posterizeSourceID = Shader.PropertyToID("_PosterizeSource"),
            posterizeLevelsID = Shader.PropertyToID("_PosterizeLevels");

        [HideInInspector] public Shader posterizeShader;

        [System.Serializable]
        public struct PosterizeSettings
        {
            public int levels;
        }

        [System.NonSerialized] public PosterizeSettings settings;
        public override string DisplayName => "Posterize";

        public override string ShaderName => "Hidden/TaoTie RP/Posterize";

        public override void EnsureShaderReference()
        {
            if (posterizeShader == null)
                posterizeShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<PosterizeVolume>();
            if (vol == null) return source;
            settings = new PosterizeSettings
            {
                levels = vol.levels.value
            };
            if (!IsEnabled) return source;

            Camera camera = stack.Camera;
            if (camera.cameraType == CameraType.SceneView ||
                camera.cameraType == CameraType.Preview)
                return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, posterizeShader, posterizeSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(posterizeLevelsID, p.levels);
                });
        }
    }
}
