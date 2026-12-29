$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../../../..").Path
$exe = Join-Path $PSScriptRoot "src/AutoTest.Cli/bin/Release/net10.0/autotest.exe"
$plugin = Join-Path $PSScriptRoot "extensions/AutoTest.VspChecks/bin/Release/net10.0/AutoTest.VspChecks.dll"
if (!(Test-Path $exe) -or !(Test-Path $plugin)) {
    & dotnet run --project "$repo/Engine/Source/Programs/BuildTool/BuildTool.csproj" -c Release -- compile --root $repo --config Release --target "$PSScriptRoot/AutoTest.slnx"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
& $exe @args
exit $LASTEXITCODE
