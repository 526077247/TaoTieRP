using UnityEngine;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class TiltShiftEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Tilt Shift");

        static readonly int
            sourceID = Shader.PropertyToID("_TiltShiftSource"),
            texelSizeID = Shader.PropertyToID("_TiltShiftTexelSize"),
            focusOffsetID = Shader.PropertyToID("_TiltShiftFocusOffset"),
            focusRangeID = Shader.PropertyToID("_TiltShiftFocusRange"),
            smoothnessID = Shader.PropertyToID("_TiltShiftSmoothness"),
            blurStrengthID = Shader.PropertyToID("_TiltShiftBlurStrength"),
            blurDirectionID = Shader.PropertyToID("_TiltShiftBlurDirection");

        [HideInInspector] public Shader tiltShiftShader;

        [System.Serializable]
        public struct TiltShiftSettings
        {
            public float focusOffset;
            public float focusRange;
            public float smoothness;
            public float blurStrength;
            public int blurDirection;
        }

        [System.NonSerialized] public TiltShiftSettings settings;

        public override string DisplayName => "Tilt Shift";
        public override string ShaderName => "Hidden/TaoTie RP/Tilt Shift";

        public override void EnsureShaderReference()
        {
            if (tiltShiftShader == null)
                tiltShiftShader = Shader.Find(ShaderName);
        }

        public override TextureHandle Execute(
            RenderGraph renderGraph, PostFXStack stack,
            TextureHandle source, in CameraRendererTextures textures)
        {
            var vol = stack.GetActiveVolume<TiltShiftVolume>();
            if (vol == null) return source;
            settings = new TiltShiftSettings
            {
                focusOffset = vol.focusOffset.value,
                focusRange = vol.focusRange.value,
                smoothness = vol.smoothness.value,
                blurStrength = vol.blurStrength.value,
                blurDirection = vol.blurDirection.value
            };
            if (!IsEnabled) return source;

            Camera camera = stack.Camera;
            if (camera.cameraType == CameraType.SceneView ||
                camera.cameraType == CameraType.Preview)
                return source;

            return DrawFullscreen(renderGraph, stack, source.IsValid() ? source : textures.colorAttachment,
                sampler, tiltShiftShader, sourceID, settings, static (cmd, p, texelSize) =>
                {
                    cmd.SetGlobalVector(texelSizeID, texelSize);
                    cmd.SetGlobalFloat(focusOffsetID, p.focusOffset);
                    cmd.SetGlobalFloat(focusRangeID, p.focusRange);
                    cmd.SetGlobalFloat(smoothnessID, p.smoothness);
                    cmd.SetGlobalFloat(blurStrengthID, p.blurStrength);
                    cmd.SetGlobalFloat(blurDirectionID, (float)p.blurDirection);
                });
        }
    }
}
