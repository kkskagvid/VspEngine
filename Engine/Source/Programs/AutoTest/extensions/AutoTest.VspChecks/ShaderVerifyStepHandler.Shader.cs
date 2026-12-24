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
        private void VerifyShader(string shaderPath)
        {
            string label = Path.GetFileNameWithoutExtension(shaderPath);
            string shaderBaseName = label;
            string shaderDirectory = Path.GetDirectoryName(shaderPath) ?? "";
            string installDirectory = _outputDirectory;
            string shaderText = File.ReadAllText(shaderPath);
            string maskedText = ShaderSourceAnalysis.Mask(shaderText);

            List<ShaderSourceAnalysis.Block> propertiesBlocks = ShaderSourceAnalysis.Blocks(maskedText, "Properties");
            Add(label + ": the shader file has a Properties block", propertiesBlocks.Count >= 1);
            List<ShaderSourceAnalysis.Block> shaderBlocks = ShaderSourceAnalysis.Blocks(maskedText, "Shader");
            Add(label + ": the shader file has a Shader block", shaderBlocks.Count >= 1);
            if (shaderBlocks.Count == 0) return;

            ShaderSourceAnalysis.Block propertiesBlock = propertiesBlocks.Count > 0 ? propertiesBlocks[0] : null;
            ShaderSourceAnalysis.Block shaderBlock = shaderBlocks[0];

            string shaderName = "";
            Match shaderNameMatch = Regex.Match(shaderBlock.HeaderText, "\"([^\"]+)\"");
            if (shaderNameMatch.Success) shaderName = shaderNameMatch.Groups[1].Value;
            Add(label + ": the Shader block names the shader", shaderName != "");

            List<ShaderSourceAnalysis.Block> passBlocks = ShaderSourceAnalysis.Blocks(shaderBlock.Body, "Pass");
            Add(label + ": the Shader block holds a Pass block", passBlocks.Count >= 1);
            if (passBlocks.Count == 0) return;

            string settingsText = ShaderSourceAnalysis.HideBlocks(shaderBlock.Body, passBlocks);
            int passCount = passBlocks.Count;
            var passNames = new List<string>();
            var passEntryPoints = new List<string[]>();
            var passLightModes = new List<string>();
            int passesNamingVertex = 0, passesNamingFragment = 0, passesIncludingHlsl = 0;
            foreach (ShaderSourceAnalysis.Block passBlock in passBlocks)
            {
                Match passNameMatch = Regex.Match(passBlock.HeaderText, "\"([^\"]*)\"");
                string passName = passNameMatch.Success ? passNameMatch.Groups[1].Value : "Pass" + passNames.Count;
                string vertexEntryPoint = ShaderSourceAnalysis.PragmaArgument(passBlock.Body, "vertex");
                string fragmentEntryPoint = ShaderSourceAnalysis.PragmaArgument(passBlock.Body, "fragment");
                if (vertexEntryPoint != "") passesNamingVertex++;
                if (fragmentEntryPoint != "") passesNamingFragment++;
                if (Regex.IsMatch(passBlock.Body, "#include\\s+\"[^\"]+\\.hlsl\"")) passesIncludingHlsl++;
                if (vertexEntryPoint == "") vertexEntryPoint = "PassVertex";
                if (fragmentEntryPoint == "") fragmentEntryPoint = "PassFragment";
                string lightMode = "Forward";
                Match lightModeMatch = Regex.Match(passBlock.Body, "(?im)^[ \\t]*LightMode\\s*=\\s*\"?(?<mode>[A-Za-z_][A-Za-z0-9_]*)\"?");
                if (lightModeMatch.Success) lightMode = lightModeMatch.Groups["mode"].Value;
                passNames.Add(passName);
                passEntryPoints.Add(new[] { vertexEntryPoint, fragmentEntryPoint });
                passLightModes.Add(lightMode);
            }

            Add(label + ": every Pass block names its vertex entry point", passesNamingVertex == passCount);
            Add(label + ": every Pass block names its fragment entry point", passesNamingFragment == passCount);
            Add(label + ": a Pass block includes an HLSL file", passesIncludingHlsl >= 1);

            var propertyNames = new List<string>();
            if (propertiesBlock is not null)
                foreach (string line in Regex.Split(propertiesBlock.Body, "\\r?\\n"))
                {
                    Match propertyMatch = Regex.Match(line, @"^\s*(_[A-Za-z0-9_]+)\s*\(");
                    if (propertyMatch.Success && !propertyNames.Contains(propertyMatch.Groups[1].Value))
                        propertyNames.Add(propertyMatch.Groups[1].Value);
                }
            Add(label + ": the Properties block declares a shader property", propertyNames.Count >= 1);

            List<ShaderSourceAnalysis.KeywordGroup> keywordGroups = ShaderSourceAnalysis.KeywordGroups(settingsText, passBlocks);

            string queueValue = "";
            Match queueMatch = Regex.Match(settingsText, "(?m)^[ \\t]*Queue\\s*=\\s*(?:\"(?<name>[^\"]+)\"|(?<number>\\d+))");
            if (queueMatch.Success)
                queueValue = queueMatch.Groups["name"].Success ? queueMatch.Groups["name"].Value : queueMatch.Groups["number"].Value;
            int expectedRenderQueue = _defaultRenderQueue;
            if (Regex.IsMatch(queueValue, "^\\d+$")) expectedRenderQueue = int.Parse(queueValue, CultureInfo.InvariantCulture);
            else if (queueValue != "")
            {
                if (_renderQueueNames.ContainsKey(queueValue)) expectedRenderQueue = _renderQueueNames[queueValue];
                else expectedRenderQueue = 0;
            }

            // ---- No shader source writes a binding of its own ----
            var hlslText = new StringBuilder(shaderText);
            foreach (string hlslFile in Directory.GetFiles(shaderDirectory, "*.hlsl", SearchOption.TopDirectoryOnly))
                hlslText.Append(File.ReadAllText(hlslFile));
            string bindingText = hlslText.ToString();
            Add(label + ": no shader source writes a Vulkan binding", !Regex.IsMatch(bindingText, "vk::binding"));
            Add(label + ": no shader source writes a register", !Regex.IsMatch(bindingText, "register\\s*\\("));
            Add(label + ": no shader source writes a descriptor set", !Regex.IsMatch(bindingText, "vk::descriptor_set"));
            Add(label + ": no shader source declares a push constant", !Regex.IsMatch(bindingText, "vk::push_constant|VSP_PUSH_CONSTANT"));
            Add(label + ": no shader source writes a Vulkan location", !Regex.IsMatch(bindingText, "vk::location"));
            Add(label + ": no shader source uses a removed attribute shorthand",
                !Regex.IsMatch(bindingText, "\\bVSP_LOCATION\\b|\\bVSP_INDEX\\b|\\bVSP_BUILTIN\\b|\\bVSP_BINDING\\b|\\bVSP_INPUT_ATTACHMENT_INDEX\\b"));

            // ---- Compile into the engine's shader directory ----
            ToolResult compileResult = InvokeHlslcc(shaderPath, installDirectory, Array.Empty<string>(), Array.Empty<string>());
            int compileExitCode = compileResult.ExitCode;
            Add(label + ": HLSLCC exited successfully (0)", compileExitCode == 0, compileResult.Output);
            if (compileExitCode != 0) return;

            foreach (string stageName in StageNames)
            {
                string entryPoint = passEntryPoints[0][stageName == "vertex" ? 0 : 1];
                string modulePath = Path.Combine(installDirectory,
                    ShaderSourceAnalysis.ModuleFileName(shaderBaseName, passCount, passNames[0], "", stageName));
                bool exists = File.Exists(modulePath);
                Add(label + ": the default variant's " + stageName + " module was written", exists, modulePath);
                if (!exists) continue;
                byte[] bytes = File.ReadAllBytes(modulePath);
                Add(label + ": the " + stageName + " binary is a non-empty SPIR-V module", bytes.Length >= 20 && bytes.Length % 4 == 0);
                uint magic = BitConverter.ToUInt32(bytes, 0);
                Add(label + ": the " + stageName + " binary starts with the SPIR-V magic number", magic == 0x07230203);
                string spirvText = Encoding.Latin1.GetString(bytes);
                Add(label + ": the " + stageName + " module carries the '" + entryPoint + "' entry point",
                    spirvText.Contains(entryPoint, StringComparison.Ordinal));
                if (!string.IsNullOrEmpty(SpirvValPath))
                {
                    ToolResult val = RunTool(SpirvValPath, _runDir, new[] { "--target-env", "vulkan1.3", modulePath });
                    Add(label + ": spirv-val accepts the " + stageName + " module", val.ExitCode == 0, val.Output);
                }
            }

            // ---- The reflection document ----
            string reflectionPath = Path.Combine(installDirectory, shaderBaseName + ".reflection.json");
            bool hasReflection = File.Exists(reflectionPath);
            Add(label + ": the reflection document was written", hasReflection);
            List<JsonElement> reflectionStages = new();
            if (hasReflection)
            {
                using JsonDocument reflectionDocument = JsonDocument.Parse(File.ReadAllText(reflectionPath));
                JsonElement reflectionRoot = reflectionDocument.RootElement;
                Add(label + ": the reflection names the shader", GetString(reflectionRoot, "shader") == shaderName);

                reflectionStages = ShaderSourceAnalysis.ArrayOf(reflectionRoot, "stages");
                var missingStages = new List<string>();
                for (int passIndex = 0; passIndex < passCount; passIndex++)
                    foreach (string stageName in StageNames)
                    {
                        string entryPoint = passEntryPoints[passIndex][stageName == "vertex" ? 0 : 1];
                        bool found = reflectionStages.Any(stage => GetString(stage, "stage") == stageName && GetString(stage, "entryPoint") == entryPoint);
                        if (!found) missingStages.Add(stageName + " '" + entryPoint + "'");
                    }
                Add(label + ": the reflection describes every entry point the file names", missingStages.Count == 0, string.Join(", ", missingStages));

                var reflectionSummaryProblems = new List<string>();
                var blockProblems = new List<string>();
                int blockStages = 0;
                foreach (JsonElement stage in reflectionStages)
                {
                    string stageName = GetString(stage, "stage");
                    if (ShaderSourceAnalysis.ArrayOf(stage, "inputs").Count != ShaderSourceAnalysis.IntOf(stage, "inputCount"))
                        reflectionSummaryProblems.Add(stageName + ": inputs");
                    if (ShaderSourceAnalysis.ArrayOf(stage, "outputs").Count != ShaderSourceAnalysis.IntOf(stage, "outputCount"))
                        reflectionSummaryProblems.Add(stageName + ": outputs");
                    if (ShaderSourceAnalysis.ArrayOf(stage, "resources").Count != ShaderSourceAnalysis.IntOf(stage, "resourceCount"))
                        reflectionSummaryProblems.Add(stageName + ": resources");
                    List<JsonElement> blocks = ShaderSourceAnalysis.ArrayOf(stage, "constantBuffers");
                    if (blocks.Count != ShaderSourceAnalysis.IntOf(stage, "constantBufferCount"))
                        reflectionSummaryProblems.Add(stageName + ": constant buffers");

                    int memberCount = 0;
                    int largestBlockByteSize = 0;
                    foreach (JsonElement block in blocks)
                    {
                        int members = ShaderSourceAnalysis.ArrayOf(block, "members").Count;
                        memberCount += members;
                        int byteSize = ShaderSourceAnalysis.IntOf(block, "byteSize");
                        if (byteSize > largestBlockByteSize) largestBlockByteSize = byteSize;
                        string blockName = GetString(block, "name");
                        if (byteSize <= 0 || byteSize % 16 != 0)
                            blockProblems.Add(stageName + " '" + blockName + "' is " + byteSize + " byte(s)");
                        if (members == 0)
                            blockProblems.Add(stageName + " '" + blockName + "' reports no member");
                        if (ShaderSourceAnalysis.IntOf(block, "set") != GetBinding("k_nDescriptorSet")
                            || !TestBlockBinding(ShaderSourceAnalysis.IntOf(block, "binding")))
                            blockProblems.Add(stageName + " '" + blockName + "' sits at set " + ShaderSourceAnalysis.IntOf(block, "set")
                                + " binding " + ShaderSourceAnalysis.IntOf(block, "binding"));
                    }
                    if (memberCount != ShaderSourceAnalysis.IntOf(stage, "constantBufferMemberCount"))
                        reflectionSummaryProblems.Add(stageName + ": block members");
                    if (blocks.Count > 0) blockStages++;
                    if (largestBlockByteSize != ShaderSourceAnalysis.IntOf(stage, "largestConstantBufferByteSize"))
                        reflectionSummaryProblems.Add(stageName + ": largest block size");
                }
                Add(label + ": the reflection reports the members of a uniform block", blockStages >= 1);
                Add(label + ": every uniform block is a positive multiple of 16 bytes with a member", blockProblems.Count == 0, string.Join(", ", blockProblems));
                Add(label + ": the reflection lists the variables and blocks it counts", reflectionSummaryProblems.Count == 0, string.Join(", ", reflectionSummaryProblems));

                foreach (JsonElement stage in reflectionStages)
                    foreach (JsonElement resource in ShaderSourceAnalysis.ArrayOf(stage, "resources"))
                    {
                        BindingVerdict verdict = TestResourceBinding(resource);
                        Add(label + ": the reflection's " + GetString(stage, "stage") + " '" + GetString(resource, "name")
                            + "' sits on the engine's binding", verdict.Passed, verdict.Message);
                    }
            }

            // ---- The manifest ----
            string manifestPath = Path.Combine(installDirectory, shaderBaseName + ".shader.json");
            bool hasManifest = File.Exists(manifestPath);
            Add(label + ": the shader manifest was written", hasManifest);
            if (hasManifest)
            {
                using JsonDocument manifestDocument = JsonDocument.Parse(File.ReadAllText(manifestPath));
                JsonElement manifestRoot = manifestDocument.RootElement;
                Add(label + ": the manifest names the shader", GetString(manifestRoot, "name") == shaderName);
                Add(label + ": the manifest carries the render queue", ShaderSourceAnalysis.IntOf(manifestRoot, "renderQueue") == expectedRenderQueue);

                var manifestPropertyNames = new List<string>();
                foreach (JsonElement property in ShaderSourceAnalysis.ArrayOf(manifestRoot, "properties"))
                    manifestPropertyNames.Add(GetString(property, "name"));
                Add(label + ": the manifest lists the shader's properties",
                    manifestPropertyNames.Count == propertyNames.Count && propertyNames.All(manifestPropertyNames.Contains));

                var manifestGroups = ShaderSourceAnalysis.ArrayOf(manifestRoot, "keywordGroups");
                var manifestGroupNames = manifestGroups.Select(group => GetString(group, "name")).ToList();
                Add(label + ": the manifest lists the keyword groups of the file",
                    manifestGroupNames.Count == keywordGroups.Count && keywordGroups.All(group => manifestGroupNames.Contains(group.Name)));

                foreach (ShaderSourceAnalysis.KeywordGroup keywordGroup in keywordGroups)
                {
                    JsonElement? groupMatch = null;
                    foreach (JsonElement candidate in manifestGroups)
                        if (GetString(candidate, "name") == keywordGroup.Name) { groupMatch = candidate; break; }
                    var groupStates = new List<string>();
                    if (groupMatch.HasValue)
                        groupStates = ShaderSourceAnalysis.ArrayOf(groupMatch.Value, "states").Select(state => state.GetString() ?? "").ToList();
                    bool passed = groupMatch.HasValue
                        && GetString(groupMatch.Value, "kind") == keywordGroup.Kind
                        && ShaderSourceAnalysis.BoolOf(groupMatch.Value, "strippable") == keywordGroup.Strippable
                        && groupStates.Count == keywordGroup.States.Count
                        && keywordGroup.States.All(groupStates.Contains);
                    Add(label + ": the manifest describes the keyword group '" + keywordGroup.Name + "' as " + keywordGroup.Kind
                        + " with its " + keywordGroup.States.Count + " state(s)", passed);
                }

                List<JsonElement> variants = ShaderSourceAnalysis.ArrayOf(manifestRoot, "variants");
                JsonElement defaultVariant = default;
                bool hasDefaultVariant = false;
                foreach (JsonElement variant in variants)
                    if (GetString(variant, "key") == "") { defaultVariant = variant; hasDefaultVariant = true; break; }
                if (!hasDefaultVariant && variants.Count > 0) { defaultVariant = variants[0]; hasDefaultVariant = true; }
                Add(label + ": the manifest carries the default variant", hasDefaultVariant);

                var manifestPassNames = new List<string>();
                List<JsonElement> defaultPasses = hasDefaultVariant ? ShaderSourceAnalysis.ArrayOf(defaultVariant, "passes") : new();
                foreach (JsonElement pass in defaultPasses) manifestPassNames.Add(GetString(pass, "name"));
                Add(label + ": the manifest lists the passes of the Shader block",
                    manifestPassNames.Count == passCount && passNames.All(manifestPassNames.Contains));

                var lightModeProblems = new List<string>();
                foreach (JsonElement pass in defaultPasses)
                {
                    int passIndex = ShaderSourceAnalysis.IntOf(pass, "index");
                    if (passIndex < passLightModes.Count && GetString(pass, "lightMode") != passLightModes[passIndex])
                        lightModeProblems.Add("pass " + GetString(pass, "name") + ": '" + GetString(pass, "lightMode")
                            + "' instead of '" + passLightModes[passIndex] + "'");
                }
                Add(label + ": the manifest carries each pass's declared LightMode", lightModeProblems.Count == 0, string.Join(", ", lightModeProblems));

                List<JsonElement> descriptionPasses = ShaderSourceAnalysis.ArrayOf(manifestRoot, "passes");
                var descriptionLightModeProblems = new List<string>();
                foreach (JsonElement pass in descriptionPasses)
                {
                    int passIndex = ShaderSourceAnalysis.IntOf(pass, "index");
                    if (passIndex < passLightModes.Count && GetString(pass, "lightMode") != passLightModes[passIndex])
                        descriptionLightModeProblems.Add("pass " + GetString(pass, "name") + ": '" + GetString(pass, "lightMode")
                            + "' instead of '" + passLightModes[passIndex] + "'");
                }
                Add(label + ": the shader description lists every pass and its LightMode",
                    descriptionPasses.Count == passCount && descriptionLightModeProblems.Count == 0);

                var moduleProblems = new List<string>();
                var moduleNameProblems = new List<string>();
                foreach (JsonElement variant in variants)
                    foreach (JsonElement pass in ShaderSourceAnalysis.ArrayOf(variant, "passes"))
                        foreach (JsonElement stage in ShaderSourceAnalysis.ArrayOf(pass, "stages"))
                        {
                            string expectedFileName = ShaderSourceAnalysis.ModuleFileName(shaderBaseName, passCount,
                                GetString(pass, "name"), GetString(variant, "key"), GetString(stage, "stage"));
                            if (GetString(stage, "file") != expectedFileName)
                                moduleNameProblems.Add(GetString(stage, "file") + " instead of " + expectedFileName);
                            if (!File.Exists(Path.Combine(installDirectory, GetString(stage, "file"))))
                                moduleProblems.Add(GetString(stage, "file"));
                        }
                Add(label + ": the manifest names the module of every stage", moduleNameProblems.Count == 0, string.Join(", ", moduleNameProblems));
                Add(label + ": every module the manifest names exists", moduleProblems.Count == 0, string.Join(", ", moduleProblems));

                foreach (JsonElement variant in variants)
                    foreach (JsonElement pass in ShaderSourceAnalysis.ArrayOf(variant, "passes"))
                        foreach (JsonElement stage in ShaderSourceAnalysis.ArrayOf(pass, "stages"))
                            foreach (JsonElement resource in ShaderSourceAnalysis.ArrayOf(stage, "resources"))
                            {
                                BindingVerdict verdict = TestResourceBinding(resource);
                                Add(label + ": the manifest's " + GetString(stage, "stage") + " '" + GetString(resource, "name")
                                    + "' sits on the engine's binding", verdict.Passed, verdict.Message);
                            }
            }

            VerifyContainer(label, shaderName, shaderBaseName, shaderPath, passCount, passNames, passEntryPoints, passLightModes, keywordGroups, propertyNames.Count, expectedRenderQueue);
            VerifyVariants(label, shaderPath, shaderBaseName, keywordGroups);
        }

        private static string GetString(JsonElement element, string name) => ShaderSourceAnalysis.GetStringOrEmpty(element, name);
    }
}
