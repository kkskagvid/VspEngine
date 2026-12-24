using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Configuration;
using AutoTest.Core.Extensions;
using AutoTest.Core.Model;
using AutoTest.Core.Reporting;
using AutoTest.Core.Runtime;

namespace AutoTest.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        TrySetUtf8Output();
        try
        {
            return await ExecuteAsync(args);
        }
        catch (ConfigurationException exception)
        {
            Console.Error.WriteLine($"autotest: {exception.Message}");
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"autotest: internal error: {exception.GetType().Name}: {exception.Message}");
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AUTOTEST_DEBUG")))
                Console.Error.WriteLine(exception);
            return 3;
        }
    }

    private static async Task<int> ExecuteAsync(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "help", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(args.Length > 1 && string.Equals(args[1], "run", StringComparison.OrdinalIgnoreCase) ? HelpText.Run : HelpText.General);
            return 0;
        }

        CommandLine cli = CommandLine.Parse(args);
        if (cli.Command == "version")
        {
            Console.WriteLine($"AutoTest {HelpText.Version}");
            return 0;
        }
        if (cli.Help)
        {
            Console.WriteLine(HelpText.ForCommand(cli.Command));
            return 0;
        }

        string configPath = cli.ConfigPath ?? Path.Combine(Environment.CurrentDirectory, "autotest.toml");
        TestPlan plan = PlanLoader.LoadFile(configPath);
        if (cli.All)
        {
            foreach (StageDefinition stage in plan.Stages)
                if (!cli.Stages.Contains(stage.Id, StringComparer.OrdinalIgnoreCase)) cli.Stages.Add(stage.Id);
        }
        if (cli.HasSelection && cli.Command == "validate")
            throw new ConfigurationException("Selection options are not valid with validate; validate checks the whole plan.");

        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        PluginLoader.LoadForPlan(plan, registry);
        PlanValidator.Validate(plan, registry);

        return cli.Command switch
        {
            "validate" => Validate(cli, plan, registry),
            "list" => List(cli, plan),
            "run" => await RunAsync(cli, plan, registry).ConfigureAwait(false),
            _ => throw new ConfigurationException($"Unsupported command '{cli.Command}'."),
        };
    }

    private static int Validate(CommandLine cli, TestPlan plan, ExtensionRegistry registry)
    {
        int stepCount = plan.Cases.Sum(testCase => testCase.Steps.Count);
        int enabledStages = plan.Stages.Count(stage => stage.Enabled);
        var stageEnabled = plan.Stages.ToDictionary(stage => stage.Id, stage => stage.Enabled, StringComparer.OrdinalIgnoreCase);
        int enabledCases = plan.Cases.Count(testCase => testCase.Enabled && stageEnabled[testCase.StageId]);
        Console.WriteLine($"Configuration valid: {plan.Name}");
        Console.WriteLine($"  plan       {plan.ConfigPath}");
        Console.WriteLine($"  stages     {plan.Stages.Count} ({enabledStages} enabled by default)");
        Console.WriteLine($"  cases      {plan.Cases.Count} ({enabledCases} enabled by default)");
        Console.WriteLine($"  steps      {stepCount}");
        Console.WriteLine($"  handlers   {string.Join(", ", registry.HandlerKinds)}");
        Console.WriteLine($"  reporters  {string.Join(", ", plan.Settings.Reporters.Count == 0 ? ["(none)"] : plan.Settings.Reporters)}");
        return 0;
    }

    private static int List(CommandLine cli, TestPlan plan)
    {
        Console.WriteLine($"Plan: {plan.Name}");
        Console.WriteLine($"Config: {plan.ConfigPath}");
        if (plan.Description.Length > 0) Console.WriteLine(plan.Description);
        Console.WriteLine();

        if (cli.HasSelection)
        {
            SelectedPlan selected = TestSelector.Select(plan, cli.Selection);
            Console.WriteLine($"Selection: {selected.Cases.Count} case(s) in {selected.Stages.Count} stage(s)");
            PrintSelected(selected, includeDetails: true);
        }
        else
        {
            foreach (StageDefinition stage in plan.Stages)
            {
                TestCaseDefinition[] stageCases = plan.Cases.Where(testCase => string.Equals(testCase.StageId, stage.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
                Console.WriteLine($"[{(stage.Enabled ? "enabled" : "disabled")}] {stage.Id}  {stage.Title}  ({stageCases.Length} case(s))");
                if (stage.Description.Length > 0) Console.WriteLine($"    {stage.Description}");
                foreach (TestCaseDefinition testCase in stageCases) PrintCase(testCase, "  ", $"{(testCase.Enabled ? "enabled" : "disabled")} ");
            }
        }
        return 0;
    }

    private static async Task<int> RunAsync(CommandLine cli, TestPlan plan, ExtensionRegistry registry)
    {
        SelectedPlan selected = TestSelector.Select(plan, cli.Selection);
        if (cli.DryRun)
        {
            Console.WriteLine($"Dry run: {selected.Cases.Count} case(s) in {selected.Stages.Count} stage(s). Nothing was executed.");
            PrintSelected(selected, includeDetails: true);
            return 0;
        }

        string artifactsRoot = cli.Artifacts is not null
            ? Path.GetFullPath(cli.Artifacts, Environment.CurrentDirectory)
            : Path.GetFullPath(plan.Settings.ArtifactsDirectory, plan.ConfigDirectory);
        string runId = CreateRunId(artifactsRoot);
        IReportWriter[] reportWriters = plan.Settings.Reporters.Select(registry.CreateReportWriter).ToArray();
        var stepRunner = new StepRunner(registry);
        var caseFactory = new TestCaseFactory(stepRunner);
        bool color = !cli.NoColor && !Console.IsOutputRedirected
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
        var listener = new ConsoleEventListener(Console.Out, color);
        var runner = new TestRunner(caseFactory, [listener], reportWriters);

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;
        try
        {
            var request = new TestRunRequest(artifactsRoot, runId, new Dictionary<string, string>(cli.Variables, StringComparer.Ordinal));
            TestRunResult result = await runner.RunAsync(plan, selected, request, cancellation.Token).ConfigureAwait(false);
            return result.ReportErrors.Count > 0 ? 2 : result.ExitCode;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static void PrintSelected(SelectedPlan selected, bool includeDetails)
    {
        foreach (StageDefinition stage in selected.Stages)
        {
            TestCaseDefinition[] cases = selected.Cases
                .Where(entry => string.Equals(entry.Stage.Id, stage.Id, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Case)
                .ToArray();
            Console.WriteLine();
            Console.WriteLine($"[{stage.Id}] {stage.Title}  ({cases.Length} case(s))");
            if (stage.Description.Length > 0) Console.WriteLine($"    {stage.Description}");
            foreach (TestCaseDefinition testCase in cases) PrintCase(testCase, "  ", string.Empty, includeDetails);
        }
    }

    private static void PrintCase(TestCaseDefinition testCase, string indent, string statePrefix, bool includeSteps = true)
    {
        string tags = testCase.Tags.Count == 0 ? string.Empty : $"  tags: {string.Join(", ", testCase.Tags)}";
        Console.WriteLine($"{indent}{statePrefix}{testCase.Id}  {testCase.Title}  [{testCase.Timeout.TotalSeconds:0.###}s, retries={testCase.Retries}]{tags}");
        if (testCase.Description.Length > 0) Console.WriteLine($"{indent}    {testCase.Description}");
        if (!includeSteps) return;
        foreach (StepDefinition step in testCase.Steps)
        {
            string timeout = step.Timeout is null ? string.Empty : $", timeout={step.Timeout.Value.TotalSeconds:0.###}s";
            Console.WriteLine($"{indent}    {step.Id}: {step.Kind} ({step.Name}{timeout})");
        }
    }

    private static string CreateRunId(string artifactsRoot)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            string runId = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..22];
            if (!Directory.Exists(Path.Combine(artifactsRoot, "runs", runId))) return runId;
        }
        throw new InvalidOperationException("Could not allocate a unique run directory.");
    }

    private static void TrySetUtf8Output()
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (IOException)
        {
            // A redirected host can own the stream; leave its encoding alone.
        }
    }
}
