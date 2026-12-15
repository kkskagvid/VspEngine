# Exercise selection, rejection and recovery in one Debug process. Run after building Debug x64.
$ErrorActionPreference = "Stop"
$bin = (Resolve-Path (Join-Path $PSScriptRoot "../../Binaries/Debug")).Path
$assets = Join-Path $bin "Assets/Rendering"
$selection = Join-Path $assets "Active.txt"
$original = [IO.File]::ReadAllBytes($selection)
$name = "Probe-" + [guid]::NewGuid().ToString("N")
$probe = Join-Path $assets "$name.yaml"
$process = $null
$ready = Join-Path $bin "$name.bmp"
try {
    [IO.File]::WriteAllText($selection, "Default")
    $start = Get-Date
    $process = Start-Process -FilePath "$bin/Launch_Game.exe" -WindowStyle Hidden -PassThru -ArgumentList "--silent --frames=2400 --capture=2:$name.bmp --no-cursor-lock --fixed-delta-time=16 --width=960 --height=540"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $ready)) {
        if ($process.HasExited -or $timer.Elapsed.TotalSeconds -gt 15) { throw "No first frame." }
        Start-Sleep -Milliseconds 30
    }
    [IO.File]::WriteAllText($selection, "Cartoon")
    Start-Sleep -Milliseconds 550
    [IO.File]::WriteAllText($probe, "passes: []")
    [IO.File]::WriteAllText($selection, $name)
    Start-Sleep -Milliseconds 550
    [IO.File]::WriteAllText($probe, [IO.File]::ReadAllText((Join-Path $assets "PBR.yaml")))
    if (!$process.WaitForExit(50000) -or $process.ExitCode -ne 0) { throw "Game did not exit cleanly." }
    $log = Get-ChildItem $bin -Filter "*-*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $report = Get-Content $log.FullName -Raw
    if ($log.LastWriteTime -lt $start -or $report -notmatch "(?s)3D pipeline 'Default' active.*3D pipeline 'Cartoon' active.*Pipeline reload failed.*3D pipeline '$name' active" -or $report -match "\[ERROR\]") {
        throw "Pipeline transition failed. Check $($log.FullName)"
    }
    Write-Output "Live pipeline switch, rejection and recovery passed."
} finally {
    if ($process -and !$process.HasExited) { $process.Kill() }
    [IO.File]::WriteAllBytes($selection, $original)
    if (Test-Path -LiteralPath $ready) { Remove-Item -LiteralPath $ready }
    if (Test-Path -LiteralPath $probe) { Remove-Item -LiteralPath $probe }
}
