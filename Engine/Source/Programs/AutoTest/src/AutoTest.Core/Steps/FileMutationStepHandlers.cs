using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Writes a UTF-8 text fixture. Useful for setup steps that leave no project source behind.</summary>
public sealed class WriteFileStepHandler : StepHandlerBase
{
    public override string Kind => "write_file";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "content", "overwrite", "create_directory");
        string path = options.ResolvePath(options.GetString("path"));
        string content = options.GetString("content", required: false);
        bool overwrite = options.GetBool("overwrite", true);
        bool createDirectory = options.GetBool("create_directory", true);
        if (!overwrite && File.Exists(path))
            return StepOutcome.Failure("Refusing to overwrite an existing file.", [new CheckResult("destination does not already exist", false, path)]);
        if (createDirectory)
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        long size = new FileInfo(path).Length;
        return StepOutcome.Success($"Wrote {size} byte(s) to {Path.GetFileName(path)}.", data: new Dictionary<string, object?> { ["path"] = path, ["size_bytes"] = size });
    }
}

/// <summary>Copies a file, creating the destination directory when necessary.</summary>
public sealed class CopyFileStepHandler : StepHandlerBase
{
    public override string Kind => "copy_file";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("source", "destination", "overwrite");
        string source = options.ResolvePath(options.GetString("source"));
        string destination = options.ResolvePath(options.GetString("destination"));
        bool overwrite = options.GetBool("overwrite", true);
        if (!File.Exists(source))
            return StepOutcome.Failure("Source file not found.", [new CheckResult("source file exists", false, source)]);
        if (!overwrite && File.Exists(destination))
            return StepOutcome.Failure("Refusing to overwrite an existing file.", [new CheckResult("destination does not already exist", false, destination)]);
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"Source and destination are the same file: {source}");

        string? directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        cancellationToken.ThrowIfCancellationRequested();
        bool completed = false;
        try
        {
            // Stream copy (instead of File.Copy) so a large copy responds to step/case timeouts and Ctrl+C.
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            await using (var output = new FileStream(destination, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                try { File.Delete(destination); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        long size = new FileInfo(destination).Length;
        return StepOutcome.Success($"Copied {size} byte(s) to {Path.GetFileName(destination)}.", data: new Dictionary<string, object?>
        {
            ["source"] = source, ["destination"] = destination, ["size_bytes"] = size,
        });
    }
}

/// <summary>Deletes one file or directory as a setup/cleanup action.</summary>
public sealed class DeletePathStepHandler : StepHandlerBase
{
    public override string Kind => "delete_path";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "recursive", "missing_ok");
        string path = options.ResolvePath(options.GetString("path"));
        bool recursive = options.GetBool("recursive", false);
        bool missingOk = options.GetBool("missing_ok", true);
        bool fileExists = File.Exists(path);
        bool directoryExists = Directory.Exists(path);
        if (!fileExists && !directoryExists)
        {
            if (missingOk) return Task.FromResult(StepOutcome.Success("Path was already absent.", data: new Dictionary<string, object?> { ["path"] = path, ["existed"] = false }));
            return Task.FromResult(StepOutcome.Failure("Path does not exist.", [new CheckResult("path exists", false, path)]));
        }

        if (fileExists) File.Delete(path);
        else if (recursive) DeleteDirectoryTree(path, cancellationToken);
        else Directory.Delete(path, recursive: false);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(StepOutcome.Success($"Deleted {(fileExists ? "file" : "directory")} {Path.GetFileName(path)}.", data: new Dictionary<string, object?> { ["path"] = path, ["existed"] = true }));
    }

    /// <summary>Recursive delete that checks the token at every entry instead of one long opaque call.</summary>
    private static void DeleteDirectoryTree(string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileAttributes attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                // Remove the link itself; never follow a reparse point into another tree.
                if ((attributes & FileAttributes.Directory) != 0) Directory.Delete(entry, recursive: false);
                else File.Delete(entry);
            }
            else if ((attributes & FileAttributes.Directory) != 0)
            {
                DeleteDirectoryTree(entry, cancellationToken);
            }
            else
            {
                File.Delete(entry);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        Directory.Delete(directory, recursive: false);
    }
}

/// <summary>Creates a directory (and its parents).</summary>
public sealed class MakeDirectoryStepHandler : StepHandlerBase
{
    public override string Kind => "make_directory";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("path");
        string path = options.ResolvePath(options.GetString("path"));
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(path);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(StepOutcome.Success($"Directory is ready: {path}", data: new Dictionary<string, object?> { ["path"] = path }));
    }
}
