# Runtime restructure report

This document records the completed restructuring of `Engine/Source/Runtime` into the
module set defined by [06-runtime-restructure-guide.md](06-runtime-restructure-guide.md),
what was built and run to prove it, and where the result deliberately differs from the
guide's wording. It is the current description of the native module layout; the earlier
documents in this directory describe the tree as it was before this work and are kept as
history.

## 1. The result

`Engine/Source/Runtime` holds **seven native static-library projects**, the **Engine.Native
image** that composes them, and **one managed group with three C# runtime assemblies**.
The process entries live directly under `Engine/Source` (`Launch/`, `Editor/`); the
build-tool library and the tooling stay under `Engine/Source/Programs`, and the managed
tests under `Engine/Source/Tests`.

| Directory under `Engine/Source/Runtime` | Project | Archive | Sources | Headers |
|---|---|---|---|---|
| `Core` | `Core.vcxproj` | `Core.lib` | 27 | 49 |
| `Platforms` | `Platforms.vcxproj` | `Platforms.lib` | 3 | 2 |
| `RHI` | `RHI.vcxproj` | `RHI.lib` | 14 | 17 |
| `Renderer` | `Renderer.vcxproj` | `Renderer.lib` | 11 | 11 |
| `Resource` | `Resource.vcxproj` | `Resource.lib` | 20 | 21 |
| `Physics` | `Physics.vcxproj` | `Physics.lib` | 3 | 3 |
| `ScriptBackend` | `ScriptBackend.vcxproj` | `ScriptBackend.lib` | 22 | 10 |
| `Engine.Native` | `Engine.Native.vcxproj` | `Engine.Native.dll` (+ `.lib`/`.exp`/`.map`) | 4 | 3 |
| `Managed` | `Engine.Managed`, `Engine.Managed.UI`, `Engine.Managed.Profiler` | three `.dll` | 88 + 44 + 1 `.cs` | - |

Every one of the **108 native translation units** and **120 native headers** of the old
twelve-module tree has exactly one destination in these projects; none was dropped and
none is compiled twice (the pre-migration totals were 124/150 across all seventeen native
projects, of which 108/120 belonged to the runtime tree).

The product projects:

| Path | Product | Note |
|---|---|---|
| `Engine/Source/Runtime/Engine.Native` | `Engine.Native.dll` | the one dynamic library; links all seven archives explicitly |
| `Engine/Source/Launch` | `Launch_Game.exe`, `Launch_Editor.exe` | both load the host dynamically through the eight `EngineHost_*` entry points |
| `Engine/Source/Editor` | `Editor.dll` | editor game module |
| `Engine/Source/Programs/Engine.BuildTool` | `Engine.BuildTool.dll` | the build tool's operations, driven by `Programs/VspBuildTool.Managed` |
| `Engine/Source/Tests/VspTests` | `VspTests.dll` | managed test discovery |

## 2. Which module owns what

| Module | Owns |
|---|---|
| Core | device output, strings, diagnostics, math, logging, file I/O, platform contracts (`Window`, `PlatformMisc`), allocation, service lifetime, time, jobs, events/input, configuration readers, native profiler data |
| Platforms | the Windows implementation of Core's platform contracts: window, message pump, cursor/input, OS library loading, filesystem primitives, timers, process services |
| RHI | `IGraphics`, RHI types, `ShaderBindings`, `GpuAllocator`, `RenderCore`, **and the private Vulkan backend** under `Internal/RHI/Vulkan` behind the neutral `CreateGraphicsBackend()` factory |
| Renderer | `GraphicsSystem` and its non-owning active backend, the managed-driven pipeline builders, mesh component views, `UIRenderer`, **and the native UI** under `Public/Renderer/UI` + `Src/UI` |
| Resource | file/YAML resource access, `VspPaths`, localization, subsystem configuration validation, shader library/cache, **and the scene** under `Public/Resource/Scene` + `Src/Scene` |
| Physics | `PhysicsWorld`, collision detection, integration, contacts, queries, fixed-step policy |
| ScriptBackend | the engine-facing script API, **the .NET host** under `Src/CSharp/Host`, **and the flat C exports/adapters** under `Src/CSharp/Exports` |

**Scene and resources.** `Scene` still allocates and resolves all nine object kinds in one
table, with the four-kind-bit / eight-generation-bit / one-based-20-bit-slot handle
encoding, the creation/destruction cascade, slot reuse and the stale-handle checks
together. Physics reads meshes, bodies, colliders and transforms through Resource's public
scene API; the shader cache still asks the scene whether a shader handle resolves. The
records did not move to their consumers, because that would give Resource callbacks into
libraries that depend on it.

**Graphics.** `CreateVulkanBackend` became `Vsp::CreateGraphicsBackend()` in
`RHI/Public/RHI/GraphicsBackendFactory.h`. It selects on the already-validated
`graphics.backend` value the host published in Core and returns the `IGraphics` the host
stores in its owning pointer - the same ownership transfer as before. No public RHI
header mentions a Vulkan type.

## 3. Source-to-module map

The moves were mechanical and are described by rule; each rule's count is the number of
files it accounts for.

| From | To | Files |
|---|---|---|
| `Runtime/World/Public/World/*.h` | `Runtime/Resource/Public/Resource/Scene/*.h` | 16 |
| `Runtime/World/Src/*.cpp` | `Runtime/Resource/Src/Scene/*.cpp` | 15 |
| `Runtime/VulkanRHI/Internal/VulkanRHI/*.h` | `Runtime/RHI/Internal/RHI/Vulkan/*.h` | 11 |
| `Runtime/VulkanRHI/Src/*.cpp` | `Runtime/RHI/Src/Vulkan/*.cpp` | 11 |
| `Runtime/VulkanRHI/Public/VulkanRHI/VulkanBackend.h` | `Runtime/RHI/Public/RHI/GraphicsBackendFactory.h` | 1 (rewritten) |
| `Runtime/Render/Public/Render/*.h` | `Runtime/Renderer/Public/Renderer/*.h` | 4 |
| `Runtime/Render/Src/*.cpp` | `Runtime/Renderer/Src/*.cpp` | 4 |
| `Runtime/UI/Public/UI/*.h` | `Runtime/Renderer/Public/Renderer/UI/*.h` | 6 |
| `Runtime/UI/Internal/UI/*.h` | `Runtime/Renderer/Internal/Renderer/UI/*.h` | 1 |
| `Runtime/UI/Src/*.cpp` | `Runtime/Renderer/Src/UI/*.cpp` | 7 |
| `Runtime/Interop/Public/Interop/*.h` | `Runtime/ScriptBackend/Public/ScriptBackend/*.h` | 6 |
| `Runtime/Interop/Src/*.cpp` | `Runtime/ScriptBackend/Src/CSharp/Exports/*.cpp` | 20 |
| `Runtime/Host/Dotnet/Public/DotnetHost/*.h` | `Runtime/ScriptBackend/Public/ScriptBackend/*.h` | 2 |
| `Runtime/Host/Dotnet/Src/DotnetHost.cpp` | `Runtime/ScriptBackend/Src/CSharp/Host/DotnetHost.cpp` | 1 |
| `Runtime/Host/Engine/*` | `Runtime/Engine.Native/*` | project + 7 sources/headers |
| `Runtime/Launch/*` | `Launch/*` | 2 projects + 13 files |
| `Runtime/Managed/Editor/*` | `Editor/*` | 7 `.cs` + project |
| `Runtime/Managed/Engine.BuildTool/*` | `Programs/Engine.BuildTool/*` | 19 `.cs` + project |
| `Runtime/Managed/Tests/*` | `Tests/VspTests/*` | 14 `.cs` + project |

The five project files that were merged away (`VspWorld`, `VspVulkanRHI`, `VspUI`,
`VspInterop`, `VspDotnetHost`) and their `.filters` were deleted, together with their
solution entries and every reference to them. The five surviving projects that changed name
(`VspCore`->`Core`, `VspPlatforms`->`Platforms`, `VspRHI`->`RHI`, `VspPhysics`->`Physics`,
`VspScriptBackend`->`ScriptBackend`) kept their GUIDs, and `Renderer` kept `VspRender`'s
GUID, so the renames are renames in the solution too.

Include spellings moved with the files: `World/X.h` became `Resource/Scene/X.h`,
`Render/X.h` became `Renderer/X.h`, `UI/X.h` became `Renderer/UI/X.h`, and both
`Interop/X.h` and `DotnetHost/X.h` became `ScriptBackend/X.h`. There are no transitional
include aliases left.

## 4. Dependencies as built

Project references are build-order only (`LinkLibraryDependencies=false` in every native
project); a module's archive is on the host's link line, not injected by a reference.

| Consumer | Project references | Link inputs |
|---|---|---|
| Core | none | - |
| Platforms | Core | - |
| RHI | Core | - |
| Resource | Core, RHI | - |
| Renderer | Core, Resource, RHI | - |
| Physics | Core, Resource | - |
| ScriptBackend | Core, Resource, RHI, Renderer, Physics | - |
| Engine.Native | all seven (build order) | ICU, FreeType, Vulkan, the seven archives, user32/gdi32/shell32/ole32/dbghelp |

Each module's `Internal/` include directory is named only in that module's own project file.
Platform binding is unchanged: Core declares the static `PlatformMisc` methods, Platforms
compiles their Windows definitions, and `Platforms::Register()` installs Core's window
factory before the first `Window::Create()`. There is deliberately no Core-to-Platforms
reference - it would be a build cycle.

## 5. Contracts preserved

* **Host ABI.** `Engine.Native.dll`, its calling convention, POD sizes and field offsets are
  unchanged, and all eight entry points are exported: `EngineHost_Create`,
  `LoadAssembly`, `Initialize`, `Tick`, `RequestExit`, `SimulateFatalError`, `Shutdown`,
  `Destroy`. Both launchers still `LoadLibrary` + `GetProcAddress` against the header.
* **Frame and teardown order.** The frame still runs on the engine thread: open command
  list, pump input, run script updates, advance zero or more fixed physics steps, managed
  code records and closes the frame through `VspRhi_EndFrame`, then
  `IGraphics::RenderFrame()` plays it back and presents before late update. Teardown still
  releases script instances and the managed pipeline while the runtime and GPU are alive,
  detaches the active backend before destroying it, clears Physics before Scene, and closes
  host services in the existing order.
* **Managed-to-native.** `Engine.Managed` remains the only assembly declaring
  `[DllImport]`; it binds to `Engine.Native`. The source verifier now scans
  `Engine/Source/Runtime/ScriptBackend` for `CSHARP_EXPORT` and the managed trees
  `Runtime/Managed`, `Programs`, `Editor`, `Tests` and `Assembly` for `[DllImport]`, and it reports
  **472 native exports / 472 managed P/Invoke declarations, names and arity matching**,
  exactly as before the move.
* **Native-to-managed.** The hostfxr bootstrap of `VspEngine.NativeBridge, Engine.Managed`
  through `GetBridgeFunctionTable`, protocol v2 (two header slots plus 13 function slots,
  configured `bridgeFunctionCount` 15), slot order, delegate lifetimes, validation and
  `NotifyAppExit` are untouched.
* **Managed composition.** `Profiler -> UI -> Engine.Managed` is unchanged, with the base
  assembly's friend access for UI. Game load order stays
  `Engine.Managed -> Engine.Managed.UI -> GameAssembly`; editor order stays
  `Engine.Managed -> Engine.Managed.UI -> Engine.Managed.Profiler -> Editor`.
* **Serialization.** Scene and asset formats, the handle encoding, the shader reload and
  invalidation semantics and the `.vsfo` container contract are untouched.

## 6. Build and staging edits

* **Solution.** `VspEngine.slnx` now has `/Runtime/` (seven static libraries + `Engine.Native`
+ three managed), `/Programs/` and `/Tests/`; the retired project paths appear nowhere.
  Twenty projects total, of which exactly seven are native `StaticLibrary` projects in both
  configurations.
* **Shared props.** `MSBuild/VspEngine.props` gained `VspProgramsRoot` and
  `VspTestsRoot` beside `VspRuntimeRoot`; the compiler contract, output directories,
  per-configuration third-party libraries and v145 toolset are unchanged.
* **Host linker.** The twelve old archive inputs became seven
  (`ScriptBackend.lib`, `Core.lib`, `Resource.lib`, `RHI.lib`, `Renderer.lib`,
  `Physics.lib`, `Platforms.lib`), and `/WHOLEARCHIVE:` moved from `VspInterop.lib` to
  `ScriptBackend.lib` so the P/Invoke-only exports survive a Release link. Map generation,
  the staging target and the interop-surface target stayed on the `Engine.Native` project.
* **Managed projects.** The relocated projects import `Runtime/Managed/Managed.Build.props`
  from their own `Directory.Build.props`, so they keep `net10.0`/x64, the flat output
  directory and run-directory staging. `CollectManagedProjectPaths` in
  `Engine.BuildTool` scans `Runtime/Managed`, `Programs`, `Editor` and `Tests`, and still
  skips the build-tool library it is executing.
* **Staging.** `VspPaths.yaml` names the runtimeconfig at its new path and the native image
  as `Engine.Native.dll`; the launchers stage their manifests and runtimeconfig from
  `Engine/Source/Launch`. The staged Debug and Release trees hold `Engine.Native.dll`, both
  launchers, the managed assemblies, both manifests, the runtimeconfig, the shader/content
  payload and `VspBuildTool.exe`.

## 7. Checkpoints

Each step was built and, where it changes runtime behaviour, exercised before the next move
began. `MSBUILD_EXIT=0` is an MSBuild exit status; the verification rows are
`VerifyVisualStudioBuild.ps1`, which builds the mixed solution, checks every staged
artifact and then runs `Launch_Game.exe --silent --frames=120 --fixed-delta-time=16.6667`
and scans the engine log.

| Step | Change | Command | Result |
|---|---|---|---|
| 1 | baseline | `MSBuild VspEngine.slnx -p:Configuration=Debug` (and Release) | exit 0 / 0; 480 exports = 472 `Vsp*` + 8 `EngineHost_*` in both |
| 2 | scene into Resource | `MSBuild ... -p:Configuration=Debug` | exit 0; export set identical to baseline; smoke PASS |
| 3 | Vulkan into RHI | `MSBuild ... -p:Configuration=Debug` | exit 0; export set identical; smoke PASS |
| 4 | Render + UI into Renderer | `MSBuild ... -p:Configuration=Debug` | exit 0; export set identical; smoke PASS |
| 5 | Dotnet + Interop into ScriptBackend | `MSBuild ... -p:Configuration=Debug` | exit 0; export set identical (all 472 `Vsp*` still exported through `/WHOLEARCHIVE:ScriptBackend.lib`); smoke PASS |
| 6 | products out of Runtime | `MSBuild ... -p:Configuration=Debug` | exit 0; export set identical; `Editor.dll`, `VspTests.dll`, `VspBuildTool.exe` staged; smoke PASS |
| 7 | product relocation to `Engine.Native` | `MSBuild ... -p:Configuration=Debug` | exit 0; `Engine.Native.dll` export set identical to baseline; smoke PASS (see section 9) |
| final | Debug | `VerifyVisualStudioBuild.ps1 -Configuration Debug` | **PASS**: build 42.8 s / 0 warning lines, artifacts 24/24, smoke run 120 frames exit 0, 0 problem lines |
| final | Release | `VerifyVisualStudioBuild.ps1 -Configuration Release` | **PASS**: build 68.8 s / 0 warning lines, artifacts 24/24, smoke run 120 frames exit 0, 0 problem lines |
| final | acceptance | `RunAcceptance.ps1 -Configuration Debug -SkipBuild` | **PASS**: `Acceptance test passed.` exit 0 |

## 8. Evidence

Recorded under `Engine/Intermediate/MigrationEvidence/` (ignored build output, so the
comparison is not part of the change):

* `exports-baseline-<Configuration>.txt` / `exports-final-<Configuration>.txt` - the sorted
  export names of `Engine.Native.dll` before and after. **Both configurations: 480 names,
  identical**, so the ABI did not change shape.
* `git-status-baseline.txt` - the working-tree state before the restructure.
* `stagetest-listing.txt` - the file list of a from-scratch
  `VspBuildTool.exe stage --output <fresh dir>` payload, re-run after the relocation so it
  names `Engine.Native.dll`/`.pdb`: every product the run directory holds - the native
  image, both launchers, all managed assemblies, both manifests, the runtimeconfig,
  `VspBuildTool.exe`, `HLSLCC.exe` and the shader/content trees - with no missing entry.
* Transliteration-unit audit of the ten first-party native projects: **108 `ClCompile`
  entries from 106 unique files, 0 sources on disk that no project compiles, 0 listed
  sources missing from disk**. The two files listed twice are
  `Launch/Src/LaunchHost.cpp` and `Src/Windows/LaunchEntry.cpp`, compiled into
  each of the two launcher executables by design.
* The forced relink: deleting `Engine.Native.dll` and rebuilding the host project produced a
  link line naming exactly the seven archives
  (`Core.lib`, `Platforms.lib`, `RHI.lib`, `Renderer.lib`, `Resource.lib`, `Physics.lib`,
  `ScriptBackend.lib`) and `/WHOLEARCHIVE:".../lib/ScriptBackend.lib"`; the new image had
  the same 480 exports and completed a 120-frame smoke run with a clean log.
* `Interop surface: 472 native export(s), 472 managed P/Invoke(s). / OK` from
  `Engine/Tools/Build/VerifyInteropSurface.ps1`, which the host build runs as a post-build
  step.

The full acceptance run exercised the real frame path: a 640-frame game run with scripted
input, resize and capture, the demo's physics/camera behaviour (`Behaviour: 62/62 checks
passed`), offscreen/shadow/multiview rendering self-tests, native UI and text, the shader
container rejection tests, the editor drawing its windows (`Editor.dll` as the run's own
application assembly), and the build tool's shader mode; the suite's own totals were
`RESULT: 732/732 checks passed` and `RESULT: 37/37 checks passed` before
`Acceptance test passed.`

`VspBuildTool.exe compile` was run as the separate project-discovery check. It located the
moved projects - the running tool's own library was still skipped with
`CodeCompiler: Engine.BuildTool is the tool's own library; not rebuilt`, which can only match
the relocated `Programs/Engine.BuildTool` - and its solution build rebuilt the whole tree
from the new paths (all seven archives, `Engine.Native.dll`, `Engine.Managed`,
`Engine.Managed.UI`, `Editor`, `Engine.BuildTool`, `GameAssembly`, `VspBuildTool`). Its
per-project `dotnet build` stage then hit the sandbox's named-pipe restriction
(`Access to the path '\\.\pipe\LOCAL\dotnet_...' is denied`) - that is the documented
environment boundary for a confined host running a second compiler server, not a migration
failure: the same projects are built by the solution build, and by the acceptance run.

## 9. Follow-up relocation: Engine.Native, Launch, Editor

The product layout was tightened once more after the consolidation, without touching the
module set or the ABI:

| Before | After |
|---|---|
| `Engine/Source/Programs/EngineHost` (`EngineHost.dll`) | `Engine/Source/Runtime/Engine.Native` (`Engine.Native.dll`) |
| `Engine/Source/Programs/Launch` | `Engine/Source/Launch` |
| `Engine/Source/Programs/Editor` | `Engine/Source/Editor` |

* **The image is Engine.Native.dll.** The project kept its GUID, and the import library,
  export file and map follow the target name (`Engine.Native.lib`, `Engine.Native.exp`,
  `Engine.Native.map`). The launcher looks for `Engine.Native.dll` beside itself and falls
  back to the search path; `VspPaths.yaml` stages `Engine.Native.dll` and
  `Engine.Native.pdb`.
* **The C ABI kept its symbol names.** The DLL still exports the eight `EngineHost_*` entry
  points and the launchers still resolve those exact names, so the only managed change is
  the one library constant every `[DllImport]` uses
  (`NativeLibrary.Name = "Engine.Native"`). The header is
  `Runtime/Engine.Native/Public/Engine.Native/EngineHost.h`, and the internal headers
  `Internal/Engine.Native/{EngineInstance,WindowHost}.h`; the include namespace now matches
  the module.
* **Discovery follows the editor.** `CollectManagedProjectPaths` scans `Runtime/Managed`,
  `Programs`, `Editor` and `Tests`; the interop verifier scans the same managed roots.
  The test project reference (`../../Editor/Editor.csproj`) and the editor's
  `Directory.Build.props` import (`../Runtime/Managed/Managed.Build.props`) are one level
  shallower.
* **Solution.** `/Runtime/` now lists the seven static libraries, `Engine.Native` and the
  three managed assemblies; the launchers and the editor are listed under `/Programs/` even
  though their sources sit at the `Engine/Source` root.

Evidence for the relocation:

| Check | Command | Result |
|---|---|---|
| Debug build | `MSBuild VspEngine.slnx -p:Configuration=Debug` | exit 0 (the run directory stages `Engine.Native.dll` and no `EngineHost.dll`) |
| Debug run | `VerifyVisualStudioBuild.ps1 -Configuration Debug` | **PASS**: build 9.8 s / 0 warning lines, artifacts 24/24, smoke run 120 frames exit 0, clean log |
| Release run | `VerifyVisualStudioBuild.ps1 -Configuration Release` | **PASS**: build 62.2 s / 0 warning lines, artifacts 24/24, smoke run 120 frames exit 0, clean log |
| ABI | `dumpbin /exports Engine/Binaries/<Cfg>/Engine.Native.dll` | **480 names, identical to the pre-restructure baseline** in Debug and Release (472 `Vsp*` + 8 `EngineHost_*`) |
| Acceptance | `RunAcceptance.ps1 -Configuration Debug -SkipBuild` | **PASS**: `Acceptance test passed.` exit 0 |
| Staging | `VspBuildTool.exe stage --output <fresh dir>` | 137 files copied; the payload holds `Engine.Native.dll` and `Engine.Native.pdb` and no `EngineHost` image |

## 10. Deviations from the guide, and limitations

* **Archive names.** The guide's destination table names the build outputs `Core.lib`,
  `Platforms.lib`, `RHI.lib`, `Renderer.lib`, `Resource.lib`, `Physics.lib`,
  `ScriptBackend.lib`; that is what the seven projects now produce (its host-linker row says
  `VspScriptBackend.lib` - the same archive under its old name). Project files were renamed
  to match their modules.
* **One intermediate-directory leftover.** A stale, OS-locked `EngineHost.lib` from an
  earlier build could not be overwritten or deleted in this environment (the same class of
  leftover the earlier implementation report records). The Debug intermediate `lib`
  directory was rotated once to clear it; the locked copy now sits in
  `Engine/Intermediate/Object/Debug_x64/lib_stale_locked` and is not part of any build or
  run tree.
* **Documentation.** `docs/architecture/01-architecture-specification.md`, the
  `docs/architecture/modules/` documents and `README.md` were updated to the new layout;
  `02`-`05` are historical reports and carry a note saying so.
* **Environment limits.** The acceptance suite needs a Vulkan-capable device and a desktop
  session; the runs recorded in this report executed on the same machine as the baseline, so
  any failure shared with the baseline is a pre-existing one, not a restructure regression.
  One pre-existing documentation drift was found while updating the documents and is left
  alone deliberately: the bridge-protocol prose in `README.md`, `01-architecture-specification.md`
  and the `modules/` documents still describes the old 12-slot bridge table, while the code
  has been protocol v2 (two header slots plus 13 function slots, `bridgeFunctionCount: 15`)
  for some time; and some documents still present the deleted `launch.yaml`. Neither was
  touched by this restructure and both are recorded for a separate documentation pass.
* **Project files are the source of truth.** The ten native project files were written from
  the module directories so that each lists every translation unit once; they are ordinary
  committed build descriptions from here on, and nothing in the build regenerates them.