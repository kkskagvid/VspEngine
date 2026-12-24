# Convenience launcher. It prefers the already-built Release executable and otherwise runs dotnet.
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$exe = Join-Path $root "src/AutoTest.Cli/bin/Release/net10.0/autotest.exe"
if (Test-Path $exe) {
    & $exe @args
    exit $LASTEXITCODE
}
& dotnet run --project (Join-Path $root "src/AutoTest.Cli/AutoTest.Cli.csproj") -c Release -- @args
exit $LASTEXITCODE
