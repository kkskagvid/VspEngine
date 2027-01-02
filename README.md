# VspEngine

VspEngine is a Windows x64 game engine with a C++20 runtime, C# scripting on .NET 10,
and a Vulkan 1.3 renderer. The editor and standalone game share the same runtime
and open the demo project in [Assembly](Assembly).

## Requirements

- Visual Studio 2026 with the MSVC v145 x64 C++ tools and Windows SDK. For `--compiler clang-cl`, install the x64 LLVM tools in Visual Studio or put `clang-cl.exe` on `PATH`.
- The .NET 10 SDK and PowerShell 7 (`pwsh.exe`) on `PATH`. BuildTool restores AssimpNet from NuGet.
- A GPU and driver with Vulkan 1.3 and descriptor indexing for the game, editor, and graphics tests.

## Build in Visual Studio

Open [VspEngine.slnx](VspEngine.slnx) at the repository root, select **Debug | x64**
or **Release | x64**, and choose **Build → Build Solution** (Ctrl+Shift+B).
Visual Studio builds BuildTool automatically. Set **Launch_Editor** as the startup
project to run the editor with F5.

The solution enables one build entry, `Launch_Editor`. It runs the full
[Project.yaml](Project.yaml) build, including managed assemblies, runtime files
and shaders. Visual Studio lists the other 20 projects as skipped to avoid
concurrent writes to the same outputs. Check **Output → Build** for the targets
and compiler process IDs. To build a single native module and its dependencies,
right-click the module and choose **Build**.

## Compile and generate Visual Studio projects

BuildTool reads the nearest [Project.yaml](Project.yaml) in the working directory
or its parents. To generate a separate solution with a fresh source list and
IntelliSense settings from YAML, run these commands from the repository root.

```powershell
$tool = "Engine/Source/Programs/BuildTool/BuildTool.csproj"
dotnet run --project $tool -c Release -- generate
$buildTool = (Resolve-Path Engine/Binaries/Release/BuildTool.exe).Path
& $buildTool
& $buildTool compile --target Core --config Release --verbose
```

With a manifest present, running BuildTool without arguments compiles all targets.
Use `--root DIR` to select another project and `compile --dry-run` to list inputs
without launching compilers. Each invocation scans the selected directories again.

Open the generated `Engine/Intermediate/VisualStudio/VspEngine.slnx` in Visual Studio.
Regenerate after adding source files or moving the checkout or BuildTool binaries.
Use `generate --output DIR` for a separate destination.

BuildTool invokes `cl.exe` by default, or `clang-cl.exe` with `--compiler clang-cl`.
It invokes `rc.exe`, `lib.exe`, and `link.exe` for resources, archives, and linking.
It runs `dotnet build` on individual C# projects. The .NET SDK uses MSBuild internally.
Each `BuildTool compile ->` line reports the launched executable and process ID.
Use `--verbose` to include the arguments.

Use `compile --target NAME` for a named native target and its dependencies or a
managed group. `--target` also accepts a native project, a C# project, or an `.slnx` path.
Use `--memory-backend Portable` to build without TbbMalloc. Use `build` for asset import,
compilation, staging, and shaders.

### Standalone projects

Place a single `Project.yaml` alongside your sources. This example builds a console
application from the `src` tree and one additional file.

```yaml
name: Example
platform: x64
configuration: Release
compiler: cl
optimization: speed
warningLevel: 4
native:
  Example:
    type: console
    include:
      - src
      - shared/log.cpp
    exclude:
      - src/experimental
      - src/old.cpp
      - "src/**/*.test.cpp"
    includeDirectories: shared
    defines: EXAMPLE_BUILD=1
```

Run `& $buildTool` from that directory to create `Engine/Binaries/Release/Example.exe`.
Run `& $buildTool generate` to create `Engine/Intermediate/VisualStudio/Example.slnx`.
For a standalone project, `build` also compiles without requiring engine assets.

- `directory` defaults to the project root. Both `include` and `exclude` accept a
  single path or a block list relative to that directory. Omitting `include` scans
  the entire directory. Use `*` and `?` within a path segment and `**/` for zero
  or more subdirectories. Overlaps are deduplicated and exclusions always win.
- Native targets support `console`, `windows`, `static`, and `dll`. BuildTool compiles
  C, C++, and Windows resource files and lists headers and icons in Visual Studio.
  Set `dependencies` to target names. Paths in `includeDirectories`, `libraries`,
  and `copy` start at the project root. Use `debugLibraries` and `releaseLibraries`
  for configuration-specific libraries.
- `platform` accepts `x64` and `x86`. The engine uses `engineRuntime: true` for its
  x64 libraries, allocator, asset staging, and shaders. `--platform`, `--config`,
  `--compiler`, and `--memory-backend` override the manifest for one invocation.
- `optimization` accepts `disabled` (`/Od`), `size` (`/O1`), or `speed` (`/O2`).
  The root manifest demonstrates separate Debug and Release settings. Both
  optimized modes enable .NET optimization. Native options include `standard`
  (`c++17`, `c++20`, or `c++latest`), `warningLevel` (0–4), and `warningsAsErrors`.

For C#, use a `managed` section alongside or in place of `native`. The same path
rules apply. The example builds selected C# files as a .NET 10 library and
discovers existing SDK projects under `tools`. Existing projects control their
own C# source lists.

```yaml
managed:
  ExampleLibrary:
    type: library
    include: scripts
    exclude: scripts/tests
  Tools:
    type: projects
    include: tools
```

Use `type: console` for a C# executable. BuildTool generates SDK projects for
loose sources under `Engine/Intermediate/Managed`. The default type is `projects`.

## Build with AutoTest

Build the Debug engine and verify it in one step.

```powershell
.\Engine\Source\Programs\AutoTest\autotest.cmd run -c Engine/Source/Programs/AutoTest/autotest.toml --stage build
```

The wrapper compiles the AutoTest runner and its VspChecks plugin in Release if either
is missing. The engine defaults to Debug. BuildTool imports assets, builds
the targets in [Project.yaml](Project.yaml), stages the game and editor in `Engine/Binaries/Debug`,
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
[Graphics settings](Assembly/Project/Graphics.yaml) select an asset in [Rendering](Assembly/Assets/Rendering).
Each asset names a `RenderPipeline` script. [PBR](Assembly/Assets/Scripts/Rendering/PBRRenderPipeline.cs)
and [Cartoon](Assembly/Assets/Scripts/Rendering/CartoonRenderPipeline.cs) are project examples.
See [the editor guide](Documents/Editor-Workspace.md#materials-and-render-pipeline-assets) for switching pipelines.

[Assembly/Library](Assembly/Library) contains engine settings, materials, the default pipeline
and the shader library. Edit the source project and rebuild to update the staged game.
See [UAssets](Documents/UAssets.md) for asset import and loading.

## Rebuild and test AutoTest itself

After changing AutoTest, recompile its solution and run its self-tests.

```powershell
dotnet run --project Engine/Source/Programs/BuildTool/BuildTool.csproj -c Release -- compile --root . --config Release --target Engine/Source/Programs/AutoTest/AutoTest.slnx
.\Engine\Source\Programs\AutoTest\tests\AutoTest.Tests\bin\Release\net10.0\AutoTest.Tests.exe
```
