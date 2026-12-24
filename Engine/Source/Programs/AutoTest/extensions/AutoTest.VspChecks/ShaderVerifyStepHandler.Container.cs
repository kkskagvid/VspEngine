#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoTest.VspChecks;

public sealed partial class ShaderVerifyStepHandler
{
    private sealed partial class Worker
    {
        private void VerifyContainer(string label, string shaderName, string shaderBaseName, string shaderPath,
            int passCount, IReadOnlyList<string> passNames, IReadOnlyList<string[]> passEntryPoints,
            IReadOnlyList<string> passLightModes, IReadOnlyList<ShaderSourceAnalysis.KeywordGroup> keywordGroups,
            int propertyCount, int expectedRenderQueue)
        {
            string vsfoPath = Path.Combine(_outputDirectory, shaderBaseName + ".vsfo");
            bool hasContainer = File.Exists(vsfoPath);
            Add(label + ": the shader container was written (.vsfo)", hasContainer, vsfoPath);
            if (!hasContainer) return;

            byte[] container = File.ReadAllBytes(vsfoPath);
            uint containerMagic = VsfoContainer.ReadUInt32(container, 0);
            uint containerVersionMajor = VsfoContainer.ReadUInt32(container, 4);
            ushort containerVersionMinor = BitConverter.ToUInt16(container, 44);
            uint containerHeaderSize = VsfoContainer.ReadUInt32(container, 8);
            uint containerEntryCount = VsfoContainer.ReadUInt32(container, 12);
            uint containerIndexOffset = VsfoContainer.ReadUInt32(container, 16);
            uint containerIndexSize = VsfoContainer.ReadUInt32(container, 20);
            uint containerDataOffset = VsfoContainer.ReadUInt32(container, 24);
            uint containerDataSize = VsfoContainer.ReadUInt32(container, 28);
            uint containerMetadataOffset = VsfoContainer.ReadUInt32(container, 32);
            uint containerMetadataSize = VsfoContainer.ReadUInt32(container, 36);
            uint containerTotalSize = VsfoContainer.ReadUInt32(container, 40);

            Add(label + ": the container starts with the VSFO magic number", containerMagic == 0x4F465356);
            Add(label + ": the container is version major 2, minor >= 1 (" + containerVersionMajor + "." + containerVersionMinor + ")",
                containerVersionMajor == 2 && containerVersionMinor >= 1);
            Add(label + ": the container version fits the flags word", BitConverter.ToUInt16(container, 46) == 0);
            Add(label + ": the container header is 48 bytes", containerHeaderSize == 48);
            Add(label + ": the index table starts behind the header", containerIndexOffset == 48);
            Add(label + ": the index table is 324 bytes per entry", containerIndexSize == 324 * containerEntryCount);
            Add(label + ": the data segment follows the index table",
                containerDataOffset >= containerIndexOffset + containerIndexSize);
            Add(label + ": every section lies inside the file",
                containerDataOffset + containerDataSize <= containerMetadataOffset
                && containerMetadataOffset + containerMetadataSize <= container.Length
                && containerTotalSize == container.Length);

            using JsonDocument metadataDocument = JsonDocument.Parse(
                Encoding.UTF8.GetString(container, (int)containerMetadataOffset, (int)containerMetadataSize));
            JsonElement metadata = metadataDocument.RootElement;
            Add(label + ": the container metadata names the shader", GetString(metadata, "name") == shaderName);

            List<JsonElement> metadataPasses = ShaderSourceAnalysis.ArrayOf(metadata, "passes");
            var metadataLightModeProblems = new List<string>();
            foreach (JsonElement pass in metadataPasses)
            {
                int passIndex = ShaderSourceAnalysis.IntOf(pass, "index");
                if (passIndex < passLightModes.Count && GetString(pass, "lightMode") != passLightModes[passIndex])
                    metadataLightModeProblems.Add("pass " + GetString(pass, "name") + ": '" + GetString(pass, "lightMode")
                        + "' instead of '" + passLightModes[passIndex] + "'");
            }
            Add(label + ": the container metadata lists every pass with its declared LightMode",
                metadataPasses.Count == passCount && metadataLightModeProblems.Count == 0, string.Join(", ", metadataLightModeProblems));
            Add(label + ": the container metadata carries the render queue",
                ShaderSourceAnalysis.IntOf(metadata, "renderQueue") == expectedRenderQueue);
            Add(label + ": the container metadata lists the properties",
                ShaderSourceAnalysis.ArrayOf(metadata, "properties").Count == propertyCount);
            Add(label + ": the container metadata lists the keyword groups",
                ShaderSourceAnalysis.ArrayOf(metadata, "keywordGroups").Count == keywordGroups.Count);

            var containerVariantKeys = new List<string>();
            foreach (JsonElement variant in ShaderSourceAnalysis.ArrayOf(metadata, "variants"))
                containerVariantKeys.Add(GetString(variant, "key"));
            Add(label + ": the container metadata names every variant",
                containerVariantKeys.Count == ShaderSourceAnalysis.IntOf(metadata, "variantCount"));

            int metadataPassCount = ShaderSourceAnalysis.IntOf(metadata, "passCount");
            int metadataVariantCount = ShaderSourceAnalysis.IntOf(metadata, "variantCount");
            Add(label + ": the container holds one entry per (variant, pass, stage)",
                containerEntryCount == (uint)(metadataVariantCount * metadataPassCount * StageNames.Length));

            List<VsfoContainer.Entry> containerEntries = VsfoContainer.ReadEntries(container);
            Add(label + ": every container entry names a stage",
                containerEntries.All(entry => StageNames.Contains(entry.StageName)));

            var entryPointProblems = new List<string>();
            var duplicateEntries = new List<string>();
            var seenEntryKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (VsfoContainer.Entry entry in containerEntries)
            {
                if (entry.PassIndex < passCount)
                {
                    string expectedEntryPoint = passEntryPoints[(int)entry.PassIndex][entry.StageName == "vertex" ? 0 : 1];
                    if (entry.EntryPointName != expectedEntryPoint)
                        entryPointProblems.Add(entry.StageName + " names '" + entry.EntryPointName + "' instead of '" + expectedEntryPoint + "'");
                }
                string entryKey = entry.VariantIndex + "|" + entry.PassIndex + "|" + entry.StageIndex;
                if (!seenEntryKeys.Add(entryKey)) duplicateEntries.Add(entryKey);
            }
            Add(label + ": every container entry names the entry point of its Pass block", entryPointProblems.Count == 0, string.Join(", ", entryPointProblems));
            Add(label + ": no (variant, pass, stage) is described twice", duplicateEntries.Count == 0, string.Join(", ", duplicateEntries));
            Add(label + ": every container entry names a variant of the metadata",
                containerEntries.All(entry => containerVariantKeys.Contains(entry.VariantKey)));

            var containerModuleProblems = new List<string>();
            var containerSummaryProblems = new List<string>();
            foreach (VsfoContainer.Entry entry in containerEntries)
            {
                long moduleOffset = containerDataOffset + entry.SpirvOffset;
                if (moduleOffset + entry.SpirvSize > container.Length)
                { containerModuleProblems.Add("entry " + entry.Index + " lies outside the file"); continue; }
                if (VsfoContainer.ReadUInt32(container, (int)moduleOffset) != 0x07230203)
                { containerModuleProblems.Add("entry " + entry.Index + " ('" + entry.EntryPointName + "') carries no SPIR-V magic number"); continue; }
                string looseModulePath = Path.Combine(_outputDirectory,
                    ShaderSourceAnalysis.ModuleFileName(shaderBaseName, metadataPassCount, entry.PassName, entry.VariantKey, entry.StageName));
                if (!File.Exists(looseModulePath)) { containerModuleProblems.Add(looseModulePath + " is missing"); continue; }
                byte[] looseModule = File.ReadAllBytes(looseModulePath);
                if (looseModule.Length != (int)entry.SpirvSize) { containerModuleProblems.Add(looseModulePath + " has a different size"); continue; }
                bool same = true;
                for (int index = 0; index < entry.SpirvSize; index++)
                    if (container[moduleOffset + index] != looseModule[index]) { same = false; break; }
                if (!same) containerModuleProblems.Add(looseModulePath + " differs from the container");

                VsfoContainer.Summary record = VsfoContainer.ReadSummary(container, (int)containerDataOffset, entry);
                if (record.InputCount != entry.InputCount || record.OutputCount != entry.OutputCount
                    || record.ResourceCount != entry.ResourceCount || record.ConstantBufferCount != entry.ConstantBufferCount
                    || record.ConstantBufferMemberCount != entry.ConstantBufferMemberCount
                    || record.LargestConstantBufferByteSize != entry.LargestConstantBufferByteSize)
                    containerSummaryProblems.Add("entry " + entry.Index + " ('" + entry.EntryPointName + "')");
            }
            Add(label + ": every container module matches the .spv of the same stage and variant", containerModuleProblems.Count == 0,
                string.Join(", ", containerModuleProblems.Take(5)));
            Add(label + ": every container entry summarises the reflection record it points at", containerSummaryProblems.Count == 0,
                string.Join(", ", containerSummaryProblems.Take(5)));

            var containerBlockProblems = new List<string>();
            foreach (VsfoContainer.Entry entry in containerEntries)
            {
                int memberCount = 0;
                int largestBlockByteSize = 0;
                for (int blockIndex = 0; blockIndex < entry.ConstantBufferCount; blockIndex++)
                {
                    VsfoContainer.Block block = VsfoContainer.ReadBlock(container, (int)containerDataOffset, entry, blockIndex);
                    memberCount += (int)block.MemberCount;
                    if (block.ByteSize > largestBlockByteSize) largestBlockByteSize = (int)block.ByteSize;
                    if (block.ByteSize <= 0 || block.ByteSize % 16 != 0)
                        containerBlockProblems.Add("entry " + entry.Index + " ('" + block.Name + "') is " + block.ByteSize + " byte(s)");
                    if (block.MemberCount == 0)
                        containerBlockProblems.Add("entry " + entry.Index + " ('" + block.Name + "') reports no member");
                    if (!TestBlockBinding((int)block.Binding))
                        containerBlockProblems.Add("entry " + entry.Index + " ('" + block.Name + "') sits at binding " + block.Binding);
                }
                if (memberCount != (int)entry.ConstantBufferMemberCount)
                    containerBlockProblems.Add("entry " + entry.Index + " ('" + entry.EntryPointName + "') counts "
                        + entry.ConstantBufferMemberCount + " member(s) but declares " + memberCount);
                if (largestBlockByteSize != (int)entry.LargestConstantBufferByteSize)
                    containerBlockProblems.Add("entry " + entry.Index + " ('" + entry.EntryPointName + "') reports a largest block of "
                        + entry.LargestConstantBufferByteSize + " byte(s) where its blocks are " + largestBlockByteSize);
            }
            Add(label + ": every container uniform block is a member and a multiple of 16 bytes", containerBlockProblems.Count == 0,
                string.Join(", ", containerBlockProblems.Take(5)));

            List<string> containerBindingProblems = ContainerBindingProblems(container, (int)containerDataOffset, containerEntries);
            Add(label + ": every resource of the container sits on the engine's binding", containerBindingProblems.Count == 0,
                string.Join(", ", containerBindingProblems.Take(5)));
        }

        private int ExpectedRenderQueue(string shaderPath, out string queueValue)
        {
            queueValue = "";
            string shaderText = File.ReadAllText(shaderPath);
            string maskedText = ShaderSourceAnalysis.Mask(shaderText);
            List<ShaderSourceAnalysis.Block> shaderBlocks = ShaderSourceAnalysis.Blocks(maskedText, "Shader");
            if (shaderBlocks.Count == 0) return _defaultRenderQueue;
            ShaderSourceAnalysis.Block shaderBlock = shaderBlocks[0];
            List<ShaderSourceAnalysis.Block> passBlocks = ShaderSourceAnalysis.Blocks(shaderBlock.Body, "Pass");
            string settingsText = ShaderSourceAnalysis.HideBlocks(shaderBlock.Body, passBlocks);
            Match queueMatch = Regex.Match(settingsText, "(?m)^[ \\t]*Queue\\s*=\\s*(?:\"(?<name>[^\"]+)\"|(?<number>\\d+))");
            if (queueMatch.Success) queueValue = queueMatch.Groups["name"].Success ? queueMatch.Groups["name"].Value : queueMatch.Groups["number"].Value;
            if (Regex.IsMatch(queueValue, "^\\d+$")) return int.Parse(queueValue, CultureInfo.InvariantCulture);
            if (queueValue != "")
            {
                if (_renderQueueNames.ContainsKey(queueValue)) return _renderQueueNames[queueValue];
                return 0;
            }
            return _defaultRenderQueue;
        }

        private void VerifyVariants(string label, string shaderPath, string shaderBaseName, IReadOnlyList<ShaderSourceAnalysis.KeywordGroup> keywordGroups)
        {
            string scratchDirectory = Path.Combine(_variantDirectory, shaderBaseName);
            string defaultBuildDirectory = Path.Combine(scratchDirectory, "Default");
            int defaultExitCode = InvokeShaderBuild(shaderPath, defaultBuildDirectory, Array.Empty<string>());
            Add(label + ": the stripped build succeeded", defaultExitCode == 0);
            if (defaultExitCode != 0) return;

            string defaultManifestPath = Path.Combine(defaultBuildDirectory, shaderBaseName + ".shader.json");
            using JsonDocument defaultDocument = JsonDocument.Parse(File.ReadAllText(defaultManifestPath));
            JsonElement defaultRoot = defaultDocument.RootElement;
            var defaultKeys = new List<string>();
            foreach (JsonElement variant in ShaderSourceAnalysis.ArrayOf(defaultRoot, "variants")) defaultKeys.Add(GetString(variant, "key"));
            int expectedDefaultCount = ShaderSourceAnalysis.ExpectedVariantCount(keywordGroups, Array.Empty<string>());
            Add(label + ": a build without --used-variant keeps one state per strippable group (" + expectedDefaultCount + " variant(s))",
                ShaderSourceAnalysis.IntOf(defaultRoot, "variantCount") == expectedDefaultCount && defaultKeys.Count == expectedDefaultCount);

            var strippableGroups = keywordGroups.Where(group => group.Strippable).ToList();
            var multiGroups = keywordGroups.Where(group => !group.Strippable).ToList();

            var strippedProblems = new List<string>();
            foreach (string variantKey in defaultKeys)
                foreach (ShaderSourceAnalysis.KeywordGroup group in strippableGroups)
                    foreach (string state in group.States.Where(state => state != "_"))
                        if (ShaderSourceAnalysis.VariantUsesState(variantKey, group, state))
                            strippedProblems.Add("'" + state + "' of '" + group.Name + "' shipped in '" + variantKey + "'");
            Add(label + ": the default build drops the non-default states of every strippable group", strippedProblems.Count == 0,
                string.Join(", ", strippedProblems.Take(5)));

            var multiProblems = new List<string>();
            foreach (ShaderSourceAnalysis.KeywordGroup group in multiGroups)
                foreach (string state in group.States.Where(state => state != "_"))
                    if (!defaultKeys.Any(key => ShaderSourceAnalysis.VariantUsesState(key, group, state)))
                        multiProblems.Add("'" + state + "' of '" + group.Name + "' did not ship");
            Add(label + ": the default build keeps every state of every always-kept group", multiProblems.Count == 0,
                string.Join(", ", multiProblems.Take(5)));

            foreach (ShaderSourceAnalysis.KeywordGroup group in strippableGroups)
            {
                string swapState = group.States.FirstOrDefault(state => state != "_");
                if (swapState is null) continue;
                string usedBuildDirectory = Path.Combine(scratchDirectory, "Used_" + swapState);
                int usedExitCode = InvokeShaderBuild(shaderPath, usedBuildDirectory, new[] { swapState });
                Add(label + ": the build reporting '" + swapState + "' succeeded", usedExitCode == 0);
                if (usedExitCode != 0) continue;
                using JsonDocument usedDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(usedBuildDirectory, shaderBaseName + ".shader.json")));
                JsonElement usedRoot = usedDocument.RootElement;
                var usedKeys = new List<string>();
                foreach (JsonElement variant in ShaderSourceAnalysis.ArrayOf(usedRoot, "variants")) usedKeys.Add(GetString(variant, "key"));
                int expectedUsedCount = ShaderSourceAnalysis.ExpectedVariantCount(keywordGroups, new[] { swapState });
                Add(label + ": reporting '" + swapState + "' swaps which state of '" + group.Name + "' ships (" + expectedUsedCount + " variant(s))",
                    ShaderSourceAnalysis.IntOf(usedRoot, "variantCount") == expectedUsedCount
                    && usedKeys.All(key => ShaderSourceAnalysis.VariantUsesState(key, group, swapState)));

                JsonElement? usedKeywordGroup = null;
                foreach (JsonElement candidate in ShaderSourceAnalysis.ArrayOf(usedRoot, "keywordGroups"))
                    if (GetString(candidate, "name") == group.Name) { usedKeywordGroup = candidate; break; }
                bool statesContain = usedKeywordGroup.HasValue
                    && ShaderSourceAnalysis.ArrayOf(usedKeywordGroup.Value, "states").Any(state => (state.GetString() ?? "") == swapState);
                Add(label + ": the manifest of that build names the '" + swapState + "' keyword",
                    usedKeys.Any(key => key.Contains(swapState, StringComparison.Ordinal)) && statesContain);
            }

            var allStates = new List<string>();
            foreach (ShaderSourceAnalysis.KeywordGroup group in keywordGroups) allStates.AddRange(group.States);
            string allBuildDirectory = Path.Combine(scratchDirectory, "AllStates");
            int allExitCode = InvokeShaderBuild(shaderPath, allBuildDirectory, allStates);
            Add(label + ": the build reporting every state succeeded", allExitCode == 0);
            if (allExitCode == 0)
            {
                using JsonDocument allDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(allBuildDirectory, shaderBaseName + ".shader.json")));
                JsonElement allRoot = allDocument.RootElement;
                var allKeys = new List<string>();
                foreach (JsonElement variant in ShaderSourceAnalysis.ArrayOf(allRoot, "variants")) allKeys.Add(GetString(variant, "key"));
                int expectedAllCount = ShaderSourceAnalysis.ExpectedVariantCount(keywordGroups, allStates);
                Add(label + ": reporting every state keeps every state (" + expectedAllCount + " variant(s))",
                    ShaderSourceAnalysis.IntOf(allRoot, "variantCount") == expectedAllCount && allKeys.Count == expectedAllCount);
                var missingStates = new List<string>();
                foreach (ShaderSourceAnalysis.KeywordGroup group in keywordGroups)
                    foreach (string state in group.States)
                        if (!allKeys.Any(key => ShaderSourceAnalysis.VariantUsesState(key, group, state)))
                            missingStates.Add("'" + state + "' of '" + group.Name + "'");
                Add(label + ": every declared keyword state shipped", missingStates.Count == 0, string.Join(", ", missingStates.Take(5)));
            }
        }
    }
}
