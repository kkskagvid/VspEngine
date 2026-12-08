# Module 03 - Render, RHI, VulkanRHI, UI and the shader pipeline

As-is architecture research for the VspEngine graphics stack. Every claim below is taken from the code at the cited path:line; comments and docs/*.md were used only for orientation.

**Historical report.** This document records the tree as it was before the runtime restructure: it describes the separate `Render`, `UI` and `VulkanRHI` modules and their `VspRender`/`VspUI`/`VspVulkanRHI` projects. The current seven-module layout is recorded in [07-runtime-restructure-report.md](../07-runtime-restructure-report.md): Render and native UI are now the single `Renderer` project (`Renderer/Renderer.vcxproj` -> `Renderer.lib`), and Vulkan is RHI's private backend under `RHI/Internal/RHI/Vulkan` with the neutral `RHI/Public/RHI/GraphicsBackendFactory.h` factory. Paths and counts below are period evidence for the behaviour described.

## 1. Scope and boundaries

Covered (all under Engine/Source unless noted):

- Runtime/Renderer - 22 files, 6,121 lines (`Renderer` static library, `Renderer.lib`): the former Render module (GraphicsSystem: backend registry + wrapped-API forwarding + pipeline builders; UIRenderer; MeshFilter/MeshRenderer views over the Resource scene) plus the former UI module (retained layout tree, immediate-mode command buffer, draw list, fonts/atlas, text service, native UI frame/input routing, native UI settings).
- Runtime/RHI - 31 files, 10,855 lines (`RHI` static library, `RHI.lib`): IGraphics backend interface, RhiTypes POD contract, RenderCore frame command list, ShaderBindings descriptor contract, IGpuAllocator, the neutral `CreateGraphicsBackend` factory and the private Vulkan backend (instance/device/swapchain/pipeline/descriptors/memory allocator plus the single IGraphics implementation, VulkanRenderer) under `RHI/Internal/RHI/Vulkan`.
- Engine/Source/Programs/HLSLCC - 32 files, 9,330 lines: HLSLCC.exe (Application) and HLSLCCLib (StaticLibrary), the offline HLSL-to-SPIR-V compiler and .vsfo container writer.
- Shader data: Engine/Resources/Shaders (HLSL builtin library + Runtime .vsf sources), Engine/Resources/hlslcc.yaml, Engine/ShaderVariants/** (compiled artifacts checked into the tree), graphics-related YAML under Engine/Resources/Resource.
- The engine-side shader consumers are cited where the pipeline crosses module boundaries: World/ShaderContainer.cpp, World/Shader.h, Resource/ShaderLibrary.cpp, and the Vulkan-side binding checks in Resource/ShaderLibrary.cpp. Their ownership is module 02 (World/Physics/Resource).

Deliberately out of scope (cross-referenced only): the managed render pipeline and managed UI that actually drive this stack (Engine/Source/Runtime/Managed/Engine.Managed/Rendering, Engine.Managed.UI - module 04/05); the P/Invoke ABI declaration side (module 00); build/packaging of everything except the graphics projects (module 00).

Method: public headers first, then implementations, then call-site tracing with grep. Static analysis only; no build or run was performed.

## 2. Inventory

### 2.1 RHI (Engine/Source/Runtime/RHI, static lib VspRHI)

| File | Lines | Role |
|---|---|---|
| Public/RHI/IGraphics.h | 141 | Pure-virtual backend interface: lifetime, buffers, shaders, textures, offscreen targets, pipelines, backbuffer, capture |
| Public/RHI/RhiTypes.h | 310 | POD handles, enums, RhiCommand, pipeline state, frame camera; all capacity constants |
| Public/RHI/RenderCore.h + Src/Rhi/RenderCore.cpp | 286+674 | Process-wide frame command list and frame state (clear colour, camera, light, shadow map) |
| Public/RHI/ShaderBindings.h + Src/ShaderBindings.cpp | 287+156 | Descriptor-set/binding contract shared with HLSLCC, block byte sizes, bindless capacity chooser + self-test |
| Public/RHI/GpuAllocator.h | 168 | Backend-agnostic video-memory allocator interface (IGpuAllocator) |

### 2.2 Renderer (Engine/Source/Runtime/Renderer, static lib `Renderer.lib`; absorbs the former Render module)

| File | Lines | Role |
|---|---|---|
| Public/Render/GraphicsSystem.h + Src/GraphicsSystem.cpp | 156+515 | Single native entry point of the wrapped API: holds the active IGraphics pointer, validates/forwards every resource call, owns pipeline-state builders |
| Public/Render/UIRenderer.h + Src/UIRenderer.cpp | 196+625 | Converts a UI DrawList into UiVertex/UiIndex streams and RenderCore commands; compiled into the module but never instantiated anywhere |
| Public/Render/MeshFilter.h + Src/MeshFilter.cpp | 78+123 | Component-kind view over Scene: mesh handle of a drawable |
| Public/Render/MeshRenderer.h + Src/MeshRenderer.cpp | 106+240 | Component-kind view over Scene: material + mesh-filter + renderable flag |

### 2.3 Vulkan backend (private under `RHI/Internal/RHI/Vulkan`; was the `VspVulkanRHI` module)

| File | Lines | Role |
|---|---|---|
| Public/VulkanRHI/VulkanBackend.h (historical) | 20 | The only public symbol used to be CreateVulkanBackend(); the current factory is `RHI/Public/RHI/GraphicsBackendFactory.h` (`CreateGraphicsBackend()`), and every other Vulkan header stays private under `RHI/Internal/RHI/Vulkan`. |
| Internal/VulkanRHI/VulkanRHI.h | 94 | VulkanContext facade composing instance + device |
| Internal .../VulkanInstance.h/.cpp | 47+266 | Instance, validation layer + debug messenger, Win32 surface |
| Internal .../VulkanDevice.h/.cpp | 133+506 | Physical device selection, Vulkan 1.3 + bindless negotiation, logical device, one graphics queue, command pool, one-time command helpers, allocator |
| Internal .../VulkanSwapChain.h/.cpp | 110+653 | Swapchain, image views, depth images, framebuffers, the window render pass, acquire/submit/present |
| Internal .../VulkanRenderer.h/.cpp | 503+2,836 | IGraphics implementation and frame orchestrator: record/playback, resource tables, offscreen targets, capture |
| Internal .../VulkanBuffer.h/.cpp | 83+228 | VkBuffer + memory (dedicated or suballocated), host writes |
| Internal .../VulkanImage.h/.cpp | 66+281 | RGBA8 texture upload through staging + layout transitions |
| Internal .../VulkanRenderTarget.h/.cpp | 162+329 | Offscreen colour+depth attachments, framebuffers, sampled-layout contract |
| Internal .../VulkanPipeline.h/.cpp | 86+299 | Pipeline layout (two descriptor sets, zero push constants) and VkPipeline creation |
| Internal .../VulkanDescriptors.h/.cpp | 217+597 | Set 0 (engine resources + user-block pool) and set 1 (bindless array) layouts/pools/sets/sampler |
| Internal .../VulkanGpuAllocator.h/.cpp | 173+737 | Block suballocator behind IGpuAllocator with generation-tagged handles and stats |
| Src/VulkanRHI.cpp, Src/VulkanRHIFactory.cpp | 49+12 | Context wiring / factory body |

### 2.4 Native UI (part of the `Renderer` project; was the `VspUI` module)

| File | Lines | Role |
|---|---|---|
| Public/UI/DrawList.h + Src/DrawList.cpp | 243+187 | One frame of POD draw commands + UTF-8 text pool |
| Public/UI/WidgetCommand.h + Src/WidgetCommand.cpp | 103+235 | Immediate-mode push buffer flattened into the DrawList |
| Public/UI/UILayout.h + Src/UILayout.cpp | 211+976 | Retained widget tree (generation-tagged handles), property update batch, measure/arrange, hit test, paint |
| Public/UI/UiFrame.h + Src/UiFrame.cpp | 155+355 | Frame combining layout + immediate commands, pointer-to-semantic-event routing |
| Public/UI/Font.h + Src/Font.cpp | 185+805 | FreeType face wrapper, glyph rasterization, shelf-packed coverage atlas, text shaping/metrics |
| Public/UI/TextSystem.h + Src/TextSystem.cpp | 87+407 | Process-wide font registry with 1-based handles |
| Internal/UI/NativeUiSettings.h + Src/NativeUiSettings.cpp | 61+88 | Reads ui-native.yaml metrics/limits once |

### 2.5 HLSLCC (Engine/Source/Programs/HLSLCC, HLSLCC.exe + HLSLCCLib.lib)

| File group | Lines | Role |
|---|---|---|
| HLSLCC.cpp, CommandLine.h/.cpp | 29+81+433 | CLI entry and run orchestration: parse, load paths, compile, write outputs |
| Compiler.h/.cpp | 228+501 | CompileFile/InspectFile: enumerate variants, compile every pass of each variant, assign bindings |
| VspShaderFile.h/.cpp + ShaderDefinition.h/.cpp | 181+1010, 204+347 | .vsf parser: Properties/Shader/Pass blocks, keyword pragmas, LightMode, variant keys and strip rules |
| DxcCompilerApi.h/.cpp | 97+609 | Dynamically loaded dxcompiler.dll wrapper: HLSL entry point -> SPIR-V (vulkan1.3) |
| IncludeResolver, ShaderSourceInjector, PathConfiguration, FilePathUtility | 80+462, 117+316, 128+870, 53+171 | Include expansion, prologue injection, tool-location configuration, path helpers |
| SpirvBindingAssigner, SpirvReflectionReader | 84+359, 49+1008 | First-party SPIR-V reader and engine binding renumbering/reflection extraction |
| ShaderReflection.h/.cpp, ShaderOutputWriter.h/.cpp | 207+70, 94+770 | Reflection data model; .spv/.shader.json/.reflection.json writers |
| VsfoFormat.h, VsfoWriter.h/.cpp | 245, 56+365 | .vsfo container format (duplicated into Core) and writer |
| HLSLCC.vcxproj, HLSLCCLib.vcxproj | - | Application + StaticLibrary targets |

### 2.6 Data and configuration

- Engine/Resources/Shaders/Builtin/Vsp/*.hlsl (8 headers of the builtin library: ConstantBuffer, Lighting, Shadow, Texture, Transform, Normal, Common, Builtin).
- Engine/Resources/Shaders/Runtime/*.vsf (6 shaders: SceneView, Skybox, ShadowMap, DepthOnly, PostProcess, MultiviewProbe + shared .hlsl) plus SHADOW_LAYOUT.md.
- Engine/ShaderVariants/** (compiled .spv/.vsfo/.shader.json/.reflection.json; per-set subdirectories Default, AllStates, Used__UNLIT - produced by the acceptance PowerShell, not by HLSLCC itself; Engine/Tools/Acceptance/VerifyShaderCompilation.ps1:933, 1550).
- Engine/Resources/Resource/render.yaml (RHI/render policy), ui-native.yaml (native UI metrics), engine.yaml graphics section (window, backend, bindless ladder, framesInFlight, validation), ui.yaml renderer section (managed UI shader name/quad budget), render.managed.yaml (managed pipeline shader names), Engine/Resources/Config/VspPaths.yaml, Engine/Resources/hlslcc.yaml.

## 3. Architecture and control flow

### 3.1 Layering

    Launch_Game/Launch_Editor.exe
      -> Engine.Native.dll (Runtime/Engine.Native GameEngine + ScriptBackend C ABI)
           -> Render/GraphicsSystem  (backend registry, wrapped-API forwarding)
                -> RHI/IGraphics (pure interface) + RHI/RenderCore (frame command list)
                     -> VulkanRHI/VulkanRenderer (IGraphics impl) -> Vulkan
           -> UI (UILayout/UiFrame/DrawList/Font/TextSystem)  [producer only; see gaps]
           -> World/ShaderContainer + Resource/ShaderLibrary  [shader loading]
    Build time only:  HLSLCC.exe (HLSLCCLib)  -> .vsfo/.spv/.shader.json

There is no backend registry with multiple implementations: GameEngine calls the neutral `CreateGraphicsBackend()` factory (Runtime/Engine.Native/Src/Engine.cpp:479) and registers the resulting object with GraphicsSystem::SetActiveBackend (Engine.cpp:460). The RHI boundary is an abstract-class vtable (RHI/Public/RHI/IGraphics.h:23-141) plus backend-neutral POD types in RhiTypes.h; no other module includes a Vulkan header - the factory is RHI/Public/RHI/GraphicsBackendFactory.h and the backend stays private under RHI/Internal/RHI/Vulkan. The Renderer module never includes vulkan.h; it talks to the backend only through GraphicsSystem (Renderer/Src/GraphicsSystem.cpp:57-509).

### 3.2 Initialization

Renderer initialization is one synchronous call inside GameEngine::Initialize, on the main thread:

1. CreateGraphicsBackend() -> IGraphics* (Engine.cpp:479).
2. SetBindlessTextureCapacityOverride(config) (Engine.cpp:450).
3. IGraphics::Initialize(native window handle) (Engine.cpp:451-456).
4. GraphicsSystem::SetActiveBackend (Engine.cpp:460), then backbuffer extent is published into Core (Engine.cpp:464-470).

VulkanRenderer::Initialize reads engine.yaml (frames in flight, bindless capacity ladder, validation) and render.yaml (draw-constant slot count, block size), initializes VulkanContext (instance+surface+device), VulkanSwapChain, per-frame resources and both descriptor sets (VulkanRHI/Src/VulkanRenderer.cpp:130-326). It creates no buffers, shaders, textures or pipelines: those arrive later through the wrapped API (VulkanRenderer.cpp:316-319). The frame command list is created lazily on first use of RenderCore::Get() (RHI/Src/Rhi/RenderCore.cpp:19-25), which is reached from GameEngine::BeginFrame.

### 3.3 Per-frame path (single thread)

GameEngine::TickFrame (Runtime/Engine.Native/Src/Engine.cpp:544-756):

    BeginFrame: RenderCore::BeginFrame (clear command list, frame state) + InputManager::BeginInputFrame   (Engine.cpp:79-93)
    window messages pumped                                                                              (Engine.cpp:569)
    scripts update, physics fixed steps                                                                 (Engine.cpp:580-581)
    RunRenderFrame -> ScriptHost::CallRenderFrame -> managed RenderFrameDriver::RenderFrame             (Engine.cpp:203-206)
        managed RenderPipelineManager.Render                                                           (Managed/Engine.Managed/Rendering/RenderPipelineManager.cs:122-214)
          records via NativeBridge -> VspRhi_* exports -> GraphicsSystem/RenderCore                     (ScriptBackend/Src/CSharp/Exports/RhiExport.cpp:25-441)
          closes the command list with CommandBuffer.Submit -> VspRhi_EndFrame                          (Managed/Engine.Managed/Rendering/CommandBuffer.cs:219; RhiExport.cpp:168)
    IGraphics::RenderFrame -> VulkanRenderer::RenderFrame                                              (Engine.cpp:676; VulkanRenderer.cpp:1675)
    OnLateUpdate, optional framebuffer capture                                                        (Engine.cpp:685, 712)
    poll window size -> IGraphics::OnWindowResize (deferred)                                           (Engine.cpp:725-746)
    EndFrame: input frame closes (RenderCore was closed by the managed submit)                          (Engine.cpp:751)
    Profiler::EndFrame                                                                                 (Engine.cpp:753)

VulkanRenderer::RenderFrame is the only present site (VulkanRenderer.cpp:1675-1810), in this order: apply a pending window size (and, if it applied one, return without drawing this frame), wait on the frame-in-flight fence, vkAcquireNextImageKHR with a 1 s timeout (VulkanSwapChain.cpp:490-540), write the camera and frame blocks + upload draw constants, reset and record the frame's command buffer, reset the fence, vkQueueSubmit + vkQueuePresentKHR (VulkanSwapChain.cpp:542-593), advance m_nCurrentFrameIndex by modulo frames-in-flight.

Playback (VulkanRenderer::PlaybackCommands, VulkanRenderer.cpp:1271-1497) walks RenderCore::Get().GetCommands() and translates each POD command into Vk calls: SetRenderTarget mutates the pass target and clear colour for the next BeginRenderPass; BeginRenderPass resolves the target to the window pass/framebuffer or an offscreen one; BindPipeline/BindVertexBuffer/BindIndexBuffer/Draw/DrawIndexed map 1:1; SetDrawConstants and SetMaterialConstants only move a cursor. Descriptor set 0/1 are bound lazily before the next draw with three dynamic offsets (camera at 0, per-draw block at cursor*256, material at materialCursor*256) (VulkanRenderer.cpp:1455-1485, 1499-1525). If the command list is missing or has no render pass, a single full clear pass is recorded instead (VulkanRenderer.cpp:1595-1617, 1251-1269), so a malformed frame cannot wedge the window.

### 3.4 Swapchain and recreation policy

The swapchain keeps its own render pass with colour+depth attachments, one depth image per swapchain image, framebuffers, and a final PRESENT_SRC colour layout (VulkanSwapChain.cpp:212-304, 330-438). Image count is render.yaml rhi.swapChain.preferredImageCount clamped to the surface minimum/maximum (VulkanSwapChain.cpp:112-138). Present mode prefers MAILBOX then FIFO; format prefers B8G8R8A8_UNORM/SRGB_NONLINEAR then formats[0] (VulkanSwapChain.cpp:599-634).

Resize is deferred, never acted on inside the window-message callback: OnWindowResize only records width/height/minimized (VulkanRenderer.cpp:351-372). The rebuild happens at the top of the next RenderFrame via ApplyPendingWindowSize (VulkanRenderer.cpp:1624-1673), which calls VulkanSwapChain::Recreate (WaitIdle + destroy + recreate all objects, VulkanSwapChain.cpp:57-79), clears the per-image presented flags, destroys offscreen render passes if the attachment formats changed, and rebuilds all render targets. An out-of-date acquire or present also triggers a Recreate + RebuildRenderTargets and returns without drawing that frame (VulkanRenderer.cpp:1722-1752, 1787-1798). Minimized windows acquire nothing and just return (VulkanRenderer.cpp:1700-1703).

### 3.5 Offscreen targets and multiview

Offscreen rendering is a recorded command (SetRenderTarget, RhiCommandType 12) resolved at playback. The renderer keeps one VkRenderPass per view count (index 1..8) created on demand (VulkanRenderer.cpp:1830-1975), sharing the swapchain pass's attachment formats and subpass dependencies (VulkanRenderer.cpp:1895-1924; VulkanSwapChain.cpp:251-295) so a pipeline built for the window can draw into a target. Offscreen attachments end in sampled layouts (colour SHADER_READ_ONLY_OPTIMAL, depth DEPTH_STENCIL_READ_ONLY_OPTIMAL) because those are the render pass finalLayouts (VulkanRenderTarget.h:107-110; VulkanRenderer.cpp:1858-1879), and the target's views are published into the bindless array so a later pass samples them (VulkanRenderer.cpp:2049-2084). A target's colour and depth each own a bindless slot; a target that has been drawn into is the only one whose pixel can be read back (VulkanRenderer.cpp:2274-2464).

### 3.6 Shutdown

GameEngine::~GameEngine (Engine.cpp:227-270) tears down in dependency order: Interop::Shutdown, ScriptHost shutdown, ScriptBackend::ReleaseRenderPipeline (managed pipeline releases GPU resources while the backend is alive), GraphicsSystem::SetActiveBackend(nullptr), IGraphics::Shutdown, input/Physics/Scene cleanup, window destroy. VulkanRenderer::Shutdown (VulkanRenderer.cpp:328-349) waits idle then destroys render targets, pipelines, buffers, textures, shaders, per-frame resources, descriptor sets, swapchain, context.

## 4. Interfaces and contracts

### 4.1 IGraphics (RHI/Public/RHI/IGraphics.h)

Backend lifetime: Initialize(void* nativeWindowHandle + 1), Shutdown, OnWindowResize, RenderFrame (IGraphics.h:29-34). Resources: CreateBuffer/DestroyBuffer/UpdateBuffer (37-39); CreateShader(stage, entryPoint, SPIR-V blob, bytes)/DestroyShader (44-49); CreateTexture(RGBA8 descriptor+data)/DestroyTexture/GetTextureBindlessSlot (52-57); CreateRenderTarget/DestroyRenderTarget/GetRenderTargetBindlessSlot/GetRenderTargetExtent/GetRenderTargetViewCount/ReadRenderTargetViewPixel (65-101); GetBindlessTextureCapacity/GetMaxMultiviewViewCount (107-113); CreateGraphicsPipeline/DestroyGraphicsPipeline (116-117); GetGpuAllocator (126); GetBackbufferExtent/SetBindlessTextureCapacityOverride/CaptureFramebuffer/GetDeviceDescription (129-140). Handles are 1-based uint32 with 0 invalid (RhiTypes.h:21-28); failures return 0 and log inside the backend, no exceptions.

### 4.2 RenderCore (RHI/Public/RHI/RenderCore.h)

Frame lifetime BeginFrame/EndFrame/ResetCommands/IsFrameValid (RenderCore.h:43-55); frame state SetClearColor/SetFrameCamera/SetFrameLightDirection/SetFrameLightColor/SetFrameShadowDistance/SetFrameShadowMap (58-152); recording SetRenderTarget/BeginRenderPass/EndRenderPass/SetViewport/SetScissor/BindPipeline/BindVertexBuffer/BindIndexBuffer/SetDrawConstants/SetMaterialConstants/Draw/DrawIndexed (157-190); observers GetCommands/GetDrawConstantCount/GetMaterialConstantCount/batcher counters (192-213). Limits: k_nMaxDrawConstantByteCount 256, k_nMaxRecordedCommandCount 4096, k_nMaxPipelineBuilderCount 16, k_nMaxRenderTargetViewCount 8 (RhiTypes.h:36-61). The per-frame/draw limits themselves come from render.yaml (RenderCore.cpp:49-69).

### 4.3 C ABI surface (ScriptBackend exports, declared elsewhere, consumed here)

- VspRhi_*: 51 CSHARP_EXPORT functions covering the whole wrapped API, frame state and command recording (ScriptBackend/Src/CSharp/Exports/RhiExport.cpp:25-441). Camera/light/shadow are frame state set through VspRhi_SetFrameCamera/VspRhi_SetFrameLight/VspRhi_SetFrameLightColor/VspRhi_SetFrameShadowDistance/VspRhi_SetFrameShadowMap (RhiExport.cpp:189-263); VspRhi_EndFrame closes the list (168-171).
- VspLayout_* (17) and VspUI_* (15): the native UI tree/frame/input C ABI (ScriptBackend/Src/CSharp/Exports/UiExport.cpp:104-459).
- VspText_* (13): font creation/measurement/layout/atlas copy (ScriptBackend/Src/CSharp/Exports/TextExport.cpp:37-224).
- The managed side is the only caller of the VspRhi_* family in the shipped engine; the native UI families currently have declarations but no live caller (see gap G-UI-01).

### 4.4 Shader/descriptor contract (RHI/Public/RHI/ShaderBindings.h)

Two descriptor sets. Set 0 (k_nDescriptorSet) holds the engine's resources at fixed bindings: 0 camera uniform block, 1 per-draw block, 3 shared sampler, 4 material block, 5 frame globals, 6 lighting, 7 shadow; binding 2 is reserved/undeclared; bindings 8..15 are the user-block slot pool (ShaderBindings.h:76-195). Set 1 (k_nBindlessDescriptorSet) has exactly one variable-count sampled-image binding (65535 layout ceiling; actual count chosen from the device limits at 4096/8192/65535) (ShaderBindings.h:78-86, 197-242). Blocks are named contracts: VspPerCamera, VspPreDraw, VspPerMaterial, VspPerFrame, VspLighting, VspShadow (110-115). A block is bound with a 256-byte range and there are no push constants (273-285). HLSLCC applies these numbers to compiled SPIR-V (SpirvBindingAssigner) and ShaderLibrary re-validates them at load.

### 4.5 File formats and config keys

- .vsf (input): one HLSL file with Properties {}, Shader "name" { Queue, Variant pragmas, Pass "name" { LightMode, #pragma vertex/fragment, HLSL } } (HLSLCC/VspShaderFile.h:12-67).
- .vsfo (runtime shader asset): 48-byte header + 324-byte index entries + data segment (SPIR-V modules + reflection records) + JSON metadata (VsfoFormat.h:96-245); magic 0x4F465356, version 2.1.
- .spv/.shader.json/.reflection.json: artifacts written next to the container for debuggers/tools (HLSLCC/ShaderOutputWriter.h:12-26); they are not what the runtime loads.
- render.yaml keys consumed by this stack: rhi.maxRecordedCommands, rhi.maxDrawConstantBufferCount, rhi.maxPipelineBuilderCount, rhi.gpuAllocator.defaultBlockBytes/minimumBlockBytes/maximumAutoBlockBytes, rhi.swapChain.preferredImageCount, rhi.deviceSelection.preferDiscreteGpu/preferredDeviceName, uiRenderer.maxVertexCount/maxIndexCount, shadows.fallbackRadius (Engine/Resources/Resource/render.yaml:22-38).
- engine.yaml graphics keys: backend, engineName, bindlessCapacities (three increasing counts), bindlessTextureCapacity (override), framesInFlight, enableValidation (Engine/Resources/Resource/engine.yaml:22-31).
- ui-native.yaml: layout defaults + maxWidgetCount + textPoolBytes, drawList maxCommands/textPoolBytes, widgetCommand limits, frame queue sizes, font.atlasSize/min/max pixel size (Engine/Resources/Resource/ui-native.yaml:17-39).
- ui.yaml renderer: shaderName = UiQuad, maxQuadCount = 4096 (Engine/Resources/Resource/ui.yaml:118-120).
- hlslcc.yaml: DXC/Vulkan SDK/SPIRV-Cross roots, dxcIncludeRoots, compilerBinaryRelativePaths, builtin library locations and env-var names (Engine/Resources/hlslcc.yaml:21-49).

## 5. Threading, lifetime and ownership

### 5.1 Threading: single-threaded graphics, no render thread

- No graphics thread exists. The only std::thread creation in the native runtime is the Core Jobs worker pool (Core/Src/Jobs.cpp:59-245); grep for thread creation in Render, RHI, VulkanRHI and UI returns nothing, and no queue/fence/message is used to hand work between threads. The word "render thread" appears only in a swapchain comment (VulkanSwapChain.cpp:497).
- Frame recording, playback, submit and present all execute on the frame thread inside GameEngine::TickFrame: managed code records into the global RenderCore list (RenderPipelineManager.cs:122-214), then the same thread calls IGraphics::RenderFrame (Engine.cpp:676), which waits the fence, records the Vulkan command buffer, submits and presents (VulkanRenderer.cpp:1675-1810).
- RenderCore, GraphicsSystem, TextSystem, UILayout and UiFrame are process-wide singletons created by EngineServices (RHI/Src/Rhi/RenderCore.cpp:19-25; Render/Src/GraphicsSystem.cpp:13-19; UI/Src/UILayout.cpp:519-524; UI/Src/UiFrame.cpp and TextSystem similarly). No mutex protects any of them; the registry reports lookups from a thread other than the creating one but offers no synchronization for the data.
- The only lock in the whole stack is VulkanGpuAllocator::m_Mutex (VulkanRHI/Internal/VulkanRHI/VulkanGpuAllocator.h:154), and it protects allocator bookkeeping only, not GPU submission.
- The managed render pipeline is also single-threaded: it records immediately during RenderFrame; there is no command-buffer pool, no worker recording, no double-buffered CPU command list.

### 5.2 GPU synchronization

- Per frame in flight: one VkCommandBuffer, one VkFence (created signalled), one imageAvailable VkSemaphore, plus per-swapchain-image renderFinished semaphores (VulkanRenderer.cpp:861-890; k_nMaxSwapChainImageCount = 8 at VulkanRenderer.h:67).
- The fence of the slots is waited at the start of RenderFrame and reset only immediately before the submit (VulkanRenderer.cpp:1711-1774); an out-of-date acquire returns without resetting, so the next frame's wait still passes (this is explicitly the resize-freeze fix).
- One-time upload work (texture upload, static-buffer staging copies, readbacks, captures) is submitted on the graphics queue then vkQueueWaitIdle-ed synchronously (VulkanDevice.cpp:486-505; VulkanImage.cpp:222-280).
- Destroy paths drain the whole device: DestroyBuffer, DestroyShader, DestroyTexture, DestroyGraphicsPipeline, DestroyRenderTarget all call vkDeviceWaitIdle before releasing (VulkanRenderer.cpp:530, 666, 734, 820; render target path analogous). CreateTexture also waits idle before writing the bindless descriptor (VulkanRenderer.cpp:704-711), and swapchain Recreate waits idle (VulkanSwapChain.cpp:68). There is no deferred-delete queue and no per-resource in-flight tracking.
- Barriers are implicit except for three one-time helpers: texture upload transitions UNDEFINED -> TRANSFER_DST -> SHADER_READ_ONLY (VulkanImage.cpp:144-190, 250-268), render-target pixel readback transitions sampled -> TRANSFER_SRC -> sampled (VulkanRenderer.cpp:2355-2395), and framebuffer capture transitions the swapchain image for copy (VulkanRenderer.cpp:2685-2720). Attachment transitions inside a frame are expressed only through the render pass attachment descriptions and subpass dependencies.

### 5.3 Resource lifetime and ownership

- Handles are opaque 1-based indices into per-kind ArrayLists owned by VulkanRenderer (m_Buffers, m_Shaders, m_Textures, m_Pipelines, m_RenderTargets; VulkanRenderer.h:456-460). Creation recycles the first inactive slot (e.g., VulkanRenderer.cpp:508-519); FindResource is bounds + active-flag only (VulkanRenderer.cpp:67-84). There are no generation counters, so a stale handle can silently address a recycled resource. GpuAllocationHandle is the exception: it encodes slot + generation (VulkanGpuAllocator.h:115-132).
- The backend owns every GPU object; GraphicsSystem is a stateless forwarder for resources and only keeps pipeline-builder state (Render/Public/Render/GraphicsSystem.h:128-154). Front-end handles (RenderCore command handles, UI layout handles, font handles) are also 1-based; UI layout handles additionally carry a generation in the high 32 bits (UI/Public/UI/UILayout.h:10-20).
- GPU memory: buffers are suballocated out of VulkanGpuAllocator blocks with a dedicated-allocation fallback (VulkanRenderer.cpp:488-506); textures and render-target attachments still use dedicated vkAllocateMemory. Every allocation must be freed before the allocator and device are destroyed; allocator shutdown reports live allocations once (VulkanGpuAllocator.h:24-25, 163-166).
- Teardown order is fixed by VulkanRenderer::Shutdown and GameEngine::~GameEngine (see 3.6); a resource may not outlive the device, and the descriptor sets must be destroyed after the resources they describe.

## 6. Build products and wiring

- `RHI` and `Renderer` are static libraries (`Engine/Source/Runtime/RHI/RHI.vcxproj` -> `RHI.lib`, `Engine/Source/Runtime/Renderer/Renderer.vcxproj` -> `Renderer.lib`); both are linked into Engine.Native.dll, the single native shared library (`Runtime/Engine.Native/Engine.Native.vcxproj`).
- EngineHost links RHI.lib, Renderer.lib and third-party Vulkan + FreeType: AdditionalDependencies lists RHI.lib, Renderer.lib, VspFreeTypeLib and VspVulkanLib (`Runtime/Engine.Native/Engine.Native.vcxproj`). The Vulkan import library is resolved to Engine/Binaries/Vulkun/vulkan-1.lib and FreeType to Engine/Binaries/freetype/freetype(d).lib (MSBuild/VspEngine.props:91-99). Vulkan headers come from Engine/Source/Thirdparty/Vulkan/Include (`RHI/RHI.vcxproj`); FreeType include root is added by the Renderer project and EngineHost.
- Project references encode the module DAG: Renderer references Core, Resource and RHI (`Renderer/Renderer.vcxproj`); RHI references Core for build order only (`RHI/RHI.vcxproj`).
- The per-module CMakeLists.txt files are historical: the repository has no top-level CMakeLists.txt or CMake/ directory, so the CMake path is declared-only and dead; the .slnx + .vcxproj path is the working build (module 00 owns the full build-system finding).
- HLSLCC is an Application (HLSLCC.vcxproj:41) linking HLSLCCLib.lib and reference-projecting HLSLCCLib (HLSLCC.vcxproj:77, 116-121); HLSLCCLib is a StaticLibrary with no third-party link dependency and only the DXC headers on its include path (HLSLCCLib.vcxproj include dirs, lines 72-91). HLSLCC.exe is emitted to the run directory (Engine/Binaries/<Config>) and staged there with hlslcc.yaml and Shaders/ (observed run-dir layout: HLSLCC.exe, hlslcc.yaml, Shaders/, Resource/).
- The .slnx wires HLSLCC.exe as a BuildDependency of Engine.Managed.csproj and Assembly.csproj, i.e. build ordering only; the actual shader compilation is invoked by VspBuildTool (managed, module 05).
- HarfBuzz is vendored at Engine/Source/Thirdparty/HarfBuzz/harfbuzz-14.2.0 but appears in no vcxproj, CMakeLists or first-party include; the Renderer project's only text dependency is FreeType2 (`Renderer/Renderer.vcxproj`). This is consistent with the code (see 7.6) and is a gap: a vendored shaping engine that is never linked.

## 7. Key implementation details

### 7.1 Frame resources and the command-index-as-slot scheme

Per frame in flight (default 2, max 4; engine.yaml graphics.framesInFlight) the renderer allocates: one primary command buffer; camera uniform buffer (256 B); per-draw constant buffer (drawSlotCount * 256 B); frame-globals buffer (3 * 256 B: globals, lighting, shadow); material buffer (drawSlotCount * 256 B); user-block buffer (8 * 256 B). All are host-visible+coherent and written directly by the CPU each frame (VulkanRenderer.cpp:836-953). The slot of a per-draw or material block is the INDEX OF THE RECORDING COMMAND that set it, not a separate counter: UploadDrawConstants writes command[i] at offset i*256 and playback binds offset cursor*256 (VulkanRenderer.cpp:1527-1592, 1434-1483). GetDrawConstantCount/GetMaterialConstantCount exist on RenderCore but have no caller in the native backend (RenderCore.h:196-200), so the counts are diagnostic only.

### 7.2 Frame state written natively

RenderCore carries frame-level state that the backend turns into uniform data: camera (four 16-float matrices; column-major, Vulkan clip space; RhiTypes.h:130-161), light direction+intensity and linear colour, shadow distance, shadow map handle. UpdateCameraUniform writes the camera block, the frame globals block (frame index, elapsed/delta/unscaled time), the lighting block (direction+intensity row, colour row) and the shadow block (light view-projection at offset 0, light view at offset 64, shadow-map bindless slot at offset 128, bias at 144, world depth range), and falls back to an aspect-correct orthographic projection when no camera was set for the frame (VulkanRenderer.cpp:998-1196). The heap shadow matrices are built by RenderCore::BuildLightSpaceMatrices (RenderCore.cpp:463-581); no depth map is rendered by the native layer (see gap G-VK-03).

### 7.3 Descriptor sets, bindless array and sampler

Set 0 declares 15 bindings: 7 engine resources (binding 2 deliberately absent) + 8 user-block slots; camera/draw/material are UNIFORM_BUFFER_DYNAMIC, sampler is SAMPLER, the rest are static UNIFORM_BUFFER (VulkanDescriptors.cpp:87-153). The user-block pool descriptors are static because each slot names its own fixed offset into the per-frame user-block buffer (VulkanDescriptors.cpp:134-150, 127-132). Set 1 is a partially-bound, variable-count SAMPLED_IMAGE array whose layout declares 65535 entries and whose set allocation states the real capacity (VulkanDescriptors.cpp:155-194). One shared sampler for every texture: linear/linear, clamp-to-edge, LOD 0..0 (VulkanDescriptors.cpp:44-70). The actual capacity is the largest configured ladder value the device can hold (VulkanRenderer.cpp:209-293); every set for every frame in flight gets the same capacity.

### 7.4 Pipelines and render-pass compatibility

Pipeline creation takes both shader modules and their entry-point names, one vertex binding at location 0 (stride from state), the attribute table, and fixed state: triangle topology, front face counter-clockwise, 1 sample, no depth clamp/bias, blend SRC_ALPHA/ONE_MINUS_SRC_ALPHA, dynamic viewport+scissor, depth test/write from the RHI state (depthWrite is forced false when depthTest is off) (VulkanPipeline.cpp:147-290). The pipeline layout names exactly the two engine descriptor sets and no push-constant range (VulkanPipeline.cpp:116-145). Vertices are always float1..4 attributes at a caller-provided offset (VulkanPipeline.cpp:40-50). Pipelines with viewCount == 1 are built against the swapchain render pass; multiview pipelines are built against the per-view-count offscreen pass (VulkanRenderer.cpp:765-797). The two render-pass families must declare identical attachment formats, subpass attachment references and subpass dependencies for such a pipeline to be legal in both, which the code enforces only by convention (VulkanSwapChain.cpp:251-295 vs VulkanRenderer.cpp:1895-1924).

### 7.5 GPU memory allocator

VulkanGpuAllocator owns VkDeviceMemory blocks (one per memory type used), serves allocations from per-block free lists (first fit + neighbour merging), and exposes stats (reserved/allocated/peak bytes, blocks, live allocations, free regions) (VulkanGpuAllocator.h:11-40, 96-128). Block sizing is render.yaml policy (defaultBlockBytes/minimumBlockBytes/maximumAutoBlockBytes) applied via SetBlockSizeLimits before the first allocation (VulkanGpuAllocator.h:65-73; VulkanDevice::Initialize reads the three render.yaml values right after allocator creation, VulkanDevice.cpp:47-64). Bindable results go through AllocateForRequirements/BindBuffer so VulkanBuffer can vkBindBufferMemory into the shared block (VulkanGpuAllocator.h:75-94). Only buffers use it today; textures and render-target attachments allocate dedicated VkDeviceMemory (VulkanImage.cpp:117-142; VulkanRenderTarget.cpp:95-105).

### 7.6 UI: layout, draw list, text

Two paradigms coexist in the native module and are merged once per frame: the retained widget tree (UILayout: Panel/Label/Image/Button, Vertical/Horizontal/Overlay, Auto/Fixed/Percent sizing, padding/spacing, no alignment or wrapping; UILayout.h:89-98) and an immediate-mode push buffer (WidgetCommandBuffer: rect/text/texture/clip; WidgetCommand.h:12-28). UiFrame::SubmitFrame applies the queued property updates, measures and arranges the retained tree against the frame extent, appends the tree's paint commands then the immediate commands to one DrawList, balances the clip stack, and routes queued pointer samples into semantic events (hover/pressed/click) (UiFrame.cpp:98-149, 235-298; UILayout.cpp:797-975). DrawList is a bounded POD array plus a UTF-8 pool; limits come from ui-native.yaml and overflow is reported once and dropped (DrawList.h:153-241).

Text: Font wraps a FreeType FT_Face with one shared FT_Library for the process (Font.cpp:60-80). Glyphs are looked up with FT_Get_Char_Index, advanced by FT_Load_Glyph advance and adjusted only by the legacy 'kern' table (FT_Get_Kerning); there is no OpenType shaper and no bidi (Font.cpp:237-311). Layout writes one quad per glyph in reading order with newline handling only (Font.h:101-112). Rasterization is FT_LOAD_RENDER/TARGET_NORMAL, coverage copied into one square RGBA8 atlas (configured size, default 1024) packed by a shelf packer with padding, overflow reported once and glyphs dropped thereafter (Font.cpp:662-766; ui-native.yaml font section). Every new atlas entry bumps an atlas version so a consumer can detect staleness (Font.cpp:713). TextSystem is the registry giving 1-based font handles (UI/Src/TextSystem.cpp:141-260; TextSystem.h:27-58).

Important integration fact: the retained tree, UiFrame, DrawList and native UIRenderer are not what the shipped game draws. The managed UI (Engine.Managed.UI) owns its own UiDrawList/Canvas/IMGUI implementation, uploads vertices through the managed rendering API, and uses the native module only for fonts/text (TextApi -> VspText_*), see Managed/Engine.Managed.UI/UI/UiRenderer.cs:175-273, Renderer/Src/UI/Font.cpp:40-217 and Managed/Engine.Managed/UI/TextApi.cs. The native UiNativeBridge/VspLayout_/VspUI_ declarations have no caller outside their own files. See gaps G-RENDER-01 and G-UI-01.

### 7.7 Shader pipeline end-to-end

Build time: VspBuildTool walks the configured shader source directories for *.vsf and runs HLSLCC.exe once per file with only shaderPath, --output-directory <runDir>/Shaders, --quiet (Engine/Source/Programs/Engine.BuildTool/Compiler/CodeCompiler.cs:280-328); HLSLCC.exe is located next to the tool/run directory (CodeCompiler.cs:604-611; BuildToolOptions.HlslccPath). HLSLCC loads hlslcc.yaml/VspPaths for DXC headers, dxcompiler.dll and the builtin HLSL library, dynamically loads DxcCreateInstance from dxcompiler.dll (DxcCompilerApi.cpp:350-380; PathConfiguration.h:36-96), injects the Vulkan namespace prologue unless disabled, resolves includes, then compiles each pass's vertex and fragment entry points to SPIR-V targeting vulkan1.3 (Compiler.h:31-95; ShaderSourceInjector.h:10-41). Variants come from the file's keyword pragmas: strippable groups (variant/variant_local) keep only states named by --used-variant or their first state, multi_variant groups keep all states; the variant key becomes preprocessor defines for each pass compilation (ShaderDefinition.h:30-52, 168-203). After compilation SpirvBindingAssigner renumbers every resource using the engine rules: named engine blocks by name, the pass's own blocks into the pool by declaration order, bindless image/sampler kinds from the contract (SpirvBindingAssigner.h:12-63); SpirvReflectionReader then extracts reflection. Outputs: one .spv per variant/pass/stage, a .vsfo container holding all modules + per-stage reflection + JSON metadata, a .shader.json manifest, and a .reflection.json of the default variant (CommandLine.cpp:332-431; VsfoWriter.h:27-54; ShaderOutputWriter.h:12-94).

Runtime: ShaderLibrary::LoadShader builds <shaderDirectory>/<Name><shaderContainerFileExtension> (Resource/Src/ShaderLibrary.cpp:229-244), ShaderContainer parses the VSFO header/index/data/metadata with bounds checks (World/Src/ShaderContainer.cpp:48-249), and ShaderLibrary creates a Scene Shader object, applies render queue/properties/keyword groups/variant states/pass LightModes from the container metadata, copies each module's SPIR-V words and reflection records into the Shader::VariantModule/PassModule/StageModule tables, and then validates every descriptor against ShaderBindings (fixed blocks by name and binding, bindless image at set 1 binding 0, sampler at set 0 binding 3, block size <= 256) (ShaderLibrary.cpp:246-484, 30-152). Loading happens on demand per shader name and is cached (ShaderLibrary.h:45-56). The managed renderer then creates GPU shaders/pipelines from the native Shader object (cross-module, module 04/05).

## 8. Observed gaps and underspecified details

G-RENDER-01 (dead native UI stack). UILayout/UiFrame/DrawList/WidgetCommandBuffer and UIRenderer are fully implemented and exposed through 31 VspLayout_/VspUI_ C ABI functions, but nothing in the shipped engine calls them: the only declarations on the managed side (Engine.Managed/UI/UiNativeApi.cs, Engine.Managed.UI/UiNativeBridge.cs) are themselves never referenced outside those files, and UIRenderer has no instantiation or method call anywhere (grep over Engine/Source finds only the class definition, its own .cpp, and vcxproj entries). Evidence: Interop/Src/UiExport.cpp:104-459; Render/Public/Render/UIRenderer.h:55; Render/Src/UIRenderer.cpp:22-625. Why it matters: 4k lines of native UI plus a 31-function ABI are maintenance and migration surface with no runtime behavior; the actual UI is built and drawn in managed code (Managed/Engine.Managed.UI/UI/UiRenderer.cs:210-273), so any architecture claim that native UI renders is false.

G-RENDER-02 (the Render module does not render; frame ownership is split). GraphicsSystem only forwards calls and owns pipeline-builder state (Render/Src/GraphicsSystem.cpp:57-509); UIRenderer is dead (G-RENDER-01); MeshFilter/MeshRenderer are scene-component views only (Render/Src/MeshRenderer.cpp:41-119). The per-frame render pipeline (sky, passes, post-process, UI compositing) lives in managed code (Managed/Engine.Managed/Rendering/RenderPipelineManager.cs:122-214), while the native game loop opens the command list and presents it (Engine.cpp:79-93, 676). There is no native API contract that says who must close the frame or when: RenderCore trusts BeginFrame/EndFrame order and silently falls back to a clear pass if not (RenderCore.cpp:93-141; VulkanRenderer.cpp:1595-1617). Why it matters: the layer named "Render" is a proxy, and the real architecture is Host -> managed pipeline -> RHI; a render-thread migration must first decide ownership of frame lifetime.

G-RENDER-03 (UIRenderer's pipeline contract cannot be satisfied). UIRenderer requires SPIR-V to be supplied by a caller (CreatePipeline(vertexSpirv, fragmentSpirv); UIRenderer.h:87-96) but no C ABI export, host path or engine code calls it, and the game shader UiQuad is loaded by the managed renderer instead; additionally DrawList and WidgetCommandBuffer record a per-rect corner radius (DrawList.h:127, WidgetCommand.h:44) that UIRenderer::AppendQuad does not consume at all (UIRenderer.cpp:205-265). Why it matters: even if wired, native UI would draw square corners and would need a second UI pipeline plus a SPIR-V provider.

G-RENDER-04 (configuration is split across three files and read from constructors). Clear colour and shadow distance come from engine.yaml via EngineSettings (RenderCore.cpp:75-87); command/block/builder/swapchain/device/UI-geometry limits from render.yaml via Config in four different constructors (RenderCore.cpp:35-69; GraphicsSystem.cpp:24-51; UIRenderer.cpp:22-47; VulkanSwapChain.cpp:112-138; VulkanDevice.cpp:125-140); UI metrics from ui-native.yaml via GetNativeUiSettings (UILayout.cpp:485-511; DrawList.cpp constructor). A missing/failed file produces per-subsystem behavior ranging from a refused run (VulkanRenderer::Initialize, VulkanRenderer.cpp:135-140) to zero limits that silently disable rendering (RenderCore.cpp:54-58, UIRenderer.cpp:41-46). Why it matters: there is no single validated render configuration, so a deployment can half-initialize the graphics stack.

G-RHI-01 (one global mutable command list, no concurrency design). RenderCore is a process singleton with a single ArrayList of commands, mutated by plain methods from the frame thread; no locks, no per-frame double buffering, no growth beyond the configured count (commands past the limit are silently dropped with one warning), and IsFrameValid is the only integrity check (RenderCore.h:27-284; RenderCore.cpp:155-175). The renderer records this into exactly one VkCommandBuffer per frame-in-flight slot (VulkanRenderer.cpp:836-953). Why it matters: the design cannot support a render thread as-is; a SubmitToRenderThread migration needs a command-list handoff with ownership rules, which does not exist.

G-RHI-02 (handle aliasing without generations). All RHI resource handles are 1-based indices into recyclable slot tables and lookups check only bounds and an active flag; a handle retained across Destroy can therefore address a different resource created later into the same slot (VulkanRenderer.cpp:67-84 and the recycle loops at 508-519, 645-655, 713-723, 799-809). Only GpuAllocationHandle carries a generation (VulkanGpuAllocator.h:115-166); UI layout handles do, RHI handles do not (UILayout.h:10-20). Why it matters: use-after-destroy is undetectable and turns into silent misbinding; validation layers will not catch it because the handle is legal.

G-RHI-03 (barriers exist only implicitly). The RHI has no resource-state or barrier API at all (IGraphics.h has no such method); every attachment transition is a render-pass declaration, and the two pass families must be kept dependency-identical by hand (VulkanSwapChain.cpp:251-295; VulkanRenderer.cpp:1895-1924). Explicit transitions exist only in three hard-coded helpers (VulkanImage.cpp:222-280; VulkanRenderer.cpp:2355-2395, 2685-2720). Adding a new pass type (or reusing a target between arbitrary passes) has no supported way to express its dependencies. Why it matters: correctness is convention-based and a new pipeline can produce undefined content that only shows on some drivers.

G-RHI-04 (GPU synchronization is device-wide and per-operation). Every resource destroy, texture create, swapchain recreate, dynamic render-target read, framebuffer capture and every static-buffer upload blocks on vkDeviceWaitIdle or vkQueueWaitIdle; static uploads also allocate and destroy a fresh staging buffer and submit a one-time command buffer per UpdateBuffer call (VulkanRenderer.cpp:530-535, 561-608, 666, 704-711, 734, 820, 2330, 2638; VulkanDevice.cpp:486-505; VulkanSwapChain.cpp:68). There is no deferred-deletion queue, staging ring or per-resource fence tracking. Why it matters: resource churn (level loads, UI atlas growth, editor viewport creation) serializes the CPU against the GPU; the current frame-in-flight structure is only used to reuse command buffers, not to hide latency.

G-VK-01 (presentation and format policy are hard-coded). Present mode is MAILBOX if available else FIFO, with no configuration or vsync control; surface format is B8G8R8A8_UNORM+SRGB_NONLINEAR else formats[0]; composite alpha is always OPAQUE; swapchain image count is render.yaml preferred count clamped to surface min/max but the renderer hard-fails when the driver returns more than 8 images instead of clamping (VulkanSwapChain.cpp:599-634, 112-138; VulkanRenderer.cpp:854-859). Why it matters: tearing/vsync and HDR-ish output are not expressible, and a surface with more than 8 images makes the engine refuse to start.

G-VK-02 (bindless descriptors are updated only by draining the device, and destroyed resources leave stale descriptors). Creating a texture takes vkDeviceWaitIdle before writing its bindless slot into every per-frame set (VulkanRenderer.cpp:704-711); destroying a texture frees its slot for reuse but never clears the descriptor (VulkanRenderer.cpp:726-737), and slots are re-acquired by scanning for the lowest unused index (VulkanRenderer.cpp:1994-2048). The array is partially bound, so unwritten slots are safe to leave, but a stale slot can name a destroyed image view until it is overwritten. Why it matters: texture churn stalls the device and a slot-reuse bug is a validation-layer/UB hazard rather than a caught error.

G-VK-03 (the shadow pass is not in the native renderer). The native layer builds light-space matrices, computes a world-to-normalized bias, publishes the shadow map's bindless depth slot and dims/annotates the frame (VulkanRenderer.cpp:1080-1192; RenderCore.cpp:463-581), but nothing in Render/RHI/VulkanRHI opens a depth-only pass on that target; the actual shadow prepass is managed (Engine.Managed/Rendering/ShadowMapRenderer.cs), invoked before the frame pass by the managed pipeline (RenderPipelineManager.cs:151-166). Why it matters: the boundary between "engine-owned frame data" and "pipeline-owned passes" is inconsistent, and a native pass scheduler would have to absorb a pass that currently exists only on the managed side.

G-UI-01 (HarfBuzz is vendored but never used; text has no shaper). No first-party code references hb_* symbols or HarfBuzz headers (grep over Engine/Source/Runtime and Engine/Source/Programs returns no first-party hit), and no project links HarfBuzz; UI/VspUI.vcxproj only adds FreeType2 to its include path. Font shaping is per-codepoint FT_Get_Char_Index plus legacy FT_Get_Kerning, with the code explicitly noting GPOS needs a shaper the module does not carry (Font.cpp:260-272). Why it matters: complex scripts, ligatures, mark positioning and bidi are absent; the vendored HarfBuzz tree is dead weight and a migration/cleanup candidate.

G-UI-02 (text layout has no wrapping/alignment). LayoutText breaks only on newline and advances one pen; UILayout documents and implements no alignment, wrapping or constraint solving; a Label's Auto size is the measured single-run text (UILayout.h:89-98, 96; Font.cpp:237-311). Why it matters: UI strings cannot be flowed to a width, so any real text-heavy editor panel has to pre-wrap outside the engine.

G-UI-03 (font atlas is fixed-size with no eviction). One atlas per Font of the configured size (default 1024 square), shelf packed with padding; on overflow the packer reports once and permanently refuses new glyphs for that face, and the only recovery is rebuilding the font (Font.cpp:717-766, 768-804). Every rasterized glyph bumps the atlas version, and managed UI re-uploads the whole atlas and rebuilds the frame's draw list when that happens (UiRenderer.cs:218-241). Why it matters: large scripts/locales can exhaust an atlas invisibly; per-glyph full-atlas reupload is O(atlas) per new glyph.

G-UI-04 (UI state is process-global and the native input path is unreachable). UILayout is one tree with one root, UiFrame one frame/draw-list/event queue, TextSystem one font table, all process-wide singletons with no per-window or per-viewport scoping (UILayout.h:120-121; UiFrame.h:85-87; TextSystem.h:29-58); UiFrame::PushPointerEvent/RoutePointerEvent implement hover/pressed/click routing but nothing feeds them (UiFrame.cpp:207-298; no caller outside Interop). Why it matters: editor multi-viewport (already present in the managed editor) cannot be expressed natively, and the entire native event-routing code is dead.

G-SHADER-01 (variant stripping is never driven by actual usage). HLSLCC accepts repeatable --used-variant and collapses strippable keyword groups to the reported states or the first state (ShaderDefinition.h:30-52; CommandLine.cpp:143-147), but VspBuildTool invokes HLSLCC with no --used-variant (CodeCompiler.cs:313-316), so normal builds only ever contain the default state of every strippable group; the shipped variant directories under Engine/ShaderVariants/{Default,AllStates,Used__UNLIT}/ are produced by the acceptance PowerShell (Engine/Tools/Acceptance/VerifyShaderCompilation.ps1:933, 1550), not by the build. Why it matters: a material that selects a global keyword variant (e.g. _UNLIT) has no compiled module in a normal build, and the checked-in artifacts do not represent the build output.

G-SHADER-02 (the container format header is duplicated). VsfoFormat.h exists twice, at Programs/HLSLCC/VsfoFormat.h and Runtime/Core/Public/Core/VsfoFormat.h; the two copies are byte-identical modulo line endings and one comment difference, and each side compiles its own copy (HLSLCCLib.vcxproj:77-91; `Core/Core.vcxproj` lists Core/VsfoFormat.h). The static_asserts guard sizes, not field drift. Why it matters: writer/reader agreement - the one hard contract in the shader pipeline - is maintained by editing two files in sync.

G-SHADER-03 (no runtime compilation path; SPIRV-Cross is named but not linked). EngineHost links no HLSLCC library and Compiler::CompileSource has no caller inside HLSLCC itself (Compiler.h:170-178; Engine.Native.vcxproj:75); shaders must be prebuilt by HLSLCC.exe. hlslcc.yaml documents spirvCrossRoot as if SPIRV-Cross were used (Engine/Resources/hlslcc.yaml:23; PathConfiguration.h:75-79) but HLSLCCLib declares no SPIRV-Cross dependency and the SPIR-V work is done by first-party SpirvReflectionReader/SpirvBindingAssigner. Why it matters: shader iteration requires the external tool plus file staging, and the config advertises a dependency that does not exist.

G-SHADER-04 (stale header contract and build paths leak into artifacts). ShaderLibrary.h states the runtime reads <Name>.shader.json and the modules it names (Resource/Public/Resource/ShaderLibrary.h:45-47), while the implementation reads only <Name>.vsfo (ShaderLibrary.cpp:233-244); the .shader.json and .reflection.json files are written but not consumed at runtime. The manifest records the absolute build path of the source (Engine/ShaderVariants/LitCube/Default/LitCube.shader.json:4), so staged artifacts are not relocatable. Why it matters: documentation and code disagree about the runtime asset, and artifacts are tied to one machine's tree.

## 9. f1-relevant facts

The f1 reference structure describes a PreInit/Init split, a native Engine.Native.dll with PreInitRender/InitRender/InitRenderThread, a managed library list, a thread pool/work thread, a render-thread submit in the loop, and RequestAppExit/AppExit. Status of each node in this graphics stack:

- PreInit vs Init split: absent here. Renderer creation, configuration load and Initialize are lines inside one GameEngine::Initialize on the main thread (Runtime/Engine.Native/Src/Engine.cpp:438-479); there is no PreInit phase that touches rendering. The only pre-init-like step is SetBindlessTextureCapacityOverride before Initialize (Engine.cpp:450).
- PreInitRender / InitRender: no named equivalents. Render initialization is Engine.cpp:444-470 (factory, override, Initialize, SetActiveBackend, publish backbuffer extent); shader/layout/text services are created lazily on first use via EngineServices (RenderCore.cpp:19-25; UILayout.cpp:519-524).
- InitRenderThread: absent. No render thread, no thread creation in any graphics module, no queue/fence handoff; the only worker threads in the runtime are Core Jobs (Core/Src/Jobs.cpp:59-245), which the graphics stack never uses. The loop has no SubmitToRenderThread equivalent: managed recording and native present both run inline on the frame thread (Engine.cpp:203-206, 676).
- Loop Render node: present as RunRenderFrame -> ScriptHost::CallRenderFrame -> managed RenderFrameDriver::RenderFrame (Engine.cpp:203-206; Managed/Engine.Managed/Rendering/RenderFrameDriver.cs:24-27), followed by IGraphics::RenderFrame for playback and present (Engine.cpp:676; VulkanRenderer.cpp:1675-1810). The f1 loop tail (SubmitToRenderThread) maps to "managed records the command list, then the same thread submits it".
- Native library node: the graphics code is not Engine.Native.dll but two static libraries linked into Engine.Native.dll: RHI.lib and Renderer.lib, with Vulkan private inside RHI (`Runtime/Engine.Native/Engine.Native.vcxproj`). There is no per-module native DLL anywhere in the graphics stack; all module public headers carry RUNTIME_API (e.g. IGraphics.h:23, GraphicsSystem.h:28) for the shared library boundary of EngineHost itself.
- Managed library list: not part of this module; the graphics stack is reached only through EngineHost's C ABI (VspRhi_*/VspText_*/VspUI_* exported from ScriptBackend), which is what any f1 Engine.Native.dll surface would have to reproduce.
- RequestAppExit/AppExit: GameEngine::RequestExit sets the engine flag and calls Application::RequestExit (Engine.cpp:777-784); there is no AppExit callback/event and no shutdown hook in the graphics stack beyond GameEngine::~GameEngine's ordered teardown (Engine.cpp:227-270) and VulkanRenderer::Shutdown (VulkanRenderer.cpp:328-349). A migration to f1's RequestAppExit -> AppExit would need a new exit notification contract.
- Build-product names: HLSLCC.exe and HLSLCCLib.lib are the shader-pipeline artifacts (Programs/HLSLCC); the graphics runtime artifacts are the static libs above and Engine.Native.dll. f1 has no shader-compiler node, so the HLSLCC tool + .vsfo pipeline has no f1 counterpart and would remain a build-time dependency.
- Presumed behavioral contract for migration: the frame must remain single-threaded as observed unless a render thread and a command-list handoff are introduced; the present path, swapchain recreation policy, frame-in-flight fence discipline, bindless descriptor layout and the ShaderBindings ABI are the invariants any restructuring must preserve (sections 3-5 and 7).
