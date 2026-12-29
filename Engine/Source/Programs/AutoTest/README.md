# AutoTest

`AutoTest` 是 VspEngine 仓库里的**外部自动化测试工具**：用 C#（.NET 10）实现的独立控制台程序，
以 TOML 描述测试环节（stage）、测试用例（case）和步骤（step），通过启动外部进程、检查文件/日志/HTTP
响应来判定结果。它**不引用、不加载被测项目的任何程序集，也不需要在被测项目里埋点**；被测程序对它来说
始终是黑盒。

从 `Engine/Tools/Acceptance` 的旧 PowerShell 验收脚本迁移到 AutoTest **已完成**（对应当前 v2.1.1 产品状态）。
旧脚本（`Engine/Tools/Acceptance/*.ps1`、`Engine/Tools/Build/VerifyVisualStudioBuild.ps1`、
`Engine/Tools/Build/VerifyInteropSurface.ps1`）已经**删除**：AutoTest 是当前唯一的构建/暂存与验收验证入口，
不再保留旧脚本，也不要再新增独立的 PowerShell 验证脚本。随附的 [`autotest.toml`](autotest.toml) 现在声明
**10 个环节、25 个用例、139 个步骤**：默认只启用 `native`、`smoke`、`vspcore`、`vspengine`、`assembly`
5 个环节（8 个用例）；`--all` 选中全部 10 个环节（25 个用例，包括默认禁用的 `editor`、`hlslcc`、`buildtool`、
`render-pipeline`、`build`）。VspEngine 专用的黑盒步骤放在独立扩展 `extensions/AutoTest.VspChecks`，
通过 `settings.plugins` 加载；Core 本身不含任何 VspEngine 类型。

> 旧断言为何有的不能逐条移植、当前仍有哪些覆盖缺口，见 [`docs/migration.md`](docs/migration.md)。

## 特性

- **环节可选，`--all` 全量**：`[[stages]]` 可设 `enabled = false`，默认只跑启用的环节；`--stage` / `--case`
  可显式点选，`--all` 选中每一个已声明的环节（含禁用环节）。顺序永远是计划声明顺序。
- **全部由 TOML 配置**：测试项目、阶段、用例、步骤、变量、重试、超时、日志匹配和报告列表都在配置中。
- **零第三方依赖**：自带 TOML 1.0 常用子集解析器，不依赖 NuGet；只使用 .NET BCL。
- **18 个内置步骤**：`process`、`read_file`、`write_file`、`copy_file`、`delete_path`、`make_directory`、
  `find_file`、`assert`、`http`，以及本次迁移新增的 `hash_file`、`wait_for_file`、`sleep`、`assert_number`、
  `assert_file`、`log_block_assert`、`start_process`、`wait_process`、`stop_process`。加上 VspChecks 的 8 个步骤，
  当前注册 26 种 kind；`autotest.toml` 用到其中 23 种（15 个内置 + 8 个 VspChecks），未用 `http`、`log_block_assert`、
  `stop_process`。
- **后台进程组合**：`start_process` 启动长期外部进程，`wait_for_file` / `sleep` 等待或轮询，`wait_process`
  收退出码与 stdout/stderr，`stop_process` 收尾；每次用例尝试结束后自动终止仍在运行的进程树。
- **进程黑盒**：支持 stdout/stderr 捕获、退出码、环境变量、stdin、工作目录、逐步骤/逐用例超时与重试。
- **好用的报告**：实时彩色控制台、`report.json`、`junit.xml`、`report.md`，每次运行独立工件目录，
  并保存每个进程步骤的 stdout/stderr 和每条用例的目录。
- **面向扩展**：`ITestStepHandler`、`IReportWriter`、`ITestEventListener`、`ITestCase` 等接口；
  `IAutoTestExtension` + `settings.plugins` 可在配置中动态加载扩展程序集。仓库内已有两个扩展：
  `AutoTest.SampleExtension`（演示用）与 `AutoTest.VspChecks`（VspEngine 验收专用）。
- **VspEngine 验收计划**：10 个环节 / 25 个用例 / 139 个步骤覆盖原生自测、游戏冒烟、运行期日志、渲染与像素、
  输入调度、编辑器、着色器验证、BuildTool、热切换管线、托管构建，以及完整构建/暂存/互操作面/冒烟验证（`build`）；
  `--all` 一次全跑。
- **自身的自动化测试**：102 项自测覆盖 TOML、加载校验、筛选、模板、内置与新增步骤、`--all`、重试/超时/取消、
  报告、插件和 VspChecks 的处理逻辑（含新增的 `vsp_msbuild`、`vsp_staged_run_dir_assert`、`vsp_interop_surface_assert`）。

## 快速开始

要求：Windows（VspEngine 的要求）、.NET 10 SDK 或可构建 `net10.0` 的更新 SDK。

```powershell
cd Engine\Source\Programs\AutoTest
dotnet run --project ../BuildTool/BuildTool.csproj -c Release -- compile --root ../../../.. --config Release --target AutoTest.slnx
.\autotest.cmd validate -c autotest.toml
.\autotest.cmd run -c autotest.toml          # 默认 5 环节 / 8 用例的快速门禁（不构建）
.\autotest.cmd run -c autotest.toml --stage build    # 构建/暂存/互操作面/冒烟门禁（10 用例）
.\autotest.cmd run -c autotest.toml --all    # 全部 10 环节 / 25 用例（含编辑器、HLSLCC、BuildTool、渲染管线、构建）
```

`dotnet run --project ../BuildTool/BuildTool.csproj -c Release -- compile --root ../../../.. --config Release --target AutoTest.slnx` 会同时构建 Core、CLI、两个扩展和自测；`autotest.toml` 通过
`settings.plugins` 引用 `extensions/AutoTest.VspChecks/bin/Release/net10.0/AutoTest.VspChecks.dll`，
所以 `validate` 之前要先构建。`autotest.cmd` / `autotest.ps1` 是便捷入口：已构建时直接运行 Release 的
`autotest.exe`，否则退回 `dotnet run`。也可以在仓库根目录执行：

```powershell
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage build
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --all
```

`autotest.toml` 的 `repo_root` 为 `{{ configDir }}/../../../..`，从计划文件自身的位置解析仓库根目录（旧版把
`Engine` 当仓库根的问题已修复），因此从仓库根目录运行时**不需要** `-D repo_root=...`，也不存在旧的
`Source\Program\AutoTest` 路径。`-D configuration=Release` 可切换所选配置（默认 `Debug`）；`-D memory_backend=Portable`（默认 `TbbMalloc`）会把 `-p:VspMemoryBackend=Portable` 传给所有 `vsp_msbuild` 用例，并让 `build.stage-artifacts` 不再要求 tbbmalloc DLL（默认仍为 tbbmalloc 后端，见项目根 README 的 Allocator memory backend 小节）。

先看会选中什么而不执行（不建工件目录）：

```powershell
.\autotest.cmd run -c autotest.toml --dry-run --all
.\autotest.cmd list -c autotest.toml --all
```

`--all` 会运行 `build` 环节；它通过 `vsp_msbuild` 直接调用 MSBuild（构建 `VspEngine.slnx` 与六个托管项目），
不再调用 `dotnet` CLI。这需要正常的 MSBuild 环境；在拦掉 MSBuild 子进程（例如禁止子进程使用命名管道）的受限
沙箱里 `build` 仍会失败，这是沙箱限制而不是 AutoTest 的问题，详见 [`docs/migration.md`](docs/migration.md) 的
构建说明。本次迁移在受限沙箱里用 `vsp_msbuild` 跑通了完整的 `--stage build`（10/10，约 35s）。

不带筛选参数运行一个入门计划（只用工件目录和 dotnet CLI）：

```powershell
.\autotest.cmd run samples\basic\autotest.toml
.\autotest.cmd run samples\basic\autotest.toml --stage optional   # 显式启用禁用环节
.\autotest.cmd run samples\basic\autotest.toml --all             # 所有环节，含禁用环节
```

扩展插件演示（先确保已经 Release 构建整个解决方案）：

```powershell
.\autotest.cmd run samples\plugin\autotest.toml
```

## 目录

| 路径 | 内容 |
|---|---|
| [`AutoTest.slnx`](AutoTest.slnx) | 核心库、CLI、示例扩展、VspChecks 扩展、自测的解决方案 |
| [`src/AutoTest.Core`](src/AutoTest.Core) | 解析、模型、选择、执行、步骤、报告、插件 API（不引用 VspEngine） |
| [`src/AutoTest.Cli`](src/AutoTest.Cli) | `autotest` 命令行入口（含 `--all`） |
| [`extensions/AutoTest.SampleExtension`](extensions/AutoTest.SampleExtension) | 示例插件：`json_assert`、`sha256`、`html` 报告 |
| [`extensions/AutoTest.VspChecks`](extensions/AutoTest.VspChecks) | VspEngine 专用黑盒步骤：`vsp_shot_assert`、`vsp_game_behaviour_assert`、`vsp_shader_verify`、`vsp_container_patch`、`vsp_enable_vulkan_validation`、`vsp_msbuild`、`vsp_staged_run_dir_assert`、`vsp_interop_surface_assert` |
| [`assets/vsp-shader-tests`](assets/vsp-shader-tests) | `vsp_shader_verify` 使用的着色器夹具（`.vsf` / `.hlsl`：include、显式绑定、多 pass、循环、用户块等） |
| [`tests/AutoTest.Tests`](tests/AutoTest.Tests) | 不依赖测试框架的可执行自测，102 项 |
| [`autotest.toml`](autotest.toml) | VspEngine 外部验收计划：10 环节 / 25 用例 / 139 步骤 |
| [`samples/basic/autotest.toml`](samples/basic/autotest.toml) | 自包含示例：文件、模板、进程、可选环节 |
| [`samples/plugin/autotest.toml`](samples/plugin/autotest.toml) | 插件示例计划及 JSON / 二进制夹具 |
| [`docs/configuration.md`](docs/configuration.md) | TOML 配置与全部内置步骤参考 |
| [`docs/architecture.md`](docs/architecture.md) | 架构：接口、继承、组合、扩展点、VspChecks 的位置 |
| [`docs/extending.md`](docs/extending.md) | 扩展编写和嵌入 API 指南（含 VspChecks 实例） |
| [`docs/migration.md`](docs/migration.md) | Acceptance → AutoTest 的逐项对照、已移除/未移植的旧断言与剩余缺口 |

## 配置长什么样

一个最小计划只需要 `[[cases]]`：没有声明 `[[stages]]` 时会自动得到 `default` 环节。

```toml
name = "My external tests"

[settings]
artifacts = "artifacts"
default_timeout = "60s"
reporters = ["json", "junit", "markdown"]

[variables]
repo_root = "{{ configDir }}/../.."
run_dir = "{{ repo_root }}/Binaries/Debug"

[[stages]]
id = "smoke"
title = "Game smoke"
enabled = true

[[stages]]
id = "nightly"
title = "Slow nightly checks"
enabled = false          # 默认不跑；--stage nightly 或 --all 可选中

[[cases]]
id = "game.boot"
stage = "smoke"
timeout = "90s"

[[cases.steps]]
id = "launch"
uses = "process"
command = "{{ run_dir }}/Launch_Game.exe"
args = ["--silent", "--frames=20", "--fixed-delta-time=16.6667", "--no-cursor-lock"]
working_directory = "{{ run_dir }}"

[[cases.steps]]
id = "log-file"
uses = "find_file"
directory = "{{ run_dir }}"
pattern = "*.log"
sort = "modified_desc"

[[cases.steps]]
id = "log"
uses = "read_file"
path = "{{ steps.log-file.path }}"
content = { matches = ['Main loop exited after 20 frames[.]'], not_matches = ['\[ERROR\]', '\[WARNING\]'] }
```

要点：

- `enabled = false` 的环节默认不运行；`--stage nightly` 或 `--all` 会选中它。`--all` 只启用环节，
  用例级 `enabled = false` 仍需 `--case` 显式点名。
- 步骤用 `id` 被后续步骤引用：`{{ steps.log-file.path }}`；`find_file` 产生 `path`、`count`、`paths` 等数据。
- `stage` 不是必需字段：不写 `stage` 的用例进入 `default` 环节；不写 `id` 的步骤自动命名为 `step-1`、`step-2`…
- 路径选项以**配置文件所在目录**为基准解析，不随调用者的当前目录变化；`command` 里的裸可执行文件名先查
  `working_directory`，再查 `PATH`。
- 配置键名拼错、引用不存在的环节、重复 id、未知处理器都会在运行前报错（退出码 2）。用例 id 同时是工件目录名：
  Windows 保留设备名（`NUL`、`COM1` 等，含 `NUL.txt` 形式）和尾随点（`a.`，会与 `a` 共用目录）在加载时被拒绝。

完整字段、持续时间语法、所有步骤（含 9 个新增内置步骤）的选项和文本匹配语义见
[`docs/configuration.md`](docs/configuration.md)。

## 选择与命令行

```text
autotest run      [config.toml] [筛选/运行选项]
autotest list     [config.toml] [筛选选项]
autotest validate [config.toml]
autotest help | version
```

| 选项 | 含义 |
|---|---|
| `-c, --config <path>` | 计划文件；不写时读当前目录的 `autotest.toml` |
| `-s, --stage <id>` | 只运行指定环节，可重复；**显式点名会越过 `enabled = false`** |
| `--all` | 选中**所有已声明环节**（包括 `enabled = false` 的）；等价于把每个环节都写进 `--stage` |
| `--skip-stage <id>` | 去掉某环节，可重复（可与 `--all` 连用） |
| `--case <glob>` | 只运行匹配的用例（`用例 id` 或 `环节/用例`），可重复；显式点名可启用禁用的用例 |
| `--exclude <glob>` | 排除匹配的用例 |
| `--tag <tag>` | 用例必须带此标签，可重复（同时满足所有标签） |
| `--skip-tag <tag>` | 排除带此标签的用例 |
| `-D, --set <KEY=VALUE>` | 覆盖 `[variables]` 中的变量，可重复；值按字面量使用 |
| `--artifacts <dir>` | 覆盖 `settings.artifacts`（相对调用者当前目录） |
| `--dry-run` | 只解析选择并打印计划，不执行、不建工件目录 |
| `--no-color` | 关闭 ANSI 颜色 |

规则：

1. 不传选择器时，只执行“环节启用且用例启用”的用例。
2. `--all` 把每个已声明环节都当作显式 `--stage`：所以禁用的环节也会跑，当前 `autotest.toml` 即 10 环节 / 25 用例。
   它只启用**环节**；用例级 `enabled = false` 仍要 `--case` 点名。`--all` 可与 `--skip-stage`、`--case`、
   `--exclude`、`--tag`、`--skip-tag` 组合（仍是 AND 关系）；`--all` 仅对 `run` / `list` 有效，
   `validate` 不接受选择参数（`validate --all` 退出码 2）。
3. 顺序永远是计划声明顺序，`--stage more --stage fast` 不会改变执行顺序；`--all` 也按声明顺序；同一 stage 内保持用例声明顺序。
4. 筛选按 AND 组合：环节、用例模式、必需标签、排除标签、排除用例全部满足才执行。
5. 选择结果为空会给出明确错误（退出码 2），不会假绿。
6. `settings.fail_fast = true` 时，首个非通过用例后停止；后续未执行用例会列入报告的 Not executed，
   并在 `junit.xml` 中输出为 `<testcase><skipped .../></testcase>`。
7. `--stage` 显式点名的环节里，仍只跑启用的用例，除非进一步用 `--case` 点选具体用例。

退出码：`0` 全部通过；`1` 至少一个用例未通过；`2` 用法/配置/报告写入错误；`3` 意外内部错误；
`130` 被 Ctrl+C 取消。

## 内置步骤速览

| `uses` | 作用 | 关键选项 |
|---|---|---|
| `process` | 启动外部程序，捕获 stdout/stderr，检查退出码和输出 | `command`, `args`, `working_directory`, `env`, `stdin`, `expected_exit_codes`, `stdout`, `stderr`, `encoding` |
| `read_file` | 读取文本并匹配内容 | `path`, `required`, `content` |
| `write_file` | 写 UTF-8 文本工件 | `path`, `content`, `overwrite`, `create_directory` |
| `copy_file` | 复制文件 | `source`, `destination`, `overwrite` |
| `delete_path` | 删除测试产生的文件/目录 | `path`, `recursive`, `missing_ok` |
| `make_directory` | 创建目录 | `path` |
| `find_file` | 按 glob 找文件（可选目录）并排序（默认最新修改优先） | `directory`, `pattern`, `recursive`, `include_directories`, `sort`, `required` |
| `assert` | 对模板渲染后的值应用文本断言 | `actual`, `label`, `expect` |
| `http` | 对外部 HTTP 服务发请求并检查状态/正文 | `url`, `method`, `headers`, `body`, `expected_status`, `response` |
| `hash_file` | 计算文件 SHA-256（小写 hex）与字节数，可选比对期望值 | `path`, `equals` |
| `wait_for_file` | 轮询等待文件出现、达到最小大小并稳定（受步骤 timeout 约束） | `path`, `minimum_size_bytes`, `stable_ms`, `poll_interval_ms` |
| `sleep` | 等待指定毫秒数（不启动进程） | `milliseconds` 或 `duration`（如 `"550ms"` / `"1.5s"`） |
| `assert_number` | 把模板渲染出的数字与阈值比较，可容差、多条件 | `actual`, `label`, `tolerance`, `equals` / `not_equals` / `greater_than` / `greater_or_equal` / `less_than` / `less_or_equal` |
| `assert_file` | 断言一个或多个文件存在，可选最小字节数 | `path` / `paths`, `min_size_bytes` |
| `log_block_assert` | 断言含 marker 的报告块以对应 summary 结束（旧 `Test-SuiteReport` 的迁移） | `path`, `markers`, `summaries`, `labels` |
| `start_process` | 启动长期后台进程，留给后续步骤驱动 | `session`, `command`, `args`, `working_directory`, `env` |
| `wait_process` | 等待 `start_process` 的进程退出并检查退出码/stdout/stderr | `session`, `expected_exit_codes`, `stdout`, `stderr` |
| `stop_process` | 终止仍在运行的后台进程（没启动过则成功空操作） | `session` |

文本断言表（用于 `stdout`、`stderr`、`content`、`expect`、`response`）：`contains`、`not_contains`、
`matches`、`not_matches`、`equals`、`not_equals`。`matches` 是 .NET 正则（`CultureInvariant`、2 秒超时）；
可写内联 `(?m)` 等内联选项。每次检查都会记录，不会在第一条断言失败时丢掉其余断言结果。

`process` 的 stdout/stderr/stdin 默认按 UTF-8 编解码。Windows 上 `cmd.exe` 等本地工具常按控制台代码页
（例如中文系统 GBK/936）输出；这时给该步骤加 `encoding = "gbk"`（或 `"936"`、`"ansi"`、`"oem"`）即可正确解码。
默认保持 UTF-8，不会悄悄猜测编码。

后台进程的 `session` 名称默认 `default`，在**一次用例尝试内**唯一；`wait_process` 必须能找到同名会话，
`stop_process` 对未启动的会话是成功空操作。用例尝试结束后（无论通过、失败、超时还是取消）仍在运行的后台进程树
会被终止。`wait_for_file` 与 `sleep` 都受步骤 `timeout`/取消约束。

失败语义：步骤默认失败后停止本用例的后续步骤；`continue_on_error = true` 可继续收集失败。重试可放在步骤
（`retries`）或用例（`retries`，整条用例重跑并清空上一次捕获的数据）。超时对应 `Timeout`/`TimedOut` 状态，
配置/断言外异常对应 `Error`，不会与普通断言失败混淆。步骤结束后无论通过还是失败，其数据都会登记到
`steps.<id>.*`（步骤重试只登记最后一次尝试的数据）；所以 `continue_on_error` 之后可以读取失败步骤的 `stdout` 等数据。
用例超时或取消时，报告仍保留已完成的步骤和被打断的步骤（分别标为 Timeout / Canceled），而不是清空步骤列表。

## 随附的 VspEngine 验收计划

[`autotest.toml`](autotest.toml) 是默认计划，变量 `configuration` 默认 `Debug`。`validate` 的结果：

```text
stages     10 (5 enabled by default)
cases      25 (8 enabled by default)
steps      139
handlers   assert, assert_file, assert_number, copy_file, delete_path, find_file, hash_file, http,
           log_block_assert, make_directory, process, read_file, sleep, start_process, stop_process,
           vsp_container_patch, vsp_enable_vulkan_validation, vsp_game_behaviour_assert,
           vsp_interop_surface_assert, vsp_msbuild, vsp_shader_verify, vsp_shot_assert,
           vsp_staged_run_dir_assert, wait_for_file, wait_process, write_file
reporters  json, junit, markdown
```

| 环节 | 默认 | 用例数 | 内容 |
|---|---|---|---|
| `native` | 启用 | 1 | 运行 `Engine/Binaries/<Configuration>/VspEngine.Tests.exe`：`TOTAL FAILED CHECKS: 0`、10 个原生套件标题（Resource 14、ShaderBindings 7、ShadowMatrices 6、RhiHandles 18、BridgeProtocol 17、WindowEvents 8、DirectionalLight 12、ShaderLibrary 11、SceneSlot 18、PhysicsWorld 8，共 119 项）、8 条去重后的摘要正则（`18 of 18` 与 `8 of 8` 各覆盖两个套件，套件归属由 `===` 标题钉住）、无 `[FAIL]` |
| `smoke` | 启用 | 1 | 外部启动 `Launch_Game.exe` 20 个固定步长帧（`--silent --frames=20 --fixed-delta-time=16.6667 --no-cursor-lock`），找到最新 `.log` 并断言：固定帧时钟、Vulkan/Swapchain/Renderer 就绪、物理自测、UI shader、第 20 帧正常退出，且日志无 ERROR/WARNING/FATAL |
| `vspcore` | 启用 | 1 | 90 帧游戏运行：平台/渲染 bring-up、物理、Mesh 自测、locale、UI/Shader 加载、退出；另断言 `Locales/en-US.yaml` 与 `zh-CN.yaml` 已 staged。旧启动日志里的原生自测已移到 `native`（托管套件不在此列） |
| `vspengine` | 启用 | 1 | 120 帧游戏运行并拍两张 1280x720 捕获：引擎日志（shader、sky、UI、3D pipeline、Bloom、offscreen target、render batcher、退出）；`vsp_shot_assert` 对两张 `shot*.bmp` 各做 5 项像素检查（共 10 项；天空材质替换检查只在 `assembly`） |
| `assembly` | 启用 | 4 | `assembly.full-run`（640 帧：按键/鼠标/resize 调度、10 张捕获；10 张都做存在/非空断言，7 张 `shot*.bmp` 的 37 项像素检查含天空材质替换；`vsp_game_behaviour_assert` 26 项数值/状态重算）；两个 `assembly.tamper-*`（改坏容器后应被拒绝，再恢复并核对 SHA-256）；`assembly.cursor-lock`（不传 `--no-cursor-lock`，验证锁定与释放） |
| `editor` | 禁用 | 2 | `editor.main`（180 帧、F5/F6 播放控制、窗口/chrome/层级（含 inspector / project 计数）/资产类型/重建 shader）；`editor.scene-roundtrip`（F2 保存场景后再次启动读回）。**不**再断言编辑器里的 VspTests 套件（产品已不再加载） |
| `hlslcc` | 禁用 | 1 | `hlslcc.verify`：`vsp_shader_verify` 用已 staged 的 `HLSLCC.exe` 验证 9 个游戏/引擎 shader 的编译、反射、manifest、容器、变体、`assets/vsp-shader-tests` 夹具、SPIR-V 校验与 multiview probe，并把新容器安装进运行树 |
| `buildtool` | 禁用 | 3 | `buildtool.shader-build`（shader-only 编译与缺源拒绝）、`buildtool.pipeline-shaders`（失败批次隔离、容器不变、不残留 scratch、重名拒绝）、`buildtool.pipeline-project`（`all --dry-run`、失败构建、幂等 import、pack 失败回滚） |
| `render-pipeline` | 禁用 | 1 | `render-pipeline.live-switch`：`start_process` 启动 2400 帧游戏，`wait_for_file` 等首帧，`sleep` 等切换，写 `Active.txt` / 无效 `Probe-AutoTest.yaml`，`wait_process` 收尾，最后恢复 `Active.txt` 并清理探针与捕获 |
| `build` | 禁用 | 10 | 构建/暂存/互操作面/冒烟验证（替代已删除的 `VerifyVisualStudioBuild.ps1` 全流程）：`build.solution` 用 `vsp_msbuild` 以 `-restore -m:1` 构建 `VspEngine.slnx`（所选配置，默认 Debug）；`build.game`、`build.editor`、`build.tests`、`build.engine`、`build.engine-ui`、`build.engine-profiler` 也用 `vsp_msbuild` 构建六个托管项目（不再调用 `dotnet` CLI）；`build.stage-artifacts`（`vsp_staged_run_dir_assert`）断言所需 staged 产物齐全且无残留 `lib/`；`build.interop-surface`（`vsp_interop_surface_assert`）双向按名称+参数个数核对 native `CSHARP_EXPORT` 与托管 P/Invoke；`build.verify-smoke` 启动 120 帧 `Launch_Game.exe` 并断言日志无 ERROR/WARNING/FATAL。**需要正常的 MSBuild 环境** |

`build.verify-smoke` 带 `debug-only` 标签：`--silent`、`--frames`、`--fixed-delta-time`、`--no-cursor-lock` 这类 Launch 自动化开关只在 Debug
构建解析（`Application.cpp` 的 `#if VSP_ENGINE_DEBUG`）。默认 Debug 的 `--stage build` 是完整门禁；Release 要用
`--stage build --exclude build.verify-smoke`（或 `--skip-tag debug-only`）并带 `-D configuration=Release`。

10 个用例（`smoke.game-boot`、`vspcore.boot`、`vspengine.render`、`assembly` 的 4 个、`editor` 的 2 个，以及 `build.verify-smoke`）在启动
外部进程前先跑 `vsp_enable_vulkan_validation`：它从 `VULKAN_SDK`、`Engine/Source/Thirdparty/Vulkan/Bin`、`C:\VulkanSDK\*` 中找
`VkLayer_khronos_validation.json`，把目录设进 `VK_LAYER_PATH`（找不到时记录 `enabled=false` 并继续），从而恢复旧
`Enable-VulkanValidationWhenAvailable` 的验证层覆盖。只有 `render-pipeline.live-switch` 未插入该步骤；
`editor` 的日志断言也重新检查 `[VulkanValidation]` 的 ERROR/WARNING 行。

```powershell
# 以下命令都在仓库根目录执行；repo_root 从 autotest.toml 的位置解析，不需要 -D repo_root=...

# 默认快速门禁：5 环节 / 8 用例（native、smoke、vspcore、vspengine、assembly）；不构建
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml

# 构建/暂存/互操作面/冒烟门禁：build 环节 10 个用例（build.solution 起）
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage build

# 全量：10 环节 / 25 用例，包含所有默认禁用的环节（按声明顺序跑）
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --all

# 没有 MSBuild 构建环境时跳过 build；其余 9 个禁用/启用环节照跑
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --all --skip-stage build

# 单独启用某个可选环节或用例
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage editor
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage hlslcc
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage buildtool
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage render-pipeline
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage build
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --case build.solution
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --case build.game
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml --stage native --stage assembly
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml -D configuration=Release --stage native
Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine\Source\Programs\AutoTest\autotest.toml -D configuration=Release --stage build --exclude build.verify-smoke
```

每次运行写到 `artifacts/runs/<UTC 时间>-<短 id>/`：`report.json`、`junit.xml`、`report.md`；
`cases/<caseId>/<stepId>.stdout.log` / `.stderr.log` 保存进程（含 `wait_process`）步骤的输出。
`vsp_shot_assert` 还会在 `cases/<caseId>/shot-metrics.json` 写出像素指标；`hlslcc.verify` 的变体在运行根目录的
`shader-variants/`；`vsp_msbuild`、`vsp_staged_run_dir_assert`、`vsp_interop_surface_assert` 在 `cases/<caseId>/` 下写出
`<stepId>.msbuild.log` / `<stepId>.staged-run-dir.txt` / `<stepId>.interop-surface.txt`（`build` 不再创建 `tmp/` 目录）。
游戏/编辑器日志由程序自己写在 `Engine/Binaries/<Configuration>/`，计划用 `find_file` 找到最新一个再 `read_file` 匹配。

注意可选环节并非全部只读：`hlslcc` 会把刷新后的 `.vsfo` 装进运行树；`editor.scene-roundtrip` 会让编辑器保存
`Assets/Scenes/Demo.assets`；`assembly.tamper-*` 与 `render-pipeline` 会临时改写运行树文件。这些恢复/清理是普通的
`continue_on_error` 步骤，不是 `finally`：**正常完成时**会恢复或删除，但用例超时/取消时可能来不及执行而残留
（旧 PowerShell 脚本用 `try/finally`）。需要干净运行树时请留意，必要时手工恢复被改写的文件。

### 旧断言与当前缺口

v2.1.1 的产品变化使一部分旧断言不能按原样移植：运行期启动日志不再打印原生自测摘要，原生自测现在由
`VspEngine.Tests.exe` 输出，由 `native` 断言；不再打印 RenderGraph / IMGUI / offscreen / multiview /
bindless-capacity 的运行期 PASS 行。**托管自测不在 `VspEngine.Tests.exe` 里**：IMGUI（43/43 与拒绝 5/5）和编辑器
各套件在 `VspTests.RegisteredTests` 中注册（13 个套件），但 `VspTests.dll` 是库、没有宿主，`TestHost.RunAll()`
虽有定义却无调用方；offscreen（44/44）与 multiview 两个套件连 `RegisteredTests` 都没注册（孤立套件），即使有宿主
也不会运行（`OffscreenRenderingTests` / `MultiviewRenderingTests` 编译进 `VspTests.dll` 但没在 `RegisteredTests.RegisterAll()`
里，未来即使有 `TestHost.RunAll()` 宿主也不会跑它们）。编辑器不再加载 VspTests 套件。旧脚本会设置 `VK_LAYER_PATH`
让 Debug 构建的 Vulkan validation layer 可见，新计划通过 `vsp_enable_vulkan_validation` 步骤在 10 个用例
（9 个 game/editor 用例加 `build.verify-smoke`）启动前恢复了这一点（仅 `render-pipeline.live-switch` 除外）。`Resource/engine.yaml` 与 `Engine/Resources/hlslcc.yaml` 已移除，原本基于它们的强制 bindless 容量与
`hlslcc.yaml` 校验不再存在。新计划改为断言当前产品真实可观察的行为。完整对照、未覆盖清单（含托管套件这一最大
缺口）见 [`docs/migration.md`](docs/migration.md)。

旧 `VerifyVisualStudioBuild.ps1` / `VerifyInteropSurface.ps1` 的构建、staged 产物、互操作面与 120 帧冒烟断言没有丢：它们由已删除脚本移植为 `build` 环节的 `build.solution`、`build.stage-artifacts`、`build.interop-surface`、`build.verify-smoke`（`vsp_msbuild` / `vsp_staged_run_dir_assert` / `vsp_interop_surface_assert`）；旧脚本本身已从仓库删除。

## 架构一页纸

```text
TOML ──PlanLoader──▶ TestPlan ──TestSelector──▶ SelectedPlan
                                              │
                        TestRunner ◀──────────┘
                          ├─ ITestCaseFactory → StepTestCase : TestCaseBase : ITestCase
                          │                        └─ StepRunner → ITestStepHandler (registry)
                          ├─ ITestEventListener → ConsoleEventListener / 自定义观察者
                          └─ IReportWriter[] → Json / JUnit / Markdown / 插件报告
```

- **接口**定义不同职责：`ITestStepHandler`（步骤）、`IReportWriter`（报告）、`ITestEventListener`（实时观察）、
  `ITestCase` / `ITestCaseFactory`（用例）、`IStepRunner`、`IAutoTestExtension`（插件入口）。
- **继承**承载模板流程：`TestCaseBase` 负责超时、重试、异常映射和结果组装，子类只实现一次尝试；
  `StepHandlerBase` 提供检查聚合/工件写出，内置步骤从它继承。
- **组合**承载可变行为：`StepTestCase` 组合 `IStepRunner`；`StepRunner` 组合步骤注册表；`TextExpectation` 被
  `process`、`read_file`、`assert`、`http`、`wait_process` 复用；`TestRunner` 组合工厂、监听器和报告器；
  `assert` 步骤还能组合前一步的数据；后台进程会话由 `TestExecutionContext` 持有并在尝试结束时清理。
- **扩展不需要改核心**：新步骤实现 `ITestStepHandler`（推荐继承 `StepHandlerBase`），在新程序集里实现
  `IAutoTestExtension.Register`，然后把 DLL 写进 `settings.plugins`。VspEngine 专用的 8 个步骤正是这样放进
  `extensions/AutoTest.VspChecks` 的；Core 与 CLI 不引用 VspEngine 程序集。详见 [`docs/extending.md`](docs/extending.md)。

更完整的执行流程、状态、不变量和设计取舍见 [`docs/architecture.md`](docs/architecture.md)。

## 构建与自测

```powershell
cd Engine\Source\Programs\AutoTest
dotnet run --project ../BuildTool/BuildTool.csproj -c Release -- compile --root ../../../.. --config Release --target AutoTest.slnx
.\tests\AutoTest.Tests\bin\Release\net10.0\AutoTest.Tests.exe
```

如果用不了 `dotnet` CLI，可以用 Visual Studio 的 MSBuild 构建同一解决方案：
`MSBuild Engine\Source\Programs\AutoTest\AutoTest.slnx -restore -m:1 -p:Configuration=Release`，再运行上面的 `AutoTest.Tests.exe`。

自测是独立的控制台可执行文件（不依赖 xUnit/NuGet）。可选过滤器：`AutoTest.Tests.exe toml` 只跑名字含 `toml` 的项。
当前 102 项全部通过；新增自测覆盖 `hash_file`、`wait_for_file`、`sleep`、`assert_number`、`assert_file`、
`log_block_assert`、`start_process` / `wait_process` / `stop_process`、`find_file` 的目录匹配、CLI `--all`，以及
VspChecks 的像素、行为数值、容器补丁、Vulkan 验证层前置逻辑与三个新步骤（`vsp_msbuild`、`vsp_staged_run_dir_assert`、
`vsp_interop_surface_assert`）。受限的 CI 沙箱如果拦截 .NET 编译器共享内存/命名管道，可加 `-p:UseSharedCompilation=false`；
这不是运行时要求。若 MSBuild 本身无法启动子进程，构建必须在正常的 .NET 环境里执行。

## 约束与边界

- **不外挂源码**：AutoTest 的构建只引用 `AutoTest.Core`；`autotest.toml` 只通过 `process` / 文件检查接触被测树。
  VspEngine 专用步骤也只读取日志、BMP 与 `.vsfo` 容器字节，不加载引擎程序集，不知道 `ScriptBehaviour`、
  `Engine_API` 或任何 VspEngine 类型；给其它项目用只需换一份 TOML。
- **工件隔离**：每次运行有独立临时目录；示例文件步骤都写到 `{{ artifactDir }}`，`delete_path` 也只被配置用于
  这些目录。计划里的 `shader` 输出、`shader-variants` 与 build 的 MSBuild transcript 同样落在运行工件下；`build` 不再创建临时目录。
  但 `autotest.toml` 的若干验收环节会有意临时改写 `Engine/Binaries/<Configuration>` 下的运行树文件（见上）。
- **无 shell**：`process` / `start_process` 用 `ProcessStartInfo.ArgumentList` 逐个传参，不经过 `cmd /c`，
  没有引号/转义注入。
- **取消**：Ctrl+C 协作式取消；正在运行的子进程树（Windows）会被杀掉。`process` 步骤的子进程在 Windows 上启动时
  绑定 Job Object，即使直接子进程先退出，残留的孙进程/继承的日志句柄也会在超时或取消时被清理；`start_process`
  的后台会话在用例尝试结束时（含超时/取消）按进程树 `Kill(entireProcessTree: true)` 清理（不走 Job Object）。
  已跑用例保留并继续写报告。
- **串行**：当前版本按计划顺序串行执行用例（以便日志、共享运行目录和报告顺序确定）；没有并行调度器。
- **TOML 解析器**：支持表、数组表、点分键、内联表、数组、多行/字面量字符串、转义、整数/浮点/布尔、注释和
  日期字面量；不支持的语法会带行列号报错。它是内置的、无第三方包。
