#nullable enable
#pragma warning disable CS8600, CS8602, CS8604, CS8618
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Ported from Enable-VulkanValidationWhenAvailable in the removed legacy Acceptance helpers script: finds the
/// Khronos validation layer manifest (VULKAN_SDK, the repository third-party folder, C:\VulkanSDK\*) and puts its
/// directory into the VK_LAYER_PATH environment variable so every later child process of this AutoTest run sees it.
/// </summary>
public sealed class VulkanValidationStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_enable_vulkan_validation";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("repository_root");
        string repositoryRoot = options.ResolvePath(options.GetString("repository_root"));
        var candidates = new List<string>();
        string? sdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!string.IsNullOrEmpty(sdk)) candidates.Add(Path.Combine(sdk, "Bin"));
        candidates.Add(Path.Combine(repositoryRoot, "Engine", "Source", "Thirdparty", "Vulkan", "Bin"));
        string root = @"C:\VulkanSDK";
        if (Directory.Exists(root))
            candidates.AddRange(Directory.GetDirectories(root).OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path => Path.Combine(path, "Bin")));

        string? found = null;
        foreach (string candidate in candidates)
        {
            if (candidate.Length > 0 && File.Exists(Path.Combine(candidate, "VkLayer_khronos_validation.json")))
            { found = candidate; break; }
        }
        if (found is null)
            return Task.FromResult(StepOutcome.Success("Vulkan validation layer was not found; the run continues without VK_LAYER_PATH.",
                data: new Dictionary<string, object?> { ["enabled"] = false, ["path"] = string.Empty }));
        Environment.SetEnvironmentVariable("VK_LAYER_PATH", found);
        return Task.FromResult(StepOutcome.Success($"Vulkan validation layer available through {found}",
            data: new Dictionary<string, object?> { ["enabled"] = true, ["path"] = found }));
    }
}
