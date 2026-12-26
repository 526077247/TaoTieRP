using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    [System.Serializable]
    public class ColorGradingEffect : PostFXEffect
    {
        static readonly ProfilingSampler sampler = new("Color LUT");

        static readonly string[] requiredPasses =
        {
            PostFXPassNames.ColorGradingNone,
            PostFXPassNames.ColorGradingACES,
            PostFXPassNames.ColorGradingNeutral,
            PostFXPassNames.ColorGradingReinhard
        };

        // Exact bit comparison of the numeric volume inputs. No hash collisions or boxing.
        internal struct LutInputs
        {
            public ToneMappingSettings toneMapping;
            public ColorAdjustmentsSettings colorAdjustments;
            public WhiteBalanceSettings whiteBalance;
            public SplitToningSettings splitToning;
            public ChannelMixerSettings channelMixer;
            public ShadowsMidtonesHighlightsSettings shadowsMidtonesHighlights;
            public int logSpace;

            public unsafe bool SameAs(LutInputs other)
            {
                var value = this;
                return Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemCmp(
                    &value, &other, sizeof(LutInputs)) == 0;
            }
        }

        internal sealed class LutCache
        {
            internal RTHandle texture;
            internal Material material;
            internal LutInputs previous;
            internal bool valid;

            internal void Ensure(int size)
            {
                if (texture != null && texture.rt && texture.rt.IsCreated() && texture.rt.height == size)
                    return;
                Dispose();
                texture = RTHandles.Alloc(size * size, size, colorFormat: ColorFormat,
                    filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "Color LUT");
            }

            public void Dispose()
            {
                texture?.Release();
                texture = null;
                material = null;
                valid = false;
            }
        }

        static GraphicsFormat ColorFormat => ColorFormatFor(true);

        static readonly int
            colorGradingLUTId = Shader.PropertyToID("_ColorGradingLUT"),
            colorGradingLUTParametersId = Shader.PropertyToID("_ColorGradingLUTParameters"),
            colorGradingLUTInLogId = Shader.PropertyToID("_ColorGradingLUTInLogC"),
            colorAdjustmentsId = Shader.PropertyToID("_ColorAdjustments"),
            colorFilterId = Shader.PropertyToID("_ColorFilter"),
            whiteBalanceId = Shader.PropertyToID("_WhiteBalance"),
            splitToningShadowsId = Shader.PropertyToID("_SplitToningShadows"),
            splitToningHighlightsId = Shader.PropertyToID("_SplitToningHighlights"),
            channelMixerRedId = Shader.PropertyToID("_ChannelMixerRed"),
            channelMixerGreenId = Shader.PropertyToID("_ChannelMixerGreen"),
            channelMixerBlueId = Shader.PropertyToID("_ChannelMixerBlue"),
            smhShadowsId = Shader.PropertyToID("_SMHShadows"),
            smhMidtonesId = Shader.PropertyToID("_SMHMidtones"),
            smhHighlightsId = Shader.PropertyToID("_SMHHighlights"),
            smhRangeId = Shader.PropertyToID("_SMHRange");

        [System.Serializable]
        public struct ToneMappingSettings
        {
            public enum Mode
            {
                None,
                ACES,
                Neutral,
                Reinhard
            }
            public Mode mode;
        }

        [System.Serializable]
        public struct ColorAdjustmentsSettings
        {
            public float postExposure;
            public float contrast;
            [ColorUsage(false, true)] public Color colorFilter;
            public float hueShift;
            public float saturation;
        }

        [System.Serializable]
        public struct WhiteBalanceSettings
        {
            public float temperature, tint;
        }

        [System.Serializable]
        public struct SplitToningSettings
        {
            [ColorUsage(false)] public Color shadows, highlights;
            public float balance;
        }

        [System.Serializable]
        public struct ChannelMixerSettings
        {
            public Vector3 red, green, blue;
        }

        [System.Serializable]
        public struct ShadowsMidtonesHighlightsSettings
        {
            [ColorUsage(false, true)] public Color shadows, midtones, highlights;
            public float shadowsStart, shadowsEnd, highlightsStart, highLightsEnd;
        }

        [System.NonSerialized] public ToneMappingSettings toneMapping;
        [System.NonSerialized] public ColorAdjustmentsSettings colorAdjustments;
        [System.NonSerialized] public WhiteBalanceSettings whiteBalance;
        [System.NonSerialized] public SplitToningSettings splitToning;
        [System.NonSerialized] public ChannelMixerSettings channelMixer;
        [System.NonSerialized] public ShadowsMidtonesHighlightsSettings shadowsMidtonesHighlights;

        public override string DisplayName => "Color Grading";

        public override IReadOnlyList<string> RequiredPassNames => requiredPasses;

        /// <summary>Execute 后生成的 Color LUT 纹理（如�?LUT 关闭则为 default�?/summary>
        public TextureHandle ColorGradingLUT { get; private set; }

        public override TextureHandle Execute(
            RenderGraph renderGraph,
            PostFXStack stack,
            TextureHandle source,
            in CameraRendererTextures textures)
        {
            ColorGradingLUT = default;

            var vol = stack.GetActiveVolume<ColorGradingVolume>();
            if (vol == null) return source;

            toneMapping = new ToneMappingSettings { mode = vol.toneMappingMode.value };
            colorAdjustments = new ColorAdjustmentsSettings
            {
                postExposure = vol.postExposure.value,
                contrast = vol.contrast.value,
                colorFilter = vol.colorFilter.value,
                hueShift = vol.hueShift.value,
                saturation = vol.saturation.value
            };
            whiteBalance = new WhiteBalanceSettings
            {
                temperature = vol.temperature.value,
                tint = vol.tint.value
            };
            splitToning = new SplitToningSettings
            {
                shadows = vol.splitToningShadows.value,
                highlights = vol.splitToningHighlights.value,
                balance = vol.splitToningBalance.value
            };
            channelMixer = new ChannelMixerSettings
            {
                red = vol.channelMixerRed.value,
                green = vol.channelMixerGreen.value,
                blue = vol.channelMixerBlue.value
            };
            shadowsMidtonesHighlights = new ShadowsMidtonesHighlightsSettings
            {
                shadows = vol.smhShadows.value,
                midtones = vol.smhMidtones.value,
                highlights = vol.smhHighlights.value,
                shadowsStart = vol.smhShadowsStart.value,
                shadowsEnd = vol.smhShadowsEnd.value,
                highlightsStart = vol.smhHighlightsStart.value,
                highLightsEnd = vol.smhHighlightsEnd.value
            };

            if (!IsEnabled || stack.ColorLUTResolution <= 0)
                return source;

            using RenderGraphBuilder builder = renderGraph.AddRenderPass(
                sampler.name, out ColorGradingRenderPass pass, sampler);
            pass.stack = stack;
            pass.inputs = new LutInputs
            {
                toneMapping = toneMapping, colorAdjustments = colorAdjustments, whiteBalance = whiteBalance,
                splitToning = splitToning, channelMixer = channelMixer,
                shadowsMidtonesHighlights = shadowsMidtonesHighlights,
                logSpace = stack.BufferSettings.allowHDR && toneMapping.mode != ToneMappingSettings.Mode.None ? 1 : 0
            };
            pass.colorLUTResolution = stack.ColorLUTResolution;
            stack.ColorLut.Ensure(stack.ColorLUTResolution);
            pass.colorLUT = builder.WriteTexture(renderGraph.ImportTexture(stack.ColorLut.texture));

            builder.SetRenderFunc<ColorGradingRenderPass>(
                static (pass, context) => pass.Render(context));

            ColorGradingLUT = pass.colorLUT;
            return source;
        }

        class ColorGradingRenderPass
        {
            public PostFXStack stack;
            public LutInputs inputs;
            public int colorLUTResolution;
            public TextureHandle colorLUT;

            void ConfigureColorAdjustments(CommandBuffer buffer)
            {
                ColorAdjustmentsSettings ca = inputs.colorAdjustments;
                buffer.SetGlobalVector(colorAdjustmentsId, new Vector4(
                    Mathf.Pow(2f, ca.postExposure),
                    ca.contrast * 0.01f + 1f,
                    ca.hueShift * (1f / 360f),
                    ca.saturation * 0.01f + 1f));
                buffer.SetGlobalColor(colorFilterId, ca.colorFilter.linear);
            }

            void ConfigureWhiteBalance(CommandBuffer buffer)
            {
                WhiteBalanceSettings wb = inputs.whiteBalance;
                buffer.SetGlobalVector(whiteBalanceId,
                    ColorUtils.ColorBalanceToLMSCoeffs(wb.temperature, wb.tint));
            }

            void ConfigureSplitToning(CommandBuffer buffer)
            {
                SplitToningSettings st = inputs.splitToning;
                Color splitColor = st.shadows;
                splitColor.a = st.balance * 0.01f;
                buffer.SetGlobalColor(splitToningShadowsId, splitColor);
                buffer.SetGlobalColor(splitToningHighlightsId, st.highlights);
            }

            void ConfigureChannelMixer(CommandBuffer buffer)
            {
                ChannelMixerSettings cm = inputs.channelMixer;
                buffer.SetGlobalVector(channelMixerRedId, cm.red);
                buffer.SetGlobalVector(channelMixerGreenId, cm.green);
                buffer.SetGlobalVector(channelMixerBlueId, cm.blue);
            }

            void ConfigureShadowsMidtonesHighlights(CommandBuffer buffer)
            {
                ShadowsMidtonesHighlightsSettings smh = inputs.shadowsMidtonesHighlights;
                buffer.SetGlobalColor(smhShadowsId, smh.shadows.linear);
                buffer.SetGlobalColor(smhMidtonesId, smh.midtones.linear);
                buffer.SetGlobalColor(smhHighlightsId, smh.highlights.linear);
                buffer.SetGlobalVector(smhRangeId, new Vector4(
                    smh.shadowsStart,
                    smh.shadowsEnd,
                    smh.highlightsStart,
                    smh.highLightsEnd));
            }

            public void Render(RenderGraphContext context)
            {
                CommandBuffer buffer = context.cmd;
                int n = colorLUTResolution;
                var cache = stack.ColorLut;
                var material = stack.Settings.Material;
                buffer.SetGlobalFloat(colorGradingLUTInLogId, inputs.logSpace);
                if (!cache.valid || cache.material != material || !cache.previous.SameAs(inputs))
                {
                    ConfigureColorAdjustments(buffer);
                    ConfigureWhiteBalance(buffer);
                    ConfigureSplitToning(buffer);
                    ConfigureChannelMixer(buffer);
                    ConfigureShadowsMidtonesHighlights(buffer);
                    buffer.SetGlobalVector(colorGradingLUTParametersId,
                        new Vector4(n, 0.5f / (n * n), 0.5f / n, n / (n - 1f)));
                    stack.Draw(buffer, colorLUT, stack.GetPassIndex(requiredPasses[(int)inputs.toneMapping.mode]));
                    cache.previous = inputs;
                    cache.material = material;
                    cache.valid = material != null;
                }
                buffer.SetGlobalVector(colorGradingLUTParametersId, new Vector4(1f / (n * n), 1f / n, n - 1f));
                buffer.SetGlobalTexture(colorGradingLUTId, colorLUT);
            }
        }
    }
}
