using System.Globalization;
using System.Text;
using System.Xml.Linq;
using AutoTest.Core.Extensions;
using AutoTest.Core.Model;

namespace AutoTest.Tests;

internal static class VspChecksTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("vsp extension loads its built assembly and registers eight handler kinds", ExtensionRegistersHandlers);
        yield return new("vsp_shot_assert decodes 24-bit bottom-up and 32-bit top-down BMPs and verifies the sky swap", ShotAssertPasses);
        yield return new("vsp_shot_assert fails blank captures, missing frames and configured paths", ShotAssertFailures);
        yield return new("vsp_shot_assert rejects non-BMP and compressed BMP input", ShotAssertRejectsUndecodableBmp);
        yield return new("vsp_game_behaviour_assert accepts a synthetic run that satisfies every numeric rule", GameBehaviourPasses);
        yield return new("vsp_game_behaviour_assert reports sparse evidence and a missing log", GameBehaviourFailures);
        yield return new("vsp_game_behaviour_assert recomputes the engine clock against fixed_step_ms", GameBehaviourClock);
        yield return new("vsp_container_patch rewrites block and resource bindings in place", ContainerPatchPasses);
        yield return new("vsp_container_patch reports missing targets, non-VSFO input and an invalid target", ContainerPatchFailures);
        yield return new("vsp_enable_vulkan_validation exposes a staged validation layer through VK_LAYER_PATH", VulkanValidationFindsLayer);
        yield return new("vsp_shader_verify reports staged-compiler prerequisites before running tools", ShaderVerifyPrerequisites);
        yield return new("vsp_staged_run_dir_assert accepts complete Debug and Release run directories", StagedRunDirPasses);
        yield return new("vsp_staged_run_dir_assert reports missing artifacts and a stale lib directory", StagedRunDirFailures);
        yield return new("vsp_staged_run_dir_assert accepts a Portable-backend run directory without tbbmalloc", StagedRunDirPortablePasses);
        yield return new("vsp_interop_surface_assert matches native exports to managed P/Invokes by name and arity", InteropSurfacePasses);
        yield return new("vsp_interop_surface_assert reports unbound, dead and arity-mismatched declarations", InteropSurfaceFailures);
        yield return new("vsp_build rejects a missing solution without launching BuildTool", BuildMissingSolution);
        yield return new("vsp_build never falls back to a direct compiler when BuildTool is missing", BuildStartFailure);
        yield return new("root Visual Studio solution routes one full build through BuildTool", RootSolutionBuild);
    }

    private static void RootSolutionBuild()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "VspEngine.slnx")))
            directory = directory.Parent;
        string root = directory?.FullName ?? throw new Exception("Cannot locate VspEngine.slnx.");
        var projects = XDocument.Load(Path.Combine(root, "VspEngine.slnx")).Descendants("Project").ToArray();
        var entry = projects.Single(p => (string?)p.Element("Build")?.Attribute("Project") != "false");
        AssertEx.Equal("Launch_Editor.vcxproj", Path.GetFileName((string)entry.Attribute("Path")!));

        XNamespace ms = "http://schemas.microsoft.com/developer/msbuild/2003";
        string sheet = Path.Combine(root, "MSBuild", "VspEngine.props");
        foreach (var project in projects)
        {
            string path = Path.Combine(root, (string)project.Attribute("Path")!);
            if (!path.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase)) continue;
            var xml = XDocument.Load(path);
            AssertEx.Equal("Makefile", xml.Descendants(ms + "ConfigurationType").Single().Value, path);
            var import = xml.Descendants(ms + "Import").Select(i => (string)i.Attribute("Project")!)
                .Single(p => p.EndsWith("VspEngine.props", StringComparison.Ordinal));
            AssertEx.Equal(sheet, Path.GetFullPath(import.Replace('\\', '/'), Path.GetDirectoryName(path)!), path);
        }

        var props = XDocument.Load(sheet);
        AssertEx.True(!props.Descendants(ms + "Error").Any(), "The IDE must be able to bootstrap BuildTool.");
        AssertEx.Contains("BuildTool.dll", props.Descendants(ms + "NMakeBuildCommandLine").Single().Value);
        AssertEx.Contains("--clean", props.Descendants(ms + "NMakeReBuildCommandLine").Single().Value);
    }

    private static string VspChecksPluginPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "autotest.cmd"))) directory = directory.Parent;
        string root = directory?.FullName ?? throw new Exception("Could not locate autotest.cmd above the test binary.");
        string dll = Path.Combine(root, "extensions", "AutoTest.VspChecks", "bin", "Release", "net10.0", "AutoTest.VspChecks.dll");
        AssertEx.True(File.Exists(dll), "the Release AutoTest.VspChecks.dll must be built before running the VspChecks tests: " + dll);
        return dll;
    }

    private static string VspToml(string body)
        => "[settings]\nreporters = []\nplugins = [" + TestSupport.Q(VspChecksPluginPath()) + "]\n" + body;

    private static void ExtensionRegistersHandlers()
    {
        using var workspace = new TempWorkspace();
        TestPlan plan = TestSupport.LoadToml(workspace, VspToml("[[cases]]\nid = \"probe\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n"));
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        int builtInCount = registry.HandlerKinds.Count;
        PluginLoader.LoadForPlan(plan, registry);
        string[] kinds = ["vsp_shot_assert", "vsp_game_behaviour_assert", "vsp_shader_verify", "vsp_container_patch", "vsp_enable_vulkan_validation", "vsp_build", "vsp_staged_run_dir_assert", "vsp_interop_surface_assert"];
        foreach (string kind in kinds)
            AssertEx.True(registry.HandlerKinds.Contains(kind, StringComparer.Ordinal), "the extension registered " + kind);
        AssertEx.Equal(builtInCount + kinds.Length, registry.HandlerKinds.Count, "the extension adds exactly its eight VspChecks handlers");
    }

    // ---- BMP fixtures: a synthetic "good" frame (blue sky, blue top-lit mesh, blue interface panel) ----

    private static (byte R, byte G, byte B) ShotPixel(int x, int y, int scale, byte skyR, byte skyG, byte skyB)
    {
        if (x >= 120 * scale && y < 10 * scale) return (skyR, skyG, skyB);
        if (x >= 120 * scale && x < 200 * scale && y >= 50 * scale && y < 130 * scale)
            return y < 90 * scale ? ((byte)61, (byte)208, (byte)255) : ((byte)13, (byte)45, (byte)78);
        if (x >= 20 * scale && x < 100 * scale && y >= 20 * scale && y < 80 * scale) return (10, 40, 120);
        return (0, 0, 0);
    }

    private static byte[] BuildShot(int width, int height, int bpp, bool topDown, byte skyR, byte skyG, byte skyB)
    {
        int scale = width / 320;
        int bytesPerPixel = bpp / 8;
        int stride = ((width * bytesPerPixel + 3) / 4) * 4;
        const int pixelOffset = 54;
        byte[] bytes = new byte[pixelOffset + stride * height];
        bytes[0] = 0x42;
        bytes[1] = 0x4D;
        BitConverter.TryWriteBytes(bytes.AsSpan(2, 4), (uint)bytes.Length);
        BitConverter.TryWriteBytes(bytes.AsSpan(10, 4), pixelOffset);
        BitConverter.TryWriteBytes(bytes.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(bytes.AsSpan(18, 4), width);
        BitConverter.TryWriteBytes(bytes.AsSpan(22, 4), topDown ? -height : height);
        BitConverter.TryWriteBytes(bytes.AsSpan(26, 2), (ushort)1);
        BitConverter.TryWriteBytes(bytes.AsSpan(28, 2), (ushort)bpp);
        BitConverter.TryWriteBytes(bytes.AsSpan(30, 4), 0);
        BitConverter.TryWriteBytes(bytes.AsSpan(34, 4), stride * height);
        for (int y = 0; y < height; y++)
        {
            int row = topDown ? y : height - 1 - y;
            for (int x = 0; x < width; x++)
            {
                (byte R, byte G, byte B) pixel = ShotPixel(x, y, scale, skyR, skyG, skyB);
                int offset = pixelOffset + row * stride + x * bytesPerPixel;
                bytes[offset] = pixel.B;
                bytes[offset + 1] = pixel.G;
                bytes[offset + 2] = pixel.R;
                if (bytesPerPixel == 4) bytes[offset + 3] = 255;
            }
        }
        return bytes;
    }

    private static async Task ShotAssertPasses()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("shots"));
        // First frame: 640x360, 24-bit, bottom-up so the decoder has to flip the rows and box-filter 2x2 blocks.
        File.WriteAllBytes(workspace.PathOf("shots/shot1.bmp"), BuildShot(640, 360, 24, topDown: false, 30, 80, 200));
        // Last frame: 320x180, 32-bit, top-down with a red sky so the material swap checks pass.
        File.WriteAllBytes(workspace.PathOf("shots/shot2.bmp"), BuildShot(320, 180, 32, topDown: true, 220, 80, 20));
        // Not matched by the default shot*.bmp pattern and not a valid BMP: it must never be decoded.
        workspace.Write("shots/notes.txt", "ignore me");
        string toml = VspToml("[[cases]]\nid = \"shots\"\n[[cases.steps]]\nid = \"shots\"\nuses = \"vsp_shot_assert\"\ndirectory = \"shots\"\nexpect_sky_material_replacement = true\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(12, step.Checks.Count, "five checks per frame plus the two swap checks");
        AssertEx.True(step.Checks.All(check => check.Passed), "every shot check passed");
        AssertEx.Equal(2, step.Data["count"]);
        AssertEx.Equal("shot1.bmp", step.Data["first"]);
        AssertEx.Equal("shot2.bmp", step.Data["last"]);
        string metricsFile = Path.Combine(observation.Result.Cases[0].ArtifactDirectory, "shot-metrics.json");
        AssertEx.True(File.Exists(metricsFile), "shot-metrics.json is written to the case directory");
        string metrics = File.ReadAllText(metricsFile);
        AssertEx.Contains("\"Name\": \"shot1.bmp\"", metrics);
        AssertEx.Contains("\"Name\": \"shot2.bmp\"", metrics);
        AssertEx.Contains("\"SkyBlueLead\": 170", metrics);
        AssertEx.Contains("\"SkyBlueLead\": -200", metrics);
        AssertEx.Contains("\"PlayerPixels\": 6400", metrics);
    }

    private static async Task ShotAssertFailures()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("empty"));
        string emptyToml = VspToml("[[cases]]\nid = \"empty\"\n[[cases.steps]]\nid = \"shots\"\nuses = \"vsp_shot_assert\"\ndirectory = \"empty\"\n");
        var empty = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, emptyToml, "empty.toml"), reports: false);
        AssertEx.Equal(1, empty.Result.ExitCode);
        StepResult emptyStep = TestSupport.OnlyStep(empty);
        AssertEx.Equal(StepFailureKind.Assertion, emptyStep.FailureKind);
        AssertEx.Equal("the acceptance run captured frames", emptyStep.FailedChecks.Single().Name);
        AssertEx.Contains("No frame matched", emptyStep.FailedChecks.Single().Message!);

        Directory.CreateDirectory(workspace.PathOf("blank"));
        byte[] blankPixels = BuildShot(320, 180, 24, topDown: false, 0, 0, 0);
        Array.Clear(blankPixels, 54, blankPixels.Length - 54);
        File.WriteAllBytes(workspace.PathOf("blank/shot1.bmp"), blankPixels);
        string blankToml = VspToml("[[cases]]\nid = \"blank\"\n[[cases.steps]]\nid = \"shots\"\nuses = \"vsp_shot_assert\"\ndirectory = \"blank\"\n");
        var blank = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, blankToml, "blank.toml"), reports: false);
        AssertEx.Equal(1, blank.Result.ExitCode);
        StepResult blankStep = TestSupport.OnlyStep(blank);
        AssertEx.Equal(5, blankStep.Checks.Count, "all five per-frame checks are still reported");
        AssertEx.Equal(5, blankStep.FailedChecks.Count(), "an all-black frame fails every visual check");
        AssertEx.True(blankStep.FailedChecks.Any(check => check.Name.Contains("the player is on screen", StringComparison.Ordinal)), "the missing cube is reported");
        AssertEx.True(blankStep.FailedChecks.Any(check => check.Name.Contains("the interface panel is drawn", StringComparison.Ordinal)), "the missing interface panel is reported");

        string missingToml = VspToml("[[cases]]\nid = \"missing\"\n[[cases.steps]]\nid = \"shots\"\nuses = \"vsp_shot_assert\"\npaths = [\"shots/absent.bmp\"]\n");
        var missing = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, missingToml, "missing.toml"), reports: false);
        AssertEx.Equal(1, missing.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missing);
        AssertEx.Equal(StepFailureKind.Assertion, missingStep.FailureKind);
        AssertEx.Equal("capture file exists: absent.bmp", missingStep.FailedChecks.Single().Name);
    }

    private static async Task ShotAssertRejectsUndecodableBmp()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("bad"));
        File.WriteAllBytes(workspace.PathOf("bad/shot1.bmp"), Encoding.ASCII.GetBytes("this is definitely not a bitmap file"));
        string badToml = VspToml("[[cases]]\nid = \"bad\"\n[[cases.steps]]\nid = \"shots\"\nuses = \"vsp_shot_assert\"\ndirectory = \"bad\"\n");
        var bad = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, badToml, "bad.toml"), reports: false);
        AssertEx.Equal(1, bad.Result.ExitCode);
        StepResult badStep = TestSupport.OnlyStep(bad);
        AssertEx.Equal(TestStatus.Error, bad.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Error, badStep.FailureKind);
        AssertEx.Contains("Not a BMP file.", badStep.Error!);

        Directory.CreateDirectory(workspace.PathOf("compressed"));
        byte[] compressed = BuildShot(320, 180, 24, topDown: false, 30, 80, 200);
        BitConverter.TryWriteBytes(compressed.AsSpan(30, 4), 1);
        File.WriteAllBytes(workspace.PathOf("compressed/shot1.bmp"), compressed);
        string compressedToml = VspToml("[[cases]]\nid = \"compressed\"\n[[cases.steps]]\nid = \"shots\"\nuses = \"vsp_shot_assert\"\ndirectory = \"compressed\"\n");
        var compressedRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, compressedToml, "compressed.toml"), reports: false);
        AssertEx.Equal(1, compressedRun.Result.ExitCode);
        StepResult compressedStep = TestSupport.OnlyStep(compressedRun);
        AssertEx.Equal(StepFailureKind.Error, compressedStep.FailureKind);
        AssertEx.Contains("Compressed BMP files are not supported.", compressedStep.Error!);
    }

    // ---- game behaviour log fixture ----

    private static string R(double value)
    {
        double rounded = Math.Round(value, 3);
        if (rounded == 0) rounded = 0;
        return rounded.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string State(double x, double y, double z, double velocityY, bool grounded, string spin, double yaw, double pitch, double distance)
    {
        double yOffset = -distance * Math.Sin(pitch * Math.PI / 180.0);
        double horizontal = distance * Math.Cos(pitch * Math.PI / 180.0);
        double xOffset = horizontal * Math.Sin(yaw * Math.PI / 180.0);
        double zOffset = horizontal * Math.Cos(yaw * Math.PI / 180.0);
        return string.Create(CultureInfo.InvariantCulture,
            $"Player simulation at ({R(x)}, {R(y)}, {R(z)}) velocity (0, {R(velocityY)}, 0) grounded {(grounded ? "True" : "False")} spins {spin} about Y; camera yaw {R(yaw)} pitch {R(pitch)} distance {R(distance)} at ({R(x + xOffset)}, {R(y + yOffset)}, {R(z + zOffset)})");
    }

    private static string GameLog()
    {
        var lines = new List<string>();
        for (int frame = 0; frame < 6; frame++)
            lines.Add("Capture at frame " + frame + ": shot elapsed=" + new[] { 17, 33, 50, 67, 83, 100 }[frame] + " ms");
        for (int index = 1; index <= 6; index++)
        {
            int frames = index * 20;
            lines.Add("Player lifecycle - frames " + frames + ", late updates " + frames + ", physics steps " + frames + " at 0.0166667 s each");
        }
        lines.Add(State(0, 3, 0, -2, false, "clockwise", 45, -45, 8));
        lines.Add(State(0, 2, 0, -3, false, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0.5, 0, -1, false, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0, 0, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0, 0, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0, 0, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0, 0, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(0, 2, 0, -2, false, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0.5, 0, -1, false, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0, 0, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(0, 0, -2, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(1, 0, -2, 0, true, "counter-clockwise", 45, -45, 8));
        lines.Add(State(2.5, 0, -2, 0, true, "counter-clockwise", 45, -45, 8));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", 45, -45, 8));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", 90, -45, 8));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", -135, -45, 8));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", -135, -89, 8));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", -135, 89, 8));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", -135, 10, 2));
        lines.Add(State(0.5, 0, -0.3, 0, true, "clockwise", -90, -45, 8));
        return string.Join("\n", lines);
    }

    private static async Task GameBehaviourPasses()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("run.log", GameLog());
        string toml = VspToml("[[cases]]\nid = \"behaviour\"\n[[cases.steps]]\nid = \"log\"\nuses = \"vsp_game_behaviour_assert\"\npath = \"run.log\"\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.True(step.Passed, "the synthetic run satisfies every numeric rule");
        AssertEx.Equal(20, step.Data["state_lines"]);
        AssertEx.Equal(6, step.Data["lifecycle_lines"]);
        AssertEx.Equal(6, step.Data["capture_lines"]);
        AssertEx.Equal(workspace.PathOf("run.log"), step.Data["path"]);
        AssertEx.True(step.Checks.Count >= 25, "the log is checked from several independent angles");
        AssertEx.True(step.Checks.Any(check => check.Name.Contains("the player came to rest on the plate at y = 0.00", StringComparison.Ordinal)), "resting state checked");
        AssertEx.True(step.Checks.Any(check => check.Name.Contains("the camera sits exactly where its yaw, pitch and distance put it", StringComparison.Ordinal)), "camera maths checked");
    }

    private static async Task GameBehaviourFailures()
    {
        using var workspace = new TempWorkspace();
        string sparse = "Capture at frame 0: shot elapsed=17 ms\nCapture at frame 1: shot elapsed=33 ms\n"
            + "Player lifecycle - frames 20, late updates 20, physics steps 20 at 0.0166667 s each\n"
            + "Player lifecycle - frames 40, late updates 40, physics steps 40 at 0.0166667 s each\n";
        workspace.Write("sparse.log", sparse);
        string sparseToml = VspToml("[[cases]]\nid = \"sparse\"\n[[cases.steps]]\nid = \"log\"\nuses = \"vsp_game_behaviour_assert\"\npath = \"sparse.log\"\n");
        var sparseRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, sparseToml, "sparse.toml"), reports: false);
        AssertEx.Equal(1, sparseRun.Result.ExitCode);
        StepResult sparseStep = TestSupport.OnlyStep(sparseRun);
        AssertEx.Equal(StepFailureKind.Assertion, sparseStep.FailureKind);
        AssertEx.Equal(3, sparseStep.FailedChecks.Count(), "clock coverage, lifecycle coverage and state coverage fail");
        AssertEx.Equal("the engine clock reported its elapsed time per capture", sparseStep.FailedChecks.ElementAt(0).Name);
        AssertEx.Equal("the demo reported its lifecycle hook rates", sparseStep.FailedChecks.ElementAt(1).Name);
        AssertEx.Equal("the demo reported its state throughout the run", sparseStep.FailedChecks.ElementAt(2).Name);
        AssertEx.Equal(2, sparseStep.Data["capture_lines"]);
        AssertEx.Equal(0, sparseStep.Data["state_lines"]);

        string missingToml = VspToml("[[cases]]\nid = \"missing\"\n[[cases.steps]]\nid = \"log\"\nuses = \"vsp_game_behaviour_assert\"\npath = \"absent.log\"\n");
        var missing = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, missingToml, "missing.toml"), reports: false);
        AssertEx.Equal(1, missing.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missing);
        AssertEx.Equal(StepFailureKind.Assertion, missingStep.FailureKind);
        AssertEx.Equal("log file exists", missingStep.FailedChecks.Single().Name);
    }

    private static async Task GameBehaviourClock()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("run.log", GameLog());
        string toml = VspToml("[[cases]]\nid = \"clock\"\n[[cases.steps]]\nid = \"log\"\nuses = \"vsp_game_behaviour_assert\"\npath = \"run.log\"\nfixed_step_ms = 10\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(1, step.FailedChecks.Count(), "only the clock comparison fails for a 10 ms fixed step");
        AssertEx.Equal("the engine clock's elapsed time matches the frame count", step.FailedChecks.Single().Name);
        AssertEx.Contains("frame 0 reported 17 ms instead of 10 ms", step.FailedChecks.Single().Message!);
    }

    // ---- .vsfo container fixture (shared layout with Engine/Source/Runtime/Resource/Public/Resource/VsfoFormat.h) ----

    private static void WriteUInt32(byte[] bytes, int offset, uint value) => BitConverter.TryWriteBytes(bytes.AsSpan(offset, 4), value);

    private static void WriteName(byte[] bytes, int offset, string name)
    {
        byte[] text = Encoding.UTF8.GetBytes(name);
        Array.Copy(text, 0, bytes, offset, text.Length);
    }

    private static string ReadName(byte[] bytes, int offset)
    {
        int end = offset;
        while (end < bytes.Length && bytes[end] != 0) end++;
        return Encoding.UTF8.GetString(bytes, offset, end - offset);
    }

    private static void WriteResource(byte[] bytes, int offset, string name, uint kind, uint set, uint binding)
    {
        WriteName(bytes, offset, name);
        WriteUInt32(bytes, offset + 64, kind);
        WriteUInt32(bytes, offset + 68, set);
        WriteUInt32(bytes, offset + 72, binding);
    }

    private static void WriteBlock(byte[] bytes, int offset, string name, uint binding, uint byteSize, uint memberCount)
    {
        WriteName(bytes, offset, name);
        WriteUInt32(bytes, offset + 64, binding);
        WriteUInt32(bytes, offset + 68, byteSize);
        WriteUInt32(bytes, offset + 72, memberCount);
    }

    private sealed record ContainerFixture(byte[] Bytes, int DataOffset, int ResourceBase, int BlockBase);

    private static ContainerFixture BuildContainer()
    {
        const int headerSize = 48;
        const int indexOffset = headerSize;
        const int entrySize = 324;
        const int dataOffset = indexOffset + entrySize;
        const int inputCount = 1;
        const int outputCount = 1;
        const int resourceCount = 2;
        const int blockCount = 2;
        int reflectionSize = 24 + (inputCount + outputCount + resourceCount) * 84 + blockCount * 76;
        int resourceBase = dataOffset + 24 + (inputCount + outputCount) * 84;
        int blockBase = resourceBase + resourceCount * 84;
        byte[] bytes = new byte[dataOffset + reflectionSize];
        bytes[0] = 0x56; bytes[1] = 0x53; bytes[2] = 0x46; bytes[3] = 0x4F;
        WriteUInt32(bytes, 12, 1);
        WriteUInt32(bytes, 16, indexOffset);
        WriteUInt32(bytes, 24, dataOffset);
        int entry = indexOffset;
        WriteUInt32(bytes, entry + 20, 0);
        WriteUInt32(bytes, entry + 24, (uint)reflectionSize);
        WriteUInt32(bytes, entry + 28, inputCount);
        WriteUInt32(bytes, entry + 32, outputCount);
        WriteUInt32(bytes, entry + 36, resourceCount);
        WriteUInt32(bytes, entry + 40, blockCount);
        WriteUInt32(bytes, entry + 44, 5);
        WriteUInt32(bytes, entry + 48, 64);
        WriteName(bytes, entry + 52, "vertex");
        WriteName(bytes, entry + 68, "VSMain");
        WriteName(bytes, entry + 132, "Main");
        WriteName(bytes, entry + 196, "k");
        WriteUInt32(bytes, dataOffset + 0, inputCount);
        WriteUInt32(bytes, dataOffset + 4, outputCount);
        WriteUInt32(bytes, dataOffset + 8, resourceCount);
        WriteUInt32(bytes, dataOffset + 12, blockCount);
        WriteUInt32(bytes, dataOffset + 16, 5);
        WriteUInt32(bytes, dataOffset + 20, 64);
        WriteResource(bytes, resourceBase, "g_Albedo", 5, 3, 7);
        WriteResource(bytes, resourceBase + 84, "g_Other", 2, 1, 2);
        WriteBlock(bytes, blockBase, "PerFrame", 0, 64, 2);
        WriteBlock(bytes, blockBase + 76, "UserBlock", 10, 32, 3);
        return new ContainerFixture(bytes, dataOffset, resourceBase, blockBase);
    }

    private static async Task ContainerPatchPasses()
    {
        using var workspace = new TempWorkspace();
        ContainerFixture fixture = BuildContainer();
        string path = workspace.PathOf("container.vsfo");
        File.WriteAllBytes(path, fixture.Bytes);
        string toml = VspToml("[[cases]]\nid = \"patch\"\n"
            + "[[cases.steps]]\nid = \"block\"\nuses = \"vsp_container_patch\"\npath = \"container.vsfo\"\ntarget = \"block_binding\"\nblock_name = \"UserBlock\"\nbinding = 12\n"
            + "[[cases.steps]]\nid = \"resource\"\nuses = \"vsp_container_patch\"\npath = \"container.vsfo\"\ntarget = \"resource_set_binding\"\nselect_set = 3\nset = 5\nnew_binding = 9\n"
            + "[[cases.steps]]\nid = \"block2\"\nuses = \"vsp_container_patch\"\npath = \"container.vsfo\"\ntarget = \"block_binding\"\nblock_name = \"PerFrame\"\nbinding = 3\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(3, steps.Length);
        AssertEx.True(steps.All(step => step.Passed), "all patched fields were located");
        AssertEx.Equal(fixture.BlockBase + 76 + 64, Convert.ToInt32(steps[0].Data["offset"]));
        AssertEx.Equal(fixture.ResourceBase + 68, Convert.ToInt32(steps[1].Data["offset"]));
        AssertEx.Equal(fixture.BlockBase + 64, Convert.ToInt32(steps[2].Data["offset"]));
        AssertEx.Equal(path, steps[0].Data["path"]);
        AssertEx.Equal(path, steps[1].Data["path"]);
        AssertEx.Equal(path, steps[2].Data["path"]);

        byte[] updated = File.ReadAllBytes(path);
        AssertEx.Equal(fixture.Bytes.Length, updated.Length, "the container is patched in place without changing its length");
        AssertEx.Equal((uint)12, BitConverter.ToUInt32(updated, fixture.BlockBase + 76 + 64), "UserBlock binding");
        AssertEx.Equal((uint)5, BitConverter.ToUInt32(updated, fixture.ResourceBase + 68), "g_Albedo set");
        AssertEx.Equal((uint)9, BitConverter.ToUInt32(updated, fixture.ResourceBase + 72), "g_Albedo binding");
        AssertEx.Equal((uint)3, BitConverter.ToUInt32(updated, fixture.BlockBase + 64), "PerFrame binding");
        AssertEx.Equal((uint)32, BitConverter.ToUInt32(updated, fixture.BlockBase + 76 + 68), "UserBlock byte size is untouched");
        AssertEx.Equal("UserBlock", ReadName(updated, fixture.BlockBase + 76), "the block name is untouched");
        AssertEx.Equal((uint)1, BitConverter.ToUInt32(updated, fixture.ResourceBase + 84 + 68), "the other resource set is untouched");
        AssertEx.Equal((uint)2, BitConverter.ToUInt32(updated, fixture.ResourceBase + 84 + 72), "the other resource binding is untouched");
    }

    private static async Task ContainerPatchFailures()
    {
        using var workspace = new TempWorkspace();
        ContainerFixture fixture = BuildContainer();
        string path = workspace.PathOf("container.vsfo");
        File.WriteAllBytes(path, fixture.Bytes);
        workspace.Write("not-container.vsfo", new string('x', 64));

        string missingBlockToml = VspToml("[[cases]]\nid = \"block\"\n[[cases.steps]]\nid = \"patch\"\nuses = \"vsp_container_patch\"\npath = \"container.vsfo\"\ntarget = \"block_binding\"\nblock_name = \"Absent\"\nbinding = 1\n");
        var missingBlock = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, missingBlockToml, "block.toml"), reports: false);
        AssertEx.Equal(1, missingBlock.Result.ExitCode);
        StepResult blockStep = TestSupport.OnlyStep(missingBlock);
        AssertEx.Equal(StepFailureKind.Assertion, blockStep.FailureKind);
        AssertEx.Equal("find container target: block_binding", blockStep.FailedChecks.Single().Name);
        AssertEx.True(fixture.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "a failed patch leaves the container untouched");

        string missingResourceToml = VspToml("[[cases]]\nid = \"resource\"\n[[cases.steps]]\nid = \"patch\"\nuses = \"vsp_container_patch\"\npath = \"container.vsfo\"\ntarget = \"resource_set_binding\"\nselect_set = 99\nset = 5\nnew_binding = 9\n");
        var missingResource = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, missingResourceToml, "resource.toml"), reports: false);
        AssertEx.Equal(1, missingResource.Result.ExitCode);
        AssertEx.Equal("find container target: resource_set_binding", TestSupport.OnlyStep(missingResource).FailedChecks.Single().Name);

        string missingFileToml = VspToml("[[cases]]\nid = \"file\"\n[[cases.steps]]\nid = \"patch\"\nuses = \"vsp_container_patch\"\npath = \"absent.vsfo\"\ntarget = \"block_binding\"\nblock_name = \"x\"\nbinding = 1\n");
        var missingFile = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, missingFileToml, "file.toml"), reports: false);
        AssertEx.Equal(1, missingFile.Result.ExitCode);
        AssertEx.Equal("container exists", TestSupport.OnlyStep(missingFile).FailedChecks.Single().Name);

        string nonContainerToml = VspToml("[[cases]]\nid = \"magic\"\n[[cases.steps]]\nid = \"patch\"\nuses = \"vsp_container_patch\"\npath = \"not-container.vsfo\"\ntarget = \"block_binding\"\nblock_name = \"x\"\nbinding = 1\n");
        var nonContainer = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, nonContainerToml, "magic.toml"), reports: false);
        AssertEx.Equal(1, nonContainer.Result.ExitCode);
        StepResult magicStep = TestSupport.OnlyStep(nonContainer);
        AssertEx.Equal("VSFO magic", magicStep.FailedChecks.Single().Name);
        AssertEx.Contains("Not a VSFO container.", magicStep.Error!);

        string invalidTargetToml = VspToml("[[cases]]\nid = \"target\"\n[[cases.steps]]\nid = \"patch\"\nuses = \"vsp_container_patch\"\npath = \"container.vsfo\"\ntarget = \"nonsense\"\n");
        var invalidTarget = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, invalidTargetToml, "target.toml"), reports: false);
        AssertEx.Equal(1, invalidTarget.Result.ExitCode);
        StepResult targetStep = TestSupport.OnlyStep(invalidTarget);
        AssertEx.Equal(StepFailureKind.Error, targetStep.FailureKind);
        AssertEx.Contains("Option 'target' must be 'block_binding' or 'resource_set_binding'.", targetStep.Error!);
    }

    private static async Task VulkanValidationFindsLayer()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("sdk/Bin"));
        workspace.Write("sdk/Bin/VkLayer_khronos_validation.json", "{}");
        string? previousSdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        string? previousLayerPath = Environment.GetEnvironmentVariable("VK_LAYER_PATH");
        try
        {
            Environment.SetEnvironmentVariable("VULKAN_SDK", workspace.PathOf("sdk"));
            string sdkToml = VspToml("[[cases]]\nid = \"vulkan-sdk\"\n[[cases.steps]]\nid = \"enable\"\nuses = \"vsp_enable_vulkan_validation\"\nrepository_root = \".\"\n");
            var bySdk = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, sdkToml, "sdk.toml"), reports: false);
            AssertEx.Equal(0, bySdk.Result.ExitCode, bySdk.ConsoleText);
            StepResult sdkStep = TestSupport.OnlyStep(bySdk);
            AssertEx.Equal(true, sdkStep.Data["enabled"]);
            AssertEx.Equal(workspace.PathOf("sdk/Bin"), sdkStep.Data["path"]);
            AssertEx.Equal(workspace.PathOf("sdk/Bin"), Environment.GetEnvironmentVariable("VK_LAYER_PATH"), "the layer path is exported to later children");

            Directory.CreateDirectory(workspace.PathOf("repo/Engine/Source/Thirdparty/Vulkan/Bin"));
            workspace.Write("repo/Engine/Source/Thirdparty/Vulkan/Bin/VkLayer_khronos_validation.json", "{}");
            Environment.SetEnvironmentVariable("VULKAN_SDK", workspace.PathOf("no-sdk"));
            string repoToml = VspToml("[[cases]]\nid = \"vulkan-repo\"\n[[cases.steps]]\nid = \"enable\"\nuses = \"vsp_enable_vulkan_validation\"\nrepository_root = \"repo\"\n");
            var byRepo = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, repoToml, "repo.toml"), reports: false);
            AssertEx.Equal(0, byRepo.Result.ExitCode, byRepo.ConsoleText);
            StepResult repoStep = TestSupport.OnlyStep(byRepo);
            AssertEx.Equal(true, repoStep.Data["enabled"]);
            AssertEx.Equal(workspace.PathOf("repo/Engine/Source/Thirdparty/Vulkan/Bin"), repoStep.Data["path"], "the repository third-party layer is the fallback");

            string unknownToml = VspToml("[[cases]]\nid = \"vulkan-bad\"\n[[cases.steps]]\nid = \"enable\"\nuses = \"vsp_enable_vulkan_validation\"\nrepository_root = \".\"\nbogus = true\n");
            var unknown = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, unknownToml, "unknown.toml"), reports: false);
            AssertEx.Equal(TestStatus.Error, unknown.Result.Cases[0].Status);
            AssertEx.Contains("Unknown option 'bogus'", TestSupport.OnlyStep(unknown).Error!);
        }
        finally
        {
            Environment.SetEnvironmentVariable("VULKAN_SDK", previousSdk);
            Environment.SetEnvironmentVariable("VK_LAYER_PATH", previousLayerPath);
        }
    }

    private static async Task ShaderVerifyPrerequisites()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("run/Shaders"));
        workspace.Write("run/Launch.runtimeconfig.json", "{}");
        Directory.CreateDirectory(workspace.PathOf("assets"));
        string toml = VspToml("[[cases]]\nid = \"shader\"\n[[cases.steps]]\nid = \"verify\"\nuses = \"vsp_shader_verify\"\nrepository_root = \".\"\nrun_dir = \"run\"\nassets_dir = \"assets\"\nshader_files = [\"shader.hlsl\"]\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(StepFailureKind.Assertion, step.FailureKind);
        AssertEx.Equal(3, step.Checks.Count, "the handler stops after the staged-compiler prerequisite");
        AssertEx.Equal(2, step.Checks.Count(check => check.Passed), "shader directory and runtimeconfig are present");
        AssertEx.Equal("HLSLCC.exe is staged in the run directory", step.FailedChecks.Single().Name);
        AssertEx.Equal(3, step.Data["checks"]);
        AssertEx.Equal(1, step.Data["shader_count"]);
        AssertEx.Equal(Path.Combine(observation.Result.Cases[0].ArtifactDirectory, "shader-variants"), step.Data["variant_dir"]);

        string bareToml = VspToml("[[cases]]\nid = \"bare\"\n[[cases.steps]]\nid = \"verify\"\nuses = \"vsp_shader_verify\"\nrepository_root = \".\"\nrun_dir = \"missing-run\"\nassets_dir = \"assets\"\nshader_files = [\"shader.hlsl\"]\n");
        var bare = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, bareToml, "bare.toml"), reports: false);
        AssertEx.Equal(1, bare.Result.ExitCode);
        StepResult bareStep = TestSupport.OnlyStep(bare);
        AssertEx.Equal(3, bareStep.FailedChecks.Count(), "the missing directory, runtimeconfig and compiler are all reported");
        AssertEx.Equal("the shader directory exists next to the executable", bareStep.FailedChecks.ElementAt(0).Name);
        AssertEx.Equal("the run directory carries Launch.runtimeconfig.json", bareStep.FailedChecks.ElementAt(1).Name);
    }

    // ---- staged run directory artifact table (port of VerifyVisualStudioBuild.ps1's stage half) ----

    private static readonly string[] StagedBaseFiles =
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

    private static readonly string[] StagedDirectories = { "Shaders", "Assets", "Project", "Locales", "Ui", "ShaderLibrary" };

    private static void CreateStagedRunDir(TempWorkspace workspace, string relativeRunDir, string configuration)
    {
        foreach (string file in StagedBaseFiles)
            workspace.Write(relativeRunDir + "/" + file, "staged " + file);
        workspace.Write(relativeRunDir + "/" + (configuration == "Debug" ? "tbbmalloc_debug.dll" : "tbbmalloc.dll"), "staged allocator");
        foreach (string directory in StagedDirectories)
            Directory.CreateDirectory(workspace.PathOf(relativeRunDir + "/" + directory));
    }

    private static async Task StagedRunDirPasses()
    {
        using var workspace = new TempWorkspace();
        CreateStagedRunDir(workspace, "run", "Debug");
        string debugToml = VspToml("[[cases]]\nid = \"staged-debug\"\n[[cases.steps]]\nid = \"artifacts\"\nuses = \"vsp_staged_run_dir_assert\"\nrun_dir = \"run\"\n");
        var debug = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, debugToml, "debug.toml"), reports: false);
        AssertEx.Equal(0, debug.Result.ExitCode, debug.ConsoleText);
        StepResult debugStep = TestSupport.OnlyStep(debug);
        AssertEx.True(debugStep.Passed, "the complete Debug run directory passes");
        AssertEx.Equal(26, debugStep.Checks.Count, "19 files, 6 directories and the stale-lib check");
        AssertEx.True(debugStep.Checks.All(check => check.Passed), "every staged artifact check passes");
        AssertEx.Equal(19, debugStep.Data["files_required"]);
        AssertEx.Equal(19, debugStep.Data["files_present"]);
        AssertEx.Equal(6, debugStep.Data["directories_required"]);
        AssertEx.Equal(6, debugStep.Data["directories_present"]);
        AssertEx.Equal("tbbmalloc_debug.dll", debugStep.Data["tbbmalloc_dll"]);
        AssertEx.Equal(false, debugStep.Data["stale_library_directory"]);
        AssertEx.Equal(0, ((IReadOnlyList<object?>)debugStep.Data["missing"]!).Count);
        AssertEx.Contains("25/25 required artifacts present", debugStep.Summary);
        AssertEx.Contains("19/19 files", debugStep.Summary);
        string debugReport = (string)debugStep.Data["report"]!;
        AssertEx.True(File.Exists(debugReport), "the staged-run-dir report is written");
        AssertEx.Contains("Staged run directory OK", File.ReadAllText(debugReport));
        AssertEx.Contains("Files: 19/19 present", File.ReadAllText(debugReport));

        CreateStagedRunDir(workspace, "run-release", "Release");
        string releaseToml = VspToml("[[cases]]\nid = \"staged-release\"\n[[cases.steps]]\nid = \"artifacts\"\nuses = \"vsp_staged_run_dir_assert\"\nrun_dir = \"run-release\"\nconfiguration = \"Release\"\n");
        var release = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, releaseToml, "release.toml"), reports: false);
        AssertEx.Equal(0, release.Result.ExitCode, release.ConsoleText);
        StepResult releaseStep = TestSupport.OnlyStep(release);
        AssertEx.True(releaseStep.Passed, "the complete Release run directory passes");
        AssertEx.Equal("tbbmalloc.dll", releaseStep.Data["tbbmalloc_dll"], "Release selects tbbmalloc.dll, not the debug allocator");
        AssertEx.True(releaseStep.Checks.Any(check => check.Name == "staged file exists: tbbmalloc.dll" && check.Passed), "the Release allocator is checked");
        AssertEx.False(releaseStep.Checks.Any(check => check.Name.Contains("tbbmalloc_debug.dll", StringComparison.Ordinal)), "the Debug allocator is not required for Release");
    }

    private static async Task StagedRunDirFailures()
    {
        using var workspace = new TempWorkspace();
        CreateStagedRunDir(workspace, "run", "Debug");
        File.Delete(workspace.PathOf("run/Shaders/UiQuad.vsfo"));
        File.Delete(workspace.PathOf("run/tbbmalloc_debug.dll"));
        workspace.Write("run/tbbmalloc.dll", "the Release allocator does not satisfy a Debug run");
        Directory.Delete(workspace.PathOf("run/Locales"), recursive: true);

        string toml = VspToml("[[cases]]\nid = \"staged-missing\"\n[[cases.steps]]\nid = \"artifacts\"\nuses = \"vsp_staged_run_dir_assert\"\nrun_dir = \"run\"\n");
        var missingRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml, "missing.toml"), reports: false);
        AssertEx.Equal(1, missingRun.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missingRun);
        AssertEx.Equal(StepFailureKind.Assertion, missingStep.FailureKind);
        AssertEx.Equal(26, missingStep.Checks.Count, "all artifact checks are still reported");
        AssertEx.Equal(3, missingStep.FailedChecks.Count());
        AssertEx.Equal("staged file exists: Shaders/UiQuad.vsfo", missingStep.FailedChecks.ElementAt(0).Name);
        AssertEx.Equal("staged file exists: tbbmalloc_debug.dll", missingStep.FailedChecks.ElementAt(1).Name);
        AssertEx.Equal("staged directory exists: Locales", missingStep.FailedChecks.ElementAt(2).Name);
        AssertEx.Equal(19, missingStep.Data["files_required"]);
        AssertEx.Equal(17, missingStep.Data["files_present"]);
        AssertEx.Equal(6, missingStep.Data["directories_required"]);
        AssertEx.Equal(5, missingStep.Data["directories_present"]);
        AssertEx.Equal("tbbmalloc_debug.dll", missingStep.Data["tbbmalloc_dll"]);
        AssertEx.Equal(false, missingStep.Data["stale_library_directory"]);
        var missing = (IReadOnlyList<object?>)missingStep.Data["missing"]!;
        AssertEx.Equal(3, missing.Count);
        AssertEx.Equal("Shaders/UiQuad.vsfo", (string)missing[0]!);
        AssertEx.Equal("tbbmalloc_debug.dll", (string)missing[1]!);
        AssertEx.Equal("Locales/", (string)missing[2]!);
        string missingReport = File.ReadAllText((string)missingStep.Data["report"]!);
        AssertEx.Contains("Staged run directory check FAILED", missingReport);
        AssertEx.Contains("Missing: Shaders/UiQuad.vsfo, tbbmalloc_debug.dll, Locales/", missingReport);

        workspace.Write("run/Shaders/UiQuad.vsfo", "staged");
        workspace.Write("run/tbbmalloc_debug.dll", "staged");
        Directory.CreateDirectory(workspace.PathOf("run/Locales"));
        Directory.CreateDirectory(workspace.PathOf("run/lib"));
        string staleToml = VspToml("[[cases]]\nid = \"staged-stale\"\n[[cases.steps]]\nid = \"artifacts\"\nuses = \"vsp_staged_run_dir_assert\"\nrun_dir = \"run\"\n");
        var staleRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, staleToml, "stale.toml"), reports: false);
        AssertEx.Equal(1, staleRun.Result.ExitCode);
        StepResult staleStep = TestSupport.OnlyStep(staleRun);
        AssertEx.Equal(StepFailureKind.Assertion, staleStep.FailureKind);
        AssertEx.Equal(26, staleStep.Checks.Count);
        AssertEx.Equal("no stale static-library directory (lib/)", staleStep.FailedChecks.Single().Name);
        AssertEx.Contains("stale static-library directory", staleStep.FailedChecks.Single().Message!);
        AssertEx.Equal(true, staleStep.Data["stale_library_directory"]);
        AssertEx.Equal(19, staleStep.Data["files_present"]);
        AssertEx.Equal(6, staleStep.Data["directories_present"]);
        AssertEx.Equal(0, ((IReadOnlyList<object?>)staleStep.Data["missing"]!).Count);
        AssertEx.True(File.ReadAllText((string)staleStep.Data["report"]!).Contains("STALE static-library directory", StringComparison.Ordinal), "the report calls out the stale lib/ directory");
    }

    private static async Task StagedRunDirPortablePasses()
    {
        using var workspace = new TempWorkspace();
        CreateStagedRunDir(workspace, "run-portable", "Debug");
        File.Delete(workspace.PathOf("run-portable/tbbmalloc_debug.dll"));
        string toml = VspToml("[[cases]]\nid = \"staged-portable\"\n[[cases.steps]]\nid = \"artifacts\"\nuses = \"vsp_staged_run_dir_assert\"\nrun_dir = \"run-portable\"\nmemory_backend = \"Portable\"\n");
        var run = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml, "portable.toml"), reports: false);
        AssertEx.Equal(0, run.Result.ExitCode, run.ConsoleText);
        StepResult step = TestSupport.OnlyStep(run);
        AssertEx.True(step.Passed, "a Portable run directory without tbbmalloc passes");
        AssertEx.Equal(25, step.Checks.Count, "18 files, 6 directories and the stale-lib check");
        AssertEx.True(step.Checks.All(check => check.Passed), "every staged artifact check passes");
        AssertEx.Equal(18, step.Data["files_required"]);
        AssertEx.Equal(18, step.Data["files_present"]);
        AssertEx.Equal("Portable", step.Data["memory_backend"]);
        AssertEx.Equal("", step.Data["tbbmalloc_dll"]);
        AssertEx.Equal(false, step.Data["tbbmalloc_required"]);
        AssertEx.False(step.Checks.Any(check => check.Name.Contains("tbbmalloc", StringComparison.OrdinalIgnoreCase)), "no tbbmalloc check is emitted for Portable");
        AssertEx.Contains("24/24 required artifacts present", step.Summary);
        AssertEx.Contains("18/18 files", step.Summary);
        string report = File.ReadAllText((string)step.Data["report"]!);
        AssertEx.Contains("Memory backend: Portable", report);
        AssertEx.False(report.Contains("TBBMalloc DLL:", StringComparison.Ordinal), "the portable report does not name a tbbmalloc DLL");
    }

    // ---- interop surface: native CSHARP_EXPORT <-> managed [DllImport] (port of VerifyInteropSurface.ps1) ----

    // The interop scanner reads every .cs file under Engine/Source/Programs (including this test file) textually.
    // Split the attribute token here so these fixture literals never look like real P/Invoke declarations.
    private static string DllImportLine(string arguments, string declaration)
        => "    [Dll" + "Import(" + arguments + ")] " + declaration + "\n";

    private static async Task InteropSurfacePasses()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("repo/Engine/Source/Runtime/ScriptBackend/Src/CSharp/Exports/Exports.cpp",
            "extern \"C\" {\n"
            + "CSHARP_EXPORT void VspAlpha(int a, float b);\n"
            + "CSHARP_EXPORT int VspBeta(void);\n"
            + "CSHARP_EXPORT void VspGamma(const char* name, int count);\n"
            + "CSHARP_EXPORT void VspDelta(int callback, int value);\n"
            + "CSHARP_EXPORT void VspEpsilon(\n    const char* name,\n    int a,\n    int b);\n"
            + "}\n");
        workspace.Write("repo/Engine/Source/Runtime/Managed/Engine.Managed/Interop/NativeMethods.cs",
            "using System;\nusing System.Runtime.InteropServices;\n\n"
            + "internal static class NativeMethods\n{\n"
            + DllImportLine("\"Engine.Native\", CallingConvention = CallingConvention.Cdecl", "internal static extern void VspAlpha(int a, float b);")
            + "\n"
            + DllImportLine("\"Engine.Native\"", "internal static extern int VspBeta();")
            + "\n"
            + DllImportLine("\"Engine.Native\", EntryPoint = \"VspGamma\", CallingConvention = CallingConvention.Cdecl", "internal static extern void Gamma(string name, int count);")
            + "\n"
            + DllImportLine("\"Engine.Native\"", "internal static extern void VspDelta(Action<int, string> callback, int value);")
            + "\n"
            + DllImportLine("\"Engine.Native\"", "internal static extern void VspEpsilon(string name, int a, int b);")
            + "\n"
            + DllImportLine("\"kernel32.dll\"", "internal static extern uint GetACP();")
            + "}\n");
        // Files under obj/ and bin/ are generated copies and must never be scanned, even when they name a Vsp export.
        workspace.Write("repo/Engine/Source/Runtime/Managed/Engine.Managed/obj/Generated.cs",
            DllImportLine("\"Engine.Native\"", "internal static extern void VspGhost();"));
        workspace.Write("repo/Engine/Source/Runtime/Managed/Engine.Managed/bin/Debug/Copy.cs",
            DllImportLine("\"Engine.Native\"", "internal static extern void VspGhost2();"));
        // Assembly/ is one of the scanned managed roots and may repeat a declaration.
        workspace.Write("repo/Assembly/Program.cs",
            DllImportLine("\"Engine.Native\"", "internal static extern void VspAlpha(int a, float b);"));

        string toml = VspToml("[[cases]]\nid = \"interop\"\n[[cases.steps]]\nid = \"surface\"\nuses = \"vsp_interop_surface_assert\"\nrepository_root = \"repo\"\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.True(step.Passed, "the matching interop surface passes");
        AssertEx.Equal(5, step.Data["native_count"]);
        AssertEx.Equal(5, step.Data["managed_count"]);
        AssertEx.Equal(0, step.Data["error_count"]);
        AssertEx.Equal(1, step.Checks.Count, "a passing surface reports the single summary check");
        AssertEx.True(step.Checks.Single().Passed, "the summary check passes");
        string report = Path.Combine(observation.Result.Cases[0].ArtifactDirectory, "surface.interop-surface.txt");
        AssertEx.True(File.Exists(report), "the interop report is written");
        string content = File.ReadAllText(report);
        AssertEx.Contains("Interop surface: 5 native export(s), 5 managed P/Invoke(s).", content);
        AssertEx.Contains("Interop surface OK", content);
        AssertEx.NotContains("VspGhost", content);
    }

    private static async Task InteropSurfaceFailures()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("repo/Engine/Source/Runtime/ScriptBackend/Native.cpp",
            "CSHARP_EXPORT void VspAlpha(int a, float b);\n"
            + "CSHARP_EXPORT void VspMissingBinding(int a);\n"
            + "CSHARP_EXPORT void VspSameShape(int a);\n");
        workspace.Write("repo/Engine/Source/Editor/Interop.cs",
            DllImportLine("\"Engine.Native\"", "internal static extern void VspAlpha(int a);")
            + DllImportLine("\"Engine.Native\"", "internal static extern void VspDeadBinding(int a);")
            + DllImportLine("\"Engine.Native\"", "internal static extern void VspSameShape(int a);"));

        string toml = VspToml("[[cases]]\nid = \"interop-broken\"\n[[cases.steps]]\nid = \"surface\"\nuses = \"vsp_interop_surface_assert\"\nrepository_root = \"repo\"\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(StepFailureKind.Assertion, step.FailureKind);
        AssertEx.Equal(3, step.Data["native_count"]);
        AssertEx.Equal(3, step.Data["managed_count"]);
        AssertEx.Equal(3, step.Data["error_count"]);
        AssertEx.Equal(4, step.Checks.Count, "the summary check plus one failed check per error");
        AssertEx.False(step.Checks[0].Passed, "the summary check fails with the surface");
        AssertEx.Equal(4, step.FailedChecks.Count(), "the summary check and the three error checks are all failed");
        string[] failed = step.Checks.Skip(1).Select(check => check.Name).ToArray();
        AssertEx.Equal(3, failed.Length);
        AssertEx.Equal("native export has no managed P/Invoke: VspMissingBinding (arity 1, Native.cpp)", failed[0]);
        AssertEx.Equal("managed P/Invoke has no native export: VspDeadBinding (Interop.cs)", failed[1]);
        AssertEx.Equal("arity mismatch: VspAlpha native=2 managed=1 (Interop.cs)", failed[2]);
        string report = Path.Combine(observation.Result.Cases[0].ArtifactDirectory, "surface.interop-surface.txt");
        AssertEx.True(File.Exists(report), "the failing interop report is written");
        string content = File.ReadAllText(report);
        AssertEx.Contains("Interop surface check FAILED with 3 error(s):", content);
        AssertEx.Contains("  native export has no managed P/Invoke: VspMissingBinding", content);
        AssertEx.Contains("  arity mismatch: VspAlpha native=2 managed=1 (Interop.cs)", content);
    }

    private static async Task<StepResult> RunBuild(TempWorkspace workspace)
    {
        string toml = VspToml("[[cases]]\nid = \"build\"\n[[cases.steps]]\nid = \"build\"\nuses = \"vsp_build\"\nrepository_root = \".\"\n");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(StepFailureKind.Assertion, step.FailureKind);
        return step;
    }

    private static async Task BuildMissingSolution()
    {
        using var workspace = new TempWorkspace();
        StepResult step = await RunBuild(workspace);
        AssertEx.Equal("solution exists", step.FailedChecks.Single().Name);
        AssertEx.Contains("Project.yaml does not exist", step.FailedChecks.Single().Message!);
        AssertEx.True(step.Data["exit_code"] is null, "no process was started");
        AssertEx.Equal(0L, step.Data["duration_ms"]);
        AssertEx.Equal(0, step.Data["warning_count"]);
        AssertEx.Equal(0, step.Data["error_count"]);
        AssertEx.Equal(string.Empty, step.Data["stdout"]);
        AssertEx.Equal(string.Empty, step.Data["stderr"]);
        string transcript = (string)step.Data["transcript"]!;
        AssertEx.True(File.Exists(transcript), "diagnostic transcript written even when the build cannot start");
        AssertEx.Contains("BuildTool was not run", File.ReadAllText(transcript));
    }

    private static async Task BuildStartFailure()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("Project.yaml", "native:\n  Demo:\n    include: src\n");
        StepResult step = await RunBuild(workspace);
        AssertEx.True(step.FailedChecks.Any(check => check.Name == "BuildTool launched the expected tools directly"), "no compiler ran without BuildTool");
        AssertEx.True(step.FailedChecks.Any(check => check.Name == "exit code is 0"), "dotnet rejected the missing BuildTool project");
        AssertEx.Contains("BuildTool.csproj", File.ReadAllText((string)step.Data["transcript"]!));
        AssertEx.Contains("BuildTool exited", step.Summary);
    }
}
