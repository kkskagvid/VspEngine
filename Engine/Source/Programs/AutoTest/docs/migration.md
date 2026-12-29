# 从旧 PowerShell 验收脚本迁移

`Engine/Tools/Acceptance/*.ps1`、`Engine/Tools/Build/VerifyVisualStudioBuild.ps1` 与
`Engine/Tools/Build/VerifyInteropSurface.ps1` 下的旧 PowerShell 验证脚本**已被删除**（不再作为历史参考保留；
`Engine.Native.vcxproj` 的 `VerifyInteropSurface` MSBuild 目标也已移除）。AutoTest 是当前唯一的构建/暂存与验收
验证入口，不存在第二条 PowerShell 验证路径，也不应再新增独立 `.ps1` 验证脚本。构建期仍保留的
`Engine/Tools/Build/StageRuntime.ps1` 与 `Engine/Tools/Build/CompileShaders.ps1` 只负责 run-directory staging
与 HLSLCC 编译，不是验证。

对当前 v2.1.1 产品状态，迁移已经完成：[`autotest.toml`](../autotest.toml) 用 10 个环节、25 个用例、139 个步骤
覆盖了旧脚本的验收主干，以及原 `VerifyVisualStudioBuild.ps1` 的构建/staging/互操作面/冒烟门禁；旧脚本里依赖
已被产品删除的日志/配置的断言没有逐条照搬，而是改为断言当前真实可观察的行为。本页给出逐项对照、无法移植的
旧断言、已知缺口和构建说明。

## 当前计划一览

| 项 | 值 |
|---|---|
| 环节（stage） | 10 个：`native`、`smoke`、`vspcore`、`vspengine`、`assembly`、`editor`、`hlslcc`、`buildtool`、`render-pipeline`、`build` |
| 用例（case） | 25 个（`native` 1、`smoke` 1、`vspcore` 1、`vspengine` 1、`assembly` 4、`editor` 2、`hlslcc` 1、`buildtool` 3、`render-pipeline` 1、`build` 10） |
| 步骤（step） | 139 个 |
| 默认启用 | `native`、`smoke`、`vspcore`、`vspengine`、`assembly` 共 5 个环节、8 个用例 |
| `--all` | 全部 10 个环节、25 个用例，包括默认禁用的 `editor`、`hlslcc`、`buildtool`、`render-pipeline`、`build` |
| 注册的处理器 | 26 个：18 个内置步骤 + `AutoTest.VspChecks` 的 8 个步骤；`autotest.toml` 用到了 23 种（15 个内置 + 8 个 VspChecks），未用 `http`、`log_block_assert`、`stop_process` |

`validate` 会打印 `stages 10 (5 enabled by default)`、`cases 25 (8 enabled by default)`、`steps 139`；
`--dry-run --all` 列出的是 25 个用例 / 10 个环节。

## 旧脚本 → 新环节 / 用例对照

| 旧脚本 / 责任 | 新环节 | 新用例 | 默认 | 说明 |
|---|---|---|---|---|
| `RunAcceptance.ps1`（全量编排：构建 + HLSLCC + BuildTool + 游戏/行为 + 编辑器 + 容器拒绝 + 强制 bindless 容量 + 光标） | 全部环节；`--all` | 25 个 | — | 全量入口现在是一条 `--all`；其中构建/暂存/互操作面/冒烟段 → `build`（`build.solution` 起，见下），其他段对应下表。**注意**：`build` 在声明顺序中排最后，`--all` 不会先重建再跑前面的用例 |
| `RunAcceptance.VspCore.ps1` | `vspcore` + `native` | `vspcore.boot`；`native.selftests` | 启用 | 90 帧运行期 bring-up 日志保留在 `vspcore`；旧启动日志里的原生自测移到 `VspEngine.Tests.exe`，由 `native` 断言 |
| `RunAcceptance.VspEngine.ps1` + `AnalyzeShots.ps1`（引擎段） | `vspengine` | `vspengine.render` | 启用 | 120 帧、两张 1280x720 捕获；引擎日志 + 每张 5 项像素检查（共 10 项；不检查天空材质替换） |
| `RunAcceptance.Assembly.ps1` + `RunAcceptance.ps1` 游戏段 + `AnalyzeShots.ps1` | `assembly` | `assembly.full-run`、`assembly.tamper-camera-binding`、`assembly.tamper-stale-binding`、`assembly.cursor-lock` | 启用 | 640 帧输入/捕获/resize 调度 + 37 项像素检查 + 26 项数值行为重算；两个容器拒绝用例来自旧 `RunAcceptance.ps1`；光标锁定/释放来自旧 `RunAcceptance.ps1` |
| `RunAcceptance.VspEditor.ps1` + `RunAcceptance.ps1` 编辑器段 | `editor` | `editor.main`、`editor.scene-roundtrip` | 禁用 | 保留编辑器当前仍会报告的 chrome/层级/资产类型/播放控制/场景往返；**不再**断言编辑器里的 VspTests 套件（产品已不再加载） |
| `RunAcceptance.HLSLCC.ps1` + `VerifyShaderCompilation.ps1` | `hlslcc` | `hlslcc.verify` | 禁用 | `vsp_shader_verify` 用 staged `HLSLCC.exe` 验证 9 个游戏/引擎 shader 的反射、manifest、容器、变体、夹具、SPIR-V 与 multiview probe，并安装新容器 |
| `RunAcceptance.BuildTool.ps1` + `Test-BuildToolPipeline.ps1` | `buildtool` | `buildtool.shader-build`、`buildtool.pipeline-shaders`、`buildtool.pipeline-project` | 禁用 | shader-only 编译与缺源拒绝、失败批次隔离与重名拒绝、`all --dry-run` / 失败构建 / 幂等 import / pack 回滚 |
| `Test-RenderPipeline.ps1` | `render-pipeline` | `render-pipeline.live-switch` | 禁用 | 用 `start_process` / `wait_for_file` / `sleep` / `wait_process` 实时切换管线、喂入无效探针、恢复；使用独立探针文件名 `Probe-AutoTest.yaml` 并在结束时清理 |
| `RunAcceptance.ps1` 的构建段（六个托管项目） | `build` | `build.game`、`build.editor`、`build.tests`、`build.engine`、`build.engine-ui`、`build.engine-profiler` | 禁用 | 六个项目改为用 VspChecks 的 `vsp_msbuild` 通过 MSBuild 构建（不再调用 `dotnet` CLI）：默认带 `-restore -m:1 -v:minimal -p:Configuration=<configuration> -p:Platform=x64`，`extra_args` 保留 `-p:UseSharedCompilation=false -p:EngineBinariesRoot=<run_dir>/` |
| `VerifyVisualStudioBuild.ps1` 的完整门禁（构建 → staged 产物 → interop → 冒烟） | `build` | `build.solution`、`build.stage-artifacts`、`build.interop-surface`、`build.verify-smoke` | 禁用 | 旧构建入口脚本已删除；门禁整体移植为 build 环节的 `build.solution`、`build.stage-artifacts`、`build.interop-surface`、`build.verify-smoke` 四个用例（加上六个托管项目共 10 个）。`build.solution` 用 `vsp_msbuild` 以 MSBuild `-restore -m:1` 构建 `VspEngine.slnx`（所选配置，默认 Debug） |
| `VerifyVisualStudioBuild.ps1` 的 staged 产物检查（required files + 目录 + 无 stale `lib/`） | `build` | `build.stage-artifacts` | 禁用 | 移植为 VspChecks 的 `vsp_staged_run_dir_assert`（选项 `run_dir`、`configuration`、`memory_backend`）：断言运行目录所需文件/目录齐全（TbbMalloc 时含与配置匹配的 tbbmalloc DLL；Portable 时不要求，共 25 项检查）且没有残留的 `lib/` |
| `VerifyInteropSurface.ps1`（native `CSHARP_EXPORT` 与托管 `[DllImport]` 的名称 + 参数个数，双向） | `build` | `build.interop-surface` | 禁用 | 移植为 VspChecks 的 `vsp_interop_surface_assert`（选项 `repository_root`）；不再由 `Engine.Native.vcxproj` 的 `VerifyInteropSurface` MSBuild 目标调用 |
| `VerifyVisualStudioBuild.ps1` 的 120 帧 `Launch_Game.exe` 冒烟与干净日志 | `build` | `build.verify-smoke` | 禁用 | 同样用 `--silent --frames=120 --fixed-delta-time=16.6667 --no-cursor-lock`，前置 `vsp_enable_vulkan_validation`（旧脚本也启用验证层），断言第 120 帧退出、关键启动行与无 ERROR/WARNING/FATAL |
| `AnalyzeShots.ps1` | `vspengine`、`assembly` 的 `shots` 步骤 | — | — | 逻辑移植为 VspChecks 的 `vsp_shot_assert`：每张 `shot*.bmp` 5 项检查（天空、cube 在屏、cube 灰、顶面更亮、界面），`expect_sky_material_replacement` 再加 2 项跨图检查 |
| 旧 `Test-SuiteReport` 的“marker + summary 在同一报告块”判定 | 内置步骤 `log_block_assert` | — | — | 判定逻辑已进入 Core（1 个步骤），但当前计划没有可用的套件日志，因此未使用 |
| `AcceptanceTestHelpers.ps1` 的 `Enable-VulkanValidationWhenAvailable` | `smoke`、`vspcore`、`vspengine`、`assembly`、`editor` 的 `vulkan-validation` 步骤 | — | — | VspChecks 的 `vsp_enable_vulkan_validation`：从 `VULKAN_SDK` / 仓库 Thirdparty / `C:\VulkanSDK\*` 找到 `VkLayer_khronos_validation.json` 并设置 `VK_LAYER_PATH`；10 个 case 使用（9 个 game/editor 加 `build.verify-smoke`，见 §5） |
| `Engine/Resources/hlslcc.yaml`、`Resource/engine.yaml` 相关的检查 | — | — | — | 两个配置文件已从产品移除；对应的 `hlslcc.yaml` 校验与强制 bindless 容量检查未移植，见下 |

## 旧断言无法逐条移植的部分

v2.1.1 改变了产品真实输出的日志和可配置项。以下旧断言**不能**按原样搬家；新计划改为断言当前产品真实可观察的行为，
而不是用一个永远匹配不上的旧正则宣称“已覆盖”。

### 1. 运行期自测摘要 → `VspEngine.Tests.exe`（`native` 环节）

旧脚本从游戏启动日志里找 `SUMMARY: N of N check(s) passed` 和 `[PASS] ...` 行；v2.1.1 的启动日志不再打印这些自测，
原生自测套件现在链接进 `Engine/Binaries/<Configuration>/VspEngine.Tests.exe`。`native.selftests` 运行它并断言：

- `TOTAL FAILED CHECKS: 0`，且输出不含 `[FAIL]`；
- 10 个原生套件的标题：`Resource`（14）、`ShaderBindings`（7）、`ShadowMatrices`（6）、`RhiHandles`（18）、
  `BridgeProtocol`（17）、`WindowEvents`（8）、`DirectionalLight`（12）、`ShaderLibrary`（11）、`SceneSlot`（18）、
  `PhysicsWorld`（8），共 119 项检查；
- 覆盖这 10 个套件的 `SUMMARY` 行。注意计划里只写了 8 条不同的摘要正则：`18 of 18` 与 `8 of 8` 各出现两次，
  套件归属由 10 个 `=== <Suite>` 标题钉住。

原本在启动日志里的 `Resource`（14）、`ShaderBindings`（bindless 容量分支）、`ShadowMatrices`（6）、
`DirectionalLight`（12）等原生自测，现在都能在 `VspEngine.Tests.exe` 的上述套件里找到对应；`RhiHandles`、
`BridgeProtocol`、`WindowEvents`、`ShaderLibrary`、`SceneSlot`、`PhysicsWorld` 是新的原生套件。

但**托管自测不在 `VspEngine.Tests.exe` 里**：IMGUI（43/43 与拒绝套件 5/5）、offscreen（44/44）、multiview 的
`[PASS]` 行、编辑器的 YAML / 工程配置 / `.meta` / `.assets` 场景 / 项目操作 / 播放模式 / 编辑器窗口 / chrome /
shader build 等套件都在 `VspTests.dll` 中。`VspTests` 现在是库（`TestHost.RunAll()` 在
`Engine/Source/Tests/VspTests/TestHost.cs` 中，但没有调用方/宿主），这些托管套件当前**没有任何自动化入口**，
是本次迁移最大的剩余覆盖缺口。而且**即使有宿主也不完整**：`VspTests.RegisteredTests.RegisterAll()` 注册的 13 个
套件里没有 `Rendering/OffscreenRenderingTests.cs` 与 `Rendering/MultiviewRenderingTests.cs`——它们既不在
`VspEngine.Tests.exe` 中，也没有注册进 `VspTests`（孤立套件），`TestHost.RunAll()` 也不会跑它们。旧启动日志中的
Verlet/XPBD 与粒子自测（`SUMMARY: 6 of 6`）在当前源码与测试镜像里已不存在，也没有被新的套件替代为同名断言。

### 2. 运行期渲染 / UI 日志行已被移除

以下旧断言依赖的行在 v2.1.1 的运行日志中已不存在，新计划没有假装断言它们：

- `RenderGraph`、`culled`（旧 `RunAcceptance.VspEngine.ps1` / `RunAcceptance.ps1` 的“帧由 render graph 组装 /
  它剔除了一趟 pass”）；当前日志不再打印 render graph。新计划改断言当前仍打印的 pipeline / Bloom / offscreen target /
  `3D pipeline 'Default' active` 等行。
- IMMEDIATE-MODE UI 自测 `SUMMARY: 43 of 43`、offscreen 自测 `SUMMARY: 44 of 44`、multiview 的 `[PASS]` 行、
  bindless 容量分支的 `[PASS]` 行：不再出现在运行期日志里。bindless 分支算术现在由原生 `ShaderBindings`（7）覆盖；
  IMGUI / offscreen / multiview 的托管套件在 `VspTests.dll` 中，当前无宿主（见上）。
- 旧编辑器脚本的“native EditorEngine banner + 13 项检查”更早已随 Engine.Native 重构被删除；旧脚本自己也只留了注释，
  新计划同样不断言它。

**被弱化、不能算作已保留覆盖的旧断言：**

- 旧 `RunAcceptance.ps1` 要求 `Render batcher: ... and [1-9][0-9]* material block(s) reused`（至少复用 1 次）；
  新 `assembly.full-run` 的正则允许 `[0-9]+`。当前运行日志实际是
  `0 redundant state change(s) skipped and 0 material block(s) reused`，因此“渲染批处理复用”并未被新计划保住，
  这是一个回归风险，不应被读成等价覆盖。

以下旧断言在审计后已**补回**，不再属于弱化：

- 旧 UI 布局检查的 `(N element(s)) and is drawn by the engine` 与元素数量已恢复为严格正则。
- 编辑器检查里的 `inspector N field(s), project N item(s)` 计数（当前 17 / 27）已回到 `editor.main` 的层级正则。
- 查找日志的 `find_file` 全部改为 `recursive = false`，避免把嵌套目录里的旧日志当成“最新日志”。
- `no-scratch-left` 与 `no-package-after-dry-run` 现在用 `find_file` 的 `include_directories = true`（默认 false 时
  只枚举文件）：前者查 `.shaders-*` 的目录/文件，后者从运行目录找 `Package` 目录本身（`recursive = false`），所以
  空的 Package 目录也能被发现。旧 PowerShell 的 `Get-ChildItem` 会包含目录，现在不再漏掉留下的目录。
- `assembly.full-run` 的 `view-captures` 现在列出全部 10 张捕获（7 张 `shot*.bmp` + 3 张 `view_*.bmp`），恢复了
  旧脚本对全部捕获存在性的覆盖。

### 3. 编辑器不再加载 VspTests 套件

旧 `RunAcceptance.VspEditor.ps1` 启动编辑器后读 11 个套件报告块（YAML、工程配置、`.meta`、`.assets` 场景、项目操作、
播放模式、编辑器窗口、窗口与 chrome、shader build、IMGUI 控制、IMGUI 拒绝）。v2.1.1 从运行时移除了测试注册表，
编辑器不再注册/运行 `VspTests` 套件；`VspTests.TestHost.RunAll()` 仍在（`Engine/Source/Tests/VspTests/TestHost.cs`），
但没有任何 harness 调用它。所以 `editor.main` / `editor.scene-roundtrip` 只断言编辑器**仍然报告**的行为：
`Editor: running as the APPLICATION`、`game assembly is Editor.dll`、工程读取、层级对象数与 inspector / project 计数、
chrome / 菜单 / 工具栏、资产类型计数、F5/F6 播放控制、BuildTool 重编译、场景保存与重读。
`log_block_assert` 这个内置步骤保留了旧 `Test-SuiteReport` 的“同一报告块内 marker + summary”语义，供将来接入
套件日志时复用，当前计划未使用。

### 4. `hlslcc.yaml` 与强制 bindless 容量

- `Engine/Resources/hlslcc.yaml` 已不存在；`vsp_shader_verify` 的注释说明它省略了旧脚本的 `hlslcc.yaml` 检查，其余
  sections（`.vsf` 结构、容器、变体、夹具）均已移植。
- `Resource/engine.yaml` 与其中的 `graphics.bindlessTextureCapacity` 配置路径已不存在（`Engine/Binaries/<Configuration>/Resource`
  目录不再被 staged）。旧 `RunAcceptance.ps1` 里强制 4096 / 8192 容量、以及容量 5000 被拒绝的检查未移植；旧的拒绝
  文案也不存在了。仅有容量规则的纯算术仍由原生 `ShaderBindings`（7）覆盖，真实设备上强制小容量的运行没有替代检查。

### 5. Vulkan validation layer（已通过 `vsp_enable_vulkan_validation` 恢复）

旧 `AcceptanceTestHelpers.ps1` 的 `Enable-VulkanValidationWhenAvailable` 会在 `VULKAN_SDK`、仓库 Thirdparty 或
`C:\VulkanSDK\*` 找到 `VkLayer_khronos_validation.json` 时设置 `VK_LAYER_PATH`，让 Debug 构建启用 Vulkan validation
layer。新计划把这个逻辑移植为 VspChecks 的 `vsp_enable_vulkan_validation`（唯一选项 `repository_root`；在 AutoTest
进程里设置 `VK_LAYER_PATH`，找不到 manifest 时成功返回 `enabled = false` 并继续），并作为 `vulkan-validation`
步骤插在下列 10 个 case 的启动步骤之前：`smoke.game-boot`、`vspcore.boot`、`vspengine.render`、`assembly.full-run`、
`assembly.tamper-camera-binding`、`assembly.tamper-stale-binding`、`assembly.cursor-lock`、`editor.main`、
`editor.scene-roundtrip`、`build.verify-smoke`。`run-default3` 的日志里重新出现了 `Vulkan validation layer enabled`；`editor` 的日志断言
也检查 `[VulkanValidation]` 的 ERROR/WARNING 行。

**未启用该步骤的用例**：只有 `render-pipeline.live-switch`（它自己起停游戏进程，没有 `vulkan-validation` 步骤）。
旧脚本的 `Test-RenderPipeline.ps1` 也没有启用验证层，因此不构成对旧覆盖的回归。

两个残余：找不到 manifest 时该步骤仍返回成功（`enabled = false`），计划里的检查也不消费 `enabled`，所以在没有验证层的
机器上会静默失去这层覆盖（旧 PowerShell helper 也同样静默）；`VK_LAYER_PATH` 被写进 AutoTest 进程环境且从不恢复，
对当前串行运行没问题，但将来并行运行会是进程级副作用。

### 6. 旧脚本注释里已经过时的说法

旧脚本和旧版迁移文档曾说“Launch shell 不再解析 `--key` / `--mouse` / `--capture` / `--resize`”。这对 v2.1.1 **不成立**：
当前 `Application.cpp` 已重新解析这四个开关，`autotest.toml` 的 `vspengine.render`、`assembly.full-run`、`editor.main`
都用到了它们；运行日志里有 `FrameAutomation` 的按键 / 鼠标 / resize 行并会产出捕获。新计划按当前能力断言输入时序与截图。

`autotest.toml` 的 `vspengine` 环节 `description` 已更正为 “10 pixel checks (AnalyzeShots.ps1, 5 per capture)”（2 张 × 5）；
`assembly.full-run` 的 37 项是 7 张 `shot*.bmp` × 5 + 2 项天空材质替换。以本页和报告里的实际检查为准。

## 剩余覆盖缺口（如实清单）

1. **`VspTests.dll` 的托管套件**（`RegisteredTests.RegisterAll()` 注册的 13 个：YAML / 工程配置 / `.meta` /
   场景 / 场景序列化 / 项目操作 / 播放模式 / 编辑器窗口 / chrome / shader build / IMGUI 43+5 / bridge 异常隔离）
   无自动化入口：`TestHost.RunAll()` 存在但没有宿主；这是最大缺口。
2. **offscreen（44/44）与 multiview 托管自测**在 `VspTests.dll` 中（`Rendering/OffscreenRenderingTests.cs`、
   `Rendering/MultiviewRenderingTests.cs`），且未注册进 `VspTests.RegisteredTests`——即使 `TestHost.RunAll()`
   有人调用也不会运行它们（孤立套件），当前无任何断言。
3. **强制 bindless 容量（4096 / 8192 真实运行、5000 拒绝）**：配置路径已移除，未移植（纯分支算术由 native 覆盖）。
4. **`hlslcc.yaml` 校验**：文件已移除，未移植。
5. **RenderGraph / culled 日志断言**：产品不再打印，未移植。
6. **render batcher 至少复用 1 次 material block**：新正则放宽为任意数字；当前日志是 0，未保留旧强度。
7. **Vulkan validation layer 不覆盖 `render-pipeline.live-switch`**：该用例的启动步骤前没有 `vulkan-validation` 步骤
   （其余 9 个 game/editor 用例与 `build.verify-smoke` 共 10 个都在启动前设置 `VK_LAYER_PATH`；旧 `Test-RenderPipeline.ps1` 也没有启用验证层）。
8. **`start_process` / `wait_process` 没有 Job Object 保护**：只有 `process` 步骤用 `WindowsProcessJob`。若直接子进程
   先退出而孙进程仍持有重定向的 stdout 管道，`wait_process` 读取 stdout 可能等到步骤超时；取消时 `KillIfRunning()`
   看到直接进程已退出就不再做任何事，孙进程可能残留。`render-pipeline.live-switch` 走的就是这条路径。
9. **原生套件的摘要只钉了 8 条不同正则**（10 个套件）：`18/18` 与 `8/8` 各覆盖两个套件。`===` 标题会要求 10 个套件
   都出现，`TOTAL FAILED CHECKS: 0` 与无 `[FAIL]` 也会兜底；但如果某个重复计数套件的摘要缺失或数字不对，另一个套件的
   同值摘要仍可能让它通过。逐套件钉死需要“标题 + 摘要”配对。
10. **`render-pipeline.live-switch` 没有断言所选日志的修改时间晚于进程启动**：旧 `Test-RenderPipeline.ps1` 检查了
    `$log.LastWriteTime -lt $start`。新用例只取最新 `.log`；start / wait / exit 失败仍会让用例失败，所以这是防御性
    覆盖的减少，不是当前可复现的假绿路径。
11. **`build.verify-smoke` 只在 Debug 有完整覆盖**：Launch 自动化开关（`--frames`、`--silent`、`--no-cursor-lock`、
    `--fixed-delta-time`）只在 Debug 构建解析（`Application.cpp` 的 `#if VSP_ENGINE_DEBUG`），所以该用例带
    `debug-only` 标签。`--stage build` 的默认 Debug 配置是完整门禁；Release 要用 `--stage build --exclude build.verify-smoke`
    （或 `--skip-tag debug-only`）并配合 `-D configuration=Release`。旧 `VerifyVisualStudioBuild.ps1` 同样只在 Debug 冒烟。

这些缺口没有用“通过”来掩盖：当前计划只把产品仍真实可观察、且已经验证通过的行为算作覆盖；上面列出的项需要产品
恢复相应测试入口/日志或另行加宿主后才能断言。若只是产品行为变化（例如旧日志行被删除），不应为了旧正则去恢复日志。

## 日常命令对照

以下命令都在仓库根目录执行。`autotest.toml` 的 `repo_root` 从计划文件自身的位置解析
（`{{ configDir }}/../../../..`），旧的“`Engine` 被当成仓库根”问题已修复，**不需要** `-D repo_root=...`；
旧的 `Source\Program\AutoTest` 路径也已不存在。

```powershell
# 旧：默认全量脚本（已删除；先构建，再跑所有项目；耗时较长）
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.ps1

# 新：默认短门禁（不构建，5 环节 / 8 用例）
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml

# 新：构建/暂存/互操作面/冒烟门禁（替代已删除的 VerifyVisualStudioBuild.ps1，10 个 build 用例）
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage build

# 新：等价的全量入口（10 环节 / 25 用例，含默认禁用环节；build 在最后，先验证编译而非先重建）
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --all

# 想和旧全量脚本一样“先构建、再验收”：先单独跑 build 环节，再跑默认门禁或 --all
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage build
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml

# 跳过 build 的全量（没有 MSBuild 构建环境时）
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --all --skip-stage build

# 旧：只验某个项目/某个项 -> 显式选环节或用例
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage vspcore
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage vspengine
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage assembly
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage editor
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage hlslcc
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage buildtool
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage render-pipeline
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --case build.solution
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --case build.game
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml -D configuration=Release --stage build --exclude build.verify-smoke

# 旧：跑完脚本看控制台；新还自动生成三种报告 + stdout/stderr 工件
# 路径在输出末尾的 Artifacts / Report 行里
```

`--all` 仍可与 `--skip-stage`、`--case`、`--exclude`、`--tag`、`--skip-tag` 组合（AND 关系）；它只启用环节，
用例级 `enabled = false` 仍需 `--case` 点名。`validate` 不接受任何选择参数（`validate --all` 退出码 2）。
`-D configuration=Release` 可切换配置（默认 `Debug`）。`-D memory_backend=Portable`（默认 `TbbMalloc`）把 `-p:VspMemoryBackend=Portable` 传给 7 个 `vsp_msbuild` 用例，并让 `build.stage-artifacts` 不再要求 tbbmalloc DLL（用于验证可替换的 Portable 分配器后端，见根 README 的 Allocator memory backend 小节）。`--dry-run --all` / `list --all` 可预览选择结果。


## 把旧断言改写成 TOML

旧脚本的一条日志断言：

```powershell
Test-LogContains $runLog "Main loop exited after 120 frames"
Test-LogContains $runLog "Vulkan context ready"
```

在新计划里是 `process` → `find_file` → `read_file` 的组合：

```toml
[[cases.steps]]
uses = "read_file"
path = "{{ steps.log-file.path }}"
content = { matches = ['Main loop exited after 20 frames[.]', 'Vulkan context ready'] }
```

旧脚本的 `Assert-EngineLogClean` 是检查 `\[ERROR\]|\[WARNING\]|\[FATAL\]`，对应断言表的 `not_matches` 字段：

```toml
not_matches = ['\[ERROR\]', '\[WARNING\]', '\[FATAL\]']
```

其它常见对应：

| 旧做法 | 新步骤 |
|---|---|
| 期望非零退出（例如故意拒绝非法输入） | `process` 的 `expected_exit_codes = [1, 2]` + `stderr = { matches = [...] }` |
| 文件存在 / 非空 | `assert_file`（`paths` + `min_size_bytes`） |
| 文件字节级不变 / 与备份相同 | `hash_file`（`equals = "{{ steps.<id>.hash }}"`） |
| 计数 / 阈值比较 | `assert_number`（`equals` / `greater_than` / ...） |
| 等后台进程首帧文件 / 等切换生效 | `start_process` + `wait_for_file` + `sleep` + `wait_process` |
| 旧 `Test-SuiteReport` 的 marker + summary 块 | 内置 `log_block_assert`（当前计划未使用） |
| 像素 / 天空替换 / cube 颜色与亮度 | `vsp_shot_assert`（VspChecks） |
| PlayerController 状态、时钟、生命周期钩子率 | `vsp_game_behaviour_assert`（VspChecks） |
| 全部 shader 的容器 / 反射 / manifest / 变体 | `vsp_shader_verify`（VspChecks） |
| 改坏容器字段以测试加载器拒绝 | `vsp_container_patch`（VspChecks） |
| 构建解决方案 + 检查 staged 产物 + interop 面 + 冒烟（旧 `VerifyVisualStudioBuild.ps1`） | `build` 环节：`vsp_msbuild`（`build.solution` 等）、`vsp_staged_run_dir_assert`、`vsp_interop_surface_assert`、`process` + `read_file`（`build.verify-smoke`） |

需要新“动词”时按 [`extending.md`](extending.md) 写 `ITestStepHandler` 插件；vsp_shot_assert 这类像素/BMP 与
容器字节检查已作为 VspChecks 的 `ITestStepHandler` 实现（Core 不含 VspEngine 逻辑）。

## 新增内置步骤与 VspChecks 在计划中的落点

| 步骤 | 在 `autotest.toml` 中的用途 |
|---|---|
| `hash_file` | 容器篡改前后、failed-batch 后容器未变、BuildTool 幂等 import / package manifest 摘要等（12 次） |
| `wait_for_file` | `render-pipeline.live-switch` 等首帧 `probe.bmp` 出现 |
| `sleep` | `render-pipeline.live-switch` 等管线切换生效（550ms） |
| `assert_number` | `buildtool.pipeline-shaders` 的 scratch 残留计数、`buildtool.pipeline-project` 的 dry-run 计数 |
| `assert_file` | locale 文件、截图、staged 项目、`hlslcc` 安装的容器等（9 次） |
| `log_block_assert` | 通用能力；当前计划未使用（套件日志不再出现） |
| `start_process` / `wait_process` | `render-pipeline.live-switch` 启动 2400 帧游戏并在运行中切换 |
| `stop_process` | 通用收尾；当前计划未使用（用例尝试结束会自动清理后台进程） |
| `vsp_shot_assert` | `vspengine.render`（2 张 = 10 项）与 `assembly.full-run`（7 张 + 2 项天空替换 = 37 项） |
| `vsp_game_behaviour_assert` | `assembly.full-run`：26 项时钟 / 生命周期 / PlayerController 数值状态重算 |
| `vsp_shader_verify` | `hlslcc.verify`：9 个 shader 的编译、反射、manifest、容器、变体、夹具、SPIR-V、multiview；上一次验证 857 项检查全过 |
| `vsp_container_patch` | `assembly.tamper-*`：把 `VspPerCamera` 的 binding 改成 5 / 把采样图从 set 1 binding 0 改成 set 0 binding 2 |
| `vsp_msbuild` | `build.solution`（MSBuild `-restore -m:1` 构建 `VspEngine.slnx`）与六个托管项目 `build.game` / `build.editor` / `build.tests` / `build.engine` / `build.engine-ui` / `build.engine-profiler`，共 7 次；经 MSBuild 构建，不调用 `dotnet` CLI。MSBuild 查找顺序：`MSBUILD` 环境变量 → `vswhere` → Visual Studio 安装探测 → `PATH`（不再读已删除的 `VspPaths.yaml` 的 MSBuild 路径）；选项 `repository_root`（必填）+ `solution` / `configuration` / `platform` / `verbosity` / `extra_args` / `restore`（默认 true） |
| `vsp_staged_run_dir_assert` | `build.stage-artifacts`：staged 运行目录必需文件/目录齐全（按 configuration 选择 tbbmalloc DLL）且无 stale `lib/`；逐项 CheckResult 共 26 项（19 个文件 = 18 个共享 + 按配置匹配的 tbbmalloc DLL、6 个目录、1 项 stale `lib/`），报告 `<stepId>.staged-run-dir.txt` |
| `vsp_interop_surface_assert` | `build.interop-surface`：native `CSHARP_EXPORT` 与托管 `[DllImport]` 双向按名称 + 参数个数比对；成功时 1 项检查（有错误时再逐条失败检查），报告 `<stepId>.interop-surface.txt`；本次验证 437 native / 437 managed、0 error |
| `vsp_enable_vulkan_validation` | 10 个 case（`smoke`、`vspcore`、`vspengine`、4 个 `assembly`、2 个 `editor`、`build.verify-smoke`）启动前设置 `VK_LAYER_PATH`（共 10 次；`render-pipeline` 不用） |

注意：`vsp_interop_surface_assert` 是纯文本扫描，覆盖 `Engine/Source/Programs`（含测试）以及 `Runtime/Managed`、`Editor`、`Tests`、`Assembly` 下的所有 `.cs`，所以测试夹具不要在源码里留下裸的 `[DllImport(` 字面量——`VspChecksTests` 用拆分标记的方式构造夹具声明，保证真实仓库扫描干净。`vsp_msbuild` 不创建临时目录、不覆盖 `TEMP`/`TMP`，环境变量原样传递；完整 MSBuild 输出写在 `<stepId>.msbuild.log`。

着色器夹具在 [`../assets/vsp-shader-tests`](../assets/vsp-shader-tests)：`ExplicitBindingTest`（显式绑定）、
`IncludeCycle*`（include 循环）、`MultiPassTest`、`UserBlock*`、`EntryPointInInclude*`、`BuiltinLibraryTest` 等 `.vsf`/`.hlsl`。
`vsp_shader_verify` 通过 `assets_dir` 读取它们，只写入运行根目录下的 `shader-variants/` 与运行树的 `Shaders/`。

## 构建阶段与沙箱说明

`build` 环节共 10 个用例：7 个 MSBuild 构建用例 + `build.stage-artifacts`、`build.interop-surface`、
`build.verify-smoke` 3 个验证用例。

- **7 个构建用例**：`build.solution` 用 VspChecks 的 `vsp_msbuild` 通过 MSBuild 构建整个 `VspEngine.slnx`
  （`-restore -m:1 -v:minimal -p:Configuration=<configuration> -p:Platform=x64 -nologo`）；`build.game`、
  `build.editor`、`build.tests`、`build.engine`、`build.engine-ui`、`build.engine-profiler` 同样用 `vsp_msbuild`
  构建六个托管项目（另带 `-p:UseSharedCompilation=false -p:EngineBinariesRoot=<run_dir>/`）。**不再调用 `dotnet`
  CLI**，也不再需要旧的 `tmp-dir` 步骤或 `TEMP`/`TMP`/`TMPDIR` 覆盖。
- **3 个验证用例**：`build.stage-artifacts`（`vsp_staged_run_dir_assert`：staged 文件/目录齐全、TbbMalloc 时按配置选择
  `tbbmalloc_debug.dll` / `tbbmalloc.dll`（`memory_backend=Portable` 时不要求 tbbmalloc）、拒绝 stale `lib/`）、`build.interop-surface`
  （`vsp_interop_surface_assert`：native `CSHARP_EXPORT` 与托管 `[DllImport]` 双向名称 + 参数个数比对）、
  `build.verify-smoke`（120 帧 `Launch_Game.exe` + 干净日志）。

`vsp_msbuild` 按 `MSBUILD` 环境变量 → `vswhere` → Visual Studio 安装探测（`Program Files\Microsoft Visual Studio`）
→ `PATH` 的顺序查找 `MSBuild.exe`，工作目录是仓库根目录；它要求退出码 0、合并输出里没有 `: error ` 行，并把完整
输出写入用例工件目录的 `<stepId>.msbuild.log`（默认 `-v:minimal`）。`vsp_staged_run_dir_assert` 与
`vsp_interop_surface_assert` 也把逐项结果写到用例工件目录（`<stepId>.staged-run-dir.txt` /
`<stepId>.interop-surface.txt`）。这需要**正常的 MSBuild 环境**（Visual Studio 的 MSBuild 组件），不再依赖 `dotnet` CLI。

`build.verify-smoke` 带 `debug-only` 标签：`--silent`、`--frames`、`--fixed-delta-time`、`--no-cursor-lock` 只在
Debug 构建解析（`Application.cpp` 的 `#if VSP_ENGINE_DEBUG`）。`--stage build` 的默认 Debug 配置是完整门禁；
Release 要用 `--stage build --exclude build.verify-smoke`（或 `--skip-tag debug-only`）并带 `-D configuration=Release`。
旧 `VerifyVisualStudioBuild.ps1` 也只在 Debug 做冒烟。

`build` 在 `--all` 中按计划声明顺序**最后**执行：它是“能编译、能暂存、能冒烟”的验证，不会替前面的用例先重建运行树。
要复现旧 `RunAcceptance.ps1` 的“先构建再验收”，请先单独跑 `--stage build`，再跑默认门禁或 `--all`。

### 受限沙箱里的 MSBuild

`vsp_msbuild` 直接启动 `MSBuild.exe`，不经过 `dotnet` CLI。此前的迁移里，旧 build 用例通过 `dotnet build` 调用
MSBuild 任务可执行文件时被沙箱拦截命名管道而失败（`error MSB6003 ... Access to the path '\\.\pipe\LOCAL\dotnet_...' is denied`），
那是沙箱限制而不是构建目标的缺陷。改用 `vsp_msbuild` 后，本次迁移的受限沙箱里 `--stage build` 实际 **10/10 通过**
（`build.solution` 约 14.6s，六个托管项目各约 2.7-4.1s，`build.stage-artifacts` / `build.interop-surface` 毫秒级，
`build.verify-smoke` 1.6s，总计约 35s）；另一次 Release 构建的 MSBuild 输出也扫描过，0 warning / 0 error。
如果环境仍拦截 MSBuild 子进程/命名管道，`build` 会失败；没有 MSBuild 环境时用 `--all --skip-stage build`，或只选需要的环节。

## 安全与副作用的对照

旧脚本会清理它写进运行树的捕获并恢复被篡改的容器（用 `try/finally`）；新计划把这些恢复写成 TOML 步骤：
`assembly.tamper-*` 先备份 `Shaders/Surface3D.vsfo`、篡改、运行、再从备份恢复，并用 `hash_file` 断言恢复后的
SHA-256 与篡改前一致；`render-pipeline.live-switch` 保存并恢复 `Assets/Rendering/Active.txt`，删除探针 YAML 与
`probe.bmp`。**但这些恢复/清理步骤只是普通的 `continue_on_error` 步骤，不是 `finally`**：用例正常完成时会执行，
如果整个用例超时（如 `assembly.tamper-*` 90s、`render-pipeline` 120s）或被取消，恢复步骤可能还没执行，
运行树里的 `Shaders/*.vsfo` 或 `Assets/Rendering/Active.txt` 就会留下被改写的状态，需要手工恢复。

但可选环节并非全部只读：`hlslcc` 会把刷新后的容器/模块装进运行树的 `Shaders/`；`editor.scene-roundtrip` 会让
编辑器保存 `Assets/Scenes/Demo.assets`；`build` 会写 `Engine/Binaries/<Configuration>`。运行前后需要干净运行树时请留意。

## 自测与回归保护

`tests/AutoTest.Tests` 是独立控制台自测（无 xUnit 依赖），当前 **102** 项全部通过。新增覆盖包括：
`hash_file`、`wait_for_file`、`sleep`、`assert_number`、`assert_file`、`log_block_assert`、
`start_process` / `wait_process` / `stop_process`、`find_file` 的 `include_directories` 目录数据、CLI `--all`，以及
`AutoTest.VspChecks` 的 BMP 像素断言、`vsp_game_behaviour_assert` 数值检查、`vsp_container_patch`、
`vsp_enable_vulkan_validation` 的 `VK_LAYER_PATH` 前置检查，以及新增的 `vsp_msbuild`、`vsp_staged_run_dir_assert`、
`vsp_interop_surface_assert` 三个步骤的处理逻辑（6 项新自测：staged-run-dir 的 Debug/Release 通过 + 缺失/stale lib；
interop 通过 + unbound/dead/arity 失败；msbuild 缺 solution 与启动失败）。扩展接口与结果语义仍有回归保护。
