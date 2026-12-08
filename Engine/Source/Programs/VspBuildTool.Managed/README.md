# VspBuildTool (C#)

The project build tool of VspEngine. It replaces the legacy C++ tool under
`Engine/Source/Programs/VspBuildTool/` and is a thin command-line front end over
the **Engine.BuildTool** library
(`Engine/Source/Programs/Engine.BuildTool`), so the same operations are
available to the editor and to the managed tests.

It is one of the projects of `VspEngine.slnx`, built through the .NET SDK, and
lands in the run directory as `Engine/Binaries/<Configuration>/VspBuildTool.exe`
- the location the editor and `Engine/Tools/Acceptance/RunAcceptance.VspBuildTool.ps1`
use.

## What it does

| Step | Command | Description |
| ---- | ------- | ----------- |
| Sources importer | `import` | Walks the project's asset directory and writes the engine-internal `<file>.meta` sidecar for every source file: file-format version, a **stable GUID** that survives renames, the importer type + its serialized version and the importer's settings (defaults per asset kind). Idempotent; orphaned sidecars are reported, never deleted. |
| Code compilation | `compile` | Builds the configured code: the managed projects through the .NET SDK and the native tree through the configured MSBuild. Failures are reported with the captured log and a non-zero exit. |
| Build & staging | `build` / `stage` | Copies the configured host executables, managed assemblies, content directories, configuration and compiled shaders into the run directory, makes the shipped .NET runtime reachable and creates the project content layout. |
| Packing | `pack` | Copies the staged run directory into the project's package output following the project descriptor's `packaging` settings (whole directories and single files) and writes `PackageManifest.yaml` with the project identity, every file's relative path, size and SHA-256. |
| Everything | `all` | `import` -> `compile` -> `stage` -> `shaders` -> `pack`. The shader step is part of a full build; `--no-shaders` is the explicit docs-only opt-out. |

The legacy shader mode is preserved byte for byte:
`VspBuildTool.exe --shaders --shader-source <dir> --output <dir> --hlslcc <path>`
compiles every `.vsf` with HLSLCC into `<output>/Shaders`, copies the `.vsf`
and `.hlsl` sources next to the results and prints
`VspBuildTool shader build finished: <N> shader(s) compiled into '<dir>'.`

## Usage

```
VspBuildTool import  --root <repo> [--project <Project/Config.yaml>] [--assets <dir>] [--dry-run]
VspBuildTool compile --root <repo> [--config Debug|Release] [--platform x64]
VspBuildTool stage   --root <repo> [--config Debug] [--output <runDir>] [--clean] [--list]
VspBuildTool build   --root <repo> [--config Debug] [--output <runDir>]
VspBuildTool pack    --root <repo> --project <Project/Config.yaml> [--output <packageDir>] [--dry-run]
VspBuildTool all     --root <repo> [--config Debug] [--no-shaders]
VspBuildTool --shaders --shader-source <dir> --output <dir> --hlslcc <path>
```

Default run directory: `<repo>/Engine/Binaries/<Configuration>`.
Default path configuration: `<repo>/Config/VspPaths.yaml` (`buildTool` section).
Default project descriptor: `<repo>/Assembly/Project/Config.yaml`.

`--no-shaders` is the explicit opt-out for a docs-only build: the shader step of
`build`/`all` is otherwise part of the build and a failed HLSLCC compile fails it.

Legacy flags (`--build`, `--clean`, `--list`, `--paths`, `--msbuild`,
`--runtime-source`, `--shader-source`, `--hlslcc`, `--root`, `--output`,
`--config`, `--platform`, `--verbose`) are accepted.

## Exit codes

`0` success (including `--help` and `--list`), `1` a step failed or refused,
`2` the command line is unusable.

## Building it

```
# The solution builds it with everything else:
MSBuild.exe VspEngine.slnx -p:Configuration=Debug -p:Platform=x64 -v:m -nologo

# or the project on its own:
dotnet build Engine/Source/Programs/VspBuildTool.Managed/VspBuildTool.Managed.csproj -c Debug -m:1
```

The .NET user profile is not writable in confined hosts, so set
`DOTNET_CLI_HOME` to a writable directory (the tool sets it for the
compilations it runs itself).
