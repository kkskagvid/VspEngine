# VspEngine

VspEngine is a Windows x64 game engine with a C++20 runtime, C# scripting on .NET 10,
and a Vulkan 1.3 renderer. The editor and standalone game share the same runtime
and open the demo project in [Assembly](Assembly).

## Requirements

- Visual Studio with MSBuild, the MSVC v145 x64 C++ tools, and the Windows SDK.
- The .NET 10 SDK and PowerShell 7 (`pwsh.exe`) on `PATH`. BuildTool restores AssimpNet from NuGet.
- A GPU and driver with Vulkan 1.3 and descriptor indexing for the game, editor, and graphics tests.

Run the PowerShell commands below from the repository root.

## Build with AutoTest

Build the Debug engine and verify it in one step.

```powershell
.\Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine/Source/Programs/AutoTest/autotest.toml --stage build
```

The wrapper compiles the AutoTest runner and its VspChecks plugin in Release if either
is missing. The engine defaults to Debug. BuildTool imports assets, builds
[VspEngine.slnx](VspEngine.slnx), stages the game and editor in `Engine/Binaries/Debug`,
and compiles the shaders. AutoTest checks the staged files and native/C# bindings,
then runs the game for 120 frames.

For a Release engine build, skip the smoke test because frame limits require Debug.

```powershell
.\Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine/Source/Programs/AutoTest/autotest.toml --stage build -D configuration=Release --exclude build.verify-smoke
```

## Test the Debug build

Run the Debug build stage first. The default tests use the staged binaries and cover
native code, game startup, rendering, and gameplay.

```powershell
.\Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine/Source/Programs/AutoTest/autotest.toml
```

For the full suite, including editor, shader compiler, BuildTool, and live render
pipeline tests, use this command instead. It skips the build stage, which comes
last in the [test plan](Engine/Source/Programs/AutoTest/autotest.toml).

```powershell
.\Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine/Source/Programs/AutoTest/autotest.toml --all --skip-stage build
```

AutoTest prints the results and the path to each run's `report.md`, `report.json`,
and `junit.xml` under `Engine/Source/Programs/AutoTest/artifacts/runs`.

## Run the editor or game

| To open | Run from the repository root |
| --- | --- |
| Editor | `.\Engine\Binaries\Debug\Launch_Editor.exe` |
| Standalone game | `.\Engine\Binaries\Debug\Launch_Game.exe` |

In the editor, press **F5** to play or pause and **F6** to stop and restore the
pre-play scene. See [Editor controls](Documents/Editor-Workspace.md) for navigation and editing.

## Configure the demo

[Project settings](Assembly/Project/Config.yaml) select the [startup scene](Assembly/Assets/Scenes/Demo.assets).
Edit [runtime settings](Assembly/Assets/Resource/Config) or [render pipelines](Assembly/Assets/Rendering)
in the source project, then rerun the build stage. Builds can overwrite changes
in the staged directory. See [UAssets](Documents/UAssets.md) for asset import and loading.

## Rebuild and test AutoTest itself

After changing AutoTest, recompile its solution and run its self-tests.

```powershell
dotnet run --project Engine/Source/Programs/BuildTool/BuildTool.csproj -c Release -- compile --root . --config Release --target Engine/Source/Programs/AutoTest/AutoTest.slnx
.\Engine\Source\Programs\AutoTest\tests\AutoTest.Tests\bin\Release\net10.0\AutoTest.Tests.exe
```
