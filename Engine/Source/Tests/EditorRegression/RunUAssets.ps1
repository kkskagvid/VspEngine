param([string]$Configuration = "Debug", [switch]$EditorSceneOnly, [switch]$RenderingOnly)
$ErrorActionPreference = "Stop"
$engine = (Resolve-Path "$PSScriptRoot/../../..").Path
$bin = "$engine/Binaries/$Configuration"
$workspace = "$engine/Intermediate/UAssetsRun-$([Guid]::NewGuid().ToString('N'))"
$run = "$workspace/Engine/Binaries/$Configuration"
$fixtures = "$run/Fixtures"
New-Item -ItemType Directory -Path $fixtures -Force | Out-Null
New-Item -ItemType Directory -Path "$run/Assets" -Force | Out-Null
# Keep source and staged assets distinct, just as in a development checkout.
New-Item -ItemType Directory -Path "$workspace/Assembly/Project" -Force | Out-Null
Copy-Item -LiteralPath "$engine/../Project.yaml" -Destination $workspace
Copy-Item -LiteralPath "$bin/Project/Config.yaml" -Destination "$workspace/Assembly/Project"
"Staged only" | Set-Content "$run/Assets/staged.txt"
Write-Output "Running in $run"
foreach ($name in @("BuildTool.dll","BuildTool.deps.json","BuildTool.runtimeconfig.json","AssimpNet.dll","runtimes","Launch_Editor.exe","Launch.runtimeconfig.json","Engine.Native.dll","Engine.Managed.dll",
	"Engine.Managed.UI.dll","GameAssembly.dll","Editor.dll","VspTests.dll","EditorRegression.dll","Library","Shaders","Config","Locales","Ui")) {
	Copy-Item -LiteralPath "$bin/$name" -Destination $run -Recurse
}
New-Item -ItemType Directory -Path "$run/Project" | Out-Null
Copy-Item -LiteralPath "$bin/Project/Config.yaml" -Destination "$run/Project"
$allocator = if ($Configuration -eq "Debug") { "tbbmalloc_debug.dll" } else { "tbbmalloc.dll" }
if (Test-Path "$bin/$allocator") { Copy-Item -LiteralPath "$bin/$allocator" -Destination $run }
@"
assemblies:
  - Engine.Managed.dll
  - Engine.Managed.UI.dll
  - EditorRegression.dll
"@ | Set-Content "$run/editor.manifest" -Encoding ascii

function Initialize-ImportFixtures {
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
$sky = "$run/Library/Materials/DefaultSkybox.mat"
[IO.File]::WriteAllText($sky, [IO.File]::ReadAllText($sky).Replace("_SunIntensity: 1", "_SunIntensity: 2"))
Set-FixtureValue DemoProject "moveSpeed: 2.4" "moveSpeed: 4"
Set-FixtureValue editor "pixelSize: 15" "pixelSize: 17"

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
[IO.File]::WriteAllBytes("$fixtures/opaque.bin", [byte[]](255, 0, 128))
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
if ((Invoke-FixtureImport) -notmatch "7 created") { throw "Missing imports" }
if ((Invoke-FixtureImport) -notmatch "7 unchanged") { throw "Non-deterministic output" }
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
}

if (!$EditorSceneOnly) {
	$assets = "$run/RenderAssets"
	Copy-Item -LiteralPath "$bin/Project/Graphics.yaml" -Destination "$run/Project"
	foreach ($file in @("Rendering/Default.yaml", "Rendering/Cartoon.yaml", "Rendering/PBR.yaml")) {
		New-Item -ItemType Directory -Path (Split-Path "$assets/$file") -Force | Out-Null
		Copy-Item -LiteralPath "$engine/../Assembly/Assets/$file" -Destination "$assets/$file"
	}
}
$capture = ""
$frames = 12
if ($RenderingOnly) {
	[IO.File]::WriteAllText("$fixtures/RenderingOnly", "")
	$views = @("preview", "ortho", "game")
	$frames = 5
	$capture = "--capture=4:sky.bmp"
	foreach ($view in $views) {
		foreach ($suffix in @("", "-pan", "-turn")) {
			$frames += 5
			$capture += " --capture=$($frames - 1):$view$suffix.bmp"
		}
	}
} elseif ($EditorSceneOnly) {
	[IO.File]::WriteAllText("$fixtures/EditorSceneOnly", "")
} else {
	Initialize-ImportFixtures
}

$runtime = [IO.Path]::GetRelativePath($run, "$engine/Binaries/dotnet/runtime/10.0.10")
$process = Start-Process -FilePath "$run/Launch_Editor.exe" -WorkingDirectory $run -WindowStyle Hidden -ArgumentList "--silent --dotnet-root=$runtime --frames=$frames --no-cursor-lock --width=800 --height=600 $capture" -PassThru
if (!$process.WaitForExit(30000)) {
	$process.Kill()
	throw "Test engine timed out in $run"
}
$log = Get-ChildItem -Path $run -Filter "*.log" | Get-Content -Raw
if ($RenderingOnly) {
	if ($process.ExitCode -ne 0 -or !$log -or $log -notmatch "Rendering assets passed" -or $log -match "\[ERROR\]|\[FATAL\]") {
		Write-Output $log
		throw "Rendering assets failed. See $run"
	}
	$shot = [IO.File]::ReadAllBytes("$run/sky.bmp")
	$offset = [BitConverter]::ToInt32($shot, 10)
	if ($shot[$offset] -lt 240 -or $shot[$offset+1] -gt 15 -or $shot[$offset+2] -lt 240) {
		throw "Expected a magenta sky in $run/sky.bmp"
	}
	foreach ($view in $views) {
		if ((Get-FileHash "$run/$view.bmp").Hash -ne (Get-FileHash "$run/$view-pan.bmp").Hash) {
			throw "Sky moved when translating the $view camera in $run"
		}
		# The sun adds green to a magenta sky. The initial camera faces the sun,
		# then turns to -Z, placing the sun above and right of the center.
		$start = [IO.File]::ReadAllBytes("$run/$view.bmp")
		$turn = [IO.File]::ReadAllBytes("$run/$view-turn.bmp")
		$width = [BitConverter]::ToInt32($start, 18)
		$height = [BitConverter]::ToInt32($start, 22)
		$center = $offset + 4 * (($height -shr 1) * $width + ($width -shr 1)) + 1
		$halfHeight = if ($view -eq "ortho") { 1 } else { [Math]::Tan(25 * [Math]::PI / 180) }
		$focal = $height / (2 * $halfHeight)
		$sun = $center + 4 * ([int](0.4 * $focal) + [int](0.25 * $focal) * $width)
		if ($start[$center] -lt 240 -or $turn[$center] -gt 40 -or $turn[$sun] -lt 240) {
			throw "Sky did not follow the $view camera rotation in $run"
		}
		Write-Output "$view sky stayed pixel-identical on translation and tracked rotation"
	}
	Write-Output "Rendering assets passed"
	return
}
if ($EditorSceneOnly) {
	if ($process.ExitCode -ne 0 -or !$log -or $log -notmatch "Editor scene creation and loading passed") {
		throw "Editor scene creation or loading failed. See $run"
	}
	Write-Output "Editor scene creation and loading passed"
	return
}
if ($process.ExitCode -ne 0 -or !$log -or $log -notmatch "Editor scene controls passed" -or $log -notmatch "UAssets runtime passed" -or $log -notmatch "UAssets script passed") {
	throw "Runtime regression failed. See $run"
}
if ((Get-ChildItem -LiteralPath "$run/Assets" -Recurse).Count -ne 1 -or !(Test-Path "$run/Assets/staged.txt")) {
	throw "Editor wrote to the staged Assets directory"
}
Write-Output "UAssets integration passed"
