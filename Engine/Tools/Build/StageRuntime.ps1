<#
.SYNOPSIS
    Stages the files a VspEngine run needs into the run directory.

.DESCRIPTION
    This script is the single implementation of the run-directory staging step.
    The Visual Studio build calls it from Engine.Native.vcxproj's post-build step,
    so every build stages exactly the same tree.

    Content staged into -RunDirectory (every source is OPTIONAL; a missing
    source produces a note instead of a failure):

        Resource/      <- Engine/Resources/Resource
        Locales/       <- Engine/Resources/Locales
        Config/        <- Engine/Resources/Config
        hlslcc.yaml    <- Engine/Resources/hlslcc.yaml
        Shaders/       <- Engine/Intermediate/Binaries/<Debug_x64|Release_x64>/Shaders
        Builtin/       <- Engine/Intermediate/Binaries/<Debug_x64|Release_x64>/Builtin
        Assets/        <- Assembly/Assets               (source tree shape kept)
        Config/        <- Assembly/Assets/Resource/Config
        Locales/       <- Assembly/Assets/Resource/Locales
        Ui/            <- Assembly/Assets/Resource/Ui
        Project/       <- Assembly/Project
        vulkan-1.dll   <- Engine/Source/Thirdparty/Vulkan/Bin, else %VULKAN_SDK%\Bin

    Debug selects the Debug_x64 compiled content; Release selects Release_x64
    (configuration names are case-insensitive).

    Two source trees stage into Config/ and Locales/; when both provide a file
    with the same name the later tree wins (Assembly content overrides the
    engine's defaults), which is the copy order staging has always used.

    The pre-YAML JSON configuration documents are removed from the run
    directory: the exact legacy name list below, plus every *.json in the
    Locales/Ui configuration directories. No code reads them any more, and a
    copy never deletes, so a stale document staged by an older build would
    otherwise survive next to its YAML replacement.

    The script is idempotent: a destination file that already has the source's
    size and last-write time is not copied again, so re-running it after a build
    is cheap and reports "0 copied". A destination file whose last-write time is
    strictly NEWER than its source's is kept untouched even when the bytes
    differ: staging may fill in a missing or stale file, but the run directory is
    also written by the build itself (the managed projects compile the shaders
    straight into <run>/Shaders), and staging must never regress a file the same
    build has already produced more recently. Progress is reported as counts of
    copied files, files already up to date, files kept because a newer file from
    this build already stands there, and removed documents. A missing
    -RunDirectory is a clear error: staging runs after the runtime binaries have
    been linked into their output directory.

.PARAMETER RepositoryRoot
    Repository root, the directory that contains Engine/ and Assembly/.

.PARAMETER RunDirectory
    Run directory to stage into. It must already exist.

.PARAMETER Configuration
    Debug or Release (case-insensitive). Debug uses the Debug_x64 compiled
    content; Release uses Release_x64.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Build\StageRuntime.ps1 -RepositoryRoot . -RunDirectory Engine\Binaries\Debug -Configuration Debug

.NOTES
    This script is the ONLY implementation of the staging step: there is no
    second copy of the copy plan to keep in sync.
#>
[CmdletBinding()]
param(
    # Repository root (contains Engine/ and Assembly/).
    [string]$RepositoryRoot,

    # Run directory to stage into; it must already exist.
    [string]$RunDirectory,

    # Debug or Release (case-insensitive).
    [string]$Configuration
)

$ErrorActionPreference = "Stop"

$script:copiedFileCount = 0
$script:upToDateFileCount = 0
$script:keptFileCount = 0
$script:removedDocumentCount = 0

# destination path -> @{ Source; Destination; Tree } ; a later tree overrides an
# earlier one for the same destination, exactly the staging copy order.
$script:stagePlan = @{}
$script:stageTreeDestinations = @{}
$script:stageTreeOrder = New-Object System.Collections.ArrayList
$script:skippedMessages = New-Object System.Collections.ArrayList
$script:treeCopied = @{}
$script:treeUpToDate = @{}
$script:treeKept = @{}

function Write-StageMessage {
    param([Parameter(Mandatory = $true)][string]$Message)
    Write-Host "StageRuntime: $Message"
}

function Write-SkipMessage {
    param([Parameter(Mandatory = $true)][string]$Message)
    [void]$script:skippedMessages.Add($Message)
}

function Exit-WithError {
    param([Parameter(Mandatory = $true)][string]$Message)
    [Console]::Error.WriteLine("StageRuntime: ERROR: $Message")
    exit 1
}

function Copy-StagedFile {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    $sourceItem = Get-Item -LiteralPath $Source -Force
    if (Test-Path -LiteralPath $Destination -PathType Leaf) {
        $destinationItem = Get-Item -LiteralPath $Destination -Force
        # Staging may fill in a missing or stale file, but it must never REGRESS a
        # file the same build has already produced more recently: the run
        # directory is written by the build too (the managed projects compile the
        # shaders straight into <run>/Shaders, and that output can legitimately
        # differ from the older Intermediate copy). A strictly newer destination
        # therefore wins; it is reported as "kept", not as "copied".
        if ($destinationItem.LastWriteTimeUtc -gt $sourceItem.LastWriteTimeUtc) {
            $script:keptFileCount++
            return
        }
        if ($destinationItem.Length -eq $sourceItem.Length -and $destinationItem.LastWriteTimeUtc -eq $sourceItem.LastWriteTimeUtc) {
            $script:upToDateFileCount++
            return
        }
    }

    $parent = [System.IO.Path]::GetDirectoryName($Destination)
    if ($parent -and -not (Test-Path -LiteralPath $parent -PathType Container)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    Copy-Item -LiteralPath $Source -Destination $Destination -Force
    # Copy-Item preserves the timestamp; set it explicitly so the next run compares equal.
    (Get-Item -LiteralPath $Destination -Force).LastWriteTimeUtc = $sourceItem.LastWriteTimeUtc
    $script:copiedFileCount++
}

function Add-StagePlanEntry {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination,
        [Parameter(Mandatory = $true)][string]$Tree,
        [Parameter(Mandatory = $true)][string]$TreeDestination
    )

    $script:stagePlan[$Destination] = [pscustomobject]@{
        Source      = $Source
        Destination = $Destination
        Tree        = $Tree
    }

    if (-not $script:stageTreeDestinations.ContainsKey($Tree)) {
        $script:stageTreeDestinations[$Tree] = $TreeDestination
        $script:treeCopied[$Tree] = 0
        $script:treeUpToDate[$Tree] = 0
        $script:treeKept[$Tree] = 0
        [void]$script:stageTreeOrder.Add($Tree)
    }
}

function Add-StagedFile {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$DestinationDirectory,
        [Parameter(Mandatory = $true)][string]$Tree
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Leaf)) {
        Write-SkipMessage "skipped $Tree from '$Source' (source file does not exist)."
        return
    }

    $destination = Join-Path $DestinationDirectory ([System.IO.Path]::GetFileName($Source))
    Add-StagePlanEntry -Source $Source -Destination $destination -Tree $Tree -TreeDestination $DestinationDirectory
}

function Add-StagedTree {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDirectory,
        [Parameter(Mandatory = $true)][string]$DestinationDirectory,
        [Parameter(Mandatory = $true)][string]$Tree
    )

    if (-not (Test-Path -LiteralPath $SourceDirectory -PathType Container)) {
        Write-SkipMessage "skipped $Tree from '$SourceDirectory' (source directory does not exist)."
        return
    }

    $sourceRoot = [System.IO.Path]::GetFullPath($SourceDirectory).TrimEnd([char[]]@('\', '/'))
    $destinationRoot = [System.IO.Path]::GetFullPath($DestinationDirectory).TrimEnd([char[]]@('\', '/'))

    New-Item -ItemType Directory -Path $destinationRoot -Force | Out-Null
    foreach ($directory in @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -Force -Directory)) {
        $relative = $directory.FullName.Substring($sourceRoot.Length).TrimStart([char[]]@('\', '/'))
        if ($relative) {
            New-Item -ItemType Directory -Path (Join-Path $destinationRoot $relative) -Force | Out-Null
        }
    }

    foreach ($file in @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -Force -File)) {
        $relative = $file.FullName.Substring($sourceRoot.Length).TrimStart([char[]]@('\', '/'))
        Add-StagePlanEntry -Source $file.FullName -Destination (Join-Path $destinationRoot $relative) -Tree $Tree -TreeDestination $destinationRoot
    }
}

function Remove-LegacyDocument {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        Remove-Item -LiteralPath $Path -Force
        $script:removedDocumentCount++
        Write-StageMessage "removed the pre-migration JSON document '$Path'."
    }
}

function Remove-JsonDocuments {
    param([Parameter(Mandatory = $true)][string]$Directory)

    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) {
        return
    }

    $documents = @(Get-ChildItem -LiteralPath $Directory -Filter "*.json" -File -Force)
    foreach ($document in $documents) {
        Remove-Item -LiteralPath $document.FullName -Force
        $script:removedDocumentCount++
        Write-StageMessage "removed the pre-migration JSON document '$($document.FullName)'."
    }
}

try {
    if (-not $RepositoryRoot) {
        Exit-WithError "the -RepositoryRoot parameter is required (the repository root that contains Engine/ and Assembly/)."
    }
    if (-not $RunDirectory) {
        Exit-WithError "the -RunDirectory parameter is required (the run directory the files are staged into)."
    }
    if (-not $Configuration) {
        Exit-WithError "the -Configuration parameter is required (Debug or Release)."
    }

    if (-not (Test-Path -LiteralPath $RepositoryRoot -PathType Container)) {
        Exit-WithError "the repository root '$RepositoryRoot' does not exist."
    }
    $repositoryRoot = (Resolve-Path -LiteralPath $RepositoryRoot).ProviderPath

    if (-not (Test-Path -LiteralPath $RunDirectory -PathType Container)) {
        Exit-WithError "the run directory '$RunDirectory' does not exist. Staging runs after the runtime binaries have been linked into their output directory; create the directory (or pass the build output directory) before staging."
    }
    $runDirectory = (Resolve-Path -LiteralPath $RunDirectory).ProviderPath

    $configurationName = $Configuration.Trim()
    if ($configurationName -eq "Debug") {
        $contentConfiguration = "Debug_x64"
    }
    elseif ($configurationName -eq "Release") {
        $contentConfiguration = "Release_x64"
    }
    else {
        Exit-WithError "the configuration must be Debug or Release, but '$Configuration' was given."
    }

    Write-StageMessage "staging '$runDirectory' ($configurationName, compiled content $contentConfiguration) from '$repositoryRoot'."

    $engineResources = Join-Path $repositoryRoot "Engine\Resources"
    $compiledContent = Join-Path $repositoryRoot ("Engine\Intermediate\Binaries\" + $contentConfiguration)
    $assemblyRoot = Join-Path $repositoryRoot "Assembly"

    # Plan every destination first, so a source that is overridden by a later
    # tree is only written once and a re-run has nothing to do.
    Add-StagedTree -SourceDirectory (Join-Path $engineResources "Resource") -DestinationDirectory (Join-Path $runDirectory "Resource") -Tree "Resource/"
    Add-StagedTree -SourceDirectory (Join-Path $engineResources "Locales") -DestinationDirectory (Join-Path $runDirectory "Locales") -Tree "Locales/"
    Add-StagedTree -SourceDirectory (Join-Path $engineResources "Config") -DestinationDirectory (Join-Path $runDirectory "Config") -Tree "Config/"
    Add-StagedFile -Source (Join-Path $engineResources "hlslcc.yaml") -DestinationDirectory $runDirectory -Tree "hlslcc.yaml"

    Add-StagedTree -SourceDirectory (Join-Path $compiledContent "Shaders") -DestinationDirectory (Join-Path $runDirectory "Shaders") -Tree "Shaders/"
    Add-StagedTree -SourceDirectory (Join-Path $compiledContent "Builtin") -DestinationDirectory (Join-Path $runDirectory "Builtin") -Tree "Builtin/"

    Add-StagedTree -SourceDirectory (Join-Path $assemblyRoot "Assets") -DestinationDirectory (Join-Path $runDirectory "Assets") -Tree "Assets/"
    Add-StagedTree -SourceDirectory (Join-Path $assemblyRoot "Assets\Resource\Config") -DestinationDirectory (Join-Path $runDirectory "Config") -Tree "Assets/Resource/Config/"
    Add-StagedTree -SourceDirectory (Join-Path $assemblyRoot "Assets\Resource\Locales") -DestinationDirectory (Join-Path $runDirectory "Locales") -Tree "Assets/Resource/Locales/"
    Add-StagedTree -SourceDirectory (Join-Path $assemblyRoot "Assets\Resource\Ui") -DestinationDirectory (Join-Path $runDirectory "Ui") -Tree "Assets/Resource/Ui/"
    Add-StagedTree -SourceDirectory (Join-Path $assemblyRoot "Project") -DestinationDirectory (Join-Path $runDirectory "Project") -Tree "Project/"

    # The Vulkan loader: the copy the repository carries, otherwise the SDK's.
    $vulkanLoader = Join-Path $repositoryRoot "Engine\Source\Thirdparty\Vulkan\Bin\vulkan-1.dll"
    if (Test-Path -LiteralPath $vulkanLoader -PathType Leaf) {
        Add-StagedFile -Source $vulkanLoader -DestinationDirectory $runDirectory -Tree "vulkan-1.dll"
    }
    elseif ($env:VULKAN_SDK) {
        $vulkanSdkLoader = Join-Path $env:VULKAN_SDK "Bin\vulkan-1.dll"
        if (Test-Path -LiteralPath $vulkanSdkLoader -PathType Leaf) {
            Add-StagedFile -Source $vulkanSdkLoader -DestinationDirectory $runDirectory -Tree "vulkan-1.dll"
        }
        else {
            Write-SkipMessage "skipped vulkan-1.dll (not in the repository and not at '$vulkanSdkLoader')."
        }
    }
    else {
        Write-SkipMessage "skipped vulkan-1.dll (not in the repository and VULKAN_SDK is not set)."
    }

    foreach ($entry in @($script:stagePlan.Values | Sort-Object -Property Destination)) {
        $copiedBefore = $script:copiedFileCount
        $keptBefore = $script:keptFileCount
        Copy-StagedFile -Source $entry.Source -Destination $entry.Destination
        if ($script:copiedFileCount -gt $copiedBefore) {
            $script:treeCopied[$entry.Tree]++
        }
        elseif ($script:keptFileCount -gt $keptBefore) {
            $script:treeKept[$entry.Tree]++
        }
        else {
            $script:treeUpToDate[$entry.Tree]++
        }
    }

    foreach ($tree in $script:stageTreeOrder) {
        $copied = [int]$script:treeCopied[$tree]
        $upToDate = [int]$script:treeUpToDate[$tree]
        $kept = [int]$script:treeKept[$tree]
        $planned = $copied + $upToDate + $kept
        if ($planned -eq 0) {
            Write-StageMessage ("staged {0} (0 file(s): every source was superseded by a later tree or the directory is empty) -> {1}" -f $tree, $script:stageTreeDestinations[$tree])
        }
        else {
            Write-StageMessage ("staged {0} ({1} file(s): {2} copied, {3} already up to date, {4} kept) -> {5}" -f $tree, $planned, $copied, $upToDate, $kept, $script:stageTreeDestinations[$tree])
        }
    }
    foreach ($skippedMessage in $script:skippedMessages) {
        Write-StageMessage $skippedMessage
    }

    $legacyDocuments = @(
        "hlslcc.json",
        "Config\VspPaths.json",
        "Config\DemoProject.json",
        "Project\Config.json",
        "Resource\engine.json",
        "Resource\launch.json",
        "Resource\render.json",
        "Resource\render.managed.json",
        "Resource\ui-native.json",
        "Resource\ui.json",
        "Resource\editor.json",
        "Resource\profiler.json"
    )
    foreach ($legacyDocument in $legacyDocuments) {
        Remove-LegacyDocument -Path (Join-Path $runDirectory $legacyDocument)
    }

    # launch.yaml: DELETED configuration (M-13, GAP-02). The Resource tree above is
    # staged whole, so there is no file entry to remove any more - but a run
    # directory staged BEFORE the removal still carries a copy, and a deployment
    # could keep editing a document nothing reads. This is the staging-side half of
    # the deletion: the stale copy is removed from the run directory.
    $deadLaunchConfigurationPath = Join-Path $runDirectory "Resource\launch.yaml"
    if (Test-Path -LiteralPath $deadLaunchConfigurationPath -PathType Leaf) {
        Remove-Item -LiteralPath $deadLaunchConfigurationPath -Force
        $script:removedDocumentCount++
        Write-StageMessage "removed the dead configuration document '$deadLaunchConfigurationPath'."
    }

    $configurationDirectories = @(
        "Locales",
        "Ui",
        "Assets\Resource\Locales",
        "Assets\Resource\Ui",
        "Assets\Resource\Config"
    )
    foreach ($configurationDirectory in $configurationDirectories) {
        Remove-JsonDocuments -Directory (Join-Path $runDirectory $configurationDirectory)
    }

    Write-StageMessage ("done: {0} file(s) copied, {1} already up to date, {2} kept (a newer file from this build already stands there), {3} pre-migration JSON document(s) removed." -f $script:copiedFileCount, $script:upToDateFileCount, $script:keptFileCount, $script:removedDocumentCount)
    exit 0
}
catch {
    [Console]::Error.WriteLine("StageRuntime: ERROR: staging failed: " + $_.Exception.Message)
    [Console]::Error.WriteLine($_.ScriptStackTrace)
    exit 1
}
