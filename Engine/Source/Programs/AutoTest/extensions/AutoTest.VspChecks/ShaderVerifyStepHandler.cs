#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Ported from the removed legacy Engine/Tools/Acceptance/VerifyShaderCompilation.ps1. It runs the staged HLSLCC
/// over every shader, reads the reflection/manifest/container back and checks the engine's binding contract.
/// The removed script's hlslcc.yaml checks are omitted because the current compiler has no such document;
/// everything else (sections about the .vsf shape, containers, variants, fixtures) is ported.
/// </summary>
public sealed partial class ShaderVerifyStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_shader_verify";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("repository_root", "run_dir", "output_dir", "scratch_dir", "shader_files", "assets_dir", "spirv_val", "spirv_dis");
        string repositoryRoot = options.ResolvePath(options.GetString("repository_root"));
        string runDir = options.ResolvePath(options.GetString("run_dir"));
        string outputDir = options.GetStringOrNull("output_dir") is { } configuredOutput ? options.ResolvePath(configuredOutput)
            : Path.Combine(runDir, "Shaders");
        string scratchDir = options.GetStringOrNull("scratch_dir") is { } configuredScratch ? options.ResolvePath(configuredScratch)
            : Path.Combine(invocation.CaseArtifactDirectory, "shader-variants");
        string assetsDir = options.ResolvePath(options.GetString("assets_dir"));
        IReadOnlyList<string> shaderFiles = options.GetStringList("shader_files", required: true);
        var worker = new Worker(repositoryRoot, runDir, outputDir, scratchDir, assetsDir, shaderFiles, cancellationToken);
        worker.SpirvValPath = options.GetStringOrNull("spirv_val") is { } val ? options.ResolvePath(val) : null;
        worker.SpirvDisPath = options.GetStringOrNull("spirv_dis") is { } dis ? options.ResolvePath(dis) : null;
        worker.Run();
        return Task.FromResult(FromChecks(worker.Checks.Count + " shader verification check(s) passed.", worker.Checks,
            new Dictionary<string, object?>
            {
                ["checks"] = worker.Checks.Count, ["shader_count"] = shaderFiles.Count,
                ["variant_dir"] = scratchDir,
            }));
    }

    private sealed partial class Worker
    {
        public readonly List<CheckResult> Checks = new();

        private readonly string _repositoryRoot;
        private readonly string _runDir;
        private readonly string _outputDirectory;
        private readonly string _variantDirectory;
        private readonly string _assetsDirectory;
        private readonly IReadOnlyList<string> _shaderFiles;
        private readonly CancellationToken _cancellationToken;
        private readonly string _hlslccPath;
        private readonly List<string> _shaderPaths = new();
        private readonly List<string> _shaderSourceDirectories = new();
        private readonly Dictionary<string, int> _engineBindings = new(StringComparer.Ordinal);
        private int[] _engineBlockBindings = Array.Empty<int>();
        private int _userBlockBindingBase;
        private int _maxBindingSlotCount;
        private readonly Dictionary<int, string> _resourceKindNamesByNumber = new();
        private readonly Dictionary<string, string> _bindingSetForKind = new();
        private readonly Dictionary<string, string> _bindingBindingForKind = new();
        private readonly Dictionary<string, int> _renderQueueNames = new(StringComparer.Ordinal);
        private int _defaultRenderQueue = 2000;
        private static readonly string[] StageNames = { "vertex", "fragment" };

        public string SpirvValPath;
        public string SpirvDisPath;

        public Worker(string repositoryRoot, string runDir, string outputDirectory, string variantDirectory,
            string assetsDirectory, IReadOnlyList<string> shaderFiles, CancellationToken cancellationToken)
        {
            _repositoryRoot = repositoryRoot;
            _runDir = runDir;
            _outputDirectory = outputDirectory;
            _variantDirectory = variantDirectory;
            _assetsDirectory = assetsDirectory;
            _shaderFiles = shaderFiles;
            _cancellationToken = cancellationToken;
            _hlslccPath = Path.Combine(runDir, "HLSLCC.exe");
        }

        private void Add(string name, bool passed, string detail = null)
        {
            Checks.Add(new CheckResult(name, passed, passed ? null : detail));
        }

        public void Run()
        {
            Add("the shader directory exists next to the executable", Directory.Exists(_outputDirectory), _outputDirectory);
            Add("the run directory carries Launch.runtimeconfig.json", File.Exists(Path.Combine(_runDir, "Launch.runtimeconfig.json")),
                Path.Combine(_runDir, "Launch.runtimeconfig.json"));
            if (!File.Exists(_hlslccPath))
            {
                Add("HLSLCC.exe is staged in the run directory", false, _hlslccPath);
                return;
            }

            foreach (string shaderFile in _shaderFiles)
            {
                string shaderPath = Path.GetFullPath(Path.Combine(_repositoryRoot, shaderFile.Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(shaderPath))
                {
                    Add("the shader file exists: " + shaderFile, false, shaderPath);
                    return;
                }
                _shaderPaths.Add(shaderPath);
                string directory = Path.GetDirectoryName(shaderPath) ?? "";
                if (!_shaderSourceDirectories.Contains(directory)) _shaderSourceDirectories.Add(directory);
            }

            FindSpirvTools();
            ReadEngineTables();

            if (Directory.Exists(_outputDirectory)) Directory.Delete(_outputDirectory, recursive: true);
            Directory.CreateDirectory(_outputDirectory);

            foreach (string shaderPath in _shaderPaths) VerifyShader(shaderPath);

            VerifyMultiPass();
            VerifyExplicitBindings();
            VerifyEntryPointInInclude();
            VerifyIncludeCycle();
            VerifyPostProcess();
            VerifyUserBlocks();
            VerifyUserBlockOverflow();
            VerifyBuiltinLibrary();
            VerifyMultiviewProbe();
            VerifyMisplacedPass();
            VerifyBadLightMode();

            foreach (string shaderPath in _shaderPaths)
            {
                string label = Path.GetFileNameWithoutExtension(shaderPath);
                ToolResult result = InvokeHlslcc(shaderPath, _outputDirectory, Array.Empty<string>(), new[] { "--quiet" });
                Add(label + ": the engine's shader directory was refreshed", result.ExitCode == 0, result.Output);
            }
        }

        private void FindSpirvTools()
        {
            if (SpirvValPath is null) SpirvValPath = FindVulkanSdkTool("spirv-val.exe");
            if (SpirvDisPath is null) SpirvDisPath = FindVulkanSdkTool("spirv-dis.exe");
        }

        private static string FindVulkanSdkTool(string name)
        {
            string sdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
            if (!string.IsNullOrEmpty(sdk))
            {
                string candidate = Path.Combine(sdk, "Bin", name);
                if (File.Exists(candidate)) return candidate;
            }
            string root = @"C:\VulkanSDK";
            if (Directory.Exists(root))
                foreach (string directory in Directory.GetDirectories(root).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
                {
                    string candidate = Path.Combine(directory, "Bin", name);
                    if (File.Exists(candidate)) return candidate;
                }
            return null;
        }

        private void ReadEngineTables()
        {
            string bindingsHeaderPath = Path.Combine(_repositoryRoot, "Engine", "Source", "Runtime", "RHI", "Public", "RHI", "ShaderBindings.h");
            if (File.Exists(bindingsHeaderPath))
            {
                string text = File.ReadAllText(bindingsHeaderPath);
                foreach (string name in new[]
                {
                    "k_nDescriptorSet", "k_nCameraUniformBuffer", "k_nDrawConstantBuffer", "k_nBindlessTextures", "k_nBindlessSampler",
                    "k_nPerMaterialUniformBuffer", "k_nPerFrameUniformBuffer", "k_nLightingUniformBuffer", "k_nShadowUniformBuffer",
                    "k_nUserBlockBindingBase", "k_nMaxBindingSlotCount", "k_nBindlessDescriptorSet",
                })
                {
                    Match match = Regex.Match(text, @"\b" + Regex.Escape(name) + @"\s*=\s*(\d+)");
                    if (match.Success) _engineBindings[name] = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                }
            }
            Add("the engine's binding table was read", _engineBindings.Count == 12, "found " + _engineBindings.Count + " of 12 constants");

            _engineBlockBindings = new[]
            {
                GetBinding("k_nCameraUniformBuffer"), GetBinding("k_nDrawConstantBuffer"),
                GetBinding("k_nPerMaterialUniformBuffer"), GetBinding("k_nPerFrameUniformBuffer"),
                GetBinding("k_nLightingUniformBuffer"), GetBinding("k_nShadowUniformBuffer"),
            };
            _userBlockBindingBase = GetBinding("k_nUserBlockBindingBase");
            _maxBindingSlotCount = GetBinding("k_nMaxBindingSlotCount");
            _bindingSetForKind["sampledImage"] = "k_nBindlessDescriptorSet";
            _bindingBindingForKind["sampledImage"] = "k_nBindlessTextures";
            _bindingSetForKind["sampler"] = "k_nDescriptorSet";
            _bindingBindingForKind["sampler"] = "k_nBindlessSampler";

            string reflectionHeaderPath = Path.Combine(_repositoryRoot, "Engine", "Source", "Runtime", "Resource", "Public", "Resource", "Scene", "ShaderReflection.h");
            if (File.Exists(reflectionHeaderPath))
            {
                string text = File.ReadAllText(reflectionHeaderPath);
                Match enumMatch = Regex.Match(text, @"enum\s+class\s+ShaderResourceKind[^{]*\{(?<body>[^}]*)\}");
                if (enumMatch.Success)
                    foreach (Match entry in Regex.Matches(enumMatch.Groups["body"].Value, @"(?<name>\w+)\s*=\s*(?<value>\d+)"))
                        _resourceKindNamesByNumber[int.Parse(entry.Groups["value"].Value, CultureInfo.InvariantCulture)] = entry.Groups["name"].Value;
            }
            Add("the engine's resource-kind table was read", _resourceKindNamesByNumber.Count >= 5, "found " + _resourceKindNamesByNumber.Count);

            _renderQueueNames["Background"] = 1000; _renderQueueNames["Geometry"] = 2000;
            _renderQueueNames["AlphaTest"] = 2450; _renderQueueNames["Transparent"] = 3000; _renderQueueNames["Overlay"] = 4000;
            _defaultRenderQueue = 2000;
            string shaderFileSourcePath = Path.Combine(_repositoryRoot, "Engine", "Source", "Programs", "HLSLCC", "VspShaderFile.cpp");
            if (File.Exists(shaderFileSourcePath))
            {
                string text = File.ReadAllText(shaderFileSourcePath);
                foreach (Match match in Regex.Matches(text, @"sQueueName\s*==\s*""(?<name>\w+)""\s*\)\s*\{\s*m_uRenderQueue\s*=\s*(?<value>\d+)"))
                    _renderQueueNames[match.Groups["name"].Value] = int.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture);
                Match defaultMatch = Regex.Match(text, @"m_uRenderQueue\s*=\s*(\d+)\s*;");
                if (defaultMatch.Success) _defaultRenderQueue = int.Parse(defaultMatch.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            Add("the compiler's render-queue table was read", _renderQueueNames.Count >= 5, "found " + _renderQueueNames.Count);
        }

        private int GetBinding(string name) => _engineBindings.TryGetValue(name, out int value) ? value : 0;

        private bool TestBlockBinding(int binding)
            => _engineBlockBindings.Contains(binding) || (binding >= _userBlockBindingBase && binding < _maxBindingSlotCount);

        private string KindNameFromNumber(uint kindNumber)
        {
            if (!_resourceKindNamesByNumber.TryGetValue((int)kindNumber, out string enumName) || enumName.Length == 0) return "";
            return char.ToLowerInvariant(enumName[0]) + enumName[1..];
        }

        private sealed class BindingVerdict
        {
            public bool Passed;
            public string Message = "";
        }

        private BindingVerdict TestResourceBinding(string kind, uint set, uint binding, string name)
        {
            uint expectedSet = (uint)GetBinding("k_nDescriptorSet");
            if (kind == "uniformBuffer")
            {
                bool passed = set == expectedSet && TestBlockBinding((int)binding);
                return new BindingVerdict { Passed = passed,
                    Message = "'" + name + "' (uniformBuffer) sits at set " + set + " binding " + binding
                        + "; the engine's fixed blocks are at set " + expectedSet + " bindings "
                        + string.Join(", ", _engineBlockBindings) + " and a shader's own block belongs in "
                        + _userBlockBindingBase + ".." + (_maxBindingSlotCount - 1) };
            }
            if (!_bindingSetForKind.TryGetValue(kind, out string setConstant))
                return new BindingVerdict { Passed = false, Message = "'" + name + "' is a " + kind + ", which the engine does not provide" };
            uint expectedSet2 = (uint)GetBinding(setConstant);
            string bindingConstant = _bindingBindingForKind[kind];
            uint expectedBinding = (uint)GetBinding(bindingConstant);
            return new BindingVerdict { Passed = set == expectedSet2 && binding == expectedBinding,
                Message = "'" + name + "' (" + kind + ") sits at set " + set + " binding " + binding
                    + "; the engine provides " + bindingConstant + " at set " + expectedSet2 + " binding " + expectedBinding };
        }

        private BindingVerdict TestResourceBinding(JsonElement resource)
        {
            return TestResourceBinding(ShaderSourceAnalysis.GetStringOrEmpty(resource, "kind"),
                (uint)ShaderSourceAnalysis.IntOf(resource, "set"), (uint)ShaderSourceAnalysis.IntOf(resource, "binding"),
                ShaderSourceAnalysis.GetStringOrEmpty(resource, "name"));
        }

        private List<string> ContainerBindingProblems(byte[] bytes, int dataSegmentOffset, IReadOnlyList<VsfoContainer.Entry> entries)
        {
            var problems = new List<string>();
            foreach (VsfoContainer.Entry entry in entries)
                for (int resourceIndex = 0; resourceIndex < entry.ResourceCount; resourceIndex++)
                {
                    VsfoContainer.Resource resource = VsfoContainer.ReadResource(bytes, dataSegmentOffset, entry, resourceIndex);
                    BindingVerdict verdict = TestResourceBinding(KindNameFromNumber(resource.Kind), resource.Set, resource.Binding, resource.Name);
                    if (!verdict.Passed) problems.Add(entry.StageName + ": " + verdict.Message);
                }
            return problems;
        }

        private sealed class ToolResult
        {
            public int ExitCode;
            public string Stdout = "";
            public string Stderr = "";
            public string Output => Stdout + "\n" + Stderr;
        }

        private ToolResult RunTool(string executable, string workingDirectory, IReadOnlyList<string> arguments)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var startInfo = new ProcessStartInfo
            {
                FileName = executable, WorkingDirectory = workingDirectory, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start " + executable + ".");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using CancellationTokenRegistration registration = _cancellationToken.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });
            process.WaitForExit();
            _cancellationToken.ThrowIfCancellationRequested();
            return new ToolResult { ExitCode = process.ExitCode, Stdout = stdoutTask.GetAwaiter().GetResult(), Stderr = stderrTask.GetAwaiter().GetResult() };
        }

        private ToolResult InvokeHlslcc(string shaderPath, string buildDirectory, IReadOnlyList<string> usedStates, IReadOnlyList<string> extraArguments)
        {
            var arguments = new List<string> {
                Path.Combine(_runDir, "BuildTool.dll"), "shaders", "--shader-source", shaderPath,
                "--hlslcc", _hlslccPath, "--output", buildDirectory, "--"
            };
            foreach (string state in usedStates) { arguments.Add("--used-variant"); arguments.Add(state); }
            arguments.AddRange(extraArguments);
            foreach (string includeDirectory in _shaderSourceDirectories) { arguments.Add("-I"); arguments.Add(includeDirectory); }
            return RunTool("dotnet", _runDir, arguments);
        }

        private int InvokeShaderBuild(string shaderPath, string buildDirectory, IReadOnlyList<string> usedStates)
        {
            if (Directory.Exists(buildDirectory)) Directory.Delete(buildDirectory, recursive: true);
            Directory.CreateDirectory(buildDirectory);
            return InvokeHlslcc(shaderPath, buildDirectory, usedStates, Array.Empty<string>()).ExitCode;
        }

        private string Asset(string name) => Path.Combine(_assetsDirectory, name);
    }
}
