using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class PixelateEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Pixelate");
        static readonly int
            pixelateSourceID = Shader.PropertyToID("_PixelateSource"),
            pixelateCellSizeID = Shader.PropertyToID("_PixelateCellSize"),
            pixelateTexelSizeID = Shader.PropertyToID("_PixelateTexelSize");

        [HideInInspector] public Shader pixelateShader;

        [System.Serializable]
        public struct PixelateSettings
        {
            public int cellSize;
        }

        [System.NonSerialized] public PixelateSettings settings;
        public override string DisplayName => "Pixelate";
        public override string ShaderName => "Hidden/TaoTie RP/Pixelate";

        public override void EnsureShaderReference()
        {
            if (pixelateShader == null)
                pixelateShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<PixelateVolume>();
            if (vol == null) return source;
            settings = new PixelateSettings
            {
                cellSize = vol.cellSize.value
            };
            if (!IsEnabled) return source;

            Camera camera = stack.Camera;
            if (camera.cameraType == CameraType.SceneView ||
                camera.cameraType == CameraType.Preview)
                return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, pixelateShader, pixelateSourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalFloat(pixelateCellSizeID, p.cellSize);
                    cmd.SetGlobalVector(pixelateTexelSizeID, texelSize);
                });
        }
    }
}
