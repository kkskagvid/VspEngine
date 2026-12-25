#nullable enable
using System.Text;
using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Port of the removed legacy Engine/Tools/Build/VerifyInteropSurface.ps1: scans the native
/// CSHARP_EXPORT declarations under Engine/Source/Runtime/ScriptBackend and the managed [DllImport]
/// declarations under the managed source roots, then compares names and parameter arity in both
/// directions. One failed check is reported per missing binding, dead binding and arity mismatch.
/// </summary>
public sealed class InteropSurfaceAssertStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_interop_surface_assert";

    private static readonly Regex NativePattern = new(
        @"CSHARP_EXPORT\s+[^;()]*?\b(Vsp[A-Za-z0-9_]+)\s*\(([^)]*)\)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ManagedAttributePattern = new(@"\[DllImport\s*\(", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ManagedExternPattern = new(@"extern\s+[^;{}]*?\b([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex EntryPointPattern = new(@"EntryPoint\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex VspPrefixPattern = new(@"^Vsp", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("repository_root");
        string repositoryRoot = options.ResolvePath(options.GetString("repository_root"));

        var nativeExports = new Dictionary<string, Declaration>(StringComparer.OrdinalIgnoreCase);
        string interopRoot = Path.Combine(repositoryRoot, "Engine", "Source", "Runtime", "ScriptBackend");
        if (Directory.Exists(interopRoot))
        {
            foreach (string file in EnumerateSourceFiles(interopRoot, ".cpp", ".h"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string text = File.ReadAllText(file);
                foreach (Match match in NativePattern.Matches(text))
                {
                    string name = match.Groups[1].Value;
                    int arity = GetParameterArity(match.Groups[2].Value);
                    nativeExports[name] = new Declaration(arity, Path.GetFileName(file));
                }
            }
        }

        var managedImports = new Dictionary<string, Declaration>(StringComparer.OrdinalIgnoreCase);
        string[] managedRoots =
        {
            Path.Combine(repositoryRoot, "Engine", "Source", "Runtime", "Managed"),
            Path.Combine(repositoryRoot, "Engine", "Source", "Programs"),
            Path.Combine(repositoryRoot, "Engine", "Source", "Editor"),
            Path.Combine(repositoryRoot, "Engine", "Source", "Tests"),
            Path.Combine(repositoryRoot, "Assembly"),
        };
        foreach (string root in managedRoots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (string file in EnumerateSourceFiles(root, ".cs"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Match \obj\ and \bin\ against the repository-relative path with normalized separators so
                // generated trees are skipped even when the checkout itself lives below a directory named bin.
                string normalized = "\\" + Path.GetRelativePath(repositoryRoot, file).Replace('/', '\\').TrimStart('\\');
                if (normalized.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) ||
                    normalized.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
                    continue;

                string text = File.ReadAllText(file);
                string fileName = Path.GetFileName(file);
                foreach (Match attributeMatch in ManagedAttributePattern.Matches(text))
                {
                    int attributeOpenParen = text.IndexOf('(', attributeMatch.Index);
                    if (attributeOpenParen < 0) continue;
                    int attributeCloseParen = FindMatchingParen(text, attributeOpenParen);
                    if (attributeCloseParen < 0) continue;

                    // The declaration ends at the first ';' after the attribute.
                    int declarationEnd = text.IndexOf(';', attributeCloseParen);
                    if (declarationEnd < 0) continue;

                    string attributeText = text.Substring(attributeOpenParen, attributeCloseParen - attributeOpenParen + 1);
                    string declarationText = text.Substring(attributeCloseParen + 1, declarationEnd - attributeCloseParen - 1);

                    Match entryPointMatch = EntryPointPattern.Match(attributeText);
                    Match methodMatch = ManagedExternPattern.Match(declarationText);
                    if (!methodMatch.Success) continue;

                    string name = entryPointMatch.Success ? entryPointMatch.Groups[1].Value : methodMatch.Groups[1].Value;
                    if (!VspPrefixPattern.IsMatch(name)) continue;

                    int methodNameIndex = methodMatch.Groups[1].Index;
                    int parameterOpenParen = declarationText.IndexOf('(', methodNameIndex + methodMatch.Groups[1].Length);
                    if (parameterOpenParen < 0) continue;
                    int parameterCloseParen = FindMatchingParen(declarationText, parameterOpenParen);
                    if (parameterCloseParen < 0) continue;

                    string parameterList = declarationText.Substring(parameterOpenParen + 1, parameterCloseParen - parameterOpenParen - 1);
                    managedImports[name] = new Declaration(GetParameterArity(parameterList), fileName);
                }
            }
        }

        // Compare and report, in the same order as the legacy script: unbound native exports,
        // dead managed imports, then arity mismatches.
        var errors = new List<string>();
        foreach (string name in nativeExports.Keys.Where(name => !managedImports.ContainsKey(name)).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            errors.Add($"native export has no managed P/Invoke: {name} (arity {nativeExports[name].Arity}, {nativeExports[name].File})");
        foreach (string name in managedImports.Keys.Where(name => !nativeExports.ContainsKey(name)).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            errors.Add($"managed P/Invoke has no native export: {name} ({managedImports[name].File})");
        foreach (string name in nativeExports.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            if (!managedImports.TryGetValue(name, out Declaration? managed)) continue;
            Declaration native = nativeExports[name];
            if (native.Arity != managed.Arity)
                errors.Add($"arity mismatch: {name} native={native.Arity} managed={managed.Arity} ({managed.File})");
        }

        var checks = new List<CheckResult>
        {
            new($"interop surface names and arity match in both directions", errors.Count == 0, errors.Count == 0
                ? null
                : $"{errors.Count} interop surface error(s); see the report artifact."),
        };
        foreach (string error in errors) checks.Add(new CheckResult(error, false));

        var report = new StringBuilder();
        report.AppendLine($"Interop surface: {nativeExports.Count} native export(s), {managedImports.Count} managed P/Invoke(s).");
        if (errors.Count == 0)
        {
            report.AppendLine("Interop surface OK: names and arity match in both directions.");
        }
        else
        {
            report.AppendLine($"Interop surface check FAILED with {errors.Count} error(s):");
            foreach (string error in errors) report.AppendLine("  " + error);
            report.AppendLine("Fix the interop surface (Engine/Source/Runtime/ScriptBackend/Src/CSharp/Exports <-> managed [DllImport]) or the build breaks at runtime.");
        }
        string reportPath = WriteArtifact(invocation, $"{invocation.StepId}.interop-surface.txt", report.ToString());

        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["native_count"] = nativeExports.Count,
            ["managed_count"] = managedImports.Count,
            ["error_count"] = errors.Count,
            ["errors"] = errors.Cast<object?>().ToList(),
            ["report"] = reportPath,
            ["repository_root"] = repositoryRoot,
        };

        string successSummary = $"Interop surface OK: {nativeExports.Count} native export(s) and {managedImports.Count} managed P/Invoke(s) match in name and arity.";
        string? failureSummary = errors.Count == 0 ? null : $"Interop surface check failed with {errors.Count} error(s).";
        return Task.FromResult(FromChecks(successSummary, checks, data, failureSummary));
    }

    private sealed record Declaration(int Arity, string File);

    private static IEnumerable<string> EnumerateSourceFiles(string root, params string[] extensions)
    {
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Counts top-level commas plus one, ignoring commas inside (), [], {} and &lt;&gt;. An empty list or 'void' is arity 0.</summary>
    private static int GetParameterArity(string parameterList)
    {
        string trimmed = parameterList.Trim();
        if (trimmed.Length == 0 || trimmed == "void") return 0;

        int arity = 1;
        int depth = 0;
        foreach (char character in trimmed)
        {
            if (character is '(' or '[' or '{' or '<') depth++;
            else if (character is ')' or ']' or '}' or '>') depth--;
            else if (character == ',' && depth == 0) arity++;
        }
        return arity;
    }

    /// <summary>Finds the ')' that closes the '(' at openIndex, or -1.</summary>
    private static int FindMatchingParen(string text, int openIndex)
    {
        int depth = 0;
        for (int index = openIndex; index < text.Length; index++)
        {
            char character = text[index];
            if (character == '(') depth++;
            else if (character == ')')
            {
                depth--;
                if (depth == 0) return index;
            }
        }
        return -1;
    }
}
