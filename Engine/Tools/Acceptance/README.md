# Engine/Tools/Acceptance —— 已由 AutoTest 取代

这里的 PowerShell 脚本是最初的验收实现。完整迁移现在在 [`Source/Program/AutoTest`](../../../Source/Program/AutoTest/README.md)：
外部黑盒的 TOML 计划、可复用的步骤处理器、报告和自测都在那里。本目录仅作为历史参考保留，
不要在这里新增检查；新检查请写进 AutoTest 的 `autotest.toml` 或 `extensions/AutoTest.VspChecks`。

## 新入口对照

| 旧脚本 / 步骤 | AutoTest 环节（stage） |
|---|---|
| `RunAcceptance.ps1`（全量） | `autotest run .../autotest.toml --all`（默认启用的 `native`/`smoke`/`vspcore`/`vspengine`/`assembly` 自动跑，`--all` 连禁用的显式环节一起跑） |
| `RunAcceptance.HLSLCC.ps1`、`VerifyShaderCompilation.ps1` | `hlslcc`（用例 `hlslcc.verify`，步骤 `vsp_shader_verify`） |
| `RunAcceptance.VspCore.ps1` | `vspcore`（用例 `vspcore.boot`） |
| `RunAcceptance.VspEngine.ps1` | `vspengine`（用例 `vspengine.render`） |
| `RunAcceptance.Assembly.ps1`、`RunAcceptance.ps1` 的游戏段 | `assembly`（`assembly.full-run`、`assembly.cursor-lock`、`assembly.tamper-*`） |
| `RunAcceptance.VspEditor.ps1` | `editor`（`editor.main`、`editor.scene-roundtrip`） |
| `RunAcceptance.BuildTool.ps1`、`Test-BuildToolPipeline.ps1` | `buildtool`（3 个用例） |
| `Test-RenderPipeline.ps1` | `render-pipeline`（`render-pipeline.live-switch`） |
| `RunAcceptance.ps1` 的构建段 | `build`（6 个托管项目用例） |
| `AnalyzeShots.ps1` | `vsp_shot_assert` 步骤（`extensions/AutoTest.VspChecks`） |
| `VerifyShaderCompilation.ps1` 的测试夹具 | `Source/Program/AutoTest/assets/vsp-shader-tests/` |

旧脚本依赖 `Engine/Resources/hlslcc.yaml`、`engine.yaml` 等已从当前产品移除的配置，以及已从启动日志移除的
自测摘要（自测现在由 `VspEngine.Tests.exe` 输出，由 `native` 环节断言）。新计划断言当前产品真实可观察的
行为；迁移的逐项对照与边界说明见 [`docs/migration.md`](../../../Source/Program/AutoTest/docs/migration.md)。

日常命令：

```powershell
# 默认短门禁（不构建）
.\Source\Program\AutoTest\autotest.cmd run -c Source\Program\AutoTest\autotest.toml

# 旧的全量入口等价：包含所有禁用环节（编辑器、着色器验证、BuildTool、渲染管线切换、构建）
.\Source\Program\AutoTest\autotest.cmd run -c Source\Program\AutoTest\autotest.toml --all
```
