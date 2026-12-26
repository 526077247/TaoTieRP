using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines.Editor
{
    public class ShaderStripper : IPreprocessShaders, IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;
        static readonly HashSet<string> debuggerShaders = new()
        {
            "Hidden/TaoTie RP/ForwardPlus Debugger", "Hidden/TaoTie RP/Depth Debugger",
            "Hidden/TaoTie RP/Overdraw", "Hidden/TaoTie RP/Overdraw Resolve"
        };

        // An IPreprocessShaders callback may be created separately from the player build callback.
        // Shared shader variants must cover every referenced quality pipeline.
        sealed class Features
        {
            internal readonly bool webGL1, deferred, forwardPlus, taa, fxaa, smaa;
            internal readonly bool ssao, screenShadows, shadows, lensFlare, postFX;
            internal readonly TaoTieRenderPipelineAsset[] pipelines;
            internal readonly HashSet<string> unusedShaders = new();
            internal readonly HashSet<string> unusedPasses = new();

            internal Features(BuildTarget target)
            {
                webGL1 = target == BuildTarget.WebGL &&
                    !PlayerSettings.GetGraphicsAPIs(target).Contains(GraphicsDeviceType.OpenGLES3);
                pipelines = Enumerable.Range(0, QualitySettings.names.Length)
                    .Select(QualitySettings.GetRenderPipelineAssetAt)
                    .Append(GraphicsSettings.defaultRenderPipeline)
                    .OfType<TaoTieRenderPipelineAsset>().Distinct().ToArray();

                var effects = new HashSet<Type>();
                void Collect(PostFXSettings asset)
                {
                    if (asset == null) return;
                    foreach (var effect in asset.Effects)
                        if (effect != null) effects.Add(effect.GetType());
                }

                foreach (var asset in pipelines)
                {
                    var s = asset.settings;
                    var c = s.cameraBuffer;
                    deferred |= target != BuildTarget.WebGL &&
                        s.renderingMode == TaoTieRenderPipelineSettings.RenderingMode.Deferred;
                    forwardPlus |= !webGL1 && s.shadows.forwardPlus != ShadowSettings.ForwardPlusMode.Off;
                    taa |= c.highQualityAA == CameraBufferSettings.HighQualityAAMode.TAA;
                    fxaa |= c.postProcessAA == CameraBufferSettings.PostProcessAA.FXAA ||
                        (webGL1 && c.postProcessAA == CameraBufferSettings.PostProcessAA.SMAA);
                    smaa |= IncludeSMAA(c);
                    ssao |= s.shadows.ssao?.enabled == true;
                    screenShadows |= s.shadows.screenSpaceShadows;
                    shadows |= s.shadows.directional.maxLightCount > 0;
                    postFX |= s.postFXSettings != null;
                    Collect(s.postFXSettings);
                }

                // A camera can override an empty pipeline-level PostFX queue.
                foreach (var guid in AssetDatabase.FindAssets("t:PostFXSettings"))
                    Collect(AssetDatabase.LoadAssetAtPath<PostFXSettings>(AssetDatabase.GUIDToAssetPath(guid)));
                postFX |= effects.Count != 0 || smaa;
                lensFlare = AssetDatabase.FindAssets("t:LensFlareDataSRP").Length > 0;

                // Only built-in effects are owned by this package. Leave third-party shaders alone.
                foreach (var type in TypeCache.GetTypesDerivedFrom<PostFXEffect>())
                {
                    if (type.IsAbstract || type.Assembly != typeof(PostFXEffect).Assembly ||
                        effects.Contains(type) || type.GetConstructor(Type.EmptyTypes) == null) continue;
                    var effect = (PostFXEffect)Activator.CreateInstance(type);
                    if (!string.IsNullOrEmpty(effect.ShaderName)) unusedShaders.Add(effect.ShaderName);
                    unusedPasses.UnionWith(effect.RequiredPassNames);
                }
                if (!smaa)
                {
                    unusedPasses.Add(PostFXPassNames.SMAAEdgeDetection);
                    unusedPasses.Add(PostFXPassNames.SMAABlendWeightCalculation);
                    unusedPasses.Add(PostFXPassNames.SMAANeighborhoodBlending);
                }
                if (!fxaa) unusedPasses.Add(PostFXPassNames.FXAA);
            }

            internal bool IncludeSMAA(CameraBufferSettings camera) => !webGL1 &&
                (!camera.stripSMAAWhenUnused || camera.postProcessAA == CameraBufferSettings.PostProcessAA.SMAA);
        }

        Features features;

        public void OnPreprocessBuild(BuildReport report)
        {
            features = new Features(report.summary.platform);
            foreach (var asset in features.pipelines)
                asset.SetSMAABuildDependency(features.IncludeSMAA(asset.settings.cameraBuffer));

            if (features.pipelines.Length == 0) return;
            // Retain the legacy scripting symbols for consumers. Actual stripping does not
            // depend on when Unity recompiles the player assemblies.
            var group = report.summary.platformGroup;
            var original = PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
            var defines = original.Split(';').Where(x => x.Length > 0).ToList();
            void Set(string symbol, bool strip)
            {
                if (!strip) defines.RemoveAll(s => s == symbol);
                else if (!defines.Contains(symbol)) defines.Add(symbol);
            }
            Set("SMAA_DISABLED", !features.smaa);
            Set("FXAA_DISABLED", !features.fxaa);
            Set("SSAO_DISABLED", !features.ssao);
            string updated = string.Join(";", defines);
            if (updated != original) PlayerSettings.SetScriptingDefineSymbolsForGroup(group, updated);
        }

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            if (data.Count == 0) return;
            var f = features ??= new Features(EditorUserBuildSettings.activeBuildTarget);
            if (f.pipelines.Length == 0) return;
            string name = shader.name;
            bool strip = name switch
            {
                "Hidden/TaoTie RP/TAA" => !f.taa,
                "Hidden/TaoTie RP/SSAO" => !f.ssao,
                "Hidden/TaoTie RP/Deferred Lighting" => !f.deferred,
                "Hidden/TaoTie RP/Lens Flare" => !f.lensFlare,
                "Hidden/TaoTie RP/Post FX Stack" => !f.postFX || f.unusedPasses.Contains(snippet.passName),
                "TaoTie RP/Lit" or "TaoTie RP/Unlit" => !f.deferred && snippet.passName == "DeferredGBuffer",
                _ => debuggerShaders.Contains(name) || f.unusedShaders.Contains(name)
            };
            if (strip || snippet.passType == PassType.Meta ||
                (snippet.passType == PassType.ShadowCaster && !f.shadows))
            {
                data.Clear();
                return;
            }
            if (!f.shadows) StripKeyword(data, "_SHADOW_MASK");
            if (!f.forwardPlus) StripKeyword(data, "_TAOTIE_FORWARD_PLUS");
            if (!f.ssao) StripKeyword(data, "_SSAO_ENABLED");
            if (!f.screenShadows) StripKeyword(data, "_SCREEN_SPACE_SHADOWS");
        }

        static void StripKeyword(IList<ShaderCompilerData> data, string name)
        {
            var keyword = new ShaderKeyword(name);
            for (int i = data.Count - 1; i >= 0; i--)
                if (data[i].shaderKeywordSet.IsEnabled(keyword)) data.RemoveAt(i);
        }
    }
}
