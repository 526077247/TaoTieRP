using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    public class ResolvePass
    {
        static readonly ProfilingSampler sampler = new("Resolve MSAA");

        TextureHandle msaaColor, resolvedColor;
        bool publishOpaque;
        static readonly int opaqueColorId = UnityEngine.Shader.PropertyToID("_CameraColorTexture");

        void Render(RenderGraphContext context)
        {
            CommandBuffer buffer = context.cmd;
            buffer.ResolveAntiAliasedSurface(msaaColor, resolvedColor);
            if (publishOpaque) buffer.SetGlobalTexture(opaqueColorId, resolvedColor);
            context.renderContext.ExecuteCommandBuffer(buffer);
            buffer.Clear();
        }

        public static void Record(RenderGraph renderGraph, in CameraRendererTextures textures, bool publishOpaque = false)
        {
            using RenderGraphBuilder builder =
                renderGraph.AddRenderPass(sampler.name, out ResolvePass pass, sampler);
            pass.msaaColor = builder.ReadTexture(textures.colorAttachment);
            pass.publishOpaque = publishOpaque;
            pass.resolvedColor = builder.WriteTexture(publishOpaque ? textures.colorCopy : textures.resolvedColorAttachment);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc<ResolvePass>(
                static (pass, context) => pass.Render(context));
        }
    }
}
