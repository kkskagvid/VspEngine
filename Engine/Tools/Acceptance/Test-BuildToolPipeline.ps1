param(
    [Parameter(Mandatory)][string]$Tool,
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$Scratch
)

$ErrorActionPreference = "Stop"

function Invoke-BuildToolCheck([string[]]$Arguments, [int]$ExpectedExit = 0)
{
    $ErrorActionPreference = "Continue"
    $messages = (& $Tool @Arguments 2>&1 | ForEach-Object { $_.ToString() }) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne $ExpectedExit)
    {
        throw "BuildTool $Arguments exited with $LASTEXITCODE, expected $ExpectedExit. $messages"
    }
    return $messages
}

# Compile in place as the editor does when only staged sources are available.
$shaders = Join-Path $Scratch "Shaders"
$shaderArgs = @("--shaders", "--shader-source", $shaders, "--output", $Scratch, "--hlslcc", $Compiler)
$null = Invoke-BuildToolCheck $shaderArgs
$container = Join-Path $shaders "LitCube.vsfo"
$before = (Get-Item -LiteralPath $container).LastWriteTimeUtc
$hash = (Get-FileHash -LiteralPath $container).Hash
Set-Content -LiteralPath (Join-Path $shaders "UiQuad.vsf") -Value "invalid shader" -Encoding ASCII
$failure = Invoke-BuildToolCheck $shaderArgs 1
if ($failure -notmatch "HLSLCC failed.*UiQuad" -or (Get-Item $container).LastWriteTimeUtc -ne $before -or
    (Get-FileHash $container).Hash -ne $hash -or (Get-ChildItem -LiteralPath $Scratch -Filter ".shaders-*" -Force))
{
    throw "Failed shader batch changed a working shader, retained scratch files or lost diagnostics. $failure"
}
$nested = New-Item -Path (Join-Path $shaders "Nested") -ItemType Directory
Copy-Item -LiteralPath (Join-Path $shaders "LitCube.vsf") -Destination $nested.FullName
if ((Invoke-BuildToolCheck $shaderArgs 1) -notmatch "Duplicate shader name")
{
    throw "Duplicate shader stems must be rejected before compilation."
}

# A minimal project resolves every path inside the acceptance directory.
$root = Join-Path $Scratch "Test Project"
$run = Join-Path $root "Engine\Binaries\Debug"
$assets = Join-Path $root "Assembly\Assets"
$project = Join-Path $root "Assembly\Project"
$package = Join-Path $run "Package"
$null = New-Item -ItemType Directory -Path $run, $assets, $project
$asset = Join-Path $assets "sample.txt"
$payload = Join-Path $run "sample.txt"
Set-Content -LiteralPath $asset -Value "sample" -Encoding ASCII
Copy-Item -LiteralPath $asset -Destination $payload
$config = @"
project:
  name: Acceptance
packaging:
  outputDirectory: Package
  files:
    - source: sample.txt
      destination: Data/item.txt
"@
Set-Content -LiteralPath (Join-Path $project "Config.yaml") -Value $config -Encoding ASCII
$plan = Invoke-BuildToolCheck @("all", "--root", $root, "--dry-run", "--no-shaders")
if ($plan -notmatch "(?s)Import finished.*Building .*Staging .*Package contains 1 files" -or
    $plan -match "Compiling" -or (Test-Path "$asset.meta") -or (Test-Path $package))
{
    throw "Unexpected all --dry-run behavior. $plan"
}
$failure = Invoke-BuildToolCheck @("build", "--root", $root, "--msbuild", (Join-Path $root "missing.exe")) 1
if ($failure -match "Staging|Compiling" -or $failure -notmatch "missing.exe")
{
    throw "A failed compilation must stop the pipeline. $failure"
}
$null = Invoke-BuildToolCheck @("import", "--root", $root)
$metaHash = (Get-FileHash "$asset.meta").Hash
$again = Invoke-BuildToolCheck @("import", "--root", $root)
if ($again -notmatch "1 unchanged" -or (Get-FileHash "$asset.meta").Hash -ne $metaHash)
{
    throw "Reimport changed metadata. $again"
}
$packArgs = @("pack", "--root", $root)
$null = Invoke-BuildToolCheck $packArgs
Set-Content -LiteralPath $payload -Value "updated payload" -Encoding ASCII
$null = Invoke-BuildToolCheck $packArgs
$manifest = Join-Path $package "PackageManifest.yaml"
$expected = (Get-FileHash $payload).Hash
if ((Get-Content -LiteralPath $manifest -Raw) -notmatch $expected -or
    (Get-FileHash (Join-Path $package "Data\item.txt")).Hash -ne $expected)
{
    throw "The package and manifest must describe the updated payload."
}
$previousManifest = (Get-FileHash $manifest).Hash
Remove-Item -LiteralPath $payload
$null = Invoke-BuildToolCheck $packArgs 1
if ((Get-FileHash $manifest).Hash -ne $previousManifest)
{
    throw "A missing required file must preserve the last successful package."
}
