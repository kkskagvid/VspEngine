# 架构与设计

## 目标与约束

AutoTest 把“测什么”从“怎么执行”里分离出来：TOML 描述声明，核心库负责解析、校验、筛选、执行、报告。
它约束自己三条边界：

1. **外部黑盒**：核心和 CLI 只引用 `AutoTest.Core`，不引用 `VspEngine.*`；被编项目通过 `process` 文件检查交互。
   VspEngine 专用检查（BMP 像素、日志数值重算、`.vsfo` 容器字节等）放在独立扩展 `AutoTest.VspChecks`，
   通过 `settings.plugins` 加载，同样不引用 VspEngine 程序集。
2. **声明式优先**：新增大多数测试只写 TOML，不写 C#；只有新的“动词”（步骤种类）或新报告格式才需要扩展。
3. **失败可解释**：断言、超时、运行错误、取消分开；所有检查都保留，工件和报告能还原失败现场。

## 模块图

```text
                    ┌──────────────────────────────┐
autotest.toml ─────▶│ TomlParser → PlanLoader      │──▶ TestPlan（不可变约定）
                    └──────────────────────────────┘
                                      │
                       PluginLoader / PlanValidator（注册表检查）
                                      │
                                      ▼
              TestSelector.Select(plan, request) ──▶ SelectedPlan
                                      │
                                      ▼
   TestRunner ── ITestCaseFactory ──▶ StepTestCase : TestCaseBase : ITestCase
       │                                     │
       │                                     └─ IStepRunner（StepRunner）
       │                                            └─ ITestStepHandler[]（ExtensionRegistry）
       ├── ITestEventListener[] ──▶ ConsoleEventListener（实时输出）
       └── IReportWriter[] ───────▶ Json / JUnit / Markdown / 插件 html
```

## 目录与类型地图

| 文件/目录 | 职责 |
|---|---|
| `Configuration/TomlParser.cs` | 无第三方依赖的 TOML 读取器，值存为 `Dictionary<string,object?>` / `List<object?>` / 标量 |
| `Configuration/PlanLoader.cs` | 把原始表映射成 `TestPlan` 等 record，校验键、id、时长、默认值、隐式 default 环节 |
| `Model/TestPlan.cs` | `TestPlan`、`PlanSettings`、`StageDefinition`、`TestCaseDefinition`、`StepDefinition`、`TestSelectionRequest`、`SelectedPlan` |
| `Model/TestResults.cs` | `StepOutcome`（处理器返回值）、`StepResult`、`TestCaseResult`、`TestRunResult`、状态枚举 |
| `Runtime/TestSelector.cs` | 选择规则；显式点名可启用 disabled 环节/用例；顺序保持声明序 |
| `Runtime/BackgroundProcess.cs` | `start_process` 登记的后台进程会话：进程、stdout/stderr 任务、`KillIfRunning()` |
| `Runtime/TestExecutionContext.cs` | 一次用例尝试的变量作用域、递归模板、路径解析、`steps.*` 数据、本轮已结束/被中断的 `StepResult` |
| `Runtime/StepOptions.cs`、`TextExpectation.cs` | 选项类型化/模板渲染；共享文本断言语义 |
| `Runtime/TestCaseBase.cs` | 模板方法：重试循环、超时 CTS、异常映射、尝试级清理、结果组装 |
| `Runtime/StepTestCase.cs` | 默认用例：把步骤交给 `IStepRunner`，按失败种类汇总用例状态 |
| `Runtime/StepRunner.cs` | 步骤重试、步骤超时、`continue_on_error`、处理器查找、数据登记与中断步骤记录 |
| `Runtime/TestRunner.cs` | 运行编排、runId 目录、事件、fail-fast、取消、报告写入、错误隔离 |
| `Runtime/PlanValidator.cs` | 静态注册检查（uses 的步骤种类、reporters 名字） |
| `Steps/ProcessStepHandler.cs` 等 | 18 个内置步骤处理器：9 个原有（`process`、`read_file`、`write_file`、`copy_file`、`delete_path`、`make_directory`、`find_file`、`assert`、`http`）+ 9 个迁移新增（`hash_file`、`wait_for_file`、`sleep`、`assert_number`、`assert_file`、`log_block_assert`、`start_process`、`wait_process`、`stop_process`）；新增实现位于 `Steps/AdditionalStepHandlers.cs`、`AssertFileStepHandler.cs`、`BackgroundProcessHandlers.cs` |
| `Extensions/ExtensionRegistry.cs` | kind/name → 实现/工厂；`IStepHandlerRegistry` 的实现 |
| `Extensions/PluginLoader.cs` | 从 `settings.plugins` 加载程序集、实例化 `IAutoTestExtension` |
| `Extensions/BuiltInComponents.cs` | 组合根：一次注册所有内置步骤和报告器 |
| `extensions/AutoTest.VspChecks/*` | VspEngine 专用扩展：`vsp_shot_assert`、`vsp_game_behaviour_assert`、`vsp_shader_verify`、`vsp_container_patch`、`vsp_enable_vulkan_validation`；只引用 `AutoTest.Core`，自带 BMP 解码与 VSFO 容器读取 |
| `extensions/AutoTest.SampleExtension/*` | 示例扩展：`json_assert`、`sha256`、`html` 报告 |
| `Reporting/*.cs` | 控制台监听器 + 三种报告器 |
| `src/AutoTest.Cli/CommandLine.cs`、`Program.cs` | 无依赖参数解析、命令分派、退出码 |

## 一次运行的生命周期

1. `CommandLine` 解析命令和选项，得到 `TestSelectionRequest`、变量覆盖、工件根等。
2. `PlanLoader.LoadFile` 读 TOML → `TestPlan`；字段和默认值在此校验。
   若 CLI 给了 `--all`，`Program` 在加载计划后把每个已声明 stage 的 id 都加入 `cli.Stages`（与 `--stage` 同等语义，
   因此禁用的环节也会被选中；仍受 `--case`/标签/排除过滤）。`validate` 与任何选择参数（含 `--all`）互斥，退出码 2。
3. `BuiltInComponents.CreateRegistry()` 建立注册表；`PluginLoader.LoadForPlan` 加载扩展并让其注册；
   `PlanValidator.Validate` 确认所有 `uses` 和 `reporters` 已注册。
4. `TestSelector.Select` 计算 `SelectedPlan`；若空则抛 `SelectionException`（退出码 2）。
5. CLI 生成 runId、解析工件根，用注册表创建报告器，组装 `TestRunner`：
   `new TestRunner(new TestCaseFactory(new StepRunner(registry)), [ConsoleEventListener], writers)`。
6. `TestRunner.RunAsync` 建立 `<artifacts>/runs/<runId>/`，发 `OnRunStartedAsync`。对每个用例：建 `cases/<id>/`，
   建 `TestExecutionContext`，发 `OnCaseStartedAsync`，让 `ITestCase.ExecuteAsync` 跑，收集 `TestCaseResult`，
   发 `OnCaseFinishedAsync`；根据 fail-fast/取消决定是否继续。
7. `StepTestCase` 通过 `TestCaseBase` 的重试/超时模板进入 `StepRunner`；`StepRunner` 顺序执行步骤：查处理器、
   建新 `StepInvocation`、`await handler.ExecuteAsync(invocation, attemptToken)`；把返回/异常的 `StepOutcome` 包装成
   `StepResult`，写入 `TestExecutionContext.AttemptSteps` 并登记 `steps.<id>.*`（失败步骤也登记），根据 `Passed`
   和 `continue_on_error` 决定下一步。调用者取消或用例超时中断当前步骤时，也会记录该中断步骤再向上抛。
8. 所有用例结束后，`TestRunner` 构造 `TestRunResult`，依次让每个 `IReportWriter` 写文件，记录 `ReportFiles` /
   `ReportErrors`；若启用了内置 `json` 报告器，再在最后重写一次 `report.json` 让这两个字段完整；最后发
   `OnRunFinishedAsync`。CLI 按 `result.ExitCode`（报告有错则 2）退出。

## 用到的三种 OOP 手段

### 接口：把“能力”从“实现”里拿出来

| 接口 | 实现者（内置或示例） | 用途 |
|---|---|---|
| `ITestStepHandler` | 18 个内置 + 示例 `JsonAssertStepHandler`、`Sha256StepHandler` + VspChecks 的 5 个处理器 | 增加一种步骤 kind |
| `IStepHandlerRegistry` | `ExtensionRegistry` | StepRunner 只依赖查找能力，便于替换 |
| `IStepRunner` | `StepRunner` | 用例体不关心如何执行/重试单个步骤 |
| `ITestCase` | `TestCaseBase` 的所有子类 | 运行器只要求一个 `ExecuteAsync` |
| `ITestCaseFactory` | `TestCaseFactory` | 可替换用例构造，接入自定义用例类 |
| `ITestEventListener` | `ConsoleEventListener`、任意观察者 | 运行生命周期事件，不影响结果 |
| `IReportWriter` | Json/JUnit/Markdown + 示例 HTML | 输出新格式 |
| `IAutoTestExtension` | `SampleExtension`、`VspChecksExtension` | 程序集级注册入口 |

### 继承：把固定流程放进基类，把变化留给子类

`TestCaseBase` 是模板方法模式：`ExecuteAsync` 是固定的（重试循环、`CancellationTokenSource` 超时、清理捕获、
异常到 `TimedOut`/`Error`/`Canceled` 的映射、计时、构造 `TestCaseResult`），子类只实现
`protected abstract Task<CaseAttemptOutcome> ExecuteAttemptAsync(...)`。`StepTestCase` 的实现仅是把步骤执行结果汇总成
`CaseAttemptOutcome`。新的 C# 用例继承它即可复用全部超时/重试语义。

`StepHandlerBase` 是步骤侧基类：把“检查是否全通过、拼失败详情、写工件”复用给内置处理器，子类只写
`ExecuteAsync` 的选项解析和动作。示例插件处理器也继承它，但扩展不是必须——只实现接口同样可用。

### 组合：把可变策略拼到运行时

- `StepTestCase` **组合** `IStepRunner`，不继承某个具体步骤执行器。
- `StepRunner` **组合** `IStepHandlerRegistry`；处理器由 TOML `uses` 选择，步骤只负责编排与重试。
- `TextExpectation` 是一个独立可复用的值对象，被 `process`（stdout/stderr）、`read_file`、`assert`、`http` 组合使用，
  保证“contains / matches / equals”等语义只有一份。
- `TestRunner` 组合 `ITestCaseFactory` + 任意数量监听器 + 任意数量报告器；报告器失败被捕获到 `ReportErrors`，
  不会改变测试是否通过。
- `TestExecutionContext` 组合模板变量解析、环境变量、`steps.*` 数据；步骤通过 `StepInvocation` 使用它，不各自实现模板。
- `StepOptions` 可 `For(table)` 生成同一上下文下的嵌套视图，`TextExpectation.Parse` 因而可复用任意级别的内联表。

没有使用反射扫描业务类、没有全局服务定位器；唯一的反射在插件加载处（找 `IAutoTestExtension` 实现）。

## VspEngine 专用扩展：`AutoTest.VspChecks`

`extensions/AutoTest.VspChecks` 是 `IAutoTestExtension` 的真实用例，也是一个“Core 保持通用、领域检查放扩展”的范例。
它的 `.csproj` 只引用 `AutoTest.Core`（`Private=false` / `ExcludeAssets=runtime`），不引用任何 VspEngine 程序集，
对被测系统仍然是黑盒：读取游戏日志文本、解码 BMP 捕获、读取/改写 `.vsfo` 容器字节、启动 staged 的 `HLSLCC.exe`。

| kind | 处理器 | 作用 |
|---|---|---|
| `vsp_shot_assert` | `ShotAssertStepHandler` / `BmpImage` | 移植 `AnalyzeShots.ps1`：320×180 扫描，逐张 `shot*.bmp` 检查天空、cube、灰色、顶光、界面；`expect_sky_material_replacement` 时再检查天空材质替换；写 `shot-metrics.json` |
| `vsp_game_behaviour_assert` | `GameBehaviourStepHandler` | 从日志重算引擎时钟、生命周期钩子率、PlayerController 状态、camera 几何、按键/指针效果（26 项检查） |
| `vsp_shader_verify` | `ShaderVerifyStepHandler`（partial：Shader / Container / Fixtures） | 移植 `VerifyShaderCompilation.ps1`：调 staged `HLSLCC.exe` 编译 9 个 shader，检查反射 / manifest / 容器 / 变体 / 夹具 / SPIR-V，并安装容器 |
| `vsp_container_patch` | `ContainerPatchStepHandler` | 在 `.vsfo` 里改一个绑定（`block_binding` 或 `resource_set_binding`），供 `assembly.tamper-*` 验证加载器拒绝；恢复由用例的其他步骤负责 |
| `vsp_enable_vulkan_validation` | `VulkanValidationStepHandler` | 移植 `Enable-VulkanValidationWhenAvailable`：在 `VULKAN_SDK` / 仓库 Thirdparty / `C:\VulkanSDK\*` 找到 `VkLayer_khronos_validation.json` 后设置 AutoTest 进程的 `VK_LAYER_PATH`（后续子进程继承）；找不到时成功返回 `enabled=false`。计划在 9 个 game/editor 用例里把它放在启动步骤之前 |

`vsp_shader_verify` 的夹具在 [`../assets/vsp-shader-tests`](../assets/vsp-shader-tests)（`.vsf` + `.hlsl`）；变体输出写运行根目录的
`shader-variants/`。插件通过 `settings.plugins` 的相对路径 `extensions/AutoTest.VspChecks/bin/Release/net10.0/AutoTest.VspChecks.dll`
加载，因此 `validate` / `run` 前要先 `dotnet build AutoTest.slnx -c Release`。

## 结果模型与失败语义

```text
ITestStepHandler.ExecuteAsync → StepOutcome { Passed, Summary, Checks[], Data, Error }
                                       │ StepRunner 加计时/尝试次数/失败种类
                                       ▼
                              StepResult { ..., FailureKind }
                                       │ StepTestCase 汇总
                                       ▼
                               CaseAttemptOutcome { Status, Steps, Error }
                                       │ TestCaseBase 加重试/超时
                                       ▼
                              TestCaseResult { Status, Attempts, ... }
```

- **检查结果不短路**：一个 `TextExpectation.Evaluate` 会为 `contains` 每一项、`matches` 每一条、`equals` 等各返回一个
  `CheckResult`；报告保留所有通过/失败的检查。
- **Assertion 与 Error 分开**：处理器正常返回 `Passed=false` → `StepFailureKind.Assertion`；选项缺失/类型错误、
  找不到可执行文件、插件代码抛异常、JSON 无效等 → `FailureKind.Error`；CTS 仅由步骤或外层超时触发 → `Timeout`；
  调用者取消沿 `OperationCanceledException` 向上传递，由 `TestCaseBase` 标 `Canceled`。
- **步骤超时**由 `StepRunner` 自己创建链接 CTS 并归为 Timeout；**用例超时**由 `TestCaseBase` 的外层 CTS 触发，
  因为步骤的 token 被取消后向上传播，`TestCaseBase` 用 `timeoutSource.IsCancellationRequested` 判定 TimedOut。
  `StepRunner` 对处理器返回的 Task 使用 `WaitAsync(attemptToken)` 并在返回后再检查一次 token：即使处理器完全
  忽略取消（同步文件 API），超时后也不可能返回 Passed。被中断的步骤由 `TestCaseBase` 标记为 Timeout 或 Canceled，
  与之前已完成的步骤一起保留在 `CaseAttemptOutcome.Steps` 中。
- **重试**是循环，不是装饰器类：步骤重试只重做当前步骤；用例重试重新进入 `BeginAttempt()`（清空捕获步骤数据、
  变量缓存、从第 1 步开始）。`Attempts` 记录最后一次结果经历了多少次尝试。
- **取消**：Ctrl+C 把 `CancellationTokenSource` 置为取消；`ProcessStepHandler` 在等待取消时调用
  `Process.Kill(entireProcessTree: true)`，然后向上抛。stdin 写入、stdout/stderr `ReadToEndAsync` 与
  `WaitForExitAsync` 都接收同一个 token；子进程退出但孙进程仍持有管道时，等待读取也会在超时后中止，不会被拖住。
  Windows 上 `ProcessStepHandler` 还在启动后立刻用 `WindowsProcessJob`（Job Object，无 KILL_ON_JOB_CLOSE）
  绑定子进程：超时/取消时先 `TerminateJobObject`，即使直接子进程已退出也能终止残留孙进程并释放其管道/文件锁；
  正常成功时不终止残留后代。Job 创建/绑定失败时退回 `Kill(entireProcessTree: true)`。
  `TestRunner` 记录已跑结果，设置 `Canceled` 和原因，仍写报告，退出码 130。
  `start_process` 的后台进程由 `TestExecutionContext.TerminateBackgroundProcesses()` 在每次用例尝试的 `finally` 中统一
  `Dispose()`（`Kill(entireProcessTree: true)`），所以成功、失败、超时、取消都会清理；`stop_process` 是显式提前收尾。

## 工件与隔离

- 工件根默认是 `<配置文件目录>/artifacts`；每次运行独立 `runs/<yyyyMMdd-HHmmss>-<6位随机>`。
- `TestExecutionContext` 提供 `artifactDir`（运行根）和 `caseDir`（`cases/<caseId>`）；进程输出文件由 `StepRunner`
  传入的工件目录写出，示例/计划里的 fixture 也都写 `{{ artifactDir }}`，因此不会污染项目源码。
- 内置文件步骤只做配置指定的操作；`delete_path` 没有隐式清理逻辑，计划负责只删自己的工件。
- `autotest.toml` 的可选环节会有意改写运行树（`hlslcc` 安装容器；`editor.scene-roundtrip` 保存场景；`assembly.tamper-*`、
  `render-pipeline` 临时改文件）。恢复/清理是计划里的普通 `continue_on_error` 步骤，不是 `finally`：用例正常完成时会执行，
  超时/取消时可能残留，需要手工恢复。只有后台进程的清理在 `TestCaseBase` 的 `finally` 里。
- 所有用例串行；不启动额外 worker；测试代码可以安全地共享同一运行目录之外的系统资源（但计划自身不要并行用）。

## 为什么这样取舍

- **小核心**：TOML、断言、内置步骤、报告都在 Core；扩展只需要实现接口，不必复制框架。
- **不做 shell**：用参数数组而不是拼接命令行，避免引号转义和命令注入问题，也避免平台 shell 差异。
- **未知键报错**：比静默忽略拼写错误更利于维护计划；步骤自己决定合法选项（`RejectUnknown`）。
- **先校验再运行**：未知 step kind/reporter 在跑任何用例前失败，避免跑了很久才发现拼错。
- **`fail_fast` 在用例边界**：步骤内 `continue_on_error` 是显式选择，不会被全局 fail-fast 偷偷改变。
- **没有并行/分布式调度**：当前 VspEngine 验收依赖真实窗口、GPU 和固定帧长，串行行为可预测，结果易比较；
  并行是独立演进点，不影响接口（`TestRunner` 可增加调度器而不改 `ITestCase`）。

## 测试设计

`tests/AutoTest.Tests` 是普通控制台程序（不依赖 xUnit），`TestCatalog` 汇总十一个测试类，共 95 项：

- `TomlTests`：标量、嵌套 AoT、字符串转义、内联表、引号键、错误定位、BOM/CRLF、续行。
- `PlanLoaderTests`：默认值、完整字段、未知键、重复/引用错误、时长/重试校验、Windows 保留名与尾随点 id、空 cases。
- `SelectionAndTemplateTests`：默认/显式选择、标签/通配、错误、模板变量/循环/环境、路径基准。
- `StepHandlerTests`：进程 stdout/stderr/exit/env/stdin/CWD/超时/启动失败、stdin 背压与孙进程持管道超时、
  直接子进程先退出后的孙进程清理（pid 退出 + 独占文件锁释放）、gbk/代码页解码、文件读写/查找/复制/删除与取消、HTTP、错误选项、
  `find_file` 的 `include_directories`（默认 false；空目录匹配）、`is_directory` / `directory` 目录数据。
- `MigrationHandlerTests`：本次迁移的 9 个新内置步骤——注册表 / 未知选项、`hash_file`、`wait_for_file`（出现 / 稳定 / 超时）、
  `sleep`、`assert_number`（六种比较与容差）、`assert_file`、`log_block_assert`（跨块 / 相邻行不误判）。
- `BackgroundProcessTests`：`start_process` / `wait_process` / `stop_process` 的 stdout/stderr 工件、环境 / CWD、
  错误退出码与输出断言、未启动会话 / 重名会话、杀掉运行中进程与用例结束时清理遗留进程。
- `CliAllTests`：CLI `--all` 的 dry-run 选择（含 `--skip-stage` / `--tag`）、实际运行禁用环节的用例、`list --all`、
  help 文本，以及 `validate --all` 退出码 2。
- `VspChecksTests`：VspChecks 扩展加载与 5 个 kind、24 / 32 位 BMP 解码与天空替换、空白 / 缺失 / 非法 BMP、
  `vsp_game_behaviour_assert` 的合成日志通过 / 失败 / 时钟重算、`vsp_container_patch` 的改绑定与错误输入、
  `vsp_shader_verify` 的 staged 编译器前置条件、`vsp_enable_vulkan_validation`（`VULKAN_SDK` 候选与 `repository_root` 的
  `Engine/Source/Thirdparty/Vulkan/Bin` 回退、设置/恢复 `VK_LAYER_PATH`、未知选项报错）。
- `RunnerTests`：三报告结构、失败报告、fail_fast、步骤/用例重试、可选环节、超时/取消保留步骤、
  不响应 token 的处理器超时、report.json 的 reportFiles/reportErrors、JUnit skipped、报告器异常。
- `PluginTests`：相对插件路径加载、示例 JSON/SHA/HTML、HTML 报告取消/fail_fast 语义、插件错误、重复注册、未注册报告器。
- `LauncherTests`：`autotest.cmd` 对失败/通过计划透传退出码。

每种步骤测试通过实际 `TestRunner` 执行 TOML 计划（不是只测私有方法），进程测试使用测试程序自己的 `--child-*` 模式，
不依赖 cmd/bash；HTTP 测试用回环 TCP 临时服务。
