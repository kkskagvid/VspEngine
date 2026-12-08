# Pre-migration runtime baseline

Step 1 of [06-runtime-restructure-guide.md](06-runtime-restructure-guide.md): the state of this tree before `Engine/Source/Runtime` is restructured, recorded so every later step can be compared with it.

- Repository: `C:\Users\Yulin\Desktop\Project\VspEngine` (MSYS bash), sampled 2026-12-01 19:05-19:14 +08:00.
- HEAD: `6bbf230 Update v0.1.1119.0`.
- A build was running in this tree while the sample was taken: `Engine/Binaries/Debug` managed outputs were rewritten at 19:08 and `Engine/Binaries/Debug/EngineHost.dll` was a 0-byte file at 19:09:53. No build or MSBuild was run for this report and no file was modified except this one.
- Tools: git, MSYS bash, Windows Python 3.14.7 at `C:/miniconda3/python.exe` (ElementTree + regex parsers over solution/project/source files), VS 2026 `dumpbin` 14.52.37029.0 at `C:/Program Files/Microsoft Visual Studio/18/Community/VC/Tools/MSVC/14.52.37025/bin/Hostx64/x64/dumpbin.exe`.
- Sample window: git status 19:08, solution/project parse 19:09-19:10, dumpbin 19:09, interop scan 19:12, payload 19:11. All numbers below are from that window.
- **Tree drift while the report was being written:** at 19:17 four new untracked files appeared under the runtime tree - `Engine/Source/Runtime/Core/Core.vcxproj`, `Core/Core.vcxproj.filters`, `Engine/Source/Runtime/Platforms/Platforms.vcxproj`, `Platforms/Platforms.vcxproj.filters` (they look like the start of the migration). They are NOT in the baseline below; `VspEngine.slnx` still names `VspCore.vcxproj` and `VspPlatforms.vcxproj`, which are unchanged. So a `git status --short` run after 19:17 shows 205 entries (154 M / 36 D / 15 ??), not the 201 captured at 19:08.

## 1. Working tree

    $ git status --short | wc -l
    201
    $ git status --porcelain | cut -c1-2 | sort | uniq -c
        36  D
       154  M
        11  ??
    $ git log --oneline -3
    6bbf230 Update v0.1.1119.0
    e2e67bd Update
    5de73e9 Update

`git status --short` has **201 entries: 154 modified, 36 deleted, 11 untracked**. HEAD is `6bbf230`; the tree is far ahead of it.

**Modified (154)** - grouped by location (counts are exact; the per-file rows are exactly the ` M` lines of `git status --short`):
- `Assembly` (2): `Assembly.csproj`, `Assets/Scripts/Rendering/LitCubeRenderPipeline.cs`
- `Engine/Resources` (4): `Config/VspPaths.yaml`, `Resource/{engine,render,ui-native}.yaml`
- `Engine/Source/Programs` (9): `HLSLCC/{HLSLCC,HLSLCCLib}.vcxproj` (+`.filters`), `HLSLCC/VsfoWriter.{cpp,h}`, `VspBuildTool.Managed/{BuildToolRunner.cs,Program.cs,README.md}`
- `Engine/Source/Runtime` (126): Core 14, Host 9, Interop 8, Launch 3, Managed 37, Physics 4, Platforms 4, RHI 4, Render 5, Resource 6, ScriptBackend 3, UI 3, VulkanRHI 5, World 21
- `Engine/Tools` (12): Acceptance 9, Build 3
- `MSBuild` (1): `MSBuild/VspEngine.props`

**Deleted (36):**
- `Engine/Resources/Resource/launch.yaml`
- `Engine/Source/Programs/HLSLCC/VsfoFormat.h`
- 16 removed `CMakeLists.txt` under `Engine/Source/Runtime`: DotnetHost, EngineHost, Host/Dotnet, Host/Engine, Interop, Launch, Managed, Physics, Platforms, RHI, Render, Resource, ScriptBackend, UI, VulkanRHI, World
- `Engine/Source/Runtime/Core`: `Public/Core/String/StringConv.h`, `Public/Core/Templates/Memory.h`, `Src/String/StringConv.cpp`
- `Engine/Source/Runtime/Interop/Src/SoftBodyExport.cpp`
- `Engine/Source/Runtime/Managed/Engine.Managed/Physics/{Particles,SoftBody}.cs`
- `Engine/Source/Runtime/Physics`: `Public/Physics/{ParticleSystem,Particles,SoftBody,SoftBodySolver}.h`, `Src/{ParticleSystem,Particles,SoftBody,SoftBodySolver}.cpp`
- `docs/Coding Standard.md`, `docs/Development.md`, `docs/QA.md`, `docs/Task.md`

**Untracked (11 entries):**
- `Engine/Source/Runtime/Managed/Engine.Managed/EngineSelfTests.cs`
- `Engine/Source/Runtime/Managed/Engine.Managed/Impl/SelfTestImpl.cs`
- `Engine/Source/Runtime/Managed/Engine.Managed/NativeLibrary.cs`
- `Engine/Source/Runtime/Managed/Tests/Assets/SceneSerializationSelfTest.cs`
- `Engine/Source/Runtime/Managed/Tests/BridgeHostSelfTest.cs`
- `Engine/Source/Runtime/Managed/Tests/World/` (1 file: `WorldPhysicsShaderSelfTest.cs`)
- `Engine/Source/Runtime/Resource/Public/Resource/SubsystemConfig.h`
- `Engine/Source/Runtime/Resource/Src/SubsystemConfig.cpp`
- `Engine/Tools/Build/VerifyInteropSurface.ps1`
- `README.md`
- `docs/architecture/` (12 files: six numbered reports including the migration guide, plus `modules/00..05`)

Note: this report itself is created after the sample (a 12th untracked entry inside the already-untracked `docs/architecture/`). Additionally, the four project files listed in the tree-drift note above appeared at 19:17, after all measurements, and are not part of this baseline.

## 2. Solution membership

Command: Python ElementTree over `VspEngine.slnx` (`Folder`/`Project[Path, Id]` and `BuildDependency[Project]`) plus `ConfigurationType` from every project. `VspEngine.slnx` declares **25 projects**; each native `Id` GUID equals the `ProjectGuid` in its `.vcxproj` (0 mismatches); the 8 `.csproj` have no GUID.

| Group | Project | Path | GUID | ConfigurationType | BuildDependency |
|---|---|---|---|---|---|
| native static (12) | VspCore | Engine/Source/Runtime/Core/VspCore.vcxproj | {39EB890A-96A4-1FCA-4255-BC8C17235E90} | StaticLibrary | - |
| native static (12) | VspWorld | Engine/Source/Runtime/World/VspWorld.vcxproj | {4356ABD6-406A-F972-3B9F-012CF3E126F5} | StaticLibrary | - |
| native static (12) | VspRHI | Engine/Source/Runtime/RHI/VspRHI.vcxproj | {C510F48C-D8AC-89A8-E6AA-45B096DF9021} | StaticLibrary | - |
| native static (12) | VspVulkanRHI | Engine/Source/Runtime/VulkanRHI/VspVulkanRHI.vcxproj | {18826A15-35D3-AFAB-A114-18D43D6054CB} | StaticLibrary | - |
| native static (12) | VspResource | Engine/Source/Runtime/Resource/VspResource.vcxproj | {43ABC41D-0C21-D8B5-C378-9B991A82282A} | StaticLibrary | - |
| native static (12) | VspPhysics | Engine/Source/Runtime/Physics/VspPhysics.vcxproj | {FB167178-3186-1E60-B634-21984133154E} | StaticLibrary | - |
| native static (12) | VspUI | Engine/Source/Runtime/UI/VspUI.vcxproj | {C8F18374-009E-25B2-ECCB-235B81493845} | StaticLibrary | - |
| native static (12) | VspRender | Engine/Source/Runtime/Render/VspRender.vcxproj | {8116D6E7-231B-D2D9-B159-B813DA94B180} | StaticLibrary | - |
| native static (12) | VspPlatforms | Engine/Source/Runtime/Platforms/VspPlatforms.vcxproj | {DF8BCD0F-9D70-D698-721A-F95E4BC66AB8} | StaticLibrary | - |
| native static (12) | VspDotnetHost | Engine/Source/Runtime/Host/Dotnet/VspDotnetHost.vcxproj | {A8C81E78-85FF-2815-AC62-EE1DDEC95E31} | StaticLibrary | - |
| native static (12) | VspScriptBackend | Engine/Source/Runtime/ScriptBackend/VspScriptBackend.vcxproj | {7BFE36DE-BE24-D980-4034-77A795E27C62} | StaticLibrary | - |
| native static (12) | VspInterop | Engine/Source/Runtime/Interop/VspInterop.vcxproj | {AB921EF9-592B-C1ED-D4AF-11B023EF35AF} | StaticLibrary | - |
| host DLL (1) | EngineHost | Engine/Source/Runtime/Host/Engine/EngineHost.vcxproj | {3D65E2D1-E30D-73AD-6CD9-FD2037D5FAFD} | DynamicLibrary | - |
| executable (2) | Launch_Game | Engine/Source/Runtime/Launch/Launch_Game.vcxproj | {7BF9D653-B7CB-B772-D178-BCAD68044172} | Application | Managed/Engine.Managed.Profiler.csproj, Managed/Editor/Editor.csproj, Assembly/Assembly.csproj |
| executable (2) | Launch_Editor | Engine/Source/Runtime/Launch/Launch_Editor.vcxproj | {E80D9B13-97AE-34BE-1B77-B15AABE2E63A} | Application | Managed/Engine.Managed.Profiler.csproj, Managed/Editor/Editor.csproj, Assembly/Assembly.csproj, Programs/VspBuildTool.Managed/VspBuildTool.Managed.csproj |
| managed (6) | Engine.Managed | Engine/Source/Runtime/Managed/Engine.Managed/Engine.Managed.csproj | - | Library (SDK) | Programs/HLSLCC/HLSLCC.vcxproj |
| managed (6) | Engine.Managed.UI | Engine/Source/Runtime/Managed/Engine.Managed.UI/Engine.Managed.UI.csproj | - | Library (SDK) | - |
| managed (6) | Engine.Managed.Profiler | Engine/Source/Runtime/Managed/Engine.Managed.Profiler/Engine.Managed.Profiler.csproj | - | Library (SDK) | - |
| managed (6) | Editor | Engine/Source/Runtime/Managed/Editor/Editor.csproj | - | Library (SDK) | - |
| managed (6) | Engine.BuildTool | Engine/Source/Runtime/Managed/Engine.BuildTool/Engine.BuildTool.csproj | - | Library (SDK) | - |
| managed (6) | VspTests | Engine/Source/Runtime/Managed/Tests/VspTests.csproj | - | Library (SDK) | - |
| other (4) | HLSLCCLib | Engine/Source/Programs/HLSLCC/HLSLCCLib.vcxproj | {C6120F30-7A8C-33CB-92D1-1F17134E1814} | StaticLibrary | - |
| other (4) | HLSLCC | Engine/Source/Programs/HLSLCC/HLSLCC.vcxproj | {16B1695B-EEEC-046E-DA33-2DE36D47917B} | Application | - |
| other (4) | Assembly (game) | Assembly/Assembly.csproj | - | Library (SDK) | Programs/HLSLCC/HLSLCC.vcxproj |
| other (4) | VspBuildTool.Managed | Engine/Source/Programs/VspBuildTool.Managed/VspBuildTool.Managed.csproj | - | Exe (SDK) | - |

- 12 + 1 + 2 + 6 = 21 projects inside the runtime grouping; the solution adds HLSLCCLib (static), HLSLCC (exe), Assembly (managed game) and VspBuildTool.Managed (managed CLI) = 25.
- Only BuildDependency edges in the solution (full paths): Launch_Game -> Engine/Source/Runtime/Managed/Engine.Managed.Profiler/Engine.Managed.Profiler.csproj, Engine/Source/Runtime/Managed/Editor/Editor.csproj, Assembly/Assembly.csproj; Launch_Editor -> the same three + Engine/Source/Programs/VspBuildTool.Managed/VspBuildTool.Managed.csproj; Engine.Managed -> Engine/Source/Programs/HLSLCC/HLSLCC.vcxproj; Assembly -> Engine/Source/Programs/HLSLCC/HLSLCC.vcxproj. The table abbreviates these; there are no other BuildDependency entries.
- `VspDotnetHost` is a **StaticLibrary** despite "Host" in its name (the bridge is linked into EngineHost); the only DynamicLibrary is `EngineHost`.

## 3. Native compile inventory

Command: Python ElementTree over all 17 native `.vcxproj`: `ConfigurationType`, `ClCompile`/`ClInclude` item counts, `ItemDefinitionGroup/ClCompile/AdditionalIncludeDirectories|PreprocessorDefinitions`, `ProjectReference`, `ItemDefinitionGroup/Link/AdditionalDependencies|AdditionalOptions`. Every project has ONE unconditional ItemDefinitionGroup, so the values below are identical in Debug|x64 and Release|x64; configuration differences come from `MSBuild/VspEngine.props`.

| Project | Type | ClCompile | ClInclude | ProjectReferences |
|---|---|---|---|---|
| VspCore | StaticLibrary | 27 | 49 | - |
| VspWorld | StaticLibrary | 15 | 16 | VspCore |
| VspRHI | StaticLibrary | 2 | 5 | VspCore |
| VspVulkanRHI | StaticLibrary | 12 | 12 | VspRHI, VspCore |
| VspResource | StaticLibrary | 5 | 5 | VspWorld, VspRHI, VspCore |
| VspPhysics | StaticLibrary | 3 | 3 | VspWorld, VspCore |
| VspUI | StaticLibrary | 7 | 7 | VspCore, VspResource, VspRHI |
| VspRender | StaticLibrary | 4 | 4 | VspWorld, VspResource, VspRHI, VspUI, VspCore |
| VspPlatforms | StaticLibrary | 3 | 2 | VspCore |
| VspDotnetHost | StaticLibrary | 1 | 2 | VspCore |
| VspScriptBackend | StaticLibrary | 1 | 2 | VspCore, VspDotnetHost |
| VspInterop | StaticLibrary | 20 | 6 | VspScriptBackend, VspWorld, VspResource, VspRender, VspPhysics, VspUI, VspRHI, VspCore |
| EngineHost | DynamicLibrary | 4 | 3 | VspInterop, VspScriptBackend, VspRender, VspPhysics, VspResource, VspWorld, VspUI, VspVulkanRHI, VspRHI, VspPlatforms, VspCore, VspDotnetHost (all 12, all LinkLibraryDependencies=false) |
| Launch_Game | Application | 2 | 2 | EngineHost (LinkLibraryDependencies=false) |
| Launch_Editor | Application | 2 | 2 | EngineHost (LinkLibraryDependencies=false) |
| HLSLCCLib | StaticLibrary | 15 | 15 | - |
| HLSLCC | Application | 1 | 15 | HLSLCCLib |
| **total** | | **124** | **150** | |

Abbreviations: `R:` = `$(VspRuntimeRoot)`, `T:` = `$(VspThirdPartyRoot)`, `S:` = `$(VspSourceRoot)`, `P:` = `$(ProjectDir)`. Directories end with `%(AdditionalIncludeDirectories)` and all runtime defines end with `%(PreprocessorDefinitions)` (inherited, not repeated). `T:ICU/...` = `T:ICU/icu4c-77_1/include`, `T:FreeType2/...` = `T:FreeType2/freetype-2.14.3/include`, `T:dotnet/...` = `T:dotnet/runtime10.0.10`.

- **VspCore** - inc: R:Core/Public; R:Core/Internal; T:ICU/icu4c-77_1/include; T:fmt/include. def: ENGINE_ENABLE_PROFILER=1; U_STATIC_IMPLEMENTATION.
- **VspWorld** - inc: R:World/Public; R:Core/Public; T:ICU/...; T:fmt/include. def: common.
- **VspRHI** - inc: R:RHI/Public; R:Core/Public; T:ICU/...; T:fmt/include. def: common.
- **VspVulkanRHI** - inc: R:VulkanRHI/Public; R:VulkanRHI/Internal; T:Vulkan/Include; T:glm; R:RHI/Public; R:Core/Public; T:ICU/...; T:fmt/include. def: common.
- **VspResource** - inc: R:Resource/Public; R:World/Public; R:Core/Public; T:ICU/...; T:fmt/include; R:RHI/Public. def: common.
- **VspPhysics** - inc: R:Physics/Public; R:World/Public; R:Core/Public; T:ICU/...; T:fmt/include. def: common.
- **VspUI** - inc: R:UI/Public; R:UI/Internal; T:FreeType2/freetype-2.14.3/include; R:Core/Public; T:ICU/...; T:fmt/include; R:Resource/Public; R:World/Public; R:RHI/Public. def: common.
- **VspRender** - inc: R:Render/Public; R:World/Public; R:Core/Public; T:ICU/...; T:fmt/include; R:Resource/Public; R:RHI/Public; R:UI/Public; T:FreeType2/... . def: common.
- **VspPlatforms** - inc: R:Platforms/Public; R:Platforms/Internal; R:Core/Public; T:ICU/...; T:fmt/include. def: common.
- **VspDotnetHost** - inc: R:Host/Dotnet/Public; T:dotnet/runtime10.0.10; R:Core/Public; T:ICU/...; T:fmt/include. def: common.
- **VspScriptBackend** - inc: R:ScriptBackend/Public; R:Core/Public; T:ICU/...; T:fmt/include; R:Host/Dotnet/Public; T:dotnet/runtime10.0.10. def: common.
- **VspInterop** - inc: R:Interop/Public; T:ICU/...; R:ScriptBackend/Public; R:Core/Public; T:fmt/include; R:Host/Dotnet/Public; T:dotnet/runtime10.0.10; R:World/Public; R:Resource/Public; R:RHI/Public; R:Render/Public; R:UI/Public; T:FreeType2/...; R:Physics/Public. def: common.
- **EngineHost** - inc: R:Host/Engine/Public; R:Host/Engine/Internal; T:ICU/...; T:FreeType2/...; T:Vulkan/Include; T:glm; R:Interop/Public; R:ScriptBackend/Public; R:Core/Public; T:fmt/include; R:Host/Dotnet/Public; T:dotnet/runtime10.0.10; R:World/Public; R:Resource/Public; R:RHI/Public; R:Render/Public; R:UI/Public; R:Physics/Public; R:VulkanRHI/Public; R:Platforms/Public. def: ENGINE_ENABLE_PROFILER=1; ENGINE_HOST_EXPORTS; U_STATIC_IMPLEMENTATION. Link deps: ICU, FreeType, Vulkan libs + `$(VspLibDir)`/VspInterop.lib, VspScriptBackend.lib, VspCore.lib, VspDotnetHost.lib, VspWorld.lib, VspResource.lib, VspRHI.lib, VspRender.lib, VspUI.lib, VspPhysics.lib, VspVulkanRHI.lib, VspPlatforms.lib + advapi32, user32, gdi32, shell32, ole32, dbghelp. Link option: `/WHOLEARCHIVE:"$(VspLibDir)VspInterop.lib"`. Also ImportLibrary -> `$(VspLibDir)EngineHost.lib`, GenerateMapFile -> `$(VspRunDir)EngineHost.map`, and post-build targets `StageRunDirectory` (runs `Engine/Tools/Build/StageRuntime.ps1`) and `VerifyInteropSurface` (runs `Engine/Tools/Build/VerifyInteropSurface.ps1`).
- **Launch_Game / Launch_Editor** - inc: R:Host/Engine/Public; R:Launch/Public. def: `VSP_MANIFEST_FILE_NAME="game.manifest"` / `VSP_MANIFEST_FILE_NAME="editor.manifest"`; _WINDOWS. Link: user32; shell32; advapi32. Non-compile items: `Resource\Launch.rc`, `Resource\LaunchIcon.ico`, `Manifests\{game,editor}.manifest`, `Config\Launch.runtimeconfig.json` (the last is also staged by VspPaths.yaml).
- **HLSLCCLib** - inc: P:; S:; R:Core/Public; T:dxc/inc. def: _HAS_EXCEPTIONS=0; _CRT_SECURE_NO_WARNINGS. No refs/link.
- **HLSLCC** - inc: P:; S:; T:dxc/inc. def: _CONSOLE; _HAS_EXCEPTIONS=0; _CRT_SECURE_NO_WARNINGS. Link: `$(VspLibDir)HLSLCCLib.lib`.
- No static library declares Link AdditionalDependencies or AdditionalOptions.

## 4. Managed membership

Command: Python ElementTree over the 8 `.csproj` plus `Engine/Source/Runtime/Managed/Managed.Build.props`; `InternalsVisibleTo` found by grep (`grep -rn InternalsVisibleTo ... --include=*.csproj` plus the shared props). All 8 are `net10.0`/x64 SDK projects; `Managed.Build.props` supplies `TargetFramework` (line 27), `OutputType Library` (line 35), `Platforms x64` (line 36) and the flat output directory `Engine/Binaries/<Configuration>/`. `Managed/Directory.Build.props:7` imports it for the managed tree and `Assembly/Directory.Build.props:10` imports it for the game.

| Project | AssemblyName | RootNamespace | TFM / OutputType | ProjectReferences | InternalsVisibleTo |
|---|---|---|---|---|---|
| Managed/Engine.Managed | Engine.Managed | VspEngine | net10.0 / Library | (none) | Engine.Managed.UI |
| Managed/Engine.Managed.UI | Engine.Managed.UI | VspEngine.UI | net10.0 / Library | Engine.Managed | - |
| Managed/Engine.Managed.Profiler | Engine.Managed.Profiler | VspEngine.Profiler | net10.0 / Library | Engine.Managed.UI | - |
| Managed/Editor | Editor | VspEditor | net10.0 / Library | Engine.Managed, Engine.Managed.UI | VspTests |
| Managed/Engine.BuildTool | Engine.BuildTool | VspEngine.BuildTool | net10.0 / Library | (none) | - |
| Managed/Tests | VspTests | VspTests | net10.0 / Library | Editor, Engine.BuildTool, Engine.Managed, Engine.Managed.UI | - |
| Assembly (game) | GameAssembly | Assembly | net10.0 / Library | Engine.Managed, Engine.Managed.UI | - |
| Programs/VspBuildTool.Managed (CLI) | VspBuildTool | VspBuildTool | net10.0 / Exe | Engine.BuildTool | - |

- InternalsVisibleTo is declared as an `AssemblyAttribute` item: `Engine.Managed.csproj:30-32` grants it to `Engine.Managed.UI`; `Editor.csproj:32-34` grants it to `VspTests`. `VspTests.csproj:14` only mentions the word in a comment. No other project declares one.
- Reference direction confirmed: `Engine.Managed.Profiler -> Engine.Managed.UI -> Engine.Managed` (Profiler references UI, UI references Engine.Managed, and there is no reference in the opposite direction). Editor and Assembly both reference Engine.Managed + Engine.Managed.UI; VspTests references Editor + Engine.BuildTool + Engine.Managed + Engine.Managed.UI; the CLI references Engine.BuildTool only.
- Project/assembly names confirmed present: Engine.Managed, Engine.Managed.UI, Engine.Managed.Profiler, Editor, Engine.BuildTool, VspTests. `Editor` is also the assembly name (`AssemblyName>Editor`), and the game assembly is `GameAssembly`.

## 5. Exported names (staged binaries)

Command (VS 2026 dumpbin from the exact version directory found with `ls`):

    $ "/c/Program Files/Microsoft Visual Studio/18/Community/VC/Tools/MSVC/14.52.37025/bin/Hostx64/x64/dumpbin.exe" -exports Engine/Binaries/Release/EngineHost.dll
    Microsoft (R) COFF/PE Dumper Version 14.52.37029.0
    ...
           1 ordinal base
         548 number of functions
         548 number of names

- `Engine/Binaries/Release/EngineHost.dll`: 3,115,008 bytes, mtime 2026-11-13 23:54 (staged before the later source edits). **548 exported names total: 6 `EngineHost_*` + 542 `Vsp*` + 0 others.**
- Sorted `EngineHost_*` exports (6): `EngineHost_Create`, `EngineHost_Destroy`, `EngineHost_Initialize`, `EngineHost_LoadAssembly`, `EngineHost_Shutdown`, `EngineHost_Tick`. The source header declares 8 (`EngineHost/EngineHost.h:126-173`) and the launcher resolves all 8 with `GetProcAddress` (`LaunchHost.cpp:573-580`): `EngineHost_RequestExit` and `EngineHost_SimulateFatalError` are MISSING from this staged DLL.
- `Engine/Binaries/Debug/EngineHost.dll`: the file exists but is **0 bytes** (mtime 2026-12-01 19:09:53, rewritten by the in-progress build). `dumpbin -exports` reports `fatal error LNK1136: invalid or corrupt file`, so no Debug export list could be recorded; it was not rebuilt.
- Managed import scan: `grep -rn "DllImport" Engine/Source/Runtime/Managed --include=*.cs | grep -v /obj/` returns 475 lines; 3 are prose comments, leaving **472 `[DllImport]` declarations in 23 .cs files**. All bind through `NativeLibrary.Name` = `"EngineHost"` (`Engine.Managed/NativeLibrary.cs:15`); 0 use an explicit `EntryPoint` (the 13 `EntryPoint` grep hits are unrelated: `UnmanagedCallersOnly` and `GetPassEntryPointName`). **Distinct managed import names: 472; duplicate names: 0; arity extracted for all 472.**
- Staged-DLL vs current source: of the 542 staged `Vsp*` names, 78 no longer exist in source and 8 source names are absent from the DLL. The 78 staged-only are 42 `VspParticleSystem_*`, 33 `VspSoftBody_*`, `VspLayout_SetProperty`, `VspMeshFilter_GetOwnerGameObject`, `VspMeshRenderer_GetOwnerGameObject`; the 8 source-only are `VspPhysicsWorld_RunSelfTest`, `VspScene_RunSelfTest`, `VspShaderAsset_Destroy`, `VspShaderLibrary_{ClearCache,GetLiveShaderCount,InvalidateShader,ReloadShader,RunSelfTest}`. The staged Release host therefore predates the working tree and is not a valid ABI reference for current sources.

## 6. Managed import vs native export arity

Command 1 - Python regex scan: every `CSHARP_EXPORT <return> <name>(<params>)` in `Engine/Source/Runtime/Interop/Src/*.cpp` (paren-matched, top-level commas -> arity) vs every `[DllImport]` + `extern` declaration in `Engine/Source/Runtime/Managed/**/*.cs` (EntryPoint or method name, same arity rule).

Command 2 - the repository's own source checker:

    $ powershell -NoProfile -ExecutionPolicy Bypass -File Engine/Tools/Build/VerifyInteropSurface.ps1
    Interop surface: 472 native export(s), 472 managed P/Invoke(s).
    Interop surface OK: names and arity match in both directions.
    $ echo $?
    0

- Native side: `grep -c CSHARP_EXPORT` over the 16 `Interop/Src/*.cpp` = 472 declarations (the only other 2 occurrences in `Interop` are the macro definition at `Public/Interop/InteropExport.h:7,9`; the public headers declare no exported function). **472 distinct names, 0 duplicates.**
- Per-file native export counts: `PhysicsExport 68, RhiExport 51, NativeExport 47, MeshExport 47, AssetExport 43, SceneExport 41, MathExport 37, CameraExport 36, UiExport 31, DirectionalLightExport 21, I18NExport 17, TextExport 13, ResourceExport 8, ConfigExport 7, ProfilerExport 3, PathsExport 2` (= 472). `Cursor.cpp, Input.cpp, Interop.cpp, ScriptHost.cpp` declare 0.
- Managed side: **472 distinct names** - exactly the same set: 0 native-only names, 0 managed-only names, 0 arity mismatches.
- **Verdict: the guide claim of 472 native export declarations / 472 managed imports with matching arity is CONFIRMED for the current sources.** It is a source-level contract only at this point: the staged Release DLL exposes 542 `Vsp*` names (stale, section 5) and the Debug DLL cannot be read.

## 7. Staged payload

Command: Python `os.walk` over `Engine/Binaries/Release` (top level in full, then a total per well-known subfolder).

`Engine/Binaries/Release`: **154 files / 56,459,297 bytes** = 43 top-level files + 9 directories. (`Engine/Binaries/Debug` currently holds 210 files / 95,009,635 bytes, but its `EngineHost.dll` is 0 bytes - see section 5.)

Top-level files (bytes):

    8 run logs 2026-10-29..11-14: 18321, 18708, 18708, 32050, 20804, 33750, 33802, 33930
    Editor.dll                            82944    Editor.pdb                             34700
    Engine.BuildTool.dll                  86528    Engine.BuildTool.pdb                   41396
    Engine.Managed.Profiler.dll            7680    Engine.Managed.Profiler.pdb            12480
    Engine.Managed.UI.dll                116736    Engine.Managed.UI.pdb                  52456
    Engine.Managed.dll                   218624    Engine.Managed.pdb                     84576
    EngineHost.dll                      3115008    EngineHost.ilk                       8814330
    EngineHost.map                      3512086    EngineHost.pdb                      18647040
    GameAssembly.dll                      70144    GameAssembly.pdb                       28260
    HLSLCC.exe                           748032    HLSLCC.ilk                          2015298
    HLSLCC.pdb                          6852608    Launch.runtimeconfig.json                293
    Launch_Editor.exe                    385024    Launch_Editor.ilk                    1030360
    Launch_Editor.pdb                   3977216    Launch_Game.exe                       385024
    Launch_Game.ilk                     1030284    Launch_Game.pdb                      3977216
    VspBuildTool.dll                      22016    VspBuildTool.exe                      162304
    VspBuildTool.pdb                      14580    VspBuildTool.runtimeconfig.json          342
    VspTests.dll                          56832    VspTests.pdb                           20580
    editor.manifest                         195    game.manifest                            169
    hlslcc.yaml                            1932

| Subfolder | Files | Bytes | Contents |
|---|---|---|---|
| Assets | 19 | 174,090 | copied game content: `Scripts/` (11 .cs), `Shaders/` (4), `Resource/` (4 .yaml) |
| Builtin | 8 | 45,858 | `Vsp/*.hlsl` builtin shader library |
| Config | 2 | 7,249 | `DemoProject.yaml`, `VspPaths.yaml` |
| Locales | 2 | 1,075 | `en-US.yaml`, `zh-CN.yaml` |
| Project | 1 | 1,083 | `Config.yaml` (project descriptor) |
| Resource | 8 | 16,170 | `editor.yaml, engine.yaml, launch.yaml, profiler.yaml, render.managed.yaml, render.yaml, ui-native.yaml, ui.yaml` |
| Shaders | 69 | 252,859 | compiled shader payload |
| Ui | 1 | 1,469 | `DemoHud.yaml` |
| lib.removed | 1 | 144,078 | `EngineHost.lib` (host import library moved aside) |

Notes for comparison: the staged binaries date from 2026-11-13/14, older than the working tree (section 5); `Resource/launch.yaml` is still staged even though its source file is deleted (section 1). Compare payload by file names + sizes/counts and by the section 5 export list - not by timestamps.

## 8. Scripts and config touchpoints

Scope: every file under `Engine/Tools`, `MSBuild`, `Engine/Resources` and `Assembly` that references a runtime project path or library name. Command: a case-insensitive `grep -rniE` over those trees (`--exclude-dir=obj --exclude-dir=bin`) with the runtime project names/paths, then a token-by-token `grep -rniF` coverage check for `VspCore, VspWorld, VspRHI, VspVulkanRHI, VspResource, VspPhysics, VspUI, VspRender, VspPlatforms, VspDotnetHost, VspScriptBackend, VspInterop, VspCore.lib, Runtime/Host, Runtime/Launch, Managed/Editor, Managed/Tests, Managed/Engine.BuildTool, Interop`. Result: **23 files contain any match; 12 of them contain a real path/name that must change (A); the other 11 contain only preserved product names or comments (B).** Files in these four trees with zero matches are noted in B. No file in these four trees names a native runtime library (`*.lib`) other than in prose; the real link-input list is `EngineHost.vcxproj` (section 3), outside this scope.

**A. Must be edited when the runtime project paths/names change (12 files):**

- `Engine/Tools/Acceptance/RunAcceptance.ps1` - 128-133 (managed project paths: `Engine\Source\Runtime\Managed\Engine.Managed\Engine.Managed.csproj`, `...Engine.Managed.UI`, `...Engine.Managed.Profiler`, `...Editor\Editor.csproj`, `...Tests\VspTests.csproj`, `Assembly\Assembly.csproj`); 148-149 (`EngineHost.dll`); 154-155, 305, 308, 830, 897, 959, 995, 1025 (`Launch_Game.exe`); 1043, 1050, 1172, 1179, 1238, 1246 (`Launch_Editor.exe`); 939 (prose path `Engine/Source/Runtime/Core/Src/EngineSettings.cpp`).
- `Engine/Tools/Acceptance/RunAcceptance.VspEditor.ps1` - 39-40 (`...\Runtime\Managed\Editor\Editor.csproj`, `...\Runtime\Managed\Tests\VspTests.csproj`), 47 (prose `Engine/Source/Runtime/Managed/Tests`), 64-66, 86, 107, 218, 227 (`Launch_Editor.exe`).
- `Engine/Tools/Acceptance/RunAcceptance.VspEngine.ps1` - 31 (`...\Runtime\Managed\Engine.Managed\Engine.Managed.csproj`), 52-54, 67, 77, 80 (`Launch_Game.exe`).
- `Engine/Tools/Acceptance/RunAcceptance.VspCore.ps1` - 3, 7, 23, 39, 75, 136, 140 (`VspCore`/native-runtime wording), 43, 45 (`EngineHost.dll`), 48-50, 67, 70 (`Launch_Game.exe`).
- `Engine/Tools/Acceptance/RunAcceptance.Assembly.ps1` - 34 (`Assembly\Assembly.csproj`), 54-56, 94, 97 (`Launch_Game.exe`).
- `Engine/Tools/Acceptance/AcceptanceTestHelpers.ps1` - 12 (`VspCore` -> `RunAcceptance.VspCore.ps1` mapping), 43, 67 (`EngineHost.dll` + Launch executables), 69 (prose `Engine/Source/Runtime/Managed`).
- `Engine/Tools/Acceptance/VerifyShaderCompilation.ps1` - 683 (`...\Runtime\RHI\Public\RHI\ShaderBindings.h`), 739 (`...\Runtime\World\Public\World\ShaderReflection.h`), 679-681, 737 (prose `VspCore/Graphics`).
- `Engine/Tools/Build/VerifyInteropSurface.ps1` - 115 (native scan root `Engine\Source\Runtime\Interop`), 134 (managed scan root `Engine\Source\Runtime\Managed`), 6, 8, 241 (prose).
- `Engine/Tools/Build/VerifyVisualStudioBuild.ps1` - 505-508 (required staged names `EngineHost.dll`, `Launch_Game.exe`, `Launch_Editor.exe`, `HLSLCC.exe`), 600-614 (runs `VerifyInteropSurface.ps1`), 9, 17, 29, 59, 214, 637, 641-687 (prose + `Launch_Game.exe` smoke run).
- `Engine/Resources/Config/VspPaths.yaml` - 112 `sourceRelativePath: Engine\\Source\\Runtime\\Launch\\Config\\Launch.runtimeconfig.json` (the only real source path in configuration; must move with the launchers), 107-110, 115-116, 129-130 (staged product names `Launch_*.exe/pdb`, `EngineHost.dll/pdb`, `HLSLCC.exe/pdb`), 28 (`engineAssemblyFileName: Engine.Managed.dll` - assembly name, preserved).
- `Assembly/Assembly.csproj` - 35-36 (`..\Engine\Source\Runtime\Managed\Engine.Managed\Engine.Managed.csproj`, `...Engine.Managed.UI\Engine.Managed.UI.csproj`), 40/44 (prose HLSLCC build dependency).
- `Assembly/Directory.Build.props` - 10 (imports `..\Engine\Source\Runtime\Managed\Managed.Build.props`).

**B. Matches that need no path edit - preserved product names or comments (11 files); in-scope files with no match at all are also noted here:**

- `MSBuild/VspEngine.props` - only the tree layout: `VspRuntimeRoot=$(VspSourceRoot)Runtime\` (line 70), `VspLibDir=$(VspIntermediateDir)lib\` (95), `AdditionalLibraryDirectories=$(VspLibDir)` (163); comment at 122. No project names.
- `Engine/Tools/Build/StageRuntime.ps1` - stages from `Engine/Binaries/<Config>` + `Engine/Resources`; the only match is the comment at 7 (`EngineHost.vcxproj`'s post-build step).
- `Engine/Tools/Build/CompileShaders.ps1`, `Engine/Tools/Acceptance/RunAcceptance.HLSLCC.ps1`, `Engine/Tools/Acceptance/RunAcceptance.VspBuildTool.ps1` - HLSLCC/VspBuildTool product names only (not runtime projects).
- `Engine/Resources/Resource/*.yaml` - `engine.yaml:96` (`VspEngine.NativeBridge, Engine.Managed` - assembly name, preserved), `editor.yaml:183` (`HLSLCC.exe`); no runtime source paths.
- `Assembly/Assets/**` and `Assembly/Project/Config.yaml` - game content; `Config.yaml` lists staged assembly/PDB names only (`GameAssembly.dll`, `Engine.Managed.dll`, ...), no runtime source path.
- Comment-only historical `VspCore/Graphics/...` header paths (no build effect): `Engine/Resources/Shaders/Builtin/Vsp/Common.hlsl:9`, `ConstantBuffer.hlsl:8`, `Texture.hlsl:5`, `Engine/Resources/Shaders/Runtime/DepthPassCommon.hlsl:17`, `SceneViewCommon.hlsl:21`, `SHADOW_LAYOUT.md:59`, `Engine/Tools/Acceptance/Assets/MultiPassTest.vsf:15`, `UserBlockTest.vsf:9`, `Assembly/Assets/Shaders/LitCubeCommon.hlsl:20`.

**Summary of section 8:** 23 matching files = **12 edit targets** (A) + **11 with only preserved product names or comments** (B: `MSBuild/VspEngine.props`, the `StageRuntime.ps1:7` comment and the 9 comment-only shader files). The other files inspected in these four trees (HLSLCC/VspBuildTool scripts, `engine.yaml`, `editor.yaml`, `Assembly/Project/Config.yaml`, game assets) contain no match and need no path edit. Exact per-file `file:line` detail is in the bullet lists.

---

Baseline captured. Compare later steps against sections 1-2 (membership/counts, untouched), 3 (compile items/include roots/link inputs), 5-6 (export/import surface: 472/472 source-level; staged Release 542 `Vsp*` + 6 `EngineHost_*`), 7 (payload), and 8 (the 12 files that must be edited).
