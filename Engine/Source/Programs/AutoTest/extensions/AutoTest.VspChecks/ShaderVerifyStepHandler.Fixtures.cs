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
        private void VerifyMultiPass()
        {
            string shaderPath = Asset("MultiPassTest.vsf");
            if (!File.Exists(shaderPath)) { Add("the multi-pass test shader exists", false, shaderPath); return; }
            string text = File.ReadAllText(shaderPath);
            string masked = ShaderSourceAnalysis.Mask(text);
            List<ShaderSourceAnalysis.Block> passBlocks = ShaderSourceAnalysis.Blocks(masked, "Pass");
            Add("the multi-pass test shader declares two Pass blocks", passBlocks.Count == 2);

            string buildDirectory = Path.Combine(_variantDirectory, "MultiPassTest");
            int exitCode = InvokeShaderBuild(shaderPath, buildDirectory, Array.Empty<string>());
            Add("the multi-pass shader compiled", exitCode == 0);

            string manifestPath = Path.Combine(buildDirectory, "MultiPassTest.shader.json");
            string containerPath = Path.Combine(buildDirectory, "MultiPassTest.vsfo");
            if (File.Exists(manifestPath))
            {
                using JsonDocument manifestDocument = JsonDocument.Parse(File.ReadAllText(manifestPath));
                JsonElement manifest = manifestDocument.RootElement;
                Add("the multi-pass manifest counts both passes", ShaderSourceAnalysis.IntOf(manifest, "passCount") == 2);
                List<JsonElement> variants = ShaderSourceAnalysis.ArrayOf(manifest, "variants");
                var passNames = new List<string>();
                if (variants.Count > 0)
                    foreach (JsonElement pass in ShaderSourceAnalysis.ArrayOf(variants[0], "passes")) passNames.Add(GetString(pass, "name"));
                Add("the multi-pass manifest names both passes",
                    passNames.Count == 2 && passNames.Contains("Forward") && passNames.Contains("Tinted"));

                var moduleProblems = new List<string>();
                foreach (string passName in new[] { "Forward", "Tinted" })
                    foreach (string stageName in StageNames)
                    {
                        string expectedFileName = ShaderSourceAnalysis.ModuleFileName("MultiPassTest", 2, passName, "", stageName);
                        if (!File.Exists(Path.Combine(buildDirectory, expectedFileName))) moduleProblems.Add(expectedFileName);
                    }
                Add("every Pass produced both stages", moduleProblems.Count == 0, string.Join(", ", moduleProblems));

                var namedModules = new List<string>();
                if (variants.Count > 0)
                    foreach (JsonElement pass in ShaderSourceAnalysis.ArrayOf(variants[0], "passes"))
                        foreach (JsonElement stage in ShaderSourceAnalysis.ArrayOf(pass, "stages"))
                            namedModules.Add(GetString(stage, "file"));
                Add("the multi-pass manifest names the module of every Pass and stage",
                    namedModules.Count == 4
                    && namedModules.Contains("MultiPassTest.Forward.vert.spv") && namedModules.Contains("MultiPassTest.Forward.frag.spv")
                    && namedModules.Contains("MultiPassTest.Tinted.vert.spv") && namedModules.Contains("MultiPassTest.Tinted.frag.spv"));
            }
            else Add("the multi-pass manifest was written", false);

            if (File.Exists(containerPath))
            {
                byte[] container = File.ReadAllBytes(containerPath);
                List<VsfoContainer.Entry> entries = VsfoContainer.ReadEntries(container);
                var passEntryNames = entries.Select(entry => entry.PassName).Distinct().ToList();
                using JsonDocument metadataDocument = VsfoContainer.ParseMetadata(container, out _, out _);
                JsonElement metadata = metadataDocument.RootElement;
                var expectedKeys = new List<string>();
                int variantCount = ShaderSourceAnalysis.IntOf(metadata, "variantCount");
                int metadataPassCount = ShaderSourceAnalysis.IntOf(metadata, "passCount");
                for (int variantIndex = 0; variantIndex < variantCount; variantIndex++)
                    for (int passIndex = 0; passIndex < metadataPassCount; passIndex++)
                        for (int stageIndex = 0; stageIndex < StageNames.Length; stageIndex++)
                            expectedKeys.Add(variantIndex + "|" + passIndex + "|" + stageIndex);
                var entryKeys = entries.Select(entry => entry.VariantIndex + "|" + entry.PassIndex + "|" + entry.StageIndex).ToList();
                Add("the multi-pass container holds one entry per (variant, pass, stage)",
                    expectedKeys.Count == entryKeys.Count && expectedKeys.All(entryKeys.Contains));
                Add("the multi-pass container names both passes",
                    passEntryNames.Count == 2 && passEntryNames.Contains("Forward") && passEntryNames.Contains("Tinted"));
                List<string> bindingProblems = ContainerBindingProblems(container, (int)VsfoContainer.ReadUInt32(container, 24), entries);
                Add("the multi-pass container's resources sit on the engine's bindings", bindingProblems.Count == 0,
                    string.Join(", ", bindingProblems.Take(5)));
            }
            else Add("the multi-pass container was written", false);
        }

        private void VerifyExplicitBindings()
        {
            string shaderPath = Asset("ExplicitBindingTest.vsf");
            if (!File.Exists(shaderPath)) { Add("the explicit-binding test shader exists", false, shaderPath); return; }
            string outputDirectory = Path.Combine(_variantDirectory, "ExplicitBindings");
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            ToolResult result = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), new[] { "--quiet" });
            Add("the shader that names its own bindings compiled", result.ExitCode == 0, result.Output);
            string manifestPath = Path.Combine(outputDirectory, "ExplicitBindingTest.shader.json");
            if (File.Exists(manifestPath))
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                JsonElement root = document.RootElement;
                JsonElement? explicitBlock = null;
                List<JsonElement> variants = ShaderSourceAnalysis.ArrayOf(root, "variants");
                if (variants.Count > 0)
                {
                    List<JsonElement> passes = ShaderSourceAnalysis.ArrayOf(variants[0], "passes");
                    if (passes.Count > 0)
                        foreach (JsonElement stage in ShaderSourceAnalysis.ArrayOf(passes[0], "stages"))
                        {
                            if (GetString(stage, "stage") != "vertex") continue;
                            foreach (JsonElement resource in ShaderSourceAnalysis.ArrayOf(stage, "resources"))
                                if (GetString(resource, "name") == "ExplicitCameraBlock") { explicitBlock = resource; break; }
                        }
                }
                Add("the shader's own binding number was kept (7, not the engine's 0)",
                    explicitBlock.HasValue && ShaderSourceAnalysis.IntOf(explicitBlock.Value, "binding") == 7);
            }
            else Add("the shader that names its own bindings produced a manifest", false);

            ToolResult keepResult = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), new[] { "--keep-explicit-bindings", "--quiet" });
            Add("--keep-explicit-bindings still compiles the shader", keepResult.ExitCode == 0, keepResult.Output);
        }

        private void VerifyEntryPointInInclude()
        {
            string shaderPath = Asset("EntryPointInIncludeTest.vsf");
            if (!File.Exists(shaderPath)) { Add("the included-entry-point test shader exists", false, shaderPath); return; }
            string outputDirectory = Path.Combine(_variantDirectory, "EntryPointInInclude");
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            ToolResult result = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), new[] { "--quiet" });
            Add("a Pass whose entry points live in an included file compiled", result.ExitCode == 0, result.Output);
            string manifestPath = Path.Combine(outputDirectory, "EntryPointInIncludeTest.shader.json");
            if (File.Exists(manifestPath))
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                JsonElement root = document.RootElement;
                var entryPoints = new List<string>();
                List<JsonElement> variants = ShaderSourceAnalysis.ArrayOf(root, "variants");
                if (variants.Count > 0)
                {
                    List<JsonElement> passes = ShaderSourceAnalysis.ArrayOf(variants[0], "passes");
                    if (passes.Count > 0)
                        foreach (JsonElement stage in ShaderSourceAnalysis.ArrayOf(passes[0], "stages"))
                            entryPoints.Add(GetString(stage, "entryPoint"));
                }
                Add("the manifest names the entry points the included file defines",
                    entryPoints.Contains("IncludedPassVertex") && entryPoints.Contains("IncludedPassFragment"));
            }
            else Add("the included-entry-point shader produced a manifest", false);
        }

        private void VerifyIncludeCycle()
        {
            string shaderPath = Asset("IncludeCycleTest.vsf");
            if (!File.Exists(shaderPath)) { Add("the include-cycle test shader exists", false, shaderPath); return; }
            string outputDirectory = Path.Combine(_variantDirectory, "IncludeCycle");
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            ToolResult result = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), new[] { "--quiet" });
            Add("an #include cycle is refused", result.ExitCode != 0);
        }

        private void VerifyPostProcess()
        {
            string shaderPath = Path.Combine(_repositoryRoot, "Assembly", "Library", "ShaderLibrary", "Runtime", "PostProcess.vsf");
            if (!File.Exists(shaderPath)) { Add("the post-processing shader exists", false, shaderPath); return; }
            string masked = ShaderSourceAnalysis.Mask(File.ReadAllText(shaderPath));
            List<ShaderSourceAnalysis.Block> shaderBlocks = ShaderSourceAnalysis.Blocks(masked, "Shader");
            List<ShaderSourceAnalysis.Block> passBlocks = new();
            if (shaderBlocks.Count >= 1) passBlocks = ShaderSourceAnalysis.Blocks(shaderBlocks[0].Body, "Pass");
            Add("PostProcess declares three Pass blocks", passBlocks.Count == 3);
            Add("no PostProcess Pass block defines PostVertex (the included file does)",
                passBlocks.Count(block => Regex.IsMatch(block.Body, @"\bPostVertex\s*\(")) == 0);
            var lightModes = new List<string>();
            foreach (ShaderSourceAnalysis.Block block in passBlocks)
            {
                Match match = Regex.Match(block.Body, "(?im)^[ \\t]*LightMode\\s*=\\s*\"?(?<mode>[A-Za-z_][A-Za-z0-9_]*)\"?");
                if (match.Success) lightModes.Add(match.Groups["mode"].Value);
            }
            Add("every PostProcess Pass declares LightMode Unlit", lightModes.Count == 3 && lightModes.All(mode => mode == "Unlit"));
            string manifestPath = Path.Combine(_outputDirectory, "PostProcess.shader.json");
            if (File.Exists(manifestPath))
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                JsonElement root = document.RootElement;
                List<JsonElement> variants = ShaderSourceAnalysis.ArrayOf(root, "variants");
                List<JsonElement> passes = variants.Count > 0 ? ShaderSourceAnalysis.ArrayOf(variants[0], "passes") : new();
                var vertexEntries = new List<string>();
                var manifestLightModes = new List<string>();
                foreach (JsonElement pass in passes)
                {
                    manifestLightModes.Add(GetString(pass, "lightMode"));
                    foreach (JsonElement stage in ShaderSourceAnalysis.ArrayOf(pass, "stages"))
                        if (GetString(stage, "stage") == "vertex") vertexEntries.Add(GetString(stage, "entryPoint"));
                }
                Add("the compiled PostProcess names PostVertex for every pass",
                    vertexEntries.Count == 3 && vertexEntries.All(entry => entry == "PostVertex"));
                Add("the compiled PostProcess passes are all Unlit",
                    manifestLightModes.Count == 3 && manifestLightModes.All(mode => mode == "Unlit"));
            }
            else Add("PostProcess produced a manifest", false);
        }

        private void VerifyUserBlocks()
        {
            string shaderPath = Asset("UserBlockTest.vsf");
            if (!File.Exists(shaderPath)) { Add("the user-block test shader exists", false, shaderPath); return; }
            string outputDirectory = Path.Combine(_variantDirectory, "UserBlocks");
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            ToolResult result = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), new[] { "--quiet" });
            Add("the shader with blocks of its own compiled", result.ExitCode == 0, result.Output);
            string containerPath = Path.Combine(outputDirectory, "UserBlockTest.vsfo");
            Add("the shader with blocks of its own produced a container", File.Exists(containerPath));
            if (!File.Exists(containerPath)) return;
            byte[] container = File.ReadAllBytes(containerPath);
            List<VsfoContainer.Entry> entries = VsfoContainer.ReadEntries(container);
            int dataOffset = (int)VsfoContainer.ReadUInt32(container, 24);
            var ownBlockBindings = new Dictionary<string, uint>(StringComparer.Ordinal);
            var allNames = new List<string>();
            foreach (VsfoContainer.Entry entry in entries)
                for (int blockIndex = 0; blockIndex < entry.ConstantBufferCount; blockIndex++)
                {
                    VsfoContainer.Block block = VsfoContainer.ReadBlock(container, dataOffset, entry, blockIndex);
                    allNames.Add(block.Name);
                    if (!ownBlockBindings.ContainsKey(block.Name)) ownBlockBindings[block.Name] = block.Binding;
                }
            if (!ownBlockBindings.ContainsKey("VspOwnFirstBlock"))
                Add("found user block names", true, string.Join(", ", allNames.Distinct()));
            Add("the first block of the pass's own took pool slot 0 (binding " + _userBlockBindingBase + ")",
                ownBlockBindings.ContainsKey("VspOwnFirstBlock") && ownBlockBindings["VspOwnFirstBlock"] == _userBlockBindingBase,
                "found: " + string.Join(", ", ownBlockBindings.Keys));
            Add("the next block of the pass's own took pool slot 1 (binding " + (_userBlockBindingBase + 1) + ")",
                ownBlockBindings.ContainsKey("VspOwnSecondBlock") && ownBlockBindings["VspOwnSecondBlock"] == _userBlockBindingBase + 1);
            List<string> bindingProblems = ContainerBindingProblems(container, dataOffset, entries);
            Add("the shader's own blocks sit where the engine's pool says", bindingProblems.Count == 0,
                string.Join(", ", bindingProblems));
        }

        private void VerifyUserBlockOverflow()
        {
            string shaderPath = Asset("UserBlockOverflowTest.vsf");
            if (!File.Exists(shaderPath)) { Add("the pool-overflow test shader exists", false, shaderPath); return; }
            string outputDirectory = Path.Combine(_variantDirectory, "UserBlockOverflow");
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            ToolResult result = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), Array.Empty<string>());
            string overflowLog = result.Output;
            int overflowBlockCount = Regex.Matches(File.ReadAllText(shaderPath), @"CONSTANT_BUFFER\s*\(\s*OverflowBlock").Count;
            int poolSlotCount = _maxBindingSlotCount - _userBlockBindingBase;
            Add("the pool-overflow asset declares one block more than the pool has slots (" + overflowBlockCount + " block(s), "
                + poolSlotCount + " slot(s))", overflowBlockCount == poolSlotCount + 1);
            Add("HLSLCC REFUSED the shader with more own blocks than the pool has slots", result.ExitCode != 0);
            Add("the refusal names the limit (" + poolSlotCount + " constant buffer(s) of its own)",
                Regex.IsMatch(overflowLog, "pass declares more than " + poolSlotCount + @" constant buffer\(s\) of\s+its own"));
            Add("the refusal names the bindings the pool covers (" + _userBlockBindingBase + " to " + (_maxBindingSlotCount - 1) + ")",
                Regex.IsMatch(overflowLog, "bindings " + _userBlockBindingBase + " to " + (_maxBindingSlotCount - 1)));
            Add("no container was written for the refused shader", !File.Exists(Path.Combine(outputDirectory, "UserBlockOverflowTest.vsfo")));
        }

        private void VerifyBuiltinLibrary()
        {
            string shaderPath = Asset("BuiltinLibraryTest.vsf");
            Add("the builtin library was staged next to the compiler", File.Exists(Path.Combine(_runDir, "ShaderLibrary", "Vsp", "Lighting.hlsl")));
            if (!File.Exists(shaderPath)) { Add("the builtin library test shader exists", false, shaderPath); return; }
            string outputDirectory = Path.Combine(_variantDirectory, "BuiltinLibrary");
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            ToolResult result = InvokeHlslcc(shaderPath, outputDirectory, Array.Empty<string>(), Array.Empty<string>());
            Add("the shader using the builtin library compiled", result.ExitCode == 0, result.Output);
            Add("the compiler reported the builtin library it used", Regex.IsMatch(result.Output, @"builtin library\s+:"));
            string containerPath = Path.Combine(outputDirectory, "BuiltinLibraryTest.vsfo");
            Add("the builtin test produced a container", File.Exists(containerPath));
            if (!File.Exists(containerPath)) return;
            byte[] container = File.ReadAllBytes(containerPath);
            List<VsfoContainer.Entry> entries = VsfoContainer.ReadEntries(container);
            Add("the builtin test compiled both stages", entries.Count == 2);
            VsfoContainer.Entry fragment = entries.FirstOrDefault(entry => entry.StageName == "fragment");
            Add("the builtin test shaded with the library's lighting model", fragment is not null);
            if (fragment is not null)
            {
                List<string> problems = ContainerBindingProblems(container, (int)VsfoContainer.ReadUInt32(container, 24), new[] { fragment });
                Add("the builtin library's resources landed on the engine's bindings", problems.Count == 0,
                    string.Join(", ", problems));
            }
        }

        private void VerifyMultiviewProbe()
        {
            string shaderPath = Path.Combine(_repositoryRoot, "Assembly", "Library", "ShaderLibrary", "Runtime", "MultiviewProbe.vsf");
            string source = File.Exists(shaderPath) ? File.ReadAllText(shaderPath) : "";
            Add("the engine's multiview probe shader exists", File.Exists(shaderPath));
            Add("the probe declares the view index semantic (SV_ViewID) in its fragment stage", source.Contains("SV_ViewID", StringComparison.Ordinal));
            string reflectionPath = Path.Combine(_outputDirectory, "MultiviewProbe.reflection.json");
            Add("the probe was compiled into the run's shader directory by this run", File.Exists(reflectionPath));
            if (!File.Exists(reflectionPath)) return;
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(reflectionPath));
            List<JsonElement> stages = ShaderSourceAnalysis.ArrayOf(document.RootElement, "stages");
            JsonElement? fragment = null, vertex = null;
            foreach (JsonElement stage in stages)
            {
                if (GetString(stage, "stage") == "fragment" && fragment is null) fragment = stage;
                if (GetString(stage, "stage") == "vertex" && vertex is null) vertex = stage;
            }
            JsonElement? viewIndexInput = null;
            if (fragment.HasValue)
                foreach (JsonElement input in ShaderSourceAnalysis.ArrayOf(fragment.Value, "inputs"))
                    if (ShaderSourceAnalysis.BoolOf(input, "builtIn")) { viewIndexInput = input; break; }
            Add("the probe's fragment stage takes the view index as a BUILTIN input", viewIndexInput.HasValue);
            Add("the view index is one 32-bit scalar",
                viewIndexInput.HasValue
                && ShaderSourceAnalysis.IntOf(viewIndexInput.Value, "components") == 1
                && ShaderSourceAnalysis.IntOf(viewIndexInput.Value, "byteSize") == 4
                && GetString(viewIndexInput.Value, "class") == "scalar");
            JsonElement? vertexIdInput = null;
            if (vertex.HasValue)
                foreach (JsonElement input in ShaderSourceAnalysis.ArrayOf(vertex.Value, "inputs"))
                    if (ShaderSourceAnalysis.BoolOf(input, "builtIn")) { vertexIdInput = input; break; }
            Add("the probe's vertex stage takes its corner from the vertex index (a BUILTIN, no vertex buffer)", vertexIdInput.HasValue);

            var resourceProblems = new List<string>();
            int resourceCount = 0;
            foreach (JsonElement stage in stages)
                foreach (JsonElement resource in ShaderSourceAnalysis.ArrayOf(stage, "resources"))
                {
                    resourceCount++;
                    BindingVerdict verdict = TestResourceBinding(resource);
                    if (!verdict.Passed) resourceProblems.Add(GetString(stage, "stage") + ": " + verdict.Message);
                }
            Add("every descriptor the probe declares sits on the engine's binding (the view index is a BUILTIN, not a binding)",
                resourceProblems.Count == 0, string.Join(", ", resourceProblems));

            string fragmentModule = Path.Combine(_outputDirectory, "MultiviewProbe.frag.spv");
            if (!string.IsNullOrEmpty(SpirvDisPath) && File.Exists(fragmentModule))
            {
                ToolResult disassembly = RunTool(SpirvDisPath, _runDir, new[] { fragmentModule });
                string text = disassembly.Output;
                Add("the probe's fragment module declares the ViewIndex builtin", Regex.IsMatch(text, "OpDecorate %[0-9]+ BuiltIn ViewIndex"));
                Add("the probe's fragment module asks for the MultiView capability", text.Contains("OpCapability MultiView", StringComparison.Ordinal));
                Add("the probe was compiled from shader model 6.1 (HLSL 610)", text.Contains("OpSource HLSL 610", StringComparison.Ordinal));
            }
        }

        private void VerifyMisplacedPass()
        {
            Directory.CreateDirectory(_variantDirectory);
            string path = Path.Combine(_variantDirectory, "MisplacedPass.vsf");
            File.WriteAllText(path,
                "Properties\n{\n    _ColorMode (\"Color Mode\", Float) = 3\n}\n\nShader \"Vsp/Misplaced\"\n{\n    Queue = \"Geometry\"\n}\n\nPass\n{\n    #pragma vertex PassVertex\n    #pragma fragment PassFragment\n\n    float4 PassVertex(float2 position : POSITION) : SV_Position { return float4(position, 0.0, 1.0); }\n    float4 PassFragment() : SV_Target0 { return float4(1.0, 1.0, 1.0, 1.0); }\n}\n");
            ToolResult result = InvokeHlslcc(path, _variantDirectory, Array.Empty<string>(), new[] { "--quiet" });
            Add("a Pass block outside the Shader block is rejected", result.ExitCode != 0);
        }

        private void VerifyBadLightMode()
        {
            Directory.CreateDirectory(_variantDirectory);
            string path = Path.Combine(_variantDirectory, "BadLightMode.vsf");
            File.WriteAllText(path,
                "Shader \"Vsp/BadLightMode\"\n{\n    Pass\n    {\n        LightMode = \"Screenspace\"\n        #pragma vertex PassVertex\n        #pragma fragment PassFragment\n\n        float4 PassVertex(float2 position : POSITION) : SV_Position { return float4(position, 0.0, 1.0); }\n        float4 PassFragment() : SV_Target0 { return float4(1.0, 1.0, 1.0, 1.0); }\n    }\n}\n");
            ToolResult result = InvokeHlslcc(path, _variantDirectory, Array.Empty<string>(), new[] { "--quiet" });
            Add("an unknown LightMode is refused", result.ExitCode != 0);
        }
    }
}
