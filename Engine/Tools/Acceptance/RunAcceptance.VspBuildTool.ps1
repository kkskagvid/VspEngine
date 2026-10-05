<#
.SYNOPSIS
    The VspBuildTool project acceptance test: the build tool compiles a project's
    shaders, which is the half the editor drives.

.DESCRIPTION
    WHY THIS PROJECT HAS ITS OWN RUN. VspBuildTool is the tool the EDITOR runs when
    the scene changes or a game is playtested (VspEditor's ShaderBuild), so what has
    to be true of it is that "compile this project's shaders" really compiles them -
    without the editor, without a window and without staging a whole run directory.

    WHAT IT DOES
      1. builds VspBuildTool.exe and the HLSLCC.exe it drives,
      2. runs the tool's SHADER-ONLY mode over the game's shader sources into a
         scratch directory and checks the containers, the manifest and the staged
         sources the engine loads,
      3. and checks the REFUSAL: a --shader-source that is not there is an error
         with a non-zero exit, not a silent success.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspBuildTool.ps1
#>
param(
    [string]$Configuration = "Debug",
    [string]$Platform = "x64",
    [switch]$SkipBuild,
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "AcceptanceTestHelpers.ps1")

$repositoryRoot = Get-RepositoryRoot
$outputRoot = Resolve-OutputRoot $OutputRoot $repositoryRoot
$runDirectory = Get-RunDirectory $outputRoot $Configuration $Platform

Write-AcceptanceSection "VspBuildTool"

if (-not $SkipBuild)
{
    # The tool, and the compiler it runs: both are the project this run checks.
    $solutionPath = Join-Path $repositoryRoot "VspEngine.slnx"
    $hlslccProject = Join-Path $repositoryRoot "Engine\Source\Programs\HLSLCC\HLSLCC.vcxproj"
    $buildToolProject = Join-Path $repositoryRoot "Engine\Source\Programs\VspBuildTool\VspBuildTool.vcxproj"
    if (-not (Invoke-ProjectBuild -ProjectPath $hlslccProject -SolutionPath $solutionPath -Configuration $Configuration -Platform $Platform -RunDirectory $runDirectory -OutputRoot $outputRoot))
    {
        exit 1
    }
    if (-not (Invoke-ProjectBuild -ProjectPath $buildToolProject -SolutionPath $solutionPath -Configuration $Configuration -Platform $Platform -RunDirectory $runDirectory -OutputRoot $outputRoot))
    {
        exit 1
    }
}

$buildToolPath = Join-Path $runDirectory "VspBuildTool.exe"
$hlslccPath = Join-Path $runDirectory "HLSLCC.exe"
if (-not (Test-Path $buildToolPath))
{
    Write-Host "VspBuildTool.exe was not found in $runDirectory. Build the solution first." -ForegroundColor Red
    exit 1
}
if (-not (Test-Path $hlslccPath))
{
    Write-Host "HLSLCC.exe was not found in $runDirectory. Build the solution first." -ForegroundColor Red
    exit 1
}

$shaderSourceDirectory = Join-Path $repositoryRoot "Assembly\Assets\Shaders"
$pathConfiguration = Join-Path $repositoryRoot "Config\VspPaths.json"
$scratchDirectory = Join-Path $outputRoot "vspbuildtool-shaders"
if (Test-Path $scratchDirectory)
{
    Remove-Item -LiteralPath $scratchDirectory -Recurse -Force
}

$failures = @()

# ---------------------------------------------------------------------------
# 1. The tool compiles a project's shaders with no run directory involved.
# ---------------------------------------------------------------------------
Write-Host "Compiling $shaderSourceDirectory through VspBuildTool ..."
$toolOutput = @()
& $buildToolPath --shaders --shader-source $shaderSourceDirectory --output $scratchDirectory --hlslcc $hlslccPath --root $repositoryRoot --paths $pathConfiguration --verbose 2>&1 |
    ForEach-Object { Write-Host $_; $toolOutput += [string]$_ }
if ($LASTEXITCODE -ne 0)
{
    Write-Host "VspBuildTool --shaders exited with code $LASTEXITCODE." -ForegroundColor Red
    exit 1
}

if (-not ($toolOutput -match "VspBuildTool shader build finished: 2 shader\(s\) compiled into"))
{
    $failures += "the tool reporting how many shaders it compiled"
}

$shaderOutputDirectory = Join-Path $scratchDirectory "Shaders"
foreach ($expected in @("LitCube.vsfo", "UiQuad.vsfo", "LitCube.shader.json", "UiQuad.shader.json", "LitCube.vsf", "LitCubeCommon.hlsl"))
{
    $expectedPath = Join-Path $shaderOutputDirectory $expected
    if (-not (Test-Path $expectedPath))
    {
        $failures += "the compiled shader output $expected"
        continue
    }
    if ((Get-Item $expectedPath).Length -le 0)
    {
        $failures += "the compiled shader output $expected holding data"
    }
}

# ---------------------------------------------------------------------------
# 2. And it REFUSES a shader source directory that is not there: a compiler that
#    reported success while compiling nothing would be worse than one that fails.
# ---------------------------------------------------------------------------
$missingSourceDirectory = Join-Path $shaderSourceDirectory "NoSuchShaders"

# The tool reports the refusal on STDERR, and this script runs with
# $ErrorActionPreference = "Stop": a native command's stderr would be turned into a
# terminating error BEFORE its exit code could be read, so the preference is relaxed
# around this one call and restored immediately.
$previousErrorActionPreference = $ErrorActionPreference
$ErrorActionPreference = "Continue"
$refusalOutput = & $buildToolPath --shaders --shader-source $missingSourceDirectory --output $scratchDirectory --root $repositoryRoot 2>&1
$refusalExitCode = $LASTEXITCODE
$ErrorActionPreference = $previousErrorActionPreference

if ($refusalExitCode -eq 0)
{
    $failures += "the tool refusing a shader source directory that does not exist"
}
if (-not ($refusalOutput -match "shader source directory .* does not exist"))
{
    $failures += "the tool naming the shader source directory it could not find"
}

if (Test-Path $scratchDirectory)
{
    Remove-Item -LiteralPath $scratchDirectory -Recurse -Force
}

if ($failures.Count -gt 0)
{
    foreach ($failure in $failures)
    {
        Write-Host ("VspBuildTool: the run did not report " + $failure + ".") -ForegroundColor Red
    }
    exit 1
}

Write-Host "VspBuildTool acceptance passed: the tool compiles the project's shaders and refuses a source directory that is not there."
exit 0
