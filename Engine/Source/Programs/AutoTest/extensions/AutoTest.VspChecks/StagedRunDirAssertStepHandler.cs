#nullable enable
using System.Globalization;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Port of the staged-artifact half of the removed legacy Engine/Tools/Build/VerifyVisualStudioBuild.ps1:
/// checks the required files and content directories of a run tree and rejects a stale static-library
/// directory (lib/) left over from the removed second build description. One CheckResult is emitted per
/// file, per directory and for the stale-lib check; a concise report is written to the case artifact directory.
/// </summary>
public sealed class StagedRunDirAssertStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_staged_run_dir_assert";

    private static readonly string[] BaseRequiredFiles =
    {
        "Engine.Native.dll",
        "Launch_Game.exe",
        "Launch_Editor.exe",
        "HLSLCC.exe",
        "BuildTool.exe",
        "Engine.Managed.dll",
        "Engine.Managed.UI.dll",
        "Engine.Managed.Profiler.dll",
        "Editor.dll",
        "GameAssembly.dll",
        "Launch.runtimeconfig.json",
        "game.manifest",
        "editor.manifest",
        "BuildTool.dll",
        "BuildTool.runtimeconfig.json",
        "Shaders/SceneView.vsfo",
        "Shaders/UiQuad.vsfo",
        "Shaders/LitCube.vsfo",
    };

    private static readonly string[] RequiredDirectories =
    {
        "Shaders",
        "Assets",
        "Project",
        "Locales",
        "Ui",
        "ShaderLibrary",
    };

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("run_dir", "configuration", "memory_backend");
        string runDir = options.ResolvePath(options.GetString("run_dir"));
        string configured = options.GetStringOrNull("configuration") ?? string.Empty;
        string configuration = string.IsNullOrWhiteSpace(configured) ? "Debug" : configured.Trim();
        bool debugConfiguration = string.Equals(configuration, "Debug", StringComparison.OrdinalIgnoreCase);
        string configuredBackend = options.GetStringOrNull("memory_backend") ?? string.Empty;
        string memoryBackend = string.IsNullOrWhiteSpace(configuredBackend) ? "TbbMalloc" : configuredBackend.Trim();
        bool requiresTbbMalloc = !string.Equals(memoryBackend, "Portable", StringComparison.OrdinalIgnoreCase);
        string tbbmallocDll = requiresTbbMalloc ? (debugConfiguration ? "tbbmalloc_debug.dll" : "tbbmalloc.dll") : string.Empty;
        var requiredFiles = new List<string>(BaseRequiredFiles);
        if (requiresTbbMalloc) requiredFiles.Add(tbbmallocDll);

        var checks = new List<CheckResult>();
        var missing = new List<string>();
        var report = new StringBuilder();
        report.AppendLine("Staged run directory: " + runDir);
        report.AppendLine("Configuration: " + configuration);
        report.AppendLine("Memory backend: " + memoryBackend);
        if (requiresTbbMalloc) report.AppendLine("TBBMalloc DLL: " + tbbmallocDll);
        report.AppendLine();
        report.AppendLine(FormatRow("ARTIFACT", "KIND", "PRESENT", "DETAIL"));
        report.AppendLine(FormatRow(new string('-', 42), new string('-', 6), new string('-', 8), new string('-', 24)));

        int filesPresent = 0;
        foreach (string file in requiredFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fullPath = Path.Combine(runDir, file.Replace('/', Path.DirectorySeparatorChar));
            bool present = File.Exists(fullPath);
            string detail = string.Empty;
            if (present)
            {
                filesPresent++;
                try { detail = new FileInfo(fullPath).Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes"; }
                catch (IOException) { detail = "present"; }
            }
            else
            {
                missing.Add(file.Replace('\\', '/'));
            }
            checks.Add(new CheckResult("staged file exists: " + file, present, present ? null : "Missing: " + fullPath));
            report.AppendLine(FormatRow(file, "file", present ? "yes" : "no", detail));
        }

        int directoriesPresent = 0;
        foreach (string directory in RequiredDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fullPath = Path.Combine(runDir, directory);
            bool present = Directory.Exists(fullPath);
            string detail = string.Empty;
            if (present)
            {
                directoriesPresent++;
                detail = CountFiles(fullPath).ToString(CultureInfo.InvariantCulture) + " file(s)";
            }
            else
            {
                missing.Add(directory + "/");
            }
            checks.Add(new CheckResult("staged directory exists: " + directory, present, present ? null : "Missing: " + fullPath));
            report.AppendLine(FormatRow(directory + "/", "dir", present ? "yes" : "no", detail));
        }

        // ONE BUILD DESCRIPTION, ONE LIBRARY LOCATION: a lib/ directory inside the run directory is residue
        // of the removed second build description and could silently satisfy a link with stale archives.
        string staleLibraryDirectory = Path.Combine(runDir, "lib");
        bool staleLibraryPresent = Directory.Exists(staleLibraryDirectory);
        string staleMessage = $"The run directory holds a stale static-library directory ({staleLibraryDirectory}). Static libraries belong in Engine/Intermediate/Object/<Configuration>_x64/lib; a lib/ inside the run directory is residue of the removed second build description and could satisfy a link with stale archives.";
        checks.Add(new CheckResult("no stale static-library directory (lib/)", !staleLibraryPresent, staleLibraryPresent ? staleMessage : null));
        report.AppendLine(FormatRow("lib/", "dir", staleLibraryPresent ? "yes" : "no", staleLibraryPresent ? "STALE static-library directory" : string.Empty));

        int totalRequired = requiredFiles.Count + RequiredDirectories.Length;
        int totalPresent = filesPresent + directoriesPresent;
        bool passed = missing.Count == 0 && !staleLibraryPresent;
        report.AppendLine();
        report.AppendLine($"Files: {filesPresent}/{requiredFiles.Count} present");
        report.AppendLine($"Directories: {directoriesPresent}/{RequiredDirectories.Length} present");
        report.AppendLine($"Missing: {(missing.Count == 0 ? "(none)" : string.Join(", ", missing))}");
        report.AppendLine($"Stale static-library directory (lib/): {(staleLibraryPresent ? "PRESENT" : "absent")}");
        report.AppendLine(passed
            ? $"Staged run directory OK: {totalPresent}/{totalRequired} required artifacts present and no stale lib/ directory."
            : $"Staged run directory check FAILED: {missing.Count} missing required artifact(s), stale lib/ {(staleLibraryPresent ? "present" : "absent")}.");
        string reportPath = WriteArtifact(invocation, $"{invocation.StepId}.staged-run-dir.txt", report.ToString());

        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["files_required"] = requiredFiles.Count,
            ["files_present"] = filesPresent,
            ["directories_required"] = RequiredDirectories.Length,
            ["directories_present"] = directoriesPresent,
            ["missing"] = missing.Cast<object?>().ToList(),
            ["tbbmalloc_dll"] = tbbmallocDll,
            ["tbbmalloc_required"] = requiresTbbMalloc,
            ["memory_backend"] = memoryBackend,
            ["stale_library_directory"] = staleLibraryPresent,
            ["required"] = totalRequired,
            ["present"] = totalPresent,
            ["run_dir"] = runDir,
            ["configuration"] = configuration,
            ["report"] = reportPath,
        };

        string successSummary = $"Staged run directory is complete: {totalPresent}/{totalRequired} required artifacts present ({filesPresent}/{requiredFiles.Count} files, {directoriesPresent}/{RequiredDirectories.Length} directories), and no stale lib/ directory.";
        string? failureSummary = null;
        if (!passed)
        {
            failureSummary = missing.Count > 0
                ? $"Staged run directory is missing {missing.Count} of {totalRequired} required artifact(s){(staleLibraryPresent ? " and holds a stale lib/ directory" : string.Empty)}."
                : "The run directory holds a stale static-library directory (lib/).";
        }
        return Task.FromResult(FromChecks(successSummary, checks, data, failureSummary));
    }

    private static string FormatRow(string artifact, string kind, string present, string detail)
        => string.Format(CultureInfo.InvariantCulture, "  {0,-42} {1,-6} {2,-8} {3}", artifact, kind, present, detail);

    private static int CountFiles(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Count();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
