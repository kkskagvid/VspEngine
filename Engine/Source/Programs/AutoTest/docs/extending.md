# 扩展指南

AutoTest 有三级扩展方式，按成本从低到高：

1. **只加 TOML**：组合内置步骤（最常见，不需要写 C#）。
2. **加步骤种类 / 报告格式**：写一个程序集，实现 `IAutoTestExtension`，由 `settings.plugins` 加载。
3. **嵌入 API**：在自己的 C# 程序里组装 `TestRunner`，替换用例工厂、监听器、报告器。

## 1. 只写 TOML

例如“运行工具 → 检查 stdout → 读它写出的文件 → 匹配内容”的组合：

```toml
[[cases]]
id = "tool.roundtrip"
stage = "smoke"
retries = 1

[[cases.steps]]
id = "run"
uses = "process"
command = "{{ run_dir }}/MyTool.exe"
args = ["--output", "{{ artifactDir }}/result.txt"]
timeout = "30s"
stdout = { matches = ["(?m)^done$"] }

[[cases.steps]]
id = "result"
uses = "read_file"
path = "{{ artifactDir }}/result.txt"
content = { contains = ["OK"], not_contains = ["FAILED"] }
```

### 把旧 PowerShell 的日志检查搬过来

旧脚本常见的是 `Test-LogContains $runLog "pattern"`。在 AutoTest 里变成三步：

```toml
[[cases.steps]]
uses = "find_file"
id = "log-file"
directory = "{{ run_dir }}"
pattern = "*.log"
sort = "modified_desc"

[[cases.steps]]
uses = "read_file"
id = "log"
path = "{{ steps.log-file.path }}"
content = { matches = ['Main loop exited after 20 frames[.]'], not_matches = ['\[ERROR\]', '\[WARNING\]'] }
```

注意 TOML 字面量字符串（单引号）不会处理反斜杠，写正则最省心；基本字符串（双引号）里反斜杠要写双份。
如果旧脚本是像素级检查，VspEngine 已把它移植为 VspChecks 的 `vsp_shot_assert`（见 2.4）；别的项目或领域需要新
“动词”时，走下面第 2 节写处理器。

迁移后 Core 里新增的内置步骤——`hash_file`、`wait_for_file`、`sleep`、`assert_number`、`assert_file`、
`log_block_assert`、`start_process` / `wait_process` / `stop_process`——以及 `find_file` 的 `include_directories`
都只需 TOML 组合；完整选项见 [`configuration.md`](configuration.md)。

## 2. 扩展程序集

入口是 `IAutoTestExtension`：

```csharp
using AutoTest.Core.Abstractions;
using AutoTest.Core.Extensions;

public sealed class MyExtension : IAutoTestExtension
{
    public string Name => "my-extension";

    public void Register(ExtensionRegistry registry)
    {
        registry.RegisterStepHandler(new WordCountStepHandler());
        registry.RegisterReportWriter("word-summary", () => new WordSummaryReportWriter());
    }
}
```

Loader 会加载 `settings.plugins` 中列出的 DLL，反射找出所有公开、非抽象、实现 `IAutoTestExtension` 的类型，
用无参构造创建并调用 `Register`。插件 DLL 的私有托管依赖（与它同目录的 `<依赖名>.dll`）会自动从该目录探测加载。
插件在默认 `AssemblyLoadContext` 中加载，当前进程生命周期内不卸载。

### 2.1 新增步骤：`WordCountStepHandler`

```csharp
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

public sealed class WordCountStepHandler : StepHandlerBase
{
    public override string Kind => "word_count";

    public override async Task<StepOutcome> ExecuteAsync(
        StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "min_words");          // 拼错选项直接报 Error

        string path = options.ResolvePath(options.GetString("path"));
        int minimum = options.GetInt("min_words", defaultValue: 1);
        if (!File.Exists(path))
            return StepOutcome.Failure("File not found.", [new CheckResult("file exists", false, path)]);

        string text = await File.ReadAllTextAsync(path, cancellationToken);
        int count = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var checks = new List<CheckResult> {
            new($"word count >= {minimum}", count >= minimum,
                count >= minimum ? null : $"Found {count} word(s)."),
        };
        var data = new Dictionary<string, object?> { ["count"] = count };
        return FromChecks($"Counted {count} word(s).", checks, data);
    }
}
```

要点：

- **`Kind`** 是 TOML 中 `uses` 的值；注册表查找忽略大小写。
- **`invocation.Options`** 的 `GetString` / `GetInt` / `GetStringList` / `GetTable` / `GetStringMap` 会自动渲染其中的模板，
  `ResolvePath` 按配置文件目录解析。未知键用 `RejectUnknown(...)` 拒绝。
- **`invocation.Context` / `StepInvocation`** 还暴露 `ResolvePath`、`Render`、`CaseArtifactDirectory` 等。
- **`StepOutcome`**：成功用 `StepOutcome.Success(summary, checks, data)`，失败用 `StepOutcome.Failure(...)`；也可以直接 `new`。
  **不要**把预期内的断言失败抛成异常（那会变成 Error / 触发不同状态）；抛异常表示真正的执行错误。
- **`FromChecks`**（来自 `StepHandlerBase`）把所有 `CheckResult.Passed` 汇总，失败时拼出 error 文本。
- **`WriteArtifact(invocation, "name.txt", content)`**（同上）写到当前用例工件目录。
- **取消**：把 `cancellationToken` 传给 `File.ReadAllTextAsync`、`HttpClient.SendAsync`、`Task.Delay` 等；忽略取消会让
  用例/步骤超时无法及时生效。`StepRunner` 会用 `WaitAsync(attemptToken)` 等待处理器并在返回后再检查一次 token，
  所以**超时后不会被记为通过**；但同步阻塞的处理器仍会拖慢取消的响应，尽量用异步 API 并传入 token。
- **长期进程**：处理器不要自己 `Process.Start` 后不管。复用 `start_process` / `wait_process` / `stop_process` 的
  `BackgroundProcess` 机制（见 `BackgroundProcessHandlers.cs`）：用 `context.AddBackgroundProcess(...)` 登记的会话会在
  `TestCaseBase` 的 `finally` 中按进程树 `Kill(entireProcessTree: true)`；或自己在 `finally` 里杀进程树。
- **进程级环境**：需要让后续子进程看到环境变量时可在处理器里 `Environment.SetEnvironmentVariable`（例如
  `vsp_enable_vulkan_validation` 设置 `VK_LAYER_PATH`）；它作用于整个 AutoTest 进程直到结束，应按步骤顺序安排。
- **数据**：`data` 的键会变成 `{{ steps.<stepId>.<key> }}`，可为字符串、数字、布尔、列表、字典；最好保持 JSON 友好，
  因为完整结果会进 `report.json`。步骤结束后无论通过还是失败都会登记数据（步骤重试只登记最后一次尝试），
  所以 `continue_on_error` 之后的步骤也能读取失败步骤的现场数据。

复用已有断言：`TextExpectation.Parse(options, "content", "content")` 会读取一个断言内联表，`Evaluate(text)` 返回
`CheckResult[]`；`find_file` 的排序、`process` 的 stdout 处理都可参考源码实现。

### 2.2 新增报告：`IReportWriter`

```csharp
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

public sealed class MyReportWriter : IReportWriter
{
    public string Name => "my-format";

    public async Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(result.RunDirectory, "report.my");
        await File.WriteAllTextAsync(path, $"passed={result.Passed} failed={result.Failed}", cancellationToken);
        return path;
    }
}
```

`Name` 是 `[settings] reporters = ["json", "my-format"]` 中写的名字，不能与内置的 `json`/`junit`/`markdown` 重复。
写文件放进 `result.RunDirectory`，返回主报告路径。若 `WriteAsync` 抛异常，`TestRunner` 会把它记录进
`result.ReportErrors`（不会吞掉测试结果），CLI 以 2 退出。每个报告器只写一次；内置 `json` 是例外——它会在
全部报告器写完后被最后刷新一次，这样 `report.json` 里的 `reportFiles` / `reportErrors` 才是完整的。

### 2.3 项目文件和加载

新建一个库项目，目标是 `net10.0`：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\AutoTest.Core\AutoTest.Core.csproj">
      <!-- Core 已由宿主提供，不要把副本放进插件输出目录 -->
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>
</Project>
```

构建之后在 TOML 里写：

```toml
[settings]
plugins = ["../../extensions/MyExtension/bin/Release/net10.0/MyExtension.dll"]
reporters = ["json", "junit", "markdown", "my-format"]
```

插件路径相对于**配置文件目录**，不支持模板变量。加载失败（文件不存在、不是有效程序集、没有扩展类型、注册冲突、
注册代码抛异常）会在运行前以 `ConfigurationException` 失败（退出码 2），不会默默跳过。

### 2.4 仓库内的可运行示例

[`extensions/AutoTest.SampleExtension`](../extensions/AutoTest.SampleExtension) 示范了三种扩展：

- `JsonAssertStepHandler`（kind `json_assert`）：读取 JSON 文件，点/下标属性（如 `packages[1].name`），可 `equals` /
  `not_equals`。
- `Sha256StepHandler`（kind `sha256`）：哈希文件，可选与 64 位十六进制小写或大写摘要比较。
- `HtmlReportWriter`（name `html`）：独立的 HTML 表格报告；与 Markdown 一样区分 CANCELED / FAILED 并列出 Not executed。

[`samples/plugin/autotest.toml`](../samples/plugin/autotest.toml) 使用这三样。先 `dotnet build AutoTest.slnx -c Release`，
再运行：

```powershell
.\autotest.cmd run samples\plugin\autotest.toml
```

[`extensions/AutoTest.VspChecks`](../extensions/AutoTest.VspChecks) 是验收计划实际加载的第二个扩展，示范了“领域检查留在
扩展、Core 只放通用步骤”的分工。它的项目只引用 `AutoTest.Core`，不引用任何 VspEngine 程序集；处理器只读游戏日志、BMP
捕获和 `.vsfo` 字节，或启动 staged 的 `HLSLCC.exe`。

| kind | 处理器 | 选项要点 |
|---|---|---|
| `vsp_shot_assert` | `ShotAssertStepHandler` | `paths` 或 `directory` + `pattern`（默认 `shot*.bmp`，仅顶层）；`expect_sky_material_replacement`；每张 5 项像素检查（2 张时再加 2 项天空替换），写 `caseDir/shot-metrics.json` |
| `vsp_game_behaviour_assert` | `GameBehaviourStepHandler` | `path`（日志）、`fixed_step_ms`（默认 `16.6667`）；26 项时钟 / 生命周期 / PlayerController / 相机数值检查 |
| `vsp_shader_verify` | `ShaderVerifyStepHandler` | 必填 `repository_root`、`run_dir`、`assets_dir`、`shader_files`；可选 `output_dir`、`scratch_dir`、`spirv_val`、`spirv_dis`；调 staged HLSLCC 编译并安装容器 |
| `vsp_container_patch` | `ContainerPatchStepHandler` | `path`、`target`；`block_binding` 用 `block_name` + `binding`，`resource_set_binding` 用 `select_set` + `set` + `new_binding`；就地改 `.vsfo` 字段 |
| `vsp_enable_vulkan_validation` | `VulkanValidationStepHandler` | `repository_root`；从 `VULKAN_SDK` / 仓库 Thirdparty / `C:\VulkanSDK\*` 找 `VkLayer_khronos_validation.json` 并设置 `VK_LAYER_PATH`；找不到时成功返回 `enabled=false` |

[`autotest.toml`](../autotest.toml) 用 `plugins = ["extensions/AutoTest.VspChecks/bin/Release/net10.0/AutoTest.VspChecks.dll"]`
加载它（所以 `validate` 前要先构建整个解决方案）。着色器夹具在 [`assets/vsp-shader-tests`](../assets/vsp-shader-tests)；
`tests/AutoTest.Tests/VspChecksTests.cs` 用合成 BMP / 日志 / 容器覆盖这 5 个处理器（需要先构建 VspChecks 的 Release DLL）。
以后新增 VspEngine 专用检查时，优先加在 VspChecks 里，而不是往 Core 里加入 VspEngine 概念。

## 3. 嵌入 API

`AutoTest.Core` 的公开 API 不依赖 CLI。最小宿主：

```csharp
using AutoTest.Core.Abstractions;
using AutoTest.Core.Configuration;
using AutoTest.Core.Extensions;
using AutoTest.Core.Reporting;
using AutoTest.Core.Runtime;

TestPlan plan = PlanLoader.LoadFile("autotest.toml");
ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
PluginLoader.LoadForPlan(plan, registry);
PlanValidator.Validate(plan, registry);

SelectedPlan selected = TestSelector.Select(plan, new TestSelectionRequest { Stages = ["smoke"] });
IReportWriter[] writers = plan.Settings.Reporters.Select(registry.CreateReportWriter).ToArray();
var runner = new TestRunner(
    new TestCaseFactory(new StepRunner(registry)),
    [new ConsoleEventListener(Console.Out, color: false)],
    writers);

TestRunResult result = await runner.RunAsync(
    plan,
    selected,
    new TestRunRequest(
        ArtifactsRoot: Path.GetFullPath("artifacts"),
        RunId: DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"),
        VariableOverrides: new Dictionary<string, string> { ["configuration"] = "Debug" }));

return result.ReportErrors.Count > 0 ? 2 : result.ExitCode;
```

（`RunId` 必须是安全的目录名；上面的时间戳在重复运行时需自行加随机后缀/检查存在性，CLI 已这样做。）

### 替换用例工厂

想用 C# 写复杂用例，可以继承 `TestCaseBase`，复用它的重试、超时和异常映射：

```csharp
public sealed class InlineCase : TestCaseBase
{
    public InlineCase(TestCaseDefinition definition) : base(definition) { }
    public override string Kind => "inline";

    protected override Task<CaseAttemptOutcome> ExecuteAttemptAsync(
        TestExecutionContext context, CancellationToken cancellationToken)
    {
        var checks = new List<CheckResult> { new("always true", true) };
        return Task.FromResult(new CaseAttemptOutcome(TestStatus.Passed, [], null));
    }
}

public sealed class MyFactory : ITestCaseFactory
{
    public ITestCase Create(TestCaseDefinition definition) => new InlineCase(definition);
}
```

然后 `new TestRunner(new MyFactory(), ...)`。`TestCaseDefinition` 本身仍是 TOML 定义；需要额外数据可从
`definition.Steps` 的 `Options` 取（或自行维护映射）。`ITestCase` 接口只需 `Definition`、`Kind`、
`ExecuteAsync(TestExecutionContext, CancellationToken)`；不继承 `TestCaseBase` 的实现要自己处理超时/重试/结果计时。

### 观察运行事件

实现 `ITestEventListener`：`OnRunStartedAsync(RunStartedInfo, ...)`、`OnCaseStartedAsync(CaseStartedInfo, ...)`、
`OnCaseFinishedAsync(CaseFinishedInfo, ...)`、`OnRunFinishedAsync(TestRunResult, ...)`。监听器拿到的信息可读不可改结果；
`ConsoleEventListener` 就是内置实现。事件回调按顺序 `await`，抛异常会中断运行，所以观察者应自己隔离失败。

### 更多可替换点

- `IStepHandlerRegistry`：StepRunner 构造参数；可以不用 `ExtensionRegistry`，自己实现按 kind 查找。
- `IStepRunner`：`StepTestCase` 构造参数；可加步骤级并发、分布式转发等，不改 `TestCaseBase`。
- `TestSelector.Select` 的 `TestSelectionRequest`：直接传标签/模式/环节组合。
- `StepHandlerBase` / `TextExpectation` 是公开类型，插件可直接复用，不必重新实现文本断言或检查汇总。

## 约束清单

- 处理器不要修改被测源码；需要 fixture 就写到 `context.CaseArtifactDirectory` 或 `{{ artifactDir }}`。
- 处理器不要启动无法被取消的外部进程；短进程复用 `process` 步骤的思路（`WaitForExitAsync(token)` + 杀进程树），
  长期进程用 `start_process` / `wait_process` / `stop_process` 或 `BackgroundProcess` 机制登记，确保用例结束时会被清理。
- 不在处理器里调用 `Environment.Exit`；不要吞掉 `OperationCanceledException`。
- 插件不要随输出复制 `AutoTest.Core.dll`（用上面的 `<Private>false</Private>` / `ExcludeAssets`），否则类型身份可能不一致。
- 一切都按单线程顺序执行：静态可变状态只对当前运行安全；若将来加入并行，处理器应避免进程级共享状态。
