<#
.SYNOPSIS
    The little every per-project acceptance script shares.

.DESCRIPTION
    ONE PROJECT, ONE ACCEPTANCE SCRIPT. The engine used to have a single runner
    that built the whole solution, compiled every shader and ran the whole demo,
    so a change to one project paid for every other project test. Each project
    now has its own runner next to this file:

        HLSLCC         -> RunAcceptance.HLSLCC.ps1
        VspCore        -> RunAcceptance.VspCore.ps1
        Engine.Managed -> RunAcceptance.VspEngine.ps1
        GameAssembly   -> RunAcceptance.Assembly.ps1
        Editor         -> RunAcceptance.VspEditor.ps1

    and RunAcceptance.ps1 runs them all, which is the full-project run.

    WHAT IS SHARED is exactly what would be WRONG to write five times: where the
    run directory is, how a project is built, how a GUI-subsystem process is
    started and waited for, and how the engine log is read and judged. Everything
    a script CHECKS is its own.
#>

# A line that says which project part of a full run is starting.
function Write-AcceptanceSection([string]$title)
{
    Write-Host ""
    Write-Host ("==================== " + $title + " ====================")
}

# ---------------------------------------------------------------------------
# Where things are
# ---------------------------------------------------------------------------

# The repository root, from any script in Engine/Tools/Acceptance.
function Get-RepositoryRoot
{
    return (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
}

# The tree a build fills. Empty means the standard build tree: the Visual Studio
# build stages the native runtime (Engine.Native.dll, the Launch executables) and the
# managed projects stage their assemblies and content in Engine/Binaries/<Configuration>.
function Resolve-OutputRoot([string]$outputRoot, [string]$repositoryRoot)
{
    if (-not $outputRoot)
    {
        $outputRoot = Join-Path $repositoryRoot "Engine"
    }
    return [System.IO.Path]::GetFullPath($outputRoot)
}

# The directory the run executables, the content and the managed assemblies live
# in. The build tree is FLAT now - one directory per configuration, no platform
# suffix: Engine/Binaries/<Configuration>. -Platform is kept in the parameter list
# because every caller still passes it; it no longer names a directory.
function Get-RunDirectory([string]$outputRoot, [string]$configuration, [string]$platform)
{
    return Join-Path $outputRoot ("Binaries\" + $configuration)
}

# ---------------------------------------------------------------------------
# Building
# ---------------------------------------------------------------------------
# VspEngine.slnx plus MSBuild/VspEngine.props IS the build description: the
# solution builds the native runtime (Engine.Native.dll, the Launch executables,
# HLSLCC and VspBuildTool) and the SDK-style managed projects under
# Engine/Source/Runtime/Managed, Engine/Source/Programs and Engine/Source/Tests (and Assembly/ for the game) into the same run
# directory. An acceptance script BUILDS THE MANAGED PROJECTS through the .NET
# SDK on top of that tree and CHECKS WHAT THE BUILD TREE ALREADY HOLDS for the
# native side.

# Builds one MANAGED project into the run directory. The project's own
# Managed.Build.props stages its assembly (and the assemblies it references) into
# Engine/Binaries/<Configuration>; -EngineBinariesRoot points that staging at the
# run directory the caller resolved, which is what makes -OutputRoot work.
function Invoke-ManagedProjectBuild
{
    param(
        [string]$ProjectPath,
        [string]$Configuration,
        [string]$RunDirectory
    )

    Write-Host "Building $ProjectPath ($Configuration) ..."
    # -m:1 (ONE MSBuild node) is REQUIRED in this environment, not a speed choice:
    # a multi-process MSBuild starts worker nodes that talk to the main process over
    # named pipes, and the sandbox this project runs in refuses those pipes, so a
    # nested-node build fails with MSB4276 (SDK resolver unavailable) and zero
    # compiler errors. The build tool's own dotnet invocations hit the same
    # limitation; an in-process build needs none of those pipes.
    & dotnet build $ProjectPath -c $Configuration ("-p:EngineBinariesRoot=" + $RunDirectory + "\") -m:1 /v:m /nologo
    if ($LASTEXITCODE -ne 0)
    {
        Write-Host "The build failed with exit code $LASTEXITCODE." -ForegroundColor Red
        return $false
    }
    return $true
}

# ---------------------------------------------------------------------------
# Running the engine
# ---------------------------------------------------------------------------
# Every run has to be WAITED for: the Launch executables are GUI-subsystem images,
# and the PowerShell call operator does not wait for one - it would return while the
# demo is still opening its window. ShellExecuteEx (what Start-Process uses) is
# the first choice because it hands back the process object directly; a CONFINED
# host - a sandbox, a restricted CI job - refuses it with ERROR_CANCELLED while
# CreateProcess still works, so Process.Start with UseShellExecute turned off is
# the fallback, and WaitForExit is what puts the caller checks after the run
# instead of beside it. Returns the run exit code.
function Start-EngineRun
{
    param(
        [string]$ExecutablePath,
        [string[]]$Arguments,
        [string]$WorkingDirectory
    )

    try
    {
        $process = Start-Process -FilePath $ExecutablePath -ArgumentList $Arguments -WorkingDirectory $WorkingDirectory -Wait -PassThru -ErrorAction Stop
        return $process.ExitCode
    }
    catch
    {
        Write-Host ("Start-Process is unavailable here (" + $_.Exception.Message.Trim() + "); running through CreateProcess.")
        $processStartInfo = New-Object System.Diagnostics.ProcessStartInfo
        $processStartInfo.FileName = $ExecutablePath
        $processStartInfo.WorkingDirectory = $WorkingDirectory
        $processStartInfo.UseShellExecute = $false
        $quotedArguments = @()
        foreach ($argument in $Arguments)
        {
            if ($argument -match "[\s]")
            {
                $quotedArguments += (""" + ($argument -replace """, "\"") + """)
            }
            else
            {
                $quotedArguments += $argument
            }
        }
        $processStartInfo.Arguments = ($quotedArguments -join " ")
        $runProcess = [System.Diagnostics.Process]::Start($processStartInfo)
        $runProcess.WaitForExit()
        return $runProcess.ExitCode
    }
}

# ---------------------------------------------------------------------------
# Reading what a run said
# ---------------------------------------------------------------------------

# The log the LAST run wrote: the engine names each one after the moment it
# started, so the newest file is the run that just finished.
function Get-LatestRunLog([string]$runDirectory)
{
    return Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
}

# Fails a script when the engine logged an error, a warning or a fatal entry.
# This is the check that catches a Vulkan validation error, a failed resource
# creation and a missing shader all at once.
function Assert-EngineLogClean([System.IO.FileInfo]$runLog, [string]$projectName)
{
    $problemPattern = "\[ERROR\]|\[WARNING\]|\[FATAL\]"
    $problems = Select-String -Path $runLog.FullName -Pattern $problemPattern
    if ($problems)
    {
        Write-Host ("=== ENGINE LOG PROBLEMS (" + $runLog.Name + ") ===") -ForegroundColor Red
        $problems | ForEach-Object { $_.Line }
        Write-Host ($projectName + ": the engine logged " + $problems.Count + " error(s) or warning(s).") -ForegroundColor Red
        return $false
    }

    Write-Host ($projectName + ": the engine log is clean (" + $runLog.Name + ").")
    return $true
}

# True when the log holds the given pattern - the shape every check in a
# per-project script uses.
function Test-LogContains([System.IO.FileInfo]$runLog, [string]$pattern)
{
    return [bool](Select-String -Path $runLog.FullName -Pattern $pattern -Quiet)
}

# The Vulkan validation layer is what a Debug build runs with; enabling it
# automatically needs the loader to see it, so the SDK Bin directory is put on
# VK_LAYER_PATH when it is there.
function Enable-VulkanValidationWhenAvailable([string]$repositoryRoot)
{
    $candidates = @()
    if ($env:VULKAN_SDK) { $candidates += (Join-Path $env:VULKAN_SDK "Bin") }
    $candidates += (Join-Path $repositoryRoot "Engine\Source\Thirdparty\Vulkan\Bin")
    $candidates += (Get-ChildItem "C:\VulkanSDK\*\Bin" -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName)

    foreach ($candidate in $candidates)
    {
        if ($candidate -and (Test-Path (Join-Path $candidate "VkLayer_khronos_validation.json")))
        {
            $env:VK_LAYER_PATH = $candidate
            Write-Host "Vulkan validation layer available through $candidate"
            return
        }
    }
}