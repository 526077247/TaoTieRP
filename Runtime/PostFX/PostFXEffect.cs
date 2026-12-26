using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    /// <summary>
    /// 后期效果基类。每个子类封装一个独立效果（Bloom、ColorGrading 等）。
    /// 效果实例序列化在 PostFXSettings.effects 列表中，可重新排序和单独启用/禁用。
    /// 类似 URP ScriptableRendererFeature 模式。
    /// </summary>
    [System.Serializable]
    public abstract class PostFXEffect
    {
        [SerializeField] bool enabled = true;
        public bool IsEnabled => enabled;

        /// <summary>Inspector 中显示的名称</summary>
        public abstract string DisplayName { get; }

        /// <summary>此效果依赖的 shader pass 名称列表（用于验证 shader 完整性）</summary>
        public virtual IReadOnlyList<string> RequiredPassNames => System.Array.Empty<string>();

        /// <summary>如果此效果使用独立 shader，返回 shader 名称；使用共享 PostFXStack shader 的效果返回 null。</summary>
        public virtual string ShaderName => null;

        /// <summary>由 PostFXSettings 调用，确保序列化的 shader 引用已填充。</summary>
        public virtual void EnsureShaderReference() { }

        /// <summary>
        /// 在 RenderGraph 中执行效果。
        /// 返回处理后的纹理（如果效果禁用或无操作，返回原 source）。
        /// </summary>
        public abstract TextureHandle Execute(
            RenderGraph renderGraph,
            PostFXStack stack,
            TextureHandle source,
            in CameraRendererTextures textures);

        /// <summary>子类实现：释放自身的静态 material 等资源。默认无操作。</summary>
        protected virtual void DisposeInternal() { }

        static readonly Dictionary<Shader, Material> materials = new();
        static GraphicsFormat? cachedFormat;
        static GraphicsFormat hdrFormat => cachedFormat ??= SystemInfo.IsFormatSupported(
            GraphicsFormat.R16G16B16A16_SFloat, FormatUsage.Render)
            ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_UNorm;

        internal static GraphicsFormat ColorFormatFor(bool hdr) =>
            hdr ? hdrFormat : GraphicsFormat.R8G8B8A8_UNorm;

        protected Material GetMaterial(Shader shader)
        {
            if (!shader) shader = Shader.Find(ShaderName);
            if (!shader) return null;
            if (materials.TryGetValue(shader, out var material) && material) return material;
            if (materials.Count == 0) RegisterDispose(ReleaseMaterials);
            return materials[shader] = CoreUtils.CreateEngineMaterial(shader);
        }

        internal static void ReleaseMaterials()
        {
            foreach (var material in materials.Values) CoreUtils.Destroy(material);
            materials.Clear();
        }

        protected delegate void BindParameters<T>(CommandBuffer cmd, T parameters, Vector4 texelSize);

        sealed class FullscreenPass<T> where T : struct
        {
            public Material material;
            public Camera camera;
            public Vector2Int size;
            public TextureHandle source, result;
            public int sourceId;
            public T parameters;
            public BindParameters<T> bind;

            public void Render(RenderGraphContext context)
            {
                var cmd = context.cmd;
                cmd.SetGlobalTexture(sourceId, source);
                bind(cmd, parameters, new Vector4(1f / size.x, 1f / size.y, size.x, size.y));
                cmd.SetRenderTarget(result, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                cmd.SetViewport(new Rect(0, 0, size.x, size.y));
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                cmd.DrawMesh(CameraRendererCopier.FullscreenMesh, Matrix4x4.identity, material, 0, 0);
                cmd.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
                context.renderContext.ExecuteCommandBuffer(cmd);
                cmd.Clear();
            }
        }

        protected TextureHandle DrawFullscreen<T>(RenderGraph graph, PostFXStack stack, TextureHandle source,
            ProfilingSampler sampler, Shader shader, int sourceId, T parameters, BindParameters<T> bind) where T : struct
        {
            var material = GetMaterial(shader);
            if (!material) return source;
            using var builder = graph.AddRenderPass(sampler.name, out FullscreenPass<T> pass, sampler);
            pass.material = material;
            pass.camera = stack.Camera;
            pass.size = stack.BufferSize;
            pass.sourceId = sourceId;
            pass.parameters = parameters;
            pass.bind = bind;
            pass.source = builder.ReadTexture(source);
            var desc = new TextureDesc(pass.size.x, pass.size.y)
            {
                colorFormat = ColorFormatFor(stack.UseHDR), name = sampler.name
            };
            pass.result = builder.WriteTexture(graph.CreateTexture(desc));
            builder.SetRenderFunc<FullscreenPass<T>>(static (p, context) => p.Render(context));
            return pass.result;
        }

        static bool registered;
        static readonly List<Action> disposeActions = new();

        /// <summary>
        /// 注册一个效果的释放回调。在 AppDomain 卸载或 PlayMode 退出时自动触发。
        /// 效果类在静态构造函数或 EnsureMaterial 中调用此方法即可，无需外部 Dispose。
        /// </summary>
        protected static void RegisterDispose(Action dispose)
        {
            lock (disposeActions)
            {
                if (!registered)
                {
                    registered = true;
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
                    UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += OnDomainReload;
#endif
                }
                if (!disposeActions.Contains(dispose))
                    disposeActions.Add(dispose);
            }
        }

        static void DisposeAll()
        {
            lock (disposeActions)
            {
                foreach (var action in disposeActions)
                    action?.Invoke();
            }
        }

#if UNITY_EDITOR
        static void OnPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode ||
                state == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                DisposeAll();
            }
        }

        static void OnDomainReload()
        {
            DisposeAll();
        }
#endif
    }
}
