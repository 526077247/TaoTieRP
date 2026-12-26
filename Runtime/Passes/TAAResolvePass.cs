using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    public class TAAResolvePass
    {
        static readonly ProfilingSampler sampler = new("TAA Resolve");

        static readonly int
            taaCurrentColorID = Shader.PropertyToID("_TAACurrentColor"),
            taaHistoryColorID = Shader.PropertyToID("_TAAHistoryColor"),
            taaTexelSizeID = Shader.PropertyToID("_TAATexelSize"),
            taaFrameInfluenceID = Shader.PropertyToID("_TAAFrameInfluence"),
            taaVarianceClampScaleID = Shader.PropertyToID("_TAAVarianceClampScale"),
            taaJitterID = Shader.PropertyToID("_TAAJitter"),
            inverseNonJitteredViewProjID = Shader.PropertyToID("_InverseNonJitteredViewProj"),
            prevViewProjID = Shader.PropertyToID("_PrevViewProj"),
            cameraDepthTextureID = Shader.PropertyToID("_CameraDepthTexture");

        static Material taaMaterial;
        static Shader taaShaderSource;

        public static void SetShader(Shader shader) => taaShaderSource = shader;

        TextureHandle currentColor;
        TextureHandle historyColor;
        TextureHandle depthTexture;
        TextureHandle tempResult;
        TextureHandle colorAttachment;
        TextureHandle historyOutput;
        Vector2Int bufferSize;
        float frameInfluence;
        float varianceClampScale;
        Vector2 jitter;
        Matrix4x4 inverseNonJitteredViewProj;
        Matrix4x4 prevViewProj;
        Matrix4x4 cameraView;
        Matrix4x4 cameraProj;
        bool copyHistory;

        void Render(RenderGraphContext context)
        {
            CommandBuffer cmd = context.cmd;

            if (taaMaterial == null && taaShaderSource != null)
            {
                taaMaterial = new Material(taaShaderSource) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (taaMaterial == null)
            {
                Debug.LogError("TAA shader not available!");
                return;
            }

            cmd.SetGlobalTexture(taaCurrentColorID, currentColor);
            cmd.SetGlobalTexture(taaHistoryColorID, historyColor);
            cmd.SetGlobalTexture(cameraDepthTextureID, depthTexture);
            cmd.SetGlobalVector(taaTexelSizeID, new Vector4(
                1f / bufferSize.x, 1f / bufferSize.y, bufferSize.x, bufferSize.y));
            cmd.SetGlobalFloat(taaFrameInfluenceID, frameInfluence);
            cmd.SetGlobalFloat(taaVarianceClampScaleID, varianceClampScale);
            cmd.SetGlobalVector(taaJitterID, jitter);
            cmd.SetGlobalMatrix(inverseNonJitteredViewProjID, inverseNonJitteredViewProj);
            cmd.SetGlobalMatrix(prevViewProjID, prevViewProj);

            // Resolve into temp texture (avoid read-write hazard on colorAttachment)
            cmd.SetRenderTarget(
                tempResult,
                RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetViewport(new Rect(0, 0, bufferSize.x, bufferSize.y));
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            cmd.DrawMesh(CameraRendererCopier.FullscreenMesh, Matrix4x4.identity, taaMaterial, 0, 0);
            cmd.SetViewProjectionMatrices(cameraView, cameraProj);

            // Copy result to color attachment for PostFX/Final
            // Use Blit instead of CopyTexture to avoid D3D11 format group mismatch
            cmd.Blit(tempResult, colorAttachment);

            // The compatibility overload has only one history target.
            if (copyHistory) cmd.Blit(tempResult, historyOutput);

            context.renderContext.ExecuteCommandBuffer(cmd);
            cmd.Clear();
        }

        public static void Record(
            RenderGraph renderGraph,
            in CameraRendererTextures textures,
            TextureHandle historyTexture,
            Vector2Int bufferSize,
            float frameInfluence,
            float varianceClampScale,
            Vector2 jitter,
            Matrix4x4 inverseNonJitteredViewProj,
            Matrix4x4 prevViewProj,
            Camera camera,
            bool useHDR, TextureHandle nextHistory = default)
        {
            using RenderGraphBuilder builder = renderGraph.AddRenderPass(
                sampler.name, out TAAResolvePass pass, sampler);

            TextureHandle sourceColor = textures.resolvedColorAttachment.IsValid()
                ? textures.resolvedColorAttachment
                : textures.colorAttachment;

            pass.currentColor = builder.ReadTexture(sourceColor);
            pass.historyColor = builder.ReadTexture(historyTexture);
            pass.depthTexture = builder.ReadTexture(textures.depthCopy.IsValid()
                ? textures.depthCopy
                : textures.depthAttachment);
            pass.colorAttachment = builder.WriteTexture(textures.colorAttachment);
            pass.copyHistory = !nextHistory.IsValid();
            if (pass.copyHistory)
            {
                pass.historyOutput = builder.WriteTexture(historyTexture);
                pass.tempResult = builder.WriteTexture(renderGraph.CreateTexture(
                    new TextureDesc(bufferSize.x, bufferSize.y)
                    {
                        colorFormat = PostFXEffect.ColorFormatFor(useHDR), name = "TAA Temp Result"
                    }));
            }
            else
            {
                // Write next frame's history directly. Lens flares and PostFX only touch the camera copy.
                pass.tempResult = builder.WriteTexture(nextHistory);
            }

            pass.bufferSize = bufferSize;
            pass.frameInfluence = frameInfluence;
            pass.varianceClampScale = varianceClampScale;
            pass.jitter = jitter;
            pass.inverseNonJitteredViewProj = inverseNonJitteredViewProj;
            pass.prevViewProj = prevViewProj;
            pass.cameraView = camera.worldToCameraMatrix;
            pass.cameraProj = camera.projectionMatrix;

            builder.AllowPassCulling(false);
            builder.SetRenderFunc<TAAResolvePass>(
                static (pass, context) => pass.Render(context));
        }

        public static void Dispose()
        {
            if (taaMaterial != null)
            {
                Object.DestroyImmediate(taaMaterial);
                taaMaterial = null;
            }
        }
    }
}
