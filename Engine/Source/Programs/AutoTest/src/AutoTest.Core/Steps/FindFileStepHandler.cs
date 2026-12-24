using System.Globalization;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Finds files (optionally directories too) with a glob and selects one deterministically (newest by default).</summary>
public sealed class FindFileStepHandler : StepHandlerBase
{
    public override string Kind => "find_file";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("directory", "pattern", "recursive", "sort", "required", "include_directories");
        string directory = options.GetStringOrNull("directory") is { } configured ? options.ResolvePath(configured) : invocation.Context.Plan.ConfigDirectory;
        string pattern = options.GetString("pattern").Replace('\\', '/');
        bool recursive = options.GetBool("recursive", true);
        bool required = options.GetBool("required", true);
        bool includeDirectories = options.GetBool("include_directories", false);
        string sort = options.GetString("sort", required: false);
        if (sort.Length == 0) sort = "modified_desc";
        string sortMode = sort.ToLowerInvariant();
        if (sortMode is not ("modified_desc" or "modified_asc" or "name_asc" or "name_desc"))
            throw new StepOptionException($"Option 'sort' must be modified_desc, modified_asc, name_asc or name_desc (got '{sort}').");

        var matches = new List<FileSystemInfo>();
        if (Directory.Exists(directory))
        {
            var enumeration = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchCasing = MatchCasing.CaseInsensitive,
            };
            bool matchRelativePath = pattern.Contains('/', StringComparison.Ordinal);
            foreach (string path in Directory.EnumerateFiles(directory, "*", enumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Matches(path)) matches.Add(new FileInfo(path));
            }
            if (includeDirectories)
            {
                foreach (string path in Directory.EnumerateDirectories(directory, "*", enumeration))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Matches(path)) matches.Add(new DirectoryInfo(path));
                }
            }
            cancellationToken.ThrowIfCancellationRequested();

            bool Matches(string path)
            {
                string relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
                string candidate = matchRelativePath ? relative : Path.GetFileName(path);
                return GlobPattern.IsMatch(pattern, candidate);
            }
        }

        IEnumerable<FileSystemInfo> ordered = sortMode switch
        {
            "modified_asc" => matches.OrderBy(entry => entry.LastWriteTimeUtc).ThenBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase),
            "name_asc" => matches.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.LastWriteTimeUtc),
            "name_desc" => matches.OrderByDescending(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(entry => entry.LastWriteTimeUtc),
            _ => matches.OrderByDescending(entry => entry.LastWriteTimeUtc).ThenBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase),
        };
        cancellationToken.ThrowIfCancellationRequested();
        FileSystemInfo[] files = ordered.ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["count"] = files.Length,
            ["paths"] = files.Select(file => file.FullName).Cast<object?>().ToList(),
            ["path"] = files.Length > 0 ? files[0].FullName : string.Empty,
            ["name"] = files.Length > 0 ? files[0].Name : string.Empty,
            ["relative_path"] = files.Length > 0 ? Path.GetRelativePath(directory, files[0].FullName).Replace('\\', '/') : string.Empty,
            ["modified_utc"] = files.Length > 0 ? files[0].LastWriteTimeUtc.ToString("O", CultureInfo.InvariantCulture) : null,
            ["is_directory"] = files.Length > 0 && files[0] is DirectoryInfo,
            ["directory"] = files.Length > 0 ? Path.GetDirectoryName(files[0].FullName) ?? string.Empty : string.Empty,
        };
        if (files.Length == 0)
        {
            if (!required) return Task.FromResult(StepOutcome.Success("No matching entries; the step allows an empty result.", data: data));
            return Task.FromResult(StepOutcome.Failure("No matching entries.", [new CheckResult($"at least one entry matches \"{pattern}\"", false, $"Searched {directory} (recursive={recursive}, include_directories={includeDirectories}).")], data));
        }
        return Task.FromResult(StepOutcome.Success($"Found {files.Length} entry(ies); selected {files[0].Name}.", data: data));
    }
}
