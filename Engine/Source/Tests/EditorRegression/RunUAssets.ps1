param([string]$Configuration = "Debug")
$ErrorActionPreference = "Stop"
$engine = (Resolve-Path "$PSScriptRoot/../../..").Path
$bin = "$engine/Binaries/$Configuration"
$run = "$engine/Intermediate/UAssetsRun-$([Guid]::NewGuid().ToString('N'))"
$fixtures = "$run/Fixtures"
New-Item -ItemType Directory -Path $fixtures -Force | Out-Null
New-Item -ItemType Directory -Path "$run/Assets" -Force | Out-Null
Write-Output "Running in $run"
foreach ($name in @("BuildTool.dll","BuildTool.deps.json","BuildTool.runtimeconfig.json","AssimpNet.dll","runtimes","Launch_Editor.exe","Launch.runtimeconfig.json","Engine.Native.dll","Engine.Managed.dll",
	"Engine.Managed.UI.dll","GameAssembly.dll","Editor.dll","VspTests.dll","EditorRegression.dll","Builtin","Shaders","Config","Locales","Ui")) {
	Copy-Item -LiteralPath "$bin/$name" -Destination $run -Recurse
}
New-Item -ItemType Directory -Path "$run/Project" | Out-Null
Copy-Item -LiteralPath "$bin/Project/Config.yaml" -Destination "$run/Project"
# Exercise non-default inputs in the isolated run directory.
function Set-FixtureValue([string]$file, [string]$before, [string]$after) {
	$path = "$run/Config/$file.yaml"
	$value = [IO.File]::ReadAllText($path)
	if (!$value.Contains($before)) { throw "Missing fixture key $before" }
	[IO.File]::WriteAllText($path, $value.Replace($before, $after))
}
Set-FixtureValue physics "gravityY: -9.81" "gravityY: -6"
Set-FixtureValue physics "mass: 1" "mass: 3"
Set-FixtureValue physics "halfX: 0.5" "halfX: 0.75"
Set-FixtureValue physics "radius: 0.5" "radius: 1.25"
Set-FixtureValue physics "friction: 0.5" "friction: 0.25"
Set-FixtureValue ui "controlHeight: 34" "controlHeight: 41"
Set-FixtureValue render.managed "sunIntensity: 1" "sunIntensity: 2"
Set-FixtureValue DemoProject "moveSpeed: 2.4" "moveSpeed: 4"
Set-FixtureValue editor "pixelSize: 15" "pixelSize: 17"
$allocator = if ($Configuration -eq "Debug") { "tbbmalloc_debug.dll" } else { "tbbmalloc.dll" }
if (Test-Path "$bin/$allocator") { Copy-Item -LiteralPath "$bin/$allocator" -Destination $run }
@"
assemblies:
  - Engine.Managed.dll
  - Engine.Managed.UI.dll
  - EditorRegression.dll
"@ | Set-Content "$run/editor.manifest" -Encoding ascii

@"
assets:
  version: 1
  kind: Scene
records:
  - type: GameObject
    name: Offline
    data:
      activeSelf: true
sections: []
"@ | Set-Content "$fixtures/level.sceneasset" -Encoding ascii
@"
v 0 0 0
v 1 0 0
v 0 1 0
f 1 2 3
"@ | Set-Content "$fixtures/triangle.obj" -Encoding ascii
"Initial" | Set-Content "$fixtures/message.txt" -Encoding Unicode
ffmpeg -v error -f lavfi -i color=red:s=8x6:r=2 -frames:v 1 "$fixtures/pixel.png"
if ($LASTEXITCODE) { throw "Texture fixture failed" }
ffmpeg -v error -f lavfi -i color=blue:s=8x6:r=2 -frames:v 4 "$fixtures/movie.mp4"
if ($LASTEXITCODE) { throw "Video fixture failed" }
ffmpeg -v error -f lavfi -i anullsrc=r=8000:cl=mono -t 0.1 "$fixtures/sound.wav"
if ($LASTEXITCODE) { throw "Audio fixture failed" }

function Invoke-FixtureImport {
	$report = dotnet "$bin/BuildTool.dll" import --assets $fixtures
	if ($LASTEXITCODE) { throw "Import failed" }
	return ($report -join [Environment]::NewLine)
}
if ((Invoke-FixtureImport) -notmatch "6 created") { throw "Missing imports" }
if ((Invoke-FixtureImport) -notmatch "6 unchanged") { throw "Non-deterministic output" }
$path = "$fixtures/message.txt.uassets"
$id = [Guid]::new([byte[]]([IO.File]::ReadAllBytes($path)[48..63]))
("Changed " + [char]0x4e16 + [char]0x754c) | Set-Content "$fixtures/message.txt" -Encoding Unicode
if ((Invoke-FixtureImport) -notmatch "1 updated") { throw "Reimport failed" }
if ([Guid]::new([byte[]]([IO.File]::ReadAllBytes($path)[48..63])) -ne $id) { throw "Identity changed" }

$packed = "$fixtures/pixel.png.uassets"
$before = (Get-FileHash $packed).Hash
[IO.File]::WriteAllBytes("$fixtures/pixel.png", [byte[]](0, 1, 2))
# The invalid fixture intentionally writes to stderr. Check the exit code below.
try {
	$ErrorActionPreference = "Continue"
	dotnet "$bin/BuildTool.dll" import --assets $fixtures 2>&1 | Out-Null
} finally {
	$ErrorActionPreference = "Stop"
}
if (!$LASTEXITCODE -or (Get-FileHash $packed).Hash -ne $before) { throw "Bad input replaced a valid asset" }

$process = Start-Process -FilePath "$run/Launch_Editor.exe" -WorkingDirectory $run -WindowStyle Hidden -ArgumentList '--silent --dotnet-root=../../Binaries/dotnet/runtime/10.0.10 --frames=12 --no-cursor-lock --width=800 --height=600' -PassThru
if (!$process.WaitForExit(30000)) {
	$process.Kill()
	throw "Test engine timed out in $run"
}
$log = Get-ChildItem -Path $run -Filter "*.log" | Get-Content -Raw
if ($process.ExitCode -ne 0 -or !$log -or $log -notmatch "Editor scene controls passed" -or $log -notmatch "UAssets runtime passed" -or $log -notmatch "UAssets script passed") {
	throw "Runtime regression failed. See $run"
}
Write-Output "UAssets integration passed"
