# TaoTie RP

[English](README.md) · **简体中文**

TaoTie RP 是基于 Unity Render Graph 的可编程渲染管线，支持前向和延迟渲染、Forward+ 分块光源剔除、级联阴影、灯光遮罩纹理（Cookie）及模块化后处理。

[快速开始](#getting-started) · [SMAA 打包设置](#including-smaa-in-a-build)

<a id="requirements"></a>

## 环境要求

[English ↗](README.md#requirements)

- Unity 2022.3.x 或更高版本
- Render Pipelines Core 14.0.10+
- Unity Mathematics 1.2.6+
- Burst 1.8.18+

<a id="license"></a>

## 许可证

[English ↗](README.md#license)

[MIT](LICENSE)

<a id="features"></a>

## 功能概览

[English ↗](README.md#features)

<a id="rendering-paths"></a>

### 渲染路径

[English ↗](README.md#rendering-paths)

| 模式 | 启用条件 | 原生平台 | WebGL 2 | WebGL 1 |
|---|---|---|---|---|
| Forward | 默认路径 | 支持 | 支持 | 支持 |
| Deferred | 至少支持 3 个同时写入的渲染目标（MRT），相机不能是反射相机，强制关闭 MSAA | 支持 | 回退到 Forward | 回退到 Forward |
| Forward+ | `forwardPlus` 设为 Auto 或 Force，且图形接口支持分块剔除 | 支持 | 使用纹理存储 | 不支持 |

原生平台的 MRT 数量不足时也会回退到 Forward。编辑器可用 Deferred 测试场景，WebGL 构建始终使用 Forward。

<a id="opaque-queue"></a>

#### 不透明队列

[English ↗](README.md#opaque-queue)

| 路径 | Forward+ | LightMode | 光照计算 |
|---|---|---|---|
| Forward | 关 | `CustomLit` | 逐像素光源数量受 `maxOtherLights` 限制，超出的 Auto 光源转为逐顶点计算 |
| Forward | 开 | `CustomLit` + `_TAOTIE_FORWARD_PLUS` | 结合分块位掩码和 ZBin 剔除光源 |
| Deferred | 关 | `DeferredGBuffer` | 写入 G-buffer，再执行全屏逐像素光照，受平台数组容量限制 |
| Deferred | 开 | `DeferredGBuffer` | 全屏光照复用 Forward+ 的分块和深度剔除数据 |

<a id="transparent-queue"></a>

#### 透明队列

[English ↗](README.md#transparent-queue)

两条路径都使用 `CustomLit` 前向绘制透明物体。启用 Forward+ 后，透明队列通过 `_TAOTIE_FORWARD_PLUS` 复用分块光照数据。WebGL 1 不支持 Forward+，最多处理 8 个非平行光源。

<a id="full-pass-sequences"></a>

#### 完整渲染顺序

[English ↗](README.md#full-pass-sequences)

两条路径在不透明光照之后共用后续阶段。启用 MSAA 时，只有相机需要不透明颜色纹理才会在透明队列前执行一次解析。原生平台直接写入目标纹理，WebGL 会额外复制一次。最终解析在透明物体绘制完成后执行。

**前向渲染**

```
LightingPass → SetupPass → [DepthPrePass] → [ScreenSpaceShadowsPass] → [ForwardPlusCullPass] → GeometryPass(opaque, CustomLit) → SkyboxPass
→ [ResolvePass(MSAA)] → CopyAttachmentsPass → [SSAOPass] → [ScreenSpaceShadowsPostPass] → GeometryPass(transparent, CustomLit)
→ UnsupportedShadersPass → [ResolvePass] → [TAAResolvePass] → LensFlarePass
→ PostFXPass / FinalPass → DepthDebuggerPass → ForwardPlusDebuggerPass → GizmosPass
```

**延迟渲染**

```
LightingPass → SetupPass → [DepthPrePass] → [ScreenSpaceShadowsPass] → [ForwardPlusCullPass] → GBufferPass(opaque, DeferredGBuffer) → DeferredLightingPass
→ SkyboxPass → CopyAttachmentsPass → [SSAOPass] → [ScreenSpaceShadowsPostPass] → GeometryPass(transparent, CustomLit)
→ UnsupportedShadersPass → [TAAResolvePass] → LensFlarePass
→ PostFXPass / FinalPass → DepthDebuggerPass → ForwardPlusDebuggerPass → GizmosPass
```

方括号表示可选阶段。

- 强制深度预处理或启用屏幕空间阴影时，两条路径都会执行 `DepthPrePass`。自动模式下，前向路径同时启用 MSAA 和深度复制时也会执行此步骤。
- 屏幕空间阴影在深度预处理后生成，在透明队列前关闭。Forward+ 在几何绘制前剔除光源，2.5D 剔除依赖深度预处理。
- SSAO 需要深度纹理。启用 TAA 时执行 `TAAResolvePass`。没有活动后处理效果时，`FinalPass` 直接输出结果。

反射相机跳过延迟光照、天空盒、SSAO、TAA 和后处理，采用简化流程。

```
LightingPass → SetupPass → [DepthPrePass] → [ForwardPlusCullPass]
→ GeometryPass(opaque) → [CopyAttachmentsPass] → FinalPass
```

<a id="render-direct-to-screen"></a>

### 直接渲染到屏幕

[English ↗](README.md#render-direct-to-screen)

在 `TaoTieRenderPipelineCamera` 组件上将 `RenderingMode` 设为 `RenderDirectToScreen`，适用于 UI 叠加或简单的 3D 叠加相机。

```
Cull → SetupCameraProperties → DrawRenderers → CameraTarget
```

**同一帧内，基础相机必须先渲染。** 叠加相机复用基础相机留在 GPU 上的光照缓冲区和阴影图集，通过 `DrawRenderers` 将几何体直接绘制到后备缓冲区。

| 功能 | Base | RenderDirectToScreen |
|---|---|---|
| 临时颜色和深度纹理 | 分配 | 不分配 |
| SetupPass、FinalPass | 执行 | 跳过 |
| LightingPass | 更新光照和阴影 | 复用已有数据 |
| 后处理、抗锯齿、SSAO | 可用 | 跳过 |
| 深度预处理、天空盒、解析和复制 | 按需执行 | 跳过 |
| 逐顶点光照 | 支持 | 支持 |

<a id="forward-tile-based-light-culling"></a>

### Forward+ 分块光源剔除

[English ↗](README.md#forward-tile-based-light-culling)

- **自动切换**。可见非平行光源超过 16 个时启用，少于 8 个时关闭，中间区间维持原状态。
- **分块掩码**。每 32 个光源使用一个 `uint`。结构化缓冲区按实际光源数分配有效字数，纹理路径采用固定行布局。着色器按位序遍历光源。
- **深度分桶**。按相机空间深度划分 `zBinCount` 个区间，默认 32，可配置为 8–64。像素着色器将所在深度区间与屏幕分块的掩码按位与，缩小光源范围。
- **2.5D 剔除**。有深度预处理时，计算着色器采样分块中心深度，排除深度范围不相交的光源。否则只做二维分块，像素阶段仍可使用 ZBin。
- **平台实现**。D3D11、Vulkan 和 Metal 等后端使用 Compute Shader、结构化缓冲区和 `firstbitlow`。GPU 先清空掩码，再让每个 8×8 线程组处理一个光源的屏幕矩形。Burst Job 回退路径按整行分工，上传前等待任务完成。GLES3 和 WebGL 2 使用纹理和循环。
- **光源上限**。最多支持 4 个平行光。非平行光数组容量在 GLES2、GLES3 和其他后端上分别为 8、32 和 256。超过上限时按优先级和 `亮度 × 屏幕覆盖面积 / 距离平方` 筛选，复用静态数组。
- **配置**。通过 `maxLightsPerTile`、`tileSize`（自适应范围 8–256 像素）和 `zBinCount` 调整剔除策略。`SHADER_API` 在编译期选择平台实现，前向和延迟光照通过 `LIGHT_LOOP_BEGIN` 与 `LIGHT_LOOP_END` 共享遍历逻辑。

<a id="shadows"></a>

### 阴影

[English ↗](README.md#shadows)

- 平行光支持 1–4 级级联阴影、级联淡出和柔和混合。聚光灯支持投影阴影，点光源使用六面立方体阴影。
- 支持 Shadowmask、低中高三档滤波、256–8192 的图集分辨率、最大阴影距离及远距离淡出。
- **屏幕空间阴影**将平行光阴影写入 R8 纹理。不透明物体只需采样一次，常规逐像素阴影过滤需要 4–16 次采样。开启后自动执行深度预处理。透明物体仍逐像素计算阴影。两条路径均可用，GLES2 除外。

默认实时渲染阴影。若能确认投射阴影的物体保持静止，可通过 `Shadows.StaticCasterRevision` 为每台相机提供版本号，复用点光和聚光灯阴影图集。动态场景应返回 `null`。可见性、动画、材质、顶点位移、LOD 或几何体发生变化时需更新版本号。管线会单独检查相机和灯光变换、阴影设置及图集尺寸。平行光阴影始终实时更新。

<a id="ssao-screen-space-ambient-occlusion"></a>

### 屏幕空间环境光遮蔽（SSAO）

[English ↗](README.md#ssao-screen-space-ambient-occlusion)

两条路径均支持基于 Alchemy 和地平线的环境光遮蔽，从深度重建法线，仅影响环境光和间接光。低、中、高三档分别采样 4、8、12 次，然后沿水平和垂直方向各执行一次 5 点双边模糊。可调节半径、强度、距离衰减和分辨率比例（0.25–1 倍）。

<a id="post-processing"></a>

### 后处理

[English ↗](README.md#post-processing)

后处理参数由场景中的 Unity Volume 覆盖项控制。调色输入不变时复用 LUT。简单全屏效果共用绘制准备和材质管理逻辑，执行顺序仍由效果列表决定。

<a id="volume-system"></a>

#### Volume 系统

[English ↗](README.md#volume-system)

在 Volume Profile 中选择 **Add Override → TaoTie RP** 添加效果。`Runtime/PostFX/Volume/` 下的各个 `VolumeComponent` 子类提供参数。运行时通过 `PostFXStack.GetActiveVolume<T>()` 从活动的 `VolumeStack` 读取参数。

可在 `TaoTieRenderPipelineCamera` 的 `CameraSettings` 中设置 `volumeLayerMask`，按相机筛选 Volume。`PostFXSettings` 资源负责管理效果开关、执行顺序、共享与独立着色器引用及构建剔除信息。

<a id="built-in-effects"></a>

#### 内置效果

[English ↗](README.md#built-in-effects)

| 效果 | 说明 | 着色器 |
|---|---|---|
| **Bloom** | 泛光，支持多级降采样与升采样、散射或叠加、亮点过滤和双三次上采样 | PostFXStack.shader |
| **Color Grading** | 调色，支持 16、32、64 级 LUT、白平衡、分离色调、通道混合、阴影中间调高光和三种色调映射 | PostFXStack.shader |
| **Depth Of Field** | 景深，基于弥散圈和 13 点泊松圆盘采样处理前景与背景 | DepthOfField.shader |
| **Outline** | 描边，使用 Roberts Cross 检测深度边缘，可结合 G-buffer 法线 | Outline.shader |
| **Volumetric Fog** | 体积雾，使用光线步进、指数消光和米氏散射 | VolumetricFog.shader |
| **Motion Blur** | 运动模糊，结合深度重建与上一帧视图投影矩阵 | MotionBlur.shader |
| **Vignette** | 暗角，沿径向压暗画面边缘 | Vignette.shader |
| **Chromatic Aberration** | 色差，沿径向偏移 RGB 通道 | ChromaticAberration.shader |
| **Film Grain** | 胶片颗粒，按亮度加权的动态程序噪声 | FilmGrain.shader |
| **Lens Distortion** | 镜头畸变，支持桶形和枕形畸变与缩放补偿 | LensDistortion.shader |
| **Sharpen** | 锐化，使用反锐化掩模增强边缘 | Sharpen.shader |
| **Posterize** | 色调分离，通过颜色量化减少色阶 | Posterize.shader |
| **Pixelate** | 像素化，将 UV 对齐到网格 | Pixelate.shader |
| **Color Curves** | 颜色曲线，将八通道 AnimationCurve 烘焙为一维 LUT | ColorCurves.shader |
| **Panini Projection** | 帕尼尼投影，适用于大视场角的柱面立体投影 | PaniniProjection.shader |

扩展后处理时，创建对应的 `VolumeComponent` 和 `PostFXEffect` 子类。系统通过反射发现新类型，并在 PostFXSettings 的 **+** 菜单及 Volume Profile 的 **Add Override** 菜单中显示。

<a id="anti-aliasing"></a>

### 抗锯齿

[English ↗](README.md#anti-aliasing)

管线分别配置高质量抗锯齿和后处理抗锯齿，每组内的模式互斥。相机可通过 `allowHighQualityAA` 和 `allowPostProcessAA` 分别控制两组功能。

| 分组 | 模式 | 实现与限制 |
|---|---|---|
| 高质量 | MSAA | 硬件 2×、4×、8× 多重采样，仅支持前向路径，WebGL 1 不支持 |
| 高质量 | TAA | Halton 抖动、深度重投影、YCoCg 方差裁剪，两条路径均支持，WebGL 1 不支持 |
| 后处理 | FXAA | NVIDIA FXAA 3.11 控制台版本 |
| 后处理 | SMAA | 使用预计算查找表，依次执行边缘检测、混合权重计算和邻域混合 |

<a id="including-smaa-in-a-build"></a>

#### SMAA 打包设置

[English ↗](README.md#including-smaa-in-a-build)

在管线资源的相机缓冲设置中找到 **SMAA 打包**。构建时会检查 **Graphics** 中的默认管线以及 **Quality** 中每个质量等级引用的管线。

| 目标 | 设置方式 |
|---|---|
| 默认使用 SMAA | 将后处理抗锯齿设为 SMAA，复选框会自动勾选并锁定 |
| 运行时可切换到 SMAA | 选择其他抗锯齿模式，在需要切换的管线上勾选 **SMAA 打包** |
| 完全剔除 SMAA | 在所有引用的管线上改选其他模式，并取消勾选 **SMAA 打包** |

WebGL 1 始终剔除 SMAA，选用 SMAA 时回退到 FXAA。其他平台只要有一份管线需要 SMAA，就会保留共享的三个着色器 Pass。

构建回调会更新并保存管线资源对 [SMAA.bytes](Runtime/SMAA.bytes) 的隐藏引用。该文件包含 176 KiB 的搜索表和面积表原始数据。请将它放在 `Resources` 和 `StreamingAssets` 之外，以便构建时剔除。用脚本修改配置时，序列化字段 `stripSMAAWhenUnused` 与复选框的含义相反。

验证剔除时，确认构建报告中没有 `SMAA.bytes`，着色器日志中 Edge Detection、Blend Weight 和 Neighborhood Blending 三个 Pass 的剩余变体数均为 0。构建命令见[回归测试说明（英文）](Tests~/README.md)。

<a id="lighting"></a>

### 光照

[English ↗](README.md#lighting)

前向路径按 `Light.renderMode` 分配光源。关闭 Forward+ 时，`maxOtherLights` 控制逐像素光源上限。延迟路径忽略该模式，在平台容量范围内逐像素计算光照。

| 模式 | 前向路径的处理方式 |
|---|---|
| Important（ForcePixel） | 优先逐像素计算 |
| Auto | 在限额内逐像素计算，超出后转为逐顶点计算 |
| Not Important（ForceVertex） | 逐顶点计算 Lambert 漫反射，不计算阴影和 Cookie |

同类光源按亮度、屏幕覆盖面积和距离评分排序。转为逐顶点计算的 Auto 光源优先于 ForceVertex。两类光源共用 `_OtherLight*` 数组，逐像素索引范围为 `[0, _OtherLightCount)`，逐顶点范围为 `[_OtherLightCount, _VertexLightCount)`。

**灯光 Cookie** 使用各自的世界空间到灯光空间投影矩阵。平行光通过 Cookie 尺寸控制平铺，聚光灯支持 Forward+ 并检查索引边界。点光源暂不支持立方体 Cookie。GLES2、GLES3 和 WebGL 2 为满足 16 个采样器的限制而禁用 Cookie。未指定贴图时绑定 1×1 白色纹理。

**探针**支持光照探针插值、光照探针代理体积（LPPV）和反射探针。延迟路径在写入 G-buffer 时使用每个物体的反射探针和材质菲涅耳参数计算间接光，再按内部渲染分辨率执行全屏直接光照。

**渲染层遮罩**由灯光上的 `renderingLayerMask` 指定。相机通过 `maskLights` 和 `renderingLayerMask` 筛选光源。`RenderingLayersOverlap()` 对表面与灯光的遮罩执行按位与。

- 前向路径从 `unity_RenderingLayer` 读取表面遮罩。灯光遮罩转为浮点数后保存在 `_DirectionalLightDirectionsAndMasks` 或 `_OtherLightDirectionsAndMasks` 的 w 分量。
- 延迟路径将表面遮罩写入自发光缓冲区的 Alpha 通道（RT2.a，`R32G32B32A32_SFloat`），由 `DeferredLightingPass` 读取。
- Everything（`0x7FFFFFFF`）通过特殊值 `0x00FFFFFF` 表示，着色器将其视为匹配所有层。WebGL 1 不支持渲染层遮罩。
- 单独选择 31 层中的任意一层都能精确表示。浮点数只有 24 位有效精度，多选时建议使用第 1–24 层。混合高低位可能丢失低位，例如第 1 层与第 25 层组合的 `0x1000001` 会舍入到 `0x1000000`。

<a id="other-features"></a>

### 其他功能

[English ↗](README.md#other-features)

- `MeshBall` 示例演示一次绘制 1023 个 GPU 实例。默认启用 SRP Batcher，支持 `LOD_FADE_CROSSFADE` 渐变过渡。
- 可按相机配置 HDR、渲染比例（继承、相乘或覆盖）、透明队列前的颜色与深度复制，以及最终输出的源和目标混合模式。
- 深度预处理可选 Auto 或 Forced。双三次缩放可关闭、仅用于放大或同时用于放大和缩小。
- 镜头光晕由 `LensFlareCommonSRP` 驱动，支持图像、圆形、多边形、遮挡和光源衰减。
- GLES2 和 GLES3 使用全局变量传递光照数据。WebGL 走前向路径，平台光源上限见 [Forward+ 分块光源剔除](#forward-tile-based-light-culling)。

在 **Window → Analysis → Rendering Debugger** 中打开调试面板。

| 面板 | 用途 |
|---|---|
| Forward+ Debugger | 用热力图显示各分块的光源数量 |
| Depth Debugger | 查看 Linear Eye、Linear 01 或原始深度，支持分屏和透明度调节 |
| Overdraw Debugger | 按蓝、青、绿、黄、红、白的顺序显示重复绘制次数，定位片元着色开销较高的区域 |

<a id="shader-stripping"></a>

### 着色器剔除

[English ↗](README.md#shader-stripping)

构建时根据目标图形接口、默认管线和所有质量等级的配置决定要保留的功能，同时扫描项目中的 `PostFXSettings` 资源以覆盖相机单独配置的效果。

| 对象 | 剔除条件 |
|---|---|
| 调试着色器和 Meta Pass | 构建时始终剔除 |
| ShadowCaster 和 `_SHADOW_MASK` | 所有管线的 `directional.maxLightCount` 为 0 |
| 镜头光晕 | 项目中没有 `LensFlareDataSRP` 资源 |
| SMAA | 与查找表使用相同的[打包设置](#including-smaa-in-a-build)，WebGL 1 始终剔除 |
| `_TAOTIE_FORWARD_PLUS` | 关闭 Forward+ 或目标为 WebGL 1 |
| 独立后处理着色器、Bloom 和 Color Grading Pass | 所有后处理队列均未使用相应效果 |
| `_SSAO_ENABLED` 和 `_SCREEN_SPACE_SHADOWS` | 分别在关闭 SSAO 和屏幕空间阴影时剔除 |
| 延迟光照着色器与 G-buffer Pass | 仅使用前向路径时剔除 |

<a id="shaders"></a>

### 着色器清单

[English ↗](README.md#shaders)

| 着色器 | 用途 |
|---|---|
| `TaoTie RP/Lit` | 金属度和粗糙度 PBR，支持法线、细节、MODS 遮罩、自发光、透明裁剪和菲涅耳 |
| `TaoTie RP/Unlit` | 无光照材质 |
| `TaoTie RP/Unlit Particles` | 无光照粒子，支持近距淡出、软粒子、扭曲、顶点色和序列帧混合 |
| `TaoTie RP/UI TaoTie Blending` | 支持模板测试和自定义混合的 UI |
| `Hidden/TaoTie RP/Deferred Lighting` | 全屏延迟光照 |
| `Hidden/TaoTie RP/Post FX Stack` | 泛光、调色、FXAA、SMAA 和缩放 |
| `Hidden/TaoTie RP/Camera Renderer` | 内部纹理复制与全屏绘制 |
| `Hidden/TaoTie RP/TAA` | 时域抗锯齿解析 |
| `Hidden/TaoTie RP/SSAO` | 屏幕空间环境光遮蔽 |
| `Hidden/TaoTie RP/Screen Space Shadows` | 屏幕空间平行光阴影 |
| `Hidden/TaoTie RP/Lens Flare` | 镜头光晕（LensFlareCommonSRP，SM 3.5 及以上） |
| `Hidden/TaoTie RP/Outline` | 后处理描边 |
| `Hidden/TaoTie RP/Depth Of Field` | 景深 |
| `Hidden/TaoTie RP/Volumetric Fog` | 光线步进体积雾 |
| `Hidden/TaoTie RP/Motion Blur` | 相机运动模糊 |
| `Hidden/TaoTie RP/Vignette` | 暗角 |
| `Hidden/TaoTie RP/Chromatic Aberration` | 色差 |
| `Hidden/TaoTie RP/Film Grain` | 胶片颗粒 |
| `Hidden/TaoTie RP/Lens Distortion` | 镜头畸变 |
| `Hidden/TaoTie RP/Sharpen` | 锐化 |
| `Hidden/TaoTie RP/Posterize` | 色调分离 |
| `Hidden/TaoTie RP/Pixelate` | 像素化 |
| `Hidden/TaoTie RP/Color Curves` | 颜色曲线 |
| `Hidden/TaoTie RP/Panini Projection` | 帕尼尼投影 |
| `Hidden/ForwardPlus Debugger` | Forward+ 分块调试叠加 |
| `Hidden/Depth Debugger` | 深度可视化 |
| `Hidden/TaoTie RP/Overdraw` | 重复绘制累积 |
| `Hidden/TaoTie RP/Overdraw Resolve` | 重复绘制热力图 |

<a id="project-structure"></a>

## 项目结构

[English ↗](README.md#project-structure)

```text
com.taotie.render-pipelines/
├── package.json                # 包信息与依赖
├── README.md                   # 英文文档
├── README.zh-CN.md             # 中文文档
├── LICENSE                     # MIT 许可证
├── Runtime/
│   ├── Data/                   # 管线、相机、阴影、后处理和 SSAO 设置
│   ├── Passes/                 # Render Graph 渲染阶段
│   ├── Debugger/               # 深度、分块光照和重复绘制调试
│   ├── Attribute/              # Inspector 自定义属性
│   ├── PostFX/                 # 效果基类、注册表、Volume 和内置实现
│   ├── CameraRenderer.cs       # 相机渲染流程
│   ├── SMAA.bytes              # SMAA 查找表
│   ├── Shadows.cs              # 阴影渲染
│   └── TaoTieRenderPipeline.cs # 管线入口
├── Editor/                     # ShaderStripper、属性绘制和资源创建
├── ShaderLibrary/              # HLSL 公共库
├── Shaders/                    # 材质着色器、后处理和 Forward+ 计算着色器
├── LWGUI/                      # 着色器属性界面
└── Samples~/
    ├── Examples/               # 脚本、管线资源和后处理预设
    └── Scenes/                 # 七个示例场景与共享材质
```

<a id="getting-started"></a>

## 快速开始

[English ↗](README.md#getting-started)

1. 在 Unity 项目的 `Packages` 目录中克隆仓库。

   ```bash
   cd YourUnityProject/Packages
   git clone https://github.com/526077247/TaoTieRP.git com.taotie.render-pipelines
   ```

   也可以在 `Packages/manifest.json` 的 `dependencies` 对象中加入以下条目。

   ```json
   "com.taotie.render-pipelines": "https://github.com/526077247/TaoTieRP.git"
   ```

2. 使用 Unity 2022.3.x 或更高版本打开项目。
3. 选择 **Window → Package Manager → TaoTie RP → Samples → Import** 导入示例。
4. 在 **Project Settings → Graphics → Scriptable Render Pipeline Asset** 中指定管线资源。可直接使用 `Assets/Samples/TaoTie RP/1.0.0/TaoTie RP Samples/Examples/Tao Tie RP.asset`，或通过 **Assets → Create → Rendering/TaoTie Pipeline** 新建。
5. 在 `Assets/Samples/TaoTie RP/1.0.0/TaoTie RP Samples/Scenes/` 下打开示例场景。

<a id="example-scenes"></a>

### 示例场景

[English ↗](README.md#example-scenes)

七个示例共用 `Common Materials` 目录中的 Lit 和 Unlit 材质预设。

| 场景 | 演示内容 |
|---|---|
| Baked Light | 烘焙光照、光照贴图和 Shadowmask |
| Circuitry | 复杂材质、几何体和反射 |
| LOD | LOD 分组与渐变过渡 |
| Many Lights | Forward+ 分块光源剔除 |
| Multiple Cameras | 按相机的层遮罩筛选 Volume |
| Particles | 自定义粒子着色器、泛光和调色 |
| Tone Mapping | 通过 Volume 切换 ACES、Neutral 和 Reinhard 色调映射 |
