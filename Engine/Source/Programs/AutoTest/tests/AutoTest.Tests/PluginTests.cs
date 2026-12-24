using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Extensions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Tests;

internal static class PluginTests
{
    private const string Sha256OfAbc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    public static IEnumerable<TestEntry> All()
    {
        yield return new("plugin loader registers json_assert, sha256 and html from a relative assembly path", PluginLoadAndHtmlReport);
        yield return new("plugin json_assert reports missing properties and value mismatches", JsonAssertFailures);
        yield return new("plugin sha256 compares case-insensitively and reports actual mismatches", Sha256Behaviours);
        yield return new("plugin loader rejects missing, invalid and extensionless assemblies", PluginErrors);
        yield return new("html report shows canceled and fail_fast outcomes and lists not-executed cases", HtmlReportCanceledAndFailFast);
    }

    private static string InstallPlugin(TempWorkspace workspace)
    {
        string source = typeof(AutoTest.SampleExtension.SampleExtension).Assembly.Location;
        string relative = "plugins/AutoTest.SampleExtension.dll";
        string destination = workspace.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, overwrite: true);
        return relative;
    }

    private static void WritePluginData(TempWorkspace workspace)
    {
        workspace.Write("data.json", """{"name":"alpha","items":[{"name":"one"},{"name":"two"}],"count":2,"ok":true}""");
        workspace.Write("data.bin", "abc");
    }

    private static async Task PluginLoadAndHtmlReport()
    {
        using var workspace = new TempWorkspace();
        WritePluginData(workspace);
        string plugin = InstallPlugin(workspace);
        var toml = new StringBuilder();
        toml.AppendLine("name = \"Plugin plan\"");
        toml.AppendLine("[settings]");
        toml.AppendLine("artifacts = \"out\"");
        toml.AppendLine("plugins = [" + TestSupport.Q(plugin) + "]");
        toml.AppendLine("reporters = [\"json\", \"html\"]");
        toml.AppendLine("[[cases]]");
        toml.AppendLine("id = \"plugin.json\"");
        toml.AppendLine("[[cases.steps]]");
        toml.AppendLine("id = \"json\"");
        toml.AppendLine("uses = \"json_assert\"");
        toml.AppendLine("path = \"data.json\"");
        toml.AppendLine("property = \"items[1].name\"");
        toml.AppendLine("equals = \"two\"");
        toml.AppendLine("[[cases.steps]]");
        toml.AppendLine("id = \"hash\"");
        toml.AppendLine("uses = \"sha256\"");
        toml.AppendLine("path = \"data.bin\"");
        toml.AppendLine("equals = \"" + Sha256OfAbc + "\"");
        toml.AppendLine("[[cases.steps]]");
        toml.AppendLine("id = \"bool\"");
        toml.AppendLine("uses = \"json_assert\"");
        toml.AppendLine("path = \"data.json\"");
        toml.AppendLine("property = \"ok\"");
        toml.AppendLine("equals = \"true\"");
        TestPlan plan = TestSupport.LoadToml(workspace, toml.ToString());
        var observation = await TestSupport.RunAsync(plan);
        TestRunResult result = observation.Result;
        AssertEx.Equal(0, result.ExitCode, observation.ConsoleText);
        StepResult[] steps = result.Cases.Single().Steps.ToArray();
        AssertEx.Equal(3, steps.Length);
        AssertEx.Equal("two", steps[0].Data["value"]);
        AssertEx.Equal("string", steps[0].Data["type"]);
        AssertEx.Equal(Sha256OfAbc, steps[1].Data["hash"]);
        AssertEx.Equal(3L, steps[1].Data["size_bytes"]);
        AssertEx.Equal("true", steps[2].Data["value"]);
        string htmlFile = result.ReportFiles.Single(path => path.EndsWith("report.html", StringComparison.Ordinal));
        string html = File.ReadAllText(htmlFile);
        AssertEx.Contains("AutoTest report — Plugin plan", html);
        AssertEx.Contains("<td class=\"PASS\">PASS</td>", html);
        AssertEx.Contains("plugin.json", html);
        AssertEx.NotContains("<script", html);
    }

    private static async Task JsonAssertFailures()
    {
        using var workspace = new TempWorkspace();
        WritePluginData(workspace);
        string plugin = InstallPlugin(workspace);
        string settings = "[settings]\nplugins = [" + TestSupport.Q(plugin) + "]\nreporters = []\n";
        string missing = settings + "[[cases]]\nid=\"missing\"\n[[cases.steps]]\nuses=\"json_assert\"\npath=\"data.json\"\nproperty=\"items[9].name\"\n";
        var missingRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, missing, "missing.toml"));
        AssertEx.Equal(1, missingRun.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missingRun);
        AssertEx.Contains("JSON property not found", missingStep.Error!);
        AssertEx.Contains("exists", missingStep.FailedChecks.Single().Name);

        string mismatch = settings + "[[cases]]\nid=\"mismatch\"\n[[cases.steps]]\nuses=\"json_assert\"\npath=\"data.json\"\nproperty=\"name\"\nequals=\"wrong\"\n";
        var mismatchRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, mismatch, "mismatch.toml"));
        AssertEx.Equal(1, mismatchRun.Result.ExitCode);
        StepResult mismatchStep = TestSupport.OnlyStep(mismatchRun);
        AssertEx.Equal("alpha", mismatchStep.Data["value"]);
        AssertEx.Contains("Value was \"alpha\"", mismatchStep.Error!);
        AssertEx.Contains("JSON value equals", mismatchStep.FailedChecks.Single().Name);

        string invalidJson = settings + "[[cases]]\nid=\"invalid\"\n[[cases.steps]]\nuses=\"json_assert\"\npath=\"broken.json\"\n";
        workspace.Write("broken.json", "{not json");
        var invalidRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, invalidJson, "invalid.toml"));
        AssertEx.Equal(TestStatus.Error, invalidRun.Result.Cases.Single().Status);
        AssertEx.Contains("not valid JSON", invalidRun.Result.Cases.Single().Error!);
    }

    private static async Task Sha256Behaviours()
    {
        using var workspace = new TempWorkspace();
        WritePluginData(workspace);
        string plugin = InstallPlugin(workspace);
        string settings = "[settings]\nplugins = [" + TestSupport.Q(plugin) + "]\nreporters = []\n";
        string upper = settings + "[[cases]]\nid=\"hash-ok\"\n[[cases.steps]]\nuses=\"sha256\"\npath=\"data.bin\"\nequals=\"" + Sha256OfAbc.ToUpperInvariant() + "\"\n";
        var ok = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, upper, "upper.toml"));
        AssertEx.Equal(0, ok.Result.ExitCode, ok.ConsoleText);
        AssertEx.Equal(Sha256OfAbc, TestSupport.OnlyStep(ok).Data["hash"]);

        string wrong = settings + "[[cases]]\nid=\"hash-bad\"\n[[cases.steps]]\nuses=\"sha256\"\npath=\"data.bin\"\nequals=\"00\"\n";
        var bad = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, wrong, "wrong.toml"));
        AssertEx.Equal(1, bad.Result.ExitCode);
        AssertEx.Contains("Actual SHA-256: " + Sha256OfAbc, TestSupport.OnlyStep(bad).Error!);
    }

    private static void PluginErrors()
    {
        using var workspace = new TempWorkspace();
        TestPlan PlanFor(string[] plugins)
        {
            string settings = "[settings]\nplugins = [" + string.Join(", ", plugins.Select(TestSupport.Q)) + "]\n[[cases]]\nid=\"x\"\n[[cases.steps]]\nuses=\"assert\"\nactual=\"x\"\nexpect={ equals=\"x\" }\n";
            return TestSupport.LoadToml(workspace, settings);
        }

        var missing = AssertEx.Throws<ConfigurationException>(() => PluginLoader.LoadForPlan(PlanFor(["does-not-exist.dll"]), BuiltInComponents.CreateRegistry()));
        AssertEx.Contains("Plugin assembly not found", missing.Message);

        workspace.Write("plugins/bad.dll", "this is not a .NET assembly");
        var invalid = AssertEx.Throws<ConfigurationException>(() => PluginLoader.LoadForPlan(PlanFor(["plugins/bad.dll"]), BuiltInComponents.CreateRegistry()));
        AssertEx.Contains("Cannot load plugin assembly", invalid.Message);

        var noExtension = AssertEx.Throws<ConfigurationException>(() => PluginLoader.LoadForPlan(PlanFor([typeof(Program).Assembly.Location]), BuiltInComponents.CreateRegistry()));
        AssertEx.Contains("exports no implementation", noExtension.Message);

        TestPlan badReporterPlan = TestSupport.LoadToml(workspace, "[settings]\nreporters = [\"missing\"]\n[[cases]]\nid=\"x\"\n[[cases.steps]]\nuses=\"assert\"\nactual=\"x\"\nexpect={ equals=\"x\" }\n", "reporter.toml");
        var registry = BuiltInComponents.CreateRegistry();
        registry.RegisterStepHandler(new AutoTest.SampleExtension.JsonAssertStepHandler());
        var duplicate = AssertEx.Throws<InvalidOperationException>(() => registry.RegisterStepHandler(new AutoTest.SampleExtension.JsonAssertStepHandler()));
        AssertEx.Contains("already registered", duplicate.Message);
        registry.RegisterStepHandler(new AutoTest.SampleExtension.Sha256StepHandler());
        var reporterError = AssertEx.Throws<ConfigurationException>(() => PlanValidator.Validate(badReporterPlan, registry));
        AssertEx.Contains("unregistered report writer 'missing'", reporterError.Message);
    }

    private static async Task HtmlReportCanceledAndFailFast()
    {
        using var workspace = new TempWorkspace();
        string plugin = InstallPlugin(workspace);
        string header = "name = \"Html outcomes\"\n[settings]\nartifacts = \"out\"\nplugins = [" + TestSupport.Q(plugin) + "]\nreporters = [\"json\", \"html\"]\n";
        string twoCases =
            "[[cases]]\nid = \"first\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"no\"\nexpect = { equals = \"yes\" }\n"
            + "[[cases]]\nid = \"second\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";

        string failFastToml = header.Replace("[settings]\n", "[settings]\nfail_fast = true\n", StringComparison.Ordinal) + twoCases;
        var failFastRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, failFastToml, "failfast.toml"));
        AssertEx.Equal(1, failFastRun.Result.ExitCode, failFastRun.ConsoleText);
        string failFastHtml = File.ReadAllText(failFastRun.Result.ReportFiles.Single(path => path.EndsWith("report.html", StringComparison.Ordinal)));
        AssertEx.Contains("FAILED", failFastHtml);
        AssertEx.Contains("<h2>Not executed</h2>", failFastHtml);
        AssertEx.Contains("second", failFastHtml);
        AssertEx.Contains("fail_fast stopped", failFastHtml);

        string cancelToml = header.Replace("reporters = [\"json\", \"html\"]", "reporters = [\"html\"]", StringComparison.Ordinal) + twoCases;
        TestPlan cancelPlan = TestSupport.LoadToml(workspace, cancelToml, "cancel.toml");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var canceledRun = await TestSupport.RunAsync(cancelPlan, cancellationToken: canceled.Token);
        AssertEx.True(canceledRun.Result.Canceled, "the run is canceled");
        string canceledHtml = File.ReadAllText(canceledRun.Result.ReportFiles.Single(path => path.EndsWith("report.html", StringComparison.Ordinal)));
        AssertEx.Contains("CANCELED", canceledHtml);
        AssertEx.Contains("<h2>Not executed</h2>", canceledHtml);
        AssertEx.Contains("<li>default/first</li>", canceledHtml);
        AssertEx.Contains("<li>default/second</li>", canceledHtml);
    }
}
