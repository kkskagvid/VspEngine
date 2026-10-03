<#
.SYNOPSIS
    The little every per-project acceptance script shares.

.DESCRIPTION
    ONE PROJECT, ONE ACCEPTANCE SCRIPT. The engine used to have a single runner
    that built the whole solution, compiled every shader and ran the whole demo,
    so a change to one project paid for every other project test. Each project
    now has its own runner next to this file:

        VspCore   -> RunAcceptance.VspCore.ps1
        HLSLCC    -> RunAcceptance.HLSLCC.ps1
        VspEngine -> RunAcceptance.VspEngine.ps1
        Assembly  -> RunAcceptance.Assembly.ps1
        VspEditor -> RunAcceptance.VspEditor.ps1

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

# The tree a build fills. Empty means the standard Engine/Intermediate.
function Resolve-OutputRoot([string]$outputRoot, [string]$repositoryRoot)
{
    if (-not $outputRoot)
    {
        $outputRoot = Join-Path $repositoryRoot "Engine\Intermediate"
    }
    return [System.IO.Path]::GetFullPath($outputRoot)
}

# The directory the run executable and assets live in.
function Get-RunDirectory([string]$outputRoot, [string]$configuration, [string]$platform)
{
    return Join-Path $outputRoot ("Binaries\" + $configuration + "_" + $platform)
}

# ---------------------------------------------------------------------------
# Building
# ---------------------------------------------------------------------------

# MSBuild, located through vswhere (the same lookup VspBuildTool uses); an
# msbuild on PATH is the fallback.
function Get-MSBuildPath
{
    $programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $vswhere = Join-Path $programFilesX86 "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere)
    {
        $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if ($msbuild) { return $msbuild }
    }
    return "msbuild"
}

# Builds one project (or the whole solution when ProjectPath is empty) into the
# run directory. Returns true when the build succeeded.
function Invoke-ProjectBuild
{
    param(
        [string]$ProjectPath,
        [string]$SolutionPath,
        [string]$Configuration,
        [string]$Platform,
        [string]$RunDirectory,
        [string]$OutputRoot
    )

    $target = if ($ProjectPath) { $ProjectPath } else { $SolutionPath }
    $msbuild = Get-MSBuildPath
    $outDirArgument = "/p:OutDir=" + $RunDirectory + "\"

    # SolutionDir is passed EXPLICITLY: a project invoked on its own does not have
    # one (MSBuild only sets it when a .sln/.slnx is the target), and every project
    # in this tree resolves its output tree and its post-build staging against it.
    # Without it a per-project script would build into the wrong directory and the
    # staging step would fail.
    $solutionDirectory = Split-Path -Parent $SolutionPath

    Write-Host "Building $target ($Configuration|$Platform) ..."
    & $msbuild $target /restore /p:Configuration=$Configuration /p:Platform=$Platform "/p:SolutionDir=$solutionDirectory\" /p:EngineIntermediateRoot=$OutputRoot $outDirArgument /v:m /nologo /nodeReuse:false /m:1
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
# Every run has to be WAITED for: Launch.exe is a GUI-subsystem image, and
# the PowerShell call operator does not wait for one - it would return while the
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