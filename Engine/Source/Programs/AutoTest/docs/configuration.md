# 配置参考

AutoTest 的输入是一份 UTF-8 TOML 文件（默认 `./autotest.toml`）。本页列出所有内置字段和步骤。
解析由内置的 TOML 解析器完成：支持表、数组表、点分键、内联表、数组（可多行、可尾逗号）、基本/字面量/
多行字符串及转义、整数、浮点、布尔和注释；语法错误带 `文件(行,列)`。

## 顶层字段

| 键 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `name` | string | 配置文件名 | 计划的展示名称 |
| `description` | string | 空 | 计划说明 |
| `settings` | table | 空表 | 全局设置，见下 |
| `variables` | table | 空表 | 用户变量（可嵌套） |
| `stages` | array of tables | 自动 `default` | 用 `[[stages]]` 声明 |
| `cases` | array of tables | 必填 | 用 `[[cases]]` 声明，至少一个 |

顶层其他键会被拒绝（帮助发现拼写错误）。

### `[settings]`

| 键 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `artifacts` | string | `"artifacts"` | 工件根目录；相对**配置文件目录**。CLI `--artifacts` 覆盖它（此时相对调用者 CWD） |
| `fail_fast` | bool | `false` | 第一个非通过用例后停止后续用例 |
| `default_timeout` | duration | `"60s"` | 未写 `timeout` 的用例使用它；只约束整条用例，不会单独约束步骤 |
| `default_retries` | int ≥ 0 | `0` | 未写 `retries` 的**用例和步骤**都继承它，嵌套时重试预算相乘 |
| `plugins` | string[] | `[]` | 扩展程序集路径；相对配置文件目录，**不经过模板渲染** |
| `reporters` | string[] | `["json", "junit", "markdown"]` | 启用的报告器名字；重复/未注册会报错；`[]` 表示只输出控制台 |

内置报告器：`json`、`junit`、`markdown`。示例插件额外注册 `html`。
随附的 `autotest.toml` 用 `plugins` 加载 `extensions/AutoTest.VspChecks/bin/Release/net10.0/AutoTest.VspChecks.dll`（VspEngine 专用的 5 个步骤，
默认输出路径与 `dotnet build AutoTest.slnx -c Release` 一致）；运行前先构建整个解决方案。

### `[variables]`

值可嵌套为表/数组。字符串里可写 `{{ name }}`，解析是惰性的、递归的，并检测循环引用。示例：

```toml
[variables]
repo_root = "{{ configDir }}/../.."
run_dir = "{{ repo_root }}/Engine/Binaries/{{ configuration }}"
configuration = "Debug"
pair = { left = "hello", right = "world" }
greeting = "{{ pair.left }} {{ pair.right }}"
```

内置/保留变量名：`configDir`、`configPath`、`configName`、`planName`、`runId`、`artifactDir`、`caseDir`、
`caseId`、`caseTitle`、`stageId`、`stageTitle`、`env`、`steps`。它们不能在 `[variables]` 中重新声明。

`--set KEY=VALUE` 只覆盖用户变量，优先级高于 `[variables]`；`KEY` 可以是嵌套键（如 `--set pair.left=hi`），
`VALUE` 按字面量使用，不再做模板展开。内置变量、`env.*`、`steps.*` 不能被覆盖。

未定义变量、循环引用、直接插值非标量（例如 `{{ pair }}`）、缺失环境变量都会使使用该模板的步骤成为 Error。

## `[[stages]]` — 可选择的测试环节

| 键 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `id` | string | 必填 | 环节标识；匹配 `[A-Za-z0-9][A-Za-z0-9_.-]*` |
| `title` | string | 等于 `id` | 展示名 |
| `description` | string | 空 | 说明 |
| `enabled` | bool | `true` | 设为 `false` 时仅被 CLI 显式选中才执行 |

- 如果整份计划没有 `[[stages]]`，自动创建一个 `default` 环节；此时用例不应写 `stage`（或写 `"default"` 仅当已声明）。
- 一旦声明了 `[[stages]]`，所有用例的 `stage` 必须引用已声明的环节；不写 `stage` 等价于 `"default"`，但必须已声明它。
- 允许有空环节（它不会被选择）；`validate` 会显示数量。
- `--all` 选中所有已声明环节（包括 `enabled = false` 的），等价于把所有环节 id 都写进 `--stage`；它**不**启用
  `enabled = false` 的用例（仍需 `--case` 点名）。`--all` 仍与 `--skip-stage`、`--case`、`--exclude`、`--tag`、
  `--skip-tag` 相交；只对 `run` / `list` 有效，`validate` 不接受选择参数。

## `[[cases]]` — 测试用例

| 键 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `id` | string | 必填 | 用例标识，全局唯一（忽略大小写），字符集同 stage；也是工件子目录名。Windows 保留设备名（`NUL`、`COM1` 等，含 `NUL.txt` 形式）和尾随点（`a.`）会被拒绝 |
| `stage` | string | `"default"` | 所属环节 |
| `title` | string | 等于 `id` | 展示名 |
| `description` | string | 空 | 说明 |
| `enabled` | bool | `true` | `false` 时默认不跑，`--case` 显式命中时可启用 |
| `tags` | string[] | `[]` | 用于 `--tag` / `--skip-tag` |
| `timeout` | duration | `settings.default_timeout` | 整条用例一次尝试的上限 |
| `retries` | int 0–1000 | `settings.default_retries` | 整条用例的重试次数；每次重试重新开始所有步骤并清空步骤数据 |
| `steps` | array of tables | 必填非空 | 用 `[[cases.steps]]` 声明 |

`steps` 或 `[[cases.steps]]` 缺省、为空、步骤 id 重复、引用了未知环节/标签类型错误都会在加载时报错。

## `[[cases.steps]]` — 步骤

| 键 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `id` | string | `step-1`, `step-2`, … | 用例内唯一（忽略大小写）；用于 `steps.<id>.*` |
| `name` | string | 等于 `id` | 控制台/报告展示名 |
| `uses` | string | 必填 | 步骤处理器 kind，如 `process`、`read_file`、`assert` |
| `timeout` | duration | 无 | 该步骤单次尝试的上限；外层仍受用例 timeout 约束 |
| `retries` | int 0–1000 | `settings.default_retries` | 该步骤失败后的立即重试次数 |
| `continue_on_error` | bool | `false` | 步骤失败后继续执行后续步骤，最后用例仍为失败 |

其余键全部传给处理器；处理器会拒绝未知选项。`uses` 在运行前由注册表校验（插件加载后）。

### 持续时间

`timeout`、`default_timeout` 接受带单位的字符串：`"500ms"`、`"30s"`、`"2m"`、`"1h"`、`"1d"`，也接受
`TimeSpan` 文本（如 `"00:01:30"`）。**不带单位时一律按秒**：数字 `30`、字符串 `"30"` 和 `"1.5"` 都是秒；
字符串 `"30"` 不再被 `TimeSpan.TryParse` 当成 30 天。必须为正数，最长约 49.7 天（.NET `CancelAfter` 限制）。
重试次数（`default_retries`、用例和步骤的 `retries`）上限为 1000，超出会在加载时报错。

## 模板

字符串选项里可以写 `{{ 标识符 }}`；标识符允许字母、数字、`_`、`.`、`-`，首字符为字母或 `_`。只支持变量插值，
没有函数调用/运算表达式。一次渲染只会展开当前模板串里的占位符，展开结果不会再次被扫描。

| 名称 | 值 |
|---|---|
| `configDir` | 配置文件目录的绝对路径 |
| `configPath` | 配置文件的绝对路径 |
| `configName` | 配置文件名 |
| `planName` | 计划的 `name` |
| `runId` | 本次运行 id（UTC 时间戳 + 随机后缀） |
| `artifactDir` | 本次运行的工件目录（绝对路径） |
| `caseDir` | 当前用例的工件目录 |
| `caseId` / `caseTitle` / `stageId` / `stageTitle` | 当前用例/环节字段 |
| `env.NAME` | 进程环境变量；不存在会报错 |
| `steps.STEP.KEY` | 前面已完成步骤的数据。步骤 id 查找忽略大小写，KEY 支持嵌套 `.` 和数组下标 `0` |
| 用户变量 | `[variables]` 中定义，支持点分嵌套和数组下标 |

步骤数据只在当前用例尝试内可见，步骤结束后（**无论通过还是失败**）都会登记，所以 `continue_on_error = true` 时
后续步骤仍可读取失败步骤的 `stdout`、`exit_code` 等证据。用例重试时会清空本轮全部步骤数据；步骤重试只登记
最后一次尝试的数据，之前已完成的步骤数据保留。`--set` 的覆盖值按字面量使用。

### 路径解析

所有“路径选项”相对于**配置文件目录**解析为绝对路径：`read_file.path`、`write_file.path`、`find_file.directory`、
`process.working_directory`、`plugin` 路径等。`process.command` 的规则：绝对路径直接用；含分隔符的相对路径
相对 `working_directory`；裸名称先看 `working_directory`（Windows 自动补 `.exe`），再按 `PATH` 查找。
`command` 会做一次 Windows `%VAR%` 展开；`args` 不展开，也不经过 shell。
`hash_file.path`、`wait_for_file.path`、`assert_file.path`/`paths`、`log_block_assert.path`、
`start_process.working_directory`，以及 VspChecks 的 `vsp_shot_assert.paths`/`directory`、`vsp_container_patch.path`、
`vsp_shader_verify.*` 等也遵循同一解析规则（`start_process.command` 的查找规则同 `process.command`）。

## 文本断言表

用于 `process.stdout`、`process.stderr`、`read_file.content`、`assert.expect`、`http.response` 的内联表。
也用于 `wait_process.stdout` / `wait_process.stderr`。
所有字段可选，但至少要有一个。

| 键 | 类型 | 语义 |
|---|---|---|
| `contains` | string 或 string[] | 必须包含每个子串（区分大小写，ordinal） |
| `not_contains` | string 或 string[] | 不得包含任何子串 |
| `matches` | string 或 string[] | 必须匹配每个 .NET 正则 |
| `not_matches` | string 或 string[] | 不得匹配任何正则 |
| `equals` | string | 与完整文本逐字符相等 |
| `not_equals` | string | 与完整文本不相等 |

字符串项会先经过模板渲染。正则是 `RegexOptions.CultureInvariant`、无 `Multiline`/`Singleline`，2 秒超时；
要按行锚定可写 `(?m)^...`。Windows 进程输出通常是 `\r\n`，谨慎使用裸 `$`；用 `^` 或行内 `(?m)` 并考虑 `\r`。
每条规则各产生一个检查结果（名字里带期望文本），全部保留，不会短路。

## 内置步骤

### `process`

启动一个外部可执行文件（黑盒），读尽 stdout/stderr 并等待退出。

```toml
[[cases.steps]]
id = "run"
uses = "process"
command = "{{ run_dir }}/Launch_Game.exe"
args = ["--silent", "--frames=20", "--fixed-delta-time=16.6667"]
working_directory = "{{ run_dir }}"
timeout = "60s"
expected_exit_codes = [0]
stdout = { contains = ["done"], matches = ["frame [0-9]+"] }
stderr = { not_contains = ["error"] }
```

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `command` | string | 必填 | 可执行文件 |
| `args` | string[] | `[]` | 参数数组，逐项传入，无 shell |
| `working_directory` | string | 配置文件目录 | 子进程 CWD；相对配置目录 |
| `env` | table<string,string> | `{}` | 在继承当前环境的基础上覆盖/追加 |
| `stdin` | string | 无 | 写入标准输入后关闭 |
| `expected_exit_codes` | int 或 int[] | `[0]` | 允许的退出码，至少一个 |
| `stdout` / `stderr` | 断言表 | 无 | 对捕获文本的检查 |
| `encoding` | string | `"utf-8"` | stdout/stderr 解码与 stdin 编码使用的编码；见下 |

数据：`exit_code`、`stdout`、`stderr`、`duration_ms`、`stdout_file`、`stderr_file`、`command`、`args`。
stdout/stderr 总是写到 `caseDir/<stepId>.stdout.log` / `.stderr.log`（包括断言失败时）。进程启动失败是 Error；
超时会在杀掉子进程树后报告 Timeout；stdin 大块写入、stdout/stderr 读取（包括子进程已退出但孙进程仍持有管道）
都会随步骤超时/取消一起中止。Windows 上子进程启动后会绑定到 Job Object，因此即使**直接子进程先退出**，仍存活的
孙进程（以及它们持有的管道/文件锁）也会在超时或取消时被一并终止；正常成功完成时不会主动杀残留后代。
非 Windows 平台或 Job 绑定失败（例如不支持嵌套 Job 的宿主）会退回 `Process.Kill(entireProcessTree: true)`，
此时只有直接子进程仍存活才能清理整棵树。用 `CREATE_BREAKAWAY_FROM_JOB` 主动脱离 Job 的后代不在清理范围内。

`encoding` 默认 `"utf-8"`。可写 `utf-8`、`utf-16le`、`utf-16be`、`utf-32`、`ascii`、`latin1`，
Windows `ansi` / `oem`（系统 ANSI / OEM 代码页），代码页编号（如 `"936"`、`"cp936"`）或常见名称
（`gbk`、`gb2312`、`gb18030`、`big5`、`shift_jis`、`windows-1252` 等）。中文 Windows 上 `cmd.exe`
的 `echo` 常按 GBK/936 输出，给该步骤写 `encoding = "gbk"`（或 `"936"`）即可；未配置时非 UTF-8 字节会被
替换为 U+FFFD，表现为文本断言失败。读文件步骤仍固定用 UTF-8（带 BOM 检测）。

### `read_file`

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` | string | 必填 | 文本文件路径 |
| `required` | bool | `true` | `false` 时文件不存在直接成功（不执行内容断言） |
| `content` | 断言表 | 无 | 对完整文本的检查 |

数据：`path`、`exists`、`content`、`size_bytes`、`last_write_utc`。文件存在且无断言时也至少有 `file exists` 检查。
读文件使用 UTF-8（带 BOM 检测）。不存在且 `required = true` 是普通断言失败（Failed），不是 Error。

### `write_file`

`path`（必填）、`content`（string，默认空串）、`overwrite`（bool，默认 `true`）、`create_directory`（默认 `true`）。
以 UTF-8 无 BOM 写入，数据 `path`、`size_bytes`。`overwrite = false` 且文件已存在时为 Failed，不会改写文件。

### `copy_file`

`source`、`destination`（必填）、`overwrite`（默认 `true`）。自动创建目标目录；数据 `source`、`destination`、`size_bytes`。
复制用流式异步拷贝，大文件复制途中会响应步骤超时/取消（并清理写了一半的目标文件）。

### `delete_path`

`path`（必填）、`recursive`（默认 `false`）、`missing_ok`（默认 `true`）。文件直接删；目录按 `recursive` 删。
数据 `path`、`existed`。目录非空且未开递归会让 `Directory.Delete` 抛错 → Error。
递归删除会逐项检查取消，超时后不会再报成功。

### `make_directory`

`path`（必填）。递归创建目录，数据 `path`。
创建/枚举/删除这类同步操作会在开始前和结束后检查取消：即使某段无法中断，超时后也不会被当成通过。

### `find_file`

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `directory` | string | 配置文件目录 | 搜索根目录 |
| `pattern` | string | 必填 | glob：`*`、`?`、`**`、`[abc]`；忽略大小写 |
| `recursive` | bool | `true` | 是否递归子目录 |
| `include_directories` | bool | `false` | 是否把匹配的目录也算进结果（默认只枚举文件；`no-scratch-left` / `no-package-after-dry-run` 会打开它） |
| `sort` | string | `"modified_desc"` | `modified_desc` / `modified_asc` / `name_asc` / `name_desc` |
| `required` | bool | `true` | 无匹配是否失败；`false` 时成功并把 `path` 设为空串 |

模式不含 `/` 时匹配**文件名**（任意深度）；含 `/` 时匹配相对搜索根的 `/` 分隔路径。数据：`count`、`paths`（全部绝对
路径，按排序）、`path`（选中的第一个绝对路径）、`name`、`relative_path`、`modified_utc`、`is_directory`（选中项是否
是目录）、`directory`（选中项所在目录）。默认选最新修改的文件。`include_directories = false`（默认）时只匹配文件，
目录（例如 BuildTool 留下的 `.shaders-*` 目录）不会出现在计数里。递归枚举期间逐文件检查取消；超时/取消后不会以成功结束。

### `assert`

`actual`（必填，模板会先渲染）、`expect`（必填断言表）、`label`（默认 `"actual"`）。数据 `actual`。

```toml
uses = "assert"
label = "written file"
actual = "{{ steps.read.content }}"
expect = { equals = "hello\n", contains = ["hello"] }
```

### `http`

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `url` | string | 必填 | HTTP(S) URL |
| `method` | string | `"GET"` | HTTP 方法 |
| `headers` | table<string,string> | `{}` | 请求头，可含 Content-Type 等 content header |
| `body` | string | 无 | 请求体 UTF-8 |
| `content_type` | string | `"text/plain; charset=utf-8"` | 有 body 时的 Content-Type |
| `expected_status` | int 或 int[] | `[200]` | 允许状态码 |
| `response` | 断言表 | 无 | 对响应正文的检查 |

数据：`status_code`、`body`、`duration_ms`、`method`、`url`。不自动跟随 cookie，允许重定向；网络发送异常为 Error。

### `hash_file`

计算文件的 SHA-256 与字节数。`equals` 可选，给出期望的 SHA-256（大小写不敏感）；不匹配是普通断言失败。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` | string | 必填 | 要计算的文件 |
| `equals` | string | 无 | 期望的 SHA-256（64 位 hex，比较忽略大小写） |

数据：`path`、`hash`（小写 hex）、`size_bytes`。文件不存在是 Failed（`file exists` 检查失败）。典型用法：与备份前的
`hash` 比较 `equals = "{{ steps.hash-before.hash }}"`，确认恢复后的字节完全一致。

### `wait_for_file`

轮询等待文件出现，可选等待它达到最小大小并在一段时间内不再变化。超时/取消由步骤 `timeout` 或外层用例超时控制；
未设 `timeout` 时会一直等到用例超时。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` | string | 必填 | 等待的文件 |
| `minimum_size_bytes` | int ≥ 0 | `0` | 最小字节数 |
| `stable_ms` | int ≥ 0 | `0` | 文件大小与 mtime 保持不变这么久才算就绪；`0` 表示一出现就返回 |
| `poll_interval_ms` | int ≥ 1 | `50` | 轮询间隔 |

注意：无论 `minimum_size_bytes` 是否为 0，文件都必须是**非空**的（`size > 0`）才算出现。数据：`path`、`size_bytes`、
`waited_ms`。

### `sleep`

等待指定毫秒数，不启动进程。`milliseconds` 为正整数，或写 `duration`（只接受 `"550ms"` / `"1.5s"` 这种毫秒/秒
文本）；两者都给时以 `milliseconds` 为准。负数会报选项错误。数据：`milliseconds`。

### `assert_number`

把模板渲染出的数字与阈值比较。`actual` 必须是有限数字（invariant 文化解析），否则是选项错误（Error）。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `actual` | string（模板） | 必填 | 要比较的数字文本 |
| `label` | string | `"actual"` | 检查名称前缀 |
| `tolerance` | number ≥ 0 | `0` | 只用于 `equals` / `not_equals` 的绝对容差 |
| `equals` / `not_equals` | number | — | 相等 / 不等（带容差） |
| `greater_than` / `greater_or_equal` / `less_than` / `less_or_equal` | number | — | 大小比较（严格按数学意义） |

至少给一个比较操作；可同时给多个，全部会记录为独立检查，不会短路。数据：`actual`（数字）、`actual_text`（原始文本）。

### `assert_file`

断言一个或多个文件存在，可选最小字节数。`path` 与 `paths` 可同时给（合并检查）；至少要给一个。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` / `paths` | string / string[] | 必填其一 | 要检查的文件 |
| `min_size_bytes` | int ≥ 0 | `0` | 大于 0 时逐个断言 `size >= 最小字节数` |

每个文件产生一条检查（缺失失败；给了 `min_size_bytes` 时检查大小）。数据：`count`（路径总数）。

### `log_block_assert`

复刻旧验收脚本 `Test-SuiteReport` 的“marker 与 summary 必须在同一个报告块里”判定：只有 summary 行本身不算数，
marker 必须出现在同一个块中。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` | string | 必填 | 日志文件（必须存在，否则 Failed） |
| `markers` | string[] | 必填 | 每个块必须命中的正则（大小写不敏感） |
| `summaries` | string[] | 必填 | 每个块的 summary 正则；与 `markers` 等长 |
| `labels` | string[] | `report block 1…` | 每条检查的显示名；省略或与 `markers` 等长 |

块的算法：从 `summaries[i]` 匹配到的行向上，把连续的“以空白开头且含非空白字符”的行并进来，再加上紧邻这串行之前的
一行（通常是报告的首行/标题行）。在该块内用 `markers[i]` 查找；两者都是 .NET 正则（`IgnoreCase`、`CultureInvariant`、
2 秒超时）。数据：`path`、`checked`（对数）。`markers`/`summaries` 长度不同、`labels` 长度不符都会报选项错误。

当前 `autotest.toml` 没有使用这个步骤（v2.1.1 的编辑器不再输出套件报告块）；它是给以后的块状日志保留的通用能力。

### 后台进程：`start_process` / `wait_process` / `stop_process`

这三个步骤共享 `session` 名（默认 `default`，**一次用例尝试内**唯一，忽略大小写）。它们让计划可以在一次用例里
驱动一个长期运行的外部程序（例如 `render-pipeline.live-switch` 的游戏进程）。

#### `start_process`

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `session` | string | `"default"` | 会话名；同一次尝试里重名会报选项错误 |
| `command` | string | 必填 | 可执行文件（查找规则同 `process.command`） |
| `args` | string[] | `[]` | 参数数组，逐项传入，无 shell |
| `working_directory` | string | 配置文件目录 | 子进程 CWD |
| `env` | table<string,string> | `{}` | 在继承环境上覆盖/追加 |

启动后立即返回，stdout/stderr 在后台持续读取到内存（由 `wait_process` 写出工件）。数据：`id`、`pid`。
没有单独的 stdout/stderr 断言或退出码选项。进程本身没有步骤级 timeout；它受用例 timeout / 取消约束。

#### `wait_process`

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `session` | string | `"default"` | 必须由本次尝试的 `start_process` 启动，否则是 Error |
| `expected_exit_codes` | int 或 int[] | `[0]` | 允许的退出码，至少一个 |
| `stdout` / `stderr` | 断言表 | 无 | 对捕获文本的检查（语义同 `process`） |

等待进程退出，检查退出码与输出，并把输出写到 `caseDir/<stepId>.stdout.log` / `.stderr.log`。数据：`id`、
`exit_code`、`stdout`、`stderr`、`duration_ms`、`stdout_file`、`stderr_file`。等待期间步骤超时/取消会杀掉该后台
进程再向上报告 Timeout / Canceled。

#### `stop_process`

`session`（默认 `"default"`）。会话还没启动过时直接成功（空操作）；仍在运行则 `Kill(entireProcessTree: true)` 并
最多等 5 秒。数据：`id`。

**生命周期**：每次用例尝试结束时（无论通过、失败、超时还是取消）都会终止该尝试启动的全部后台进程并清空会话；
所以 `stop_process` 是可选的收尾。用例重试是一次新的尝试，会话与数据都从空开始。

## VspEngine 扩展步骤（`AutoTest.VspChecks`）

这些步骤不在 Core 里，由 `extensions/AutoTest.VspChecks` 通过 `settings.plugins` 注册；同样拒绝未知选项，选项里的
路径相对配置文件目录解析。它们只做黑盒检查：读日志文本、BMP 捕获与 `.vsfo` 字节，或启动 staged 的 `HLSLCC.exe`。
细节和 `autotest.toml` 里的实际用法见 [`extending.md`](extending.md) 与计划本身。

### `vsp_shot_assert`

移植 `AnalyzeShots.ps1`：把 24/32 位未压缩 BMP 以 320×180 扫描（源块平均），为每张截图产生 5 项检查——天空带、cube 在屏、
cube 灰色、顶面比侧面亮、界面面板。`expect_sky_material_replacement = true` 且至少 2 张时，再比较首尾两张的天空
红蓝平衡（默认天空偏蓝、被游戏材质替换后偏红；共 2 项）。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `paths` | string[] | 无 | 明确的截图列表；给了就忽略 `directory` / `pattern` |
| `directory` | string | 无 | 没有 `paths` 时必填；在**顶层**（不递归）枚举 |
| `pattern` | string | `"shot*.bmp"` | `directory` 模式下的文件名通配（顶层） |
| `expect_sky_material_replacement` | bool | `false` | 是否追加首尾天空材质替换的两项检查 |

没有任何匹配的截图时返回 Failed（检查名 `the acceptance run captured frames`），配置的路径缺失也是 Failed；BMP 头非法/
压缩/位深不支持是 Error。数据：`count`、`first`、`last`。成功或失败都会把逐图指标写到 `caseDir/shot-metrics.json`。

### `vsp_game_behaviour_assert`

读取游戏日志，重算引擎时钟（捕获行的 `elapsed` 对 `(frame + 1) × fixed_step_ms`，容差 2ms）、生命周期钩子率
（OnLateUpdate ≈ 每帧一次、OnPhysicsUpdate ≈ 每步一次、物理步长 1/60s）、PlayerController 数值状态（下落/落地/再掉落、
WASD 位移、T 旋转切换、相机几何 yaw/pitch/distance、鼠标水平/垂直移动只改一个轴、地面拉近相机等），共 26 项检查。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` | string | 必填 | 日志文件 |
| `fixed_step_ms` | number | `16.6667` | 固定步长，用来重算时钟 |

数据：`path`、`state_lines`、`lifecycle_lines`、`capture_lines`。日志缺失 → Failed，证据不足时对应检查失败。

### `vsp_shader_verify`

移植 `VerifyShaderCompilation.ps1`：用 `run_dir/HLSLCC.exe` 编译 `shader_files` 列出的 shader，检查 `.vsf` 结构、
反射、manifest、容器、变体、`assets_dir` 夹具（include 循环、显式绑定、多 pass、用户块等）、可用时的 SPIR-V 校验与
multiview probe，并把容器装进 `output_dir`（默认 `<run_dir>/Shaders`）。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `repository_root` | string | 必填 | 仓库根（重览源码用） |
| `run_dir` | string | 必填 | 运行树（`HLSLCC.exe` 与默认输出目录所在） |
| `assets_dir` | string | 必填 | 夹具目录（本仓库：`assets/vsp-shader-tests`） |
| `shader_files` | string[] | 必填 | 相对 `repository_root` 的 `.vsf` 列表 |
| `output_dir` | string | `<run_dir>/Shaders` | 容器与模块的安装目录 |
| `scratch_dir` | string | `<caseDir>/shader-variants` | 变体/临时输出目录；计划用 `{{ artifactDir }}/shader-variants` |
| `spirv_val` / `spirv_dis` | string | 无 | 可选：`spirv-val` / `spirv-dis` 可执行文件路径 |

数据：`checks`（检查数）、`shader_count`、`variant_dir`。缺少 `HLSLCC.exe` 等前置条件时相关检查失败。

### `vsp_container_patch`

就地修改一个 `.vsfo` 容器字段，供 `assembly.tamper-*` 测试加载器的拒绝路径。调用方负责先备份、结束后恢复。

| 选项 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `path` | string | 必填 | 要改的 `.vsfo` |
| `target` | string | 必填 | `block_binding` 或 `resource_set_binding` |
| `block_name` / `binding` | string / int | — | `target = "block_binding"` 时：要改的 uniform block 名与新 binding |
| `select_set` / `set` / `new_binding` | int | — | `target = "resource_set_binding"` 时：选中哪个 set 的资源，以及新的 set 与 binding |

文件不存在、不是 VSFO 容器、找不到目标字段都是 Failed（不是 Error）；`target` 不属于两种取值之一才是选项错误。
数据：`path`、`offset`（被改写的字节偏移）。

### `vsp_enable_vulkan_validation`

移植旧 `Enable-VulkanValidationWhenAvailable`：在 `VULKAN_SDK\Bin`、`<repo>/Engine/Source/Thirdparty/Vulkan/Bin`、
`C:\VulkanSDK\*\Bin` 中寻找 `VkLayer_khronos_validation.json`，找到后把该目录写进 AutoTest 进程的 `VK_LAYER_PATH`
（后续 `process` 子进程继承）。找不到时**成功**返回 `enabled = false`，运行不带验证层继续。

唯一选项 `repository_root`（必填；相对配置目录解析）。数据：`enabled`、`path`。要放在被检查的启动步骤之前；
当前计划在 9 个 game/editor 用例里使用（`smoke`、`vspcore`、`vspengine`、4 个 `assembly`、2 个 `editor`；只有 `render-pipeline.live-switch` 没有）。

## 执行语义与结果

1. 一个 step 会先按自己的 `retries` 重试（`1 + retries` 次尝试）；每次尝试单独计时并受步骤 timeout 约束。
2. 步骤失败且 `continue_on_error = false` 时，本用例剩余步骤不再执行；用例失败。为 true 时继续，最后仍按失败计。
3. 一条用例未通过时，若还有用例级 `retries`，会在新一次尝试里重跑整条用例（步骤数据清空，超时重算）。
4. `settings.fail_fast` 只在用例结束后生效；Ctrl+C 会终止正在运行的步骤并停止启动新用例。
5. 步骤结果 `StepFailureKind`：`None`（通过）、`Assertion`（断言/期望失败）、`Timeout`、`Error`、`Canceled`。
6. 用例状态：`Passed`、`Failed`、`TimedOut`、`Error`、`Canceled`；优先级 Error > TimedOut > Canceled > Failed。
7. 用例超时或取消时，报告保留本次尝试已完成的步骤，以及被中断的那一步（用例超时归为 `Timeout`，调用者取消归为
   `Canceled`）；不会出现 `steps: []` 丢失现场。`continue_on_error` 不阻止超时/取消。
8. 步骤超时后，即使处理器没有观察 token 也会在返回时被判定为 Timeout，绝不会假绿。
9. `start_process` 的后台进程在本次用例尝试结束时统一终止（`TestCaseBase` 的 finally）；`wait_process` 等待时取消会
   先杀进程再向上抛。`log_block_assert` 的正则失败是普通断言失败，选项错误才是 Error。

## 工件与报告

每次运行（dry-run 除外）：

```text
<artifacts>/runs/<runId>/
  report.json
  junit.xml
  report.md
  cases/<caseId>/
    <stepId>.stdout.log
    <stepId>.stderr.log
    ...（shader 输出等步骤写入的内容）
```

- `report.json`：完整结果对象（plan/cases/steps/checks/data/reportFiles/reportErrors/各计数），camelCase，枚举字符串。
  `reportFiles` 与 `reportErrors` 在全部报告写完后定稿（`json` 报告最后再刷新一次），所以包含全部成功写出的
  报告路径（含 `report.json` 自己，顺序与 `settings.reporters` 一致）和所有报告器错误。
- `junit.xml`：每个选中环节一个 `<testsuite>`，`<testcase name="caseId" classname="stageId">`；
  `Failed` → `<failure>`，其余非通过（Error/TimedOut/Canceled）→ `<error>`，包含 `message` 与详情文本。
  已被选中但因 fail_fast 或取消而未执行的用例输出 `<testcase ...><skipped message="Not executed (...)"/></testcase>`，
  `testsuites` / `testsuite` 的 `tests` 计入它们，`skipped` 给出数量。
- `report.md`：状态表 + Failures 明细 + Not executed 列表（fail-fast/取消时）。
- 报告器写失败不会覆盖测试结果：错误记录在 `TestRunResult.ReportErrors` 并在控制台标出，CLI 返回 2。
- 每个报告器返回主文件路径；顺序与 `settings.reporters` 一致。
