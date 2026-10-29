<#
.SYNOPSIS
    The HLSLCC project acceptance test: the cross compiler compiles every shader
    the run ships, and nothing links it into the runtime.

.DESCRIPTION
    WHY THIS PROJECT HAS ITS OWN RUN. HLSLCC is a BUILD-TIME tool: it belongs to
    no frame and no window, so a change to it can only break the compilation of a
    shader. Running the demo as well would prove nothing about the compiler and
    would cost the whole demo.

    WHAT IT DOES
      1. uses the HLSLCC.exe the CMake build staged (with the HLSLCCLib it links),
      2. compiles every .vsf the run ships - the game two and the engine six,
         INCLUDING SceneView.vsf, which the engine's built-in pipeline draws the
         scene with, and MultiviewProbe.vsf, which the multiview self-test draws
         with - through the engine own shader verifier, which checks the container,
         the reflection, the bindings and the SPIR-V modules the compiler wrote.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.HLSLCC.ps1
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

Write-AcceptanceSection "HLSLCC"

if (-not $SkipBuild)
{
    # The compiler and its library are a CMake target now: the native tree is
    # built once by CMake (see the repository CMakeLists.txt) and staged into the
    # run directory with the engine. This script only checks what that build
    # produced, so there is no legacy VCXPROJ/MSBuild step left to run here.
    Write-Host "HLSLCC: using the compiler the CMake build staged in $runDirectory."
}

$hlslccPath = Join-Path $runDirectory "HLSLCC.exe"
if (-not (Test-Path $hlslccPath))
{
    Write-Host "HLSLCC.exe was not found in $runDirectory. Build the run tree first (CMake)." -ForegroundColor Red
    exit 1
}

# The engine own verifier does the compiling and the checking: it is parameterised
# by the shader list, and the list below is exactly the shaders the RUN loads.
$shaderFiles = @(
    "Assembly\Assets\Shaders\LitCube.vsf",
    "Assembly\Assets\Shaders\UiQuad.vsf",
    "Engine\Resources\Shaders\Runtime\Skybox.vsf",
    "Engine\Resources\Shaders\Runtime\ShadowMap.vsf",
    "Engine\Resources\Shaders\Runtime\DepthOnly.vsf",
    "Engine\Resources\Shaders\Runtime\PostProcess.vsf",
    "Engine\Resources\Shaders\Runtime\SceneView.vsf",
    # The engine's MULTIVIEW PROBE: the multiview self-test draws with it, so a
    # run of the demo LOADS this container. It is the one shader that declares
    # SV_ViewID, the per-view vocabulary a multiview pass gives a stage.
    "Engine\Resources\Shaders\Runtime\MultiviewProbe.vsf")

$verifyScript = Join-Path $PSScriptRoot "VerifyShaderCompilation.ps1"
& $verifyScript -Configuration $Configuration -Platform $Platform -OutputRoot $outputRoot -ShaderFiles $shaderFiles
if ($LASTEXITCODE -ne 0)
{
    Write-Host "HLSLCC: the shader compilation checks failed." -ForegroundColor Red
    exit 1
}

Write-Host "HLSLCC acceptance passed: $($shaderFiles.Count) shader(s) compile and every container is well formed."
exit 0
