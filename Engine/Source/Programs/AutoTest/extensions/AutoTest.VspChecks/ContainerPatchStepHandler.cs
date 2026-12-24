#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Text.Json;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Patches one field of a .vsfo container in place (for the loader-rejection acceptance cases).
/// The surrounding case copies the original container first and restores it afterwards.
/// </summary>
public sealed class ContainerPatchStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_container_patch";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "target", "block_name", "binding", "select_set", "set", "new_binding");
        string path = options.ResolvePath(options.GetString("path"));
        string target = options.GetString("target").Trim().ToLowerInvariant();
        if (!File.Exists(path))
            return Task.FromResult(StepOutcome.Failure("Container not found.", [new CheckResult("container exists", false, path)]));
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 48 || VsfoContainer.ReadUInt32(bytes, 0) != 0x4F465356)
            return Task.FromResult(StepOutcome.Failure("Not a VSFO container.", [new CheckResult("VSFO magic", false, path)]));
        int dataOffset = (int)VsfoContainer.ReadUInt32(bytes, 24);
        List<VsfoContainer.Entry> entries = VsfoContainer.ReadEntries(bytes);
        bool found = false;
        int offset = -1;
        var oldValues = new List<uint>();
        var newValues = new List<uint>();
        if (target == "block_binding")
        {
            string blockName = options.GetString("block_name");
            uint newBinding = (uint)options.GetInt("binding");
            foreach (VsfoContainer.Entry entry in entries)
            {
                int recordOffset = dataOffset + (int)entry.ReflectionOffset;
                int blockBase = recordOffset + 24 + ((int)entry.InputCount + (int)entry.OutputCount) * 84
                    + (int)entry.ResourceCount * 84;
                for (int blockIndex = 0; blockIndex < entry.ConstantBufferCount && !found; blockIndex++)
                {
                    int blockOffset = blockBase + blockIndex * 76;
                    string name = VsfoContainer.ReadName(bytes, blockOffset, 64);
                    if (name != blockName) continue;
                    offset = blockOffset + 64;
                    oldValues.Add(VsfoContainer.ReadUInt32(bytes, offset));
                    newValues.Add(newBinding);
                    BitConverter.TryWriteBytes(bytes.AsSpan(offset, 4), newBinding);
                    found = true;
                }
                if (found) break;
            }
        }
        else if (target == "resource_set_binding")
        {
            uint selectSet = (uint)options.GetInt("select_set");
            uint newSet = (uint)options.GetInt("set");
            uint newBinding = (uint)options.GetInt("new_binding");
            foreach (VsfoContainer.Entry entry in entries)
            {
                int recordOffset = dataOffset + (int)entry.ReflectionOffset;
                int resourceBase = recordOffset + 24 + ((int)entry.InputCount + (int)entry.OutputCount) * 84;
                for (int resourceIndex = 0; resourceIndex < entry.ResourceCount && !found; resourceIndex++)
                {
                    int resourceOffset = resourceBase + resourceIndex * 84;
                    if (VsfoContainer.ReadUInt32(bytes, resourceOffset + 68) != selectSet) continue;
                    offset = resourceOffset + 68;
                    oldValues.Add(VsfoContainer.ReadUInt32(bytes, offset));
                    oldValues.Add(VsfoContainer.ReadUInt32(bytes, offset + 4));
                    newValues.Add(newSet);
                    newValues.Add(newBinding);
                    BitConverter.TryWriteBytes(bytes.AsSpan(offset, 4), newSet);
                    BitConverter.TryWriteBytes(bytes.AsSpan(offset + 4, 4), newBinding);
                    found = true;
                }
                if (found) break;
            }
        }
        else
        {
            throw new StepOptionException("Option 'target' must be 'block_binding' or 'resource_set_binding'.");
        }

        if (!found)
            return Task.FromResult(StepOutcome.Failure("The container field to patch was not found.",
                [new CheckResult($"find container target: {target}", false, "offset not located")]));
        File.WriteAllBytes(path, bytes);
        return Task.FromResult(StepOutcome.Success($"Patched container at byte {offset}.",
            data: new Dictionary<string, object?> { ["path"] = path, ["offset"] = offset }));
    }
}
