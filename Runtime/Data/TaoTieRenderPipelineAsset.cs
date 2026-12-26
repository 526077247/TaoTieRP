using UnityEngine;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    public partial class TaoTieRenderPipelineAsset : RenderPipelineAsset
    {
#if ODIN_INSPECTOR
        [Sirenix.OdinInspector.DrawWithUnity]
#endif
        [SerializeField] public TaoTieRenderPipelineSettings settings = new TaoTieRenderPipelineSettings();

        [SerializeField, HideInInspector] internal TextAsset smaaTables;

#if UNITY_EDITOR
        public void SetSMAABuildDependency(bool include)
        {
            var tables = include ? UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(SMAATextures.AssetPath) : null;
            if (include && !tables)
                throw new UnityEditor.Build.BuildFailedException("SMAA lookup tables are missing");
            if (tables == smaaTables) return;
            smaaTables = tables;
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.AssetDatabase.SaveAssetIfDirty(this);
        }
#endif

        protected override RenderPipeline CreatePipeline()
        {
            EnsureShader(ref settings.cameraRendererShader, "Hidden/TaoTie RP/Camera Renderer");
#if !UNITY_WEBGL || UNITY_EDITOR
            EnsureShader(ref settings.deferredLightingShader, "Hidden/TaoTie RP/Deferred Lighting");
#endif
            EnsureShader(ref settings.taaShader, "Hidden/TaoTie RP/TAA");
            EnsureShader(ref settings.forwardPlusDebuggerShader, "Hidden/TaoTie RP/ForwardPlus Debugger");
            EnsureShader(ref settings.depthDebuggerShader, "Hidden/TaoTie RP/Depth Debugger");
            EnsureShader(ref settings.overdrawResolveShader, "Hidden/TaoTie RP/Overdraw Resolve");
            CreatePipelineForEditor();
            return new TaoTieRenderPipeline(settings);
        }

        static void EnsureShader(ref Shader field, string name)
        {
            if (field == null)
                field = Shader.Find(name);
            if (field == null)
                Debug.LogError($"{name} shader not found!");
        }

    }
}