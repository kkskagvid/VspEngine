<#
.SYNOPSIS
    Compares the native interop exports with the managed P/Invoke declarations.

.DESCRIPTION
    WHY THIS EXISTS. The native C ABI (Engine.Native.dll) and the managed side that
    consumes it are two hand-maintained surfaces: every CSHARP_EXPORT function in
    Engine/Source/Runtime/ScriptBackend (Src/CSharp/Exports) must have exactly one
    matching [DllImport] in the managed tree, with the same name and the same arity. Nothing in the C++
    or C# compiler checks that contract, so a renamed export, a deleted binding
    or an edited parameter list used to surface at the first call in a run -
    often deep in a frame, on the user's machine.

    This script is part of the native build (the Engine.Native post-build verifies
    the sources directly, so no binaries are needed). It fails the build when:
      - a native export has no managed import (stale or missing binding),
      - a managed import has no native export (dead binding),
      - the two declarations disagree about the parameter count.

    The comparison is name + arity by design: a full signature comparison is
    expensive to make exact and this already catches the realistic drift (a
    renamed slot, a dropped parameter, a binding written against an older
    declaration). Grow it later if a mismatch class slips through.

.PARAMETER RepositoryRoot
    Repository root. Defaults to three directories above this script
    (Engine/Tools/Build -> repository root).

.PARAMETER Quiet
    Print only errors and the final result line.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Build\VerifyInteropSurface.ps1
#>
param(
    [string]$RepositoryRoot = "",
    [switch]$Quiet
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrEmpty($RepositoryRoot))
{
    $RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
}

function Write-Status([string]$Text)
{
    if (-not $Quiet)
    {
        Write-Host $Text
    }
}

# Counts the parameters of a C/C++ or C# parameter list: the number of
# top-level commas plus one, ignoring commas inside nested brackets and
# generic/pointer punctuation. An empty list is arity 0.
function Get-ParameterArity([string]$ParameterList)
{
    $trimmed = $ParameterList.Trim()
    if ([string]::IsNullOrEmpty($trimmed) -or $trimmed -eq "void")
    {
        return 0
    }

    $arity = 1
    $depth = 0
    foreach ($character in $trimmed.ToCharArray())
    {
        if ($character -eq '(' -or $character -eq '[' -or $character -eq '{' -or $character -eq '<')
        {
            $depth++
        }
        elseif ($character -eq ')' -or $character -eq ']' -or $character -eq '}' -or $character -eq '>')
        {
            $depth--
        }
        elseif ($character -eq ',' -and $depth -eq 0)
        {
            $arity++
        }
    }

    return $arity
}

# Finds the ')' that closes the '(' at $OpenIndex, or -1.
function Find-MatchingParen([string]$Text, [int]$OpenIndex)
{
    $depth = 0
    for ($index = $OpenIndex; $index -lt $Text.Length; $index++)
    {
        $character = $Text[$index]
        if ($character -eq '(')
        {
            $depth++
        }
        elseif ($character -eq ')')
        {
            $depth--
            if ($depth -eq 0)
            {
                return $index
            }
        }
    }

    return -1
}

# -------------------------------------------------------------------------
# Native side: every CSHARP_EXPORT function declaration in the script backend's
# export translation units (the native root moved with the ScriptBackend move).
# -------------------------------------------------------------------------
$nativeExports = @{}
$interopRoot = Join-Path $RepositoryRoot "Engine\Source\Runtime\ScriptBackend"
$nativeFiles = Get-ChildItem -Path $interopRoot -Recurse -File -Include "*.cpp", "*.h"
$nativePattern = [regex]'CSHARP_EXPORT\s+[^;()]*?\b(Vsp[A-Za-z0-9_]+)\s*\(([^)]*)\)'
foreach ($file in $nativeFiles)
{
    $text = [System.IO.File]::ReadAllText($file.FullName)
    foreach ($match in $nativePattern.Matches($text))
    {
        $name = $match.Groups[1].Value
        $arity = Get-ParameterArity $match.Groups[2].Value
        $nativeExports[$name] = @{ Arity = $arity; File = $file.Name }
    }
}

# -------------------------------------------------------------------------
# Managed side: every [DllImport] of the native library.
# -------------------------------------------------------------------------
$managedImports = @{}
# The managed runtime group stays under Runtime/Managed; the editor and the tests
# are product projects of their own (Engine/Source/Editor, Engine/Source/Tests/VspTests)
# and are scanned where they live, so a relocated consumer cannot drop out of the check.
$managedRoots = @(
    (Join-Path $RepositoryRoot "Engine\Source\Runtime\Managed"),
    (Join-Path $RepositoryRoot "Engine\Source\Programs"),
    (Join-Path $RepositoryRoot "Engine\Source\Editor"),
    (Join-Path $RepositoryRoot "Engine\Source\Tests"),
    (Join-Path $RepositoryRoot "Assembly")
)
$managedFiles = @()
foreach ($root in $managedRoots)
{
    if (Test-Path $root)
    {
        $managedFiles += Get-ChildItem -Path $root -Recurse -File -Include "*.cs" |
            Where-Object { $_.FullName -notmatch '\\obj\\|\\bin\\' }
    }
}
$managedAttributePattern = [regex]'\[DllImport\s*\('
$managedExternPattern = [regex]'extern\s+[^;{}]*?\b([A-Za-z_][A-Za-z0-9_]*)\s*\('
foreach ($file in $managedFiles)
{
    $text = [System.IO.File]::ReadAllText($file.FullName)
    foreach ($attributeMatch in $managedAttributePattern.Matches($text))
    {
        $attributeOpenParen = $text.IndexOf('(', $attributeMatch.Index)
        $attributeCloseParen = Find-MatchingParen $text $attributeOpenParen
        if ($attributeCloseParen -lt 0)
        {
            continue
        }

        # The declaration ends at the first ';' after the attribute.
        $declarationEnd = $text.IndexOf(';', $attributeCloseParen)
        if ($declarationEnd -lt 0)
        {
            continue
        }

        $attributeText = $text.Substring($attributeOpenParen, $attributeCloseParen - $attributeOpenParen + 1)
        $declarationText = $text.Substring($attributeCloseParen + 1, $declarationEnd - $attributeCloseParen - 1)

        $entryPointMatch = [regex]::Match($attributeText, 'EntryPoint\s*=\s*"([^"]+)"')
        $methodMatch = $managedExternPattern.Match($declarationText)
        if (-not $methodMatch.Success)
        {
            continue
        }

        $name = if ($entryPointMatch.Success) { $entryPointMatch.Groups[1].Value } else { $methodMatch.Groups[1].Value }
        if ($name -notmatch '^Vsp')
        {
            continue
        }

        $methodNameIndex = $methodMatch.Groups[1].Index
        $parameterOpenParen = $declarationText.IndexOf('(', $methodNameIndex + $methodMatch.Groups[1].Length)
        if ($parameterOpenParen -lt 0)
        {
            continue
        }
        $parameterCloseParen = Find-MatchingParen $declarationText $parameterOpenParen
        if ($parameterCloseParen -lt 0)
        {
            continue
        }

        $parameterList = $declarationText.Substring($parameterOpenParen + 1, $parameterCloseParen - $parameterOpenParen - 1)
        $managedImports[$name] = @{ Arity = Get-ParameterArity $parameterList; File = $file.Name }
    }
}

# -------------------------------------------------------------------------
# Compare and report.
# -------------------------------------------------------------------------
$errors = New-Object System.Collections.Generic.List[string]

$unboundNative = $nativeExports.Keys | Where-Object { -not $managedImports.ContainsKey($_) } | Sort-Object
foreach ($name in $unboundNative)
{
    $errors.Add(("native export has no managed P/Invoke: {0} (arity {1}, {2})" -f $name, $nativeExports[$name].Arity, $nativeExports[$name].File))
}

$deadManaged = $managedImports.Keys | Where-Object { -not $nativeExports.ContainsKey($_) } | Sort-Object
foreach ($name in $deadManaged)
{
    $errors.Add(("managed P/Invoke has no native export: {0} ({1})" -f $name, $managedImports[$name].File))
}

$arityMismatches = 0
foreach ($name in ($nativeExports.Keys | Sort-Object))
{
    if (-not $managedImports.ContainsKey($name))
    {
        continue
    }

    if ($nativeExports[$name].Arity -ne $managedImports[$name].Arity)
    {
        $arityMismatches++
        $errors.Add(("arity mismatch: {0} native={1} managed={2} ({3})" -f $name, $nativeExports[$name].Arity, $managedImports[$name].Arity, $managedImports[$name].File))
    }
}

Write-Status ("Interop surface: {0} native export(s), {1} managed P/Invoke(s)." -f $nativeExports.Count, $managedImports.Count)

if ($errors.Count -gt 0)
{
    Write-Host ("Interop surface check FAILED with {0} error(s):" -f $errors.Count) -ForegroundColor Red
    foreach ($errorLine in $errors)
    {
        Write-Host ("  " + $errorLine) -ForegroundColor Red
    }
    Write-Host "Fix the interop surface (Engine/Source/Runtime/ScriptBackend/Src/CSharp/Exports <-> managed [DllImport]) or the build breaks at runtime." -ForegroundColor Red
    exit 1
}

Write-Status ("Interop surface OK: names and arity match in both directions.")
exit 0
