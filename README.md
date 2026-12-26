# TaoTie RP

**English** · [简体中文](README.zh-CN.md)

TaoTie RP is a Unity Scriptable Render Pipeline built on Render Graph. It supports Forward and Deferred rendering, Forward+ light culling, cascaded shadows, light cookies and a modular post-processing stack.

[Getting started](#getting-started) · [SMAA build settings](#including-smaa-in-a-build)

## Requirements

[简体中文 ↗](README.zh-CN.md#requirements)

- Unity 2022.3.x or later
- Render Pipelines Core 14.0.10+
- Unity Mathematics 1.2.6+
- Burst 1.8.18+

## License

[简体中文 ↗](README.zh-CN.md#license)

[MIT](LICENSE)

---

## Features

[简体中文 ↗](README.zh-CN.md#features)

### Rendering Paths

[简体中文 ↗](README.zh-CN.md#rendering-paths)

| Setting | Condition | Native | WebGL2 | WebGL1 |
|---------|-----------|:------:|:------:|:------:|
| **Forward** | Default; always available | ✅ | ✅ | ✅ |
| **Deferred** | Requires MRT (supportedRenderTargetCount ≥ 3); not a reflection camera; forces MSAA off. Shader uses `#pragma exclude_renderers gles`. | ✅ | ❌ (forced Forward) | ❌ (forced Forward) |
| **Forward+** | Enabled when `forwardPlus != Off` and graphics API is not OpenGLES2. Auto mode activates when visible other lights exceed 16 (hysteresis: disables below 8). Uses Compute+StructuredBuffer on native (D3D11/Vulkan/Metal), Job+Texture2D fallback on GLES3/WebGL2. Stripped on WebGL1 builds. | ✅ | ✅ (Texture2D fallback) | ❌ |

> When Deferred is selected but the platform doesn't support it (all WebGL runtimes, or insufficient MRT on native), the pipeline automatically falls back to Forward rendering. In the Editor, Deferred is available on all platforms for testing purposes.

#### Opaque Queue

[简体中文 ↗](README.zh-CN.md#opaque-queue)

| Path | Forward+ | Shader LightMode | Lighting Method | Native | WebGL2 | WebGL1 |
|------|----------|-----------------|-----------------|:------:|:------:|:------:|
| Forward | Off | `CustomLit` | Per-pixel up to `maxOtherLights`; excess Auto lights demoted to per-vertex | ✅ | ✅ | ✅ (capped at 8) |
| Forward | On | `CustomLit` + `_TAOTIE_FORWARD_PLUS` | Per-pixel, bitmask + ZBin tile-culled; excess Auto lights demoted to per-vertex | ✅ (ComputeBuffer) | ✅ (Texture2D fallback) | ❌ (FP disabled → Off) |
| Deferred | Off | `DeferredGBuffer` | GBuffer MRT → fullscreen lighting (per-pixel up to the platform array capacity, no vertex lights) | ✅ | ❌ (no deferred) | ❌ |
| Deferred | On | `DeferredGBuffer` | GBuffer MRT → fullscreen lighting with bitmask + ZBin tile culling (all lights per-pixel) | ✅ | ❌ | ❌ |

> In Deferred path, opaque geometry writes to GBuffer textures via `DeferredGBuffer` shader pass. Lighting is computed in a separate fullscreen `DeferredLightingPass`. When Forward+ is enabled, the `DeferredLightingPass` also uses bitmask + ZBin tile-culled light iteration via `LIGHT_LOOP_BEGIN`/`LIGHT_LOOP_END` macros — the same tile data computed by `ForwardPlusCullPass` is reused.

#### Transparent Queue

[简体中文 ↗](README.zh-CN.md#transparent-queue)

| Path | Forward+ | Shader LightMode | Lighting Method | Native | WebGL2 | WebGL1 |
|------|----------|-----------------|-----------------|:------:|:------:|:------:|
| Forward | Off | `CustomLit` | Per-pixel up to `maxOtherLights`; excess demoted to per-vertex | ✅ | ✅ | ✅ (capped at 8) |
| Forward | On | `CustomLit` + `_TAOTIE_FORWARD_PLUS` | Per-pixel, tile-culled; excess demoted to per-vertex | ✅ | ✅ | ❌ (falls back to Off) |
| Deferred | Off | `CustomLit` | Per-pixel up to `maxOtherLights`; excess demoted to per-vertex | ✅ | ❌ | ❌ |
| Deferred | On | `CustomLit` + `_TAOTIE_FORWARD_PLUS` | Per-pixel, tile-culled; excess demoted to per-vertex | ✅ | ❌ | ❌ |

> Transparent objects are always rendered with the forward path (`CustomLit` shader tag), regardless of whether the pipeline is set to Forward or Deferred. When `forwardPlus` is not `Off`, transparent objects also benefit from Forward+ bitmask + ZBin tile-based light culling. On WebGL1 (GLES2), Forward+ is disabled and the maximum other light count is capped at 8 due to CBUFFER/array size limitations.

#### Full Pass Sequences

[简体中文 ↗](README.zh-CN.md#full-pass-sequences)

Forward and Deferred share the rendering stages after opaque lighting. With MSAA enabled, the renderer resolves before transparency only when the camera requests an opaque color texture. Native builds resolve directly into that texture. WebGL uses a separate copy. The final resolve runs after transparent geometry.

**Forward path:**
```
LightingPass → SetupPass → [DepthPrePass] → [ScreenSpaceShadowsPass] → [ForwardPlusCullPass] → GeometryPass(opaque, CustomLit) → SkyboxPass
→ [ResolvePass(MSAA)] → CopyAttachmentsPass → [SSAOPass] → [ScreenSpaceShadowsPostPass] → GeometryPass(transparent, CustomLit)
→ UnsupportedShadersPass → [ResolvePass] → [TAAResolvePass] → LensFlarePass
→ PostFXPass / FinalPass → DepthDebuggerPass → ForwardPlusDebuggerPass → GizmosPass
```

**Deferred path:**
```
LightingPass → SetupPass → [DepthPrePass] → [ScreenSpaceShadowsPass] → [ForwardPlusCullPass] → GBufferPass(opaque, DeferredGBuffer) → DeferredLightingPass
→ SkyboxPass → CopyAttachmentsPass → [SSAOPass] → [ScreenSpaceShadowsPostPass] → GeometryPass(transparent, CustomLit)
→ UnsupportedShadersPass → [TAAResolvePass] → LensFlarePass
→ PostFXPass / FinalPass → DepthDebuggerPass → ForwardPlusDebuggerPass → GizmosPass
```

> `[...]` = optional, depends on settings. DepthPrePass runs before both Forward and Deferred paths when `depthPrimingMode` is Forced, or in Forward when MSAA + Copy Depth is enabled (Auto mode), or when Screen Space Shadows is enabled. In Deferred, `depthPrimingMode = Auto` never triggers DepthPrePass unless SSS is on (MSAA is always off). ScreenSpaceShadowsPass runs after DepthPrePass, bakes directional light shadow to screen texture; ScreenSpaceShadowsPostPass disables it before transparent rendering. ForwardPlusCullPass runs when Forward+ is active, after DepthPrePass (if any) and before geometry/GBuffer rendering. 2.5D depth culling only activates when DepthPrePass is running. SSAOPass runs when SSAO is enabled and depth texture is available. TAAResolvePass runs when TAA is enabled. PostFXPass runs when active post-processing effects exist; otherwise FinalPass blits directly.

> **Reflection cameras** use a simplified path: `LightingPass → SetupPass → [DepthPrePass] → [ForwardPlusCullPass] → GeometryPass(opaque) → [CopyAttachmentsPass] → FinalPass`. They skip deferred, skybox, SSAO, TAA, and post-processing entirely.

### Render Direct To Screen

[简体中文 ↗](README.zh-CN.md#render-direct-to-screen)

A per-camera `RenderingMode` option on `TaoTieRenderPipelineCamera`. When set to `RenderDirectToScreen`, the camera renders geometry directly to the CameraTarget (backbuffer) without allocating temporary render textures or going through `SetupPass` / `FinalPass` / `LightingPass`. This is the most lightweight rendering path, suitable for UI overlay cameras and simple 3D overlay cameras.

**RenderDirectToScreen path:**
```
Cull → SetupCameraProperties → DrawRenderers(opaque + transparent) directly to CameraTarget
```

| Feature | Base | RenderDirectToScreen |
|---------|:----:|:-------------------:|
| Temp RT allocation | ✅ (color + depth) | ❌ Zero allocation |
| SetupPass | ✅ | ❌ Bypassed |
| FinalPass blit | ✅ | ❌ Bypassed |
| LightingPass | ✅ | ❌ Skipped (reuses Base camera's light data on GPU) |
| PostFX / AA / TAA / SSAO | ✅ | ❌ Skipped |
| DepthPrePass / Skybox / Resolve / Copy | ✅ | ❌ Skipped |
| Per-vertex lighting | ✅ | ✅ |

> `RenderDirectToScreen` cameras must render after a Base camera in the same frame. The Base camera's `LightingPass` sets global light data (CBUFFER / StructuredBuffer / shadow atlas textures) that persists on the GPU after the Base camera's `RenderGraph` scope ends. `RenderDirectToScreen` relies on this residual state — no `LightingPass` is executed, no shadow maps are rendered. Geometry is drawn directly to `CameraTarget` using `ScriptableRenderContext.DrawRenderers` with opaque overwrite (no alpha blend).

### Forward+ Tile-Based Light Culling

[简体中文 ↗](README.zh-CN.md#forward-tile-based-light-culling)

- **Bitmask tile data** uses one uint per 32 lights. Native structured buffers use the active word count. Texture-backed platforms use a fixed row layout. Lighting visits lights in ascending bit order.
- **ZBin depth culling** — Lights are binned by camera-space depth into `zBinCount` (default 32, configurable 8–64) depth slices. In the pixel shader, the tile bitmask is ANDed with the ZBin bitmask for the current pixel's depth, reducing per-pixel light iterations
- **2.5D tile depth culling** — When DepthPrePass is active, the compute shader samples the depth texture at each tile's center and skips lights whose Z range doesn't overlap the tile's depth. When DepthPrePass is not running, Forward+ falls back to pure 2D tile culling (ZBin still applies in pixel shader)
- **Light priority selection** — When visible lights exceed the platform limit (8 on GLES2, 32 on GLES3, 256 on native non-GLES backends), lights are scored by `brightness × screenArea / distSqr` and the top `max` are selected via partial selection sort. Static arrays avoid per-frame allocation
- **Compile-time platform branching** — Tile/ZBin data path and light loop iteration are selected via `SHADER_API` macros (non-GLES → StructuredBuffer + `firstbitlow`; GLES3 → Texture2D + for-loop), no runtime keyword variant needed
- **Hysteresis threshold** — Auto mode enables Forward+ when lights > 16, disables when lights < 8, preventing variant thrashing near the threshold
- **GPU compute culling** clears the compact tile buffer on the GPU. Each 8×8 thread group works on one light rectangle. The Burst fallback owns whole rows and completes just before upload.
- **Deferred integration** — When Forward+ is enabled, the Deferred lighting pass also uses bitmask + ZBin tile-culled light iteration via `LIGHT_LOOP_BEGIN`/`LIGHT_LOOP_END` macros
- `LIGHT_LOOP_BEGIN` / `LIGHT_LOOP_END` macros abstract the Other Light iteration so `GetLighting()` stays clean across Forward+, GLES2, and plain Forward paths
- The light arrays hold 4 directional lights and up to 256 other lights on native non-GLES backends, 32 on GLES3 and 8 on GLES2.
- Tile/ZBin data path and light loop determined by compile-time `SHADER_API` macros (no runtime keyword variant)

### Shadows

[简体中文 ↗](README.zh-CN.md#shadows)

Optional static point and spot atlas reuse is controlled by `Shadows.StaticCasterRevision`. The default is real-time rendering. Supply a camera-specific revision only for a verified static caster set, and return null for dynamic scenes. Update the revision whenever visibility, animation, materials, vertex displacement, LOD or geometry can change. Camera and light transforms, shadow settings and atlas size are checked independently. Directional shadows remain real-time.

- Directional cascaded shadows (1–4 cascades, cascade fade, soft blend)
- Spot light shadows
- Point light 6-face cube shadows
- Shadowmask support
- 3 shadow filter quality levels (Low / Medium / High)
- Configurable shadow atlas resolution (256–8192)
- Configurable shadow max distance and distance fade
- **Forward+ settings**: `maxLightsPerTile`, `tileSize` (8–256px, adaptive), `zBinCount` (8–64 depth bins)
- **Screen Space Shadows** — Bakes directional light shadow to a screen-space R8 texture. Opaque objects sample this texture (1 fetch) instead of per-pixel shadow map filtering (4–16 taps). Requires depth prepass (auto-enabled when SSS is on). Transparent objects always use per-pixel shadows. Works in both Forward and Deferred paths. `_SCREEN_SPACE_SHADOWS` shader keyword toggled at runtime; variants stripped at build time when SSS is disabled. Not available on GLES2.

### SSAO (Screen Space Ambient Occlusion)

[简体中文 ↗](README.zh-CN.md#ssao-screen-space-ambient-occlusion)

- Alchemy/Horizon-based AO algorithm with depth-reconstructed normals
- 3 quality presets: Low (4 samples), Medium (8 samples), High (12 samples)
- Bilateral blur (horizontal + vertical, 5-tap each)
- Configurable radius, intensity, distance falloff, and resolution downsample (0.25×–1×)
- Applied to ambient/indirect lighting only
- Works in both Forward and Deferred paths
- `_SSAO_ENABLED` shader keyword toggled at runtime; variants stripped at build time when SSAO is disabled

### Post-Processing

[简体中文 ↗](README.zh-CN.md#post-processing)

The post-processing stack uses a modular effect architecture with **Unity Volume system integration**. All post-processing parameters are controlled by `VolumeComponent` overrides in the scene.

The renderer reuses the color grading LUT while its inputs remain unchanged. Simple fullscreen effects share pass setup and material management. The effect list still controls execution order.

#### Volume System

[简体中文 ↗](README.zh-CN.md#volume-system)

Each post-processing effect has a corresponding `VolumeComponent` subclass in `Runtime/PostFX/Volume/`. These appear in the Volume Profile Inspector under **Add Override → TaoTie RP**. At runtime, effects read their parameters from the active `VolumeStack` via `PostFXStack.GetActiveVolume<T>()`.

**Per-camera Volume filtering** is supported via the `volumeLayerMask` field on `CameraSettings` (on the `TaoTieRenderPipelineCamera` component).

**`PostFXSettings`** (ScriptableObject) manages:
- The effects list (which effects are enabled/disabled, execution order)
- Shader references (shared PostFXStack shader + per-effect dedicated shaders)
- Shader stripping information

#### Built-in Effects

[简体中文 ↗](README.zh-CN.md#built-in-effects)

| Effect | Description | Shader |
|--------|-------------|--------|
| **Bloom** | Pyramid down/up-sampling, scatter/additive mode, firefly filtering, bicubic upsampling | PostFXStack.shader |
| **Color Grading** | Color LUT (16/32/64), color adjustments, white balance, split toning, channel mixer, SMH, tone mapping (ACES, Neutral, Reinhard) | PostFXStack.shader |
| **Depth Of Field** | CoC-based depth blur, 13-tap Poisson disc, foreground/background blur | DepthOfField.shader |
| **Outline** | Roberts Cross depth + optional G-Buffer normal edge detection | Outline.shader |
| **Volumetric Fog** | Raymarched volumetric fog with exponential extinction, Mie scattering | VolumetricFog.shader |
| **Motion Blur** | Camera-motion-based blur via depth reconstruction + previous VP matrix | MotionBlur.shader |
| **Vignette** | Radial darkening toward screen edges | Vignette.shader |
| **Chromatic Aberration** | Radial RGB channel offset | ChromaticAberration.shader |
| **Film Grain** | Animated procedural noise, luma-weighted response | FilmGrain.shader |
| **Lens Distortion** | Barrel/pincushion distortion with scale compensation | LensDistortion.shader |
| **Sharpen** | Unsharp Mask edge enhancement | Sharpen.shader |
| **Posterize** | Color quantization for stylized look | Posterize.shader |
| **Pixelate** | Grid-snap UV sampling for pixel art / retro effect | Pixelate.shader |
| **Color Curves** | 8-channel AnimationCurve-based grading, baked to 1D LUT textures | ColorCurves.shader |
| **Panini Projection** | Cylindrical stereographic projection for wide-FOV scenes | PaniniProjection.shader |

> **Extensibility**: to add a new post-processing effect, create a `VolumeComponent` subclass and a `PostFXEffect` subclass. The effect automatically appears in PostFXSettings's `+` dropdown and in Volume Profile's Add Override menu via reflection-based discovery.

### Anti-Aliasing

[简体中文 ↗](README.zh-CN.md#anti-aliasing)

**High-Quality AA** (pipeline-level, mutually exclusive):

| Mode | Description | Forward | Deferred | WebGL1 |
|------|-------------|:-------:|:-------:|:------:|
| **MSAA** | Hardware multi-sample anti-aliasing (2x/4x/8x) | ✅ | ❌ | ❌ |
| **TAA** | Temporal anti-aliasing with Halton jitter, depth-based reprojection, YCoCg variance clamping | ✅ | ✅ | ❌ |

**Post-Process AA** (pipeline-level, mutually exclusive):

| Mode | Description |
|------|-------------|
| **FXAA** | Fast approximate anti-aliasing (NVIDIA FXAA 3.11 console variant) |
| **SMAA** | Subpixel Morphological Anti-Aliasing (full 3-pass with precomputed lookup textures). Stripped on WebGL1 builds (`SMAA_DISABLED`); when SMAA is selected but stripped, automatically falls back to FXAA |

#### Including SMAA in a build

[简体中文 ↗](README.zh-CN.md#including-smaa-in-a-build)

Use the SMAA build checkbox in the pipeline asset's camera buffer settings. The build checks the default pipeline in **Graphics** and every pipeline assigned in **Quality**.

| Intended behavior | Configuration on supported targets |
|---|---|
| Start with SMAA | Select SMAA as the post-process AA mode. The Inspector automatically checks and locks the checkbox. |
| Switch to SMAA at runtime | Select another AA mode and check the box on each pipeline that needs SMAA. |
| Exclude SMAA | Select another AA mode and clear the box on every referenced pipeline. |

WebGL 1 always strips SMAA and falls back to FXAA when SMAA is selected. On other targets, a single pipeline that needs SMAA keeps the shared shader passes in the build.

The build callback updates and saves each pipeline asset's hidden reference to [SMAA.bytes](Runtime/SMAA.bytes). This file contains 176 KiB of raw search and area data. Keep it outside `Resources` and `StreamingAssets` so Unity can omit it. For scripts that edit assets, the serialized field `stripSMAAWhenUnused` is the inverse of the checkbox.

To verify exclusion, check that the build report omits `SMAA.bytes` and the shader log shows zero variants for Edge Detection, Blend Weight and Neighborhood Blending. See the [regression checks](Tests~/README.md) for build commands.
- Per-camera control: `allowHighQualityAA` and `allowPostProcessAA`

### Lighting

[简体中文 ↗](README.zh-CN.md#lighting)

- **Per-Vertex Lighting** — Lights with `Light.renderMode` set to **Not Important (ForceVertex)** are computed per-vertex (simplified: no shadows, no cookies, Lambert diffuse only). Lights set to **Important (ForcePixel)** are always per-pixel. **Auto** lights are per-pixel up to the pixel light limit, then demoted to per-vertex. `maxOtherLights` controls the per-pixel light limit in Forward (non-Forward+) path. Deferred uses per-pixel lighting up to the platform array capacity and ignores render mode. The shader reads vertex lights from the same `_OtherLight*` arrays: indices `[0.._OtherLightCount-1]` are per-pixel, `[_OtherLightCount.._VertexLightCount-1]` are per-vertex.

  | Render Mode | Behavior |
  |-------------|----------|
  | **ForcePixel** | Always per-pixel (sorted highest, never demoted) |
  | **Auto** | Per-pixel if within limit; otherwise demoted to per-vertex |
  | **ForceVertex** | Always per-vertex |

  Light sorting priority (within each category, by descending score `brightness × screenArea / distSqr`): ForcePixel > Auto > ForceVertex. Demoted Auto lights are boosted above ForceVertex in the vertex light list.

- **Light Cookies** — Directional and spot light cookie textures with per-light world-to-light projection matrices
  - Directional lights: Supported in all paths. Cookie size controls tiling repeat.
  - Spot lights: Supported in all paths including Forward+ (with index-bounds checking).
  - Point lights: Not supported (cubemap cookies not implemented).
  - On GLES2/GLES3/WebGL2, cookie textures are disabled to stay within the 16-sampler limit.
  - When no cookie is assigned, a 1×1 white texture is bound.
- Light probe interpolation and Light Probe Proxy Volumes (LPPV)
- Reflection probes. Deferred evaluates indirect lighting during the G-buffer draw so each object uses its own probes and material Fresnel. The fullscreen pass adds direct lighting at the internal render resolution.
- **Rendering Layer Mask** — Per-light `renderingLayerMask` (set in the Light Inspector) controls which rendering layers each light affects. Per-camera `maskLights` + `renderingLayerMask` filters which lights are visible to a camera. The shader `RenderingLayersOverlap()` function performs a bitwise AND between the surface's `renderingLayerMask` (from `unity_RenderingLayer`) and the light's `renderingLayerMask` to determine overlap.
  - **Forward path**: Surface reads `renderingLayerMask` from `unity_RenderingLayer` per-pixel; light mask is packed in `_DirectionalLightDirectionsAndMasks[index].w` / `_OtherLightDirectionsAndMasks[index].w` via `(float)` value cast.
  - **Deferred path**: `DeferredGBufferPass` packs `renderingLayerMask` into the emission GBuffer's alpha channel (RT2.a, format `R32G32B32A32_SFloat` for full float32 precision). `DeferredLightingPass` reads it back from the GBuffer texture.
  - **"Everything" (0x7FFFFFFF)**: C# sends `0x00FFFFFF` as a sentinel value; the shader treats it as all-layers-match to avoid float overflow.
  - **24-Layer limitation**: Due to float32's 24-bit mantissa precision, the `(float)` value cast used for CBUFFER and GBuffer transmission preserves single-layer masks (powers of 2) exactly for all 31 layers, but **multi-layer combinations that mix bits 0–23 with bits 24–30 may lose precision** (e.g., Layer 1 + Layer 25 = `0x1000001` rounds to `0x1000000`). In practice, single-layer selection and "Everything" work correctly for all 31 layers; multi-layer masks are reliable for layers 1–24.
  - This parameter has no effect in WebGL1❌

### Other Features

[简体中文 ↗](README.zh-CN.md#other-features)

- **GPU Instancing** — `MeshBall` example demonstrates 1023-instance GPU instancing
- **LOD Cross-Fade** — `LOD_FADE_CROSSFADE` support
- **SRP Batcher** — Enabled by default for reduced draw call overhead
- **Render Scaling** — Per-camera render scale (Inherit / Multiply / Override)
- **HDR** — Per-camera HDR support
- **Copy Color & Copy Depth** — Per-camera toggles to copy opaque color and depth before transparent queue
- **Depth Priming Mode** — Auto (depth pre-pass only when needed) or Forced (always)
- **Bicubic Rescaling** — Off / Up-only / Up-and-down
- **Per-Camera Final Blend Mode** — Configurable source/destination blend mode
- **Lens Flare (SRP)** — Data-driven lens flare system powered by LensFlareCommonSRP (Image/Circle/Polygon shapes, occlusion, light attenuation)
- **WebGL/Mobile Compatibility** — Tile/ZBin data path and light loop selected via compile-time `SHADER_API` macros (non-GLES → Compute+StructuredBuffer+`firstbitlow`; GLES3 → Job+Texture2D+for-loop); GLES2/GLES3 use bare globals (no CBUFFER); no deferred on WebGL; local light arrays hold 8 lights on GLES2, 32 on GLES3 and 256 on other backends; per-vertex lighting not supported in Deferred path
- **Debug Tools** — Rendering Debugger panels accessible via **Window → Analysis → Rendering Debugger**:
  - **Forward+ Debugger** — Visualizes tile light counts as a heat map overlay
  - **Depth Debugger** — Visualizes depth buffer (Linear Eye / Linear 01 / Raw), split-screen mode, adjustable opacity
  - **Overdraw Debugger** — Visualizes pixel overdraw with an additive heat map (blue → cyan → green → yellow → red → white), reveals areas of wasted fragment shading

### Shader Stripping

[简体中文 ↗](README.zh-CN.md#shader-stripping)

The build evaluates the target graphics APIs and combines feature requirements across the default pipeline and all quality levels. It also scans PostFX settings assets for camera overrides.

- Debugger shaders and Meta passes always stripped
- ShadowCaster pass stripped when `directional.maxLightCount == 0`; `_SHADOW_MASK` keyword stripped when shadows disabled
- Lens Flare shader stripped when no `LensFlareDataSRP` assets exist in the project
- SMAA passes follow the same build decision as the lookup tables. WebGL1 strips both.
- `_TAOTIE_FORWARD_PLUS` keyword variants stripped when Forward+ is Off or WebGL1 target
- Dedicated PostFX shaders (DOF, Outline, Vignette, etc.) stripped when their effect type is not present in any `PostFXSettings` in the project
- Bloom/ColorGrading passes stripped when those effects are absent from all `PostFXSettings` queues
- `_SSAO_ENABLED` keyword variants stripped when SSAO is disabled
- `_SCREEN_SPACE_SHADOWS` keyword variants stripped when Screen Space Shadows is disabled
- Deferred lighting shader and `DeferredGBuffer` pass stripped in Forward mode

### Shaders

[简体中文 ↗](README.zh-CN.md#shaders)

| Shader | Description |
|--------|-------------|
| `TaoTie RP/Lit` | Metallic-roughness PBR lit shader with normal maps, detail maps, MODS mask map, emission, alpha clipping, fresnel |
| `TaoTie RP/Unlit` | Unlit shader |
| `TaoTie RP/Unlit Particles` | Particle shader with near fade, soft particles, distortion, vertex colors, flipbook blending |
| `TaoTie RP/UI TaoTie Blending` | UI shader with stencil and custom blending |
| `Hidden/TaoTie RP/Deferred Lighting` | Fullscreen deferred lighting pass |
| `Hidden/TaoTie RP/Post FX Stack` | Post-processing (bloom, color grading, FXAA, SMAA, rescale) |
| `Hidden/TaoTie RP/Camera Renderer` | Internal blit/copy operations |
| `Hidden/TaoTie RP/TAA` | Temporal anti-aliasing resolve |
| `Hidden/TaoTie RP/SSAO` | Screen Space Ambient Occlusion |
| `Hidden/TaoTie RP/Screen Space Shadows` | Screen-space directional shadow bake |
| `Hidden/TaoTie RP/Lens Flare` | Lens flare (LensFlareCommonSRP, SM3.5+) |
| `Hidden/TaoTie RP/Outline` | Post-process outline |
| `Hidden/TaoTie RP/Depth Of Field` | Depth of field |
| `Hidden/TaoTie RP/Volumetric Fog` | Raymarched volumetric fog |
| `Hidden/TaoTie RP/Motion Blur` | Camera motion blur |
| `Hidden/TaoTie RP/Vignette` | Vignette |
| `Hidden/TaoTie RP/Chromatic Aberration` | Chromatic aberration |
| `Hidden/TaoTie RP/Film Grain` | Film grain |
| `Hidden/TaoTie RP/Lens Distortion` | Lens distortion |
| `Hidden/TaoTie RP/Sharpen` | Sharpen |
| `Hidden/TaoTie RP/Posterize` | Posterize |
| `Hidden/TaoTie RP/Pixelate` | Pixelate |
| `Hidden/TaoTie RP/Color Curves` | Color curves |
| `Hidden/TaoTie RP/Panini Projection` | Panini projection |
| `Hidden/ForwardPlus Debugger` | Forward+ tile debug overlay |
| `Hidden/Depth Debugger` | Depth visualization |
| `Hidden/TaoTie RP/Overdraw` | Overdraw geometry accumulation |
| `Hidden/TaoTie RP/Overdraw Resolve` | Overdraw heat map resolve |

---

## Project Structure

[简体中文 ↗](README.zh-CN.md#project-structure)

```
com.taotie.render-pipelines/
├── package.json
├── README.md
├── README.zh-CN.md                # Simplified Chinese documentation
├── LICENSE
├── Runtime/
│   ├── Data/                      # Pipeline settings (camera, shadow, post-FX, SSAO, etc.)
│   ├── Passes/                    # Render graph passes (Lighting, Geometry, GBuffer, TAA, PostFX, ForwardPlusCull, etc.)
│   ├── Debugger/                  # Debug passes (depth, forward+, overdraw)
│   ├── Attribute/                 # Custom inspector attributes
│   ├── PostFX/                    # Modular post-processing effect system
│   │   ├── PostFXEffect.cs        # Abstract base class
│   │   ├── PostFXEffectRegistry.cs # Reflection-based discovery
│   │   ├── Volume/                # VolumeComponent subclasses
│   │   └── *Effect.cs             # 16 built-in effects
│   ├── CameraRenderer.cs          # Main camera renderer
│   ├── Shadows.cs                 # Shadow rendering
│   └── TaoTieRenderPipeline.cs    # Pipeline asset & entry point
├── Editor/
│   ├── ShaderStripper.cs          # Build-time shader stripping
│   └── ...                        # Property drawers, asset creators
├── ShaderLibrary/                 # HLSL includes (Common, Lighting, BRDF, GI, ForwardPlus, etc.)
├── Shaders/
│   ├── ForwardPlusCulling.compute # GPU tile light culling
│   ├── Lit.shader                 # PBR lit shader
│   ├── PostFXStack.shader         # Post-processing stack
│   └── ...                        # Additional rendering and post-processing shaders
├── LWGUI/                         # Light Weight Shader GUI
└── Samples~/                      # Sample content
    ├── Examples/                  # Scripts, pipeline asset, post-FX presets
    └── Scenes/                    # 7 example scenes and shared materials
```

---

## Getting Started

[简体中文 ↗](README.zh-CN.md#getting-started)

1. Clone this repository into your Unity project's `Packages/` directory:
   ```bash
   cd YourUnityProject/Packages
   git clone https://github.com/526077247/TaoTieRP.git com.taotie.render-pipelines
   ```
   Or add it via `manifest.json`:
   ```json
   "com.taotie.render-pipelines": "https://github.com/526077247/TaoTieRP.git"
   ```
2. Open the project in Unity 2022.3.x or later
3. Import samples via **Window → Package Manager → TaoTie RP → Samples → Import**
4. Assign the pipeline asset in **Project Settings → Graphics → Scriptable Render Pipeline Asset**
   - Use `Assets/Samples/TaoTie RP/1.0.0/TaoTie RP Samples/Examples/Tao Tie RP.asset`
   - Or create a new one via **Assets → Create → Rendering/TaoTie Pipeline**
5. Open any scene under `Assets/Samples/TaoTie RP/1.0.0/TaoTie RP Samples/Scenes/`

### Example Scenes

[简体中文 ↗](README.zh-CN.md#example-scenes)

The seven scenes share Lit and Unlit presets from the `Common Materials` folder.

| Scene | Showcases |
|-------|-----------|
| Baked Light | Baked lighting, lightmaps, shadowmask |
| Circuitry | Complex materials and geometry |
| LOD | LOD group and cross-fade |
| Many Lights | Forward+ tile-based light culling |
| Multiple Cameras | Per-camera Volume filtering via Layer Mask |
| Particles | Particle system with custom shader, Bloom + Color Grading |
| Tone Mapping | ACES / Neutral / Reinhard tone mapping via Volume overrides |
