using AutoTest.Core.Abstractions;
using AutoTest.Core.Configuration;
using AutoTest.Core.Model;

namespace AutoTest.Tests;

internal static class PlanLoaderTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("plan loader supplies defaults and an implicit default stage", MinimalDefaults);
        yield return new("plan loader maps stages, settings, case fields and step options", FullPlan);
        yield return new("plan loader rejects unknown keys", UnknownKeys);
        yield return new("plan loader validates stage references and duplicate ids", ReferencesAndDuplicates);
        yield return new("plan loader validates durations, retries, identifiers and steps", InvalidValues);
        yield return new("plan loader protects reserved variables and stage syntax", ReservedNamesAndWrongShape);
        yield return new("plan loader rejects Windows reserved names, trailing dots and an empty cases array", ReservedAndEmptyCases);
        yield return new("plan loader reads bare numeric duration strings as seconds and caps retries", DurationSemanticsAndRetryCap);
    }

    private static void MinimalDefaults()
    {
        using var workspace = new TempWorkspace();
        var plan = TestSupport.LoadToml(workspace, """
            name = "Minimal"
            [variables]
            greeting = "hello"

            [[cases]]
            id = "hello"
            title = "Says hello"

            [[cases.steps]]
            uses = "assert"
            actual = "{{ greeting }}"
            expect = { equals = "hello" }
            """);
        AssertEx.Equal("Minimal", plan.Name);
        AssertEx.Equal(Path.Combine(workspace.Root, "autotest.toml"), plan.ConfigPath);
        AssertEx.Equal(workspace.Root, plan.ConfigDirectory);
        AssertEx.Equal(1, plan.Stages.Count);
        AssertEx.Equal("default", plan.Stages[0].Id);
        AssertEx.Equal(1, plan.Cases.Count);
        AssertEx.Equal("default", plan.Cases[0].StageId);
        AssertEx.Equal("Says hello", plan.Cases[0].Title);
        AssertEx.Equal(TimeSpan.FromSeconds(60), plan.Cases[0].Timeout);
        AssertEx.Equal(0, plan.Cases[0].Retries);
        AssertEx.Equal(3, plan.Settings.Reporters.Count);
        AssertEx.Equal("artifacts", plan.Settings.ArtifactsDirectory);
        StepDefinition step = plan.Cases[0].Steps[0];
        AssertEx.Equal("step-1", step.Id);
        AssertEx.Equal("step-1", step.Name);
        AssertEx.Equal("assert", step.Kind);
        AssertEx.Equal<TimeSpan?>(null, step.Timeout);
        AssertEx.Equal<int?>(null, step.Retries);
        AssertEx.True(step.Options.ContainsKey("expect"), "handler option kept");
        AssertEx.False(step.Options.ContainsKey("uses"), "uses is not passed to handler options");
    }

    private static void FullPlan()
    {
        using var workspace = new TempWorkspace();
        var plan = TestSupport.LoadToml(workspace, """
            name = "Full plan"
            description = "covers every structural field"

            [settings]
            artifacts = "out"
            fail_fast = true
            default_timeout = "2m"
            default_retries = 2
            plugins = ["ext.dll"]
            reporters = ["json", "markdown"]

            [variables]
            configuration = "Release"
            run_dir = "{{ configDir }}/out"

            [[stages]]
            id = "unit"
            title = "Unit checks"
            description = "fast tests"
            enabled = true

            [[stages]]
            id = "integration"
            enabled = false

            [[cases]]
            id = "unit.one"
            stage = "unit"
            tags = ["fast", "smoke"]
            timeout = "1500ms"
            retries = 1

            [[cases.steps]]
            id = "run"
            name = "Run the child"
            uses = "process"
            command = "echo"
            args = ["hi"]
            timeout = "250ms"
            retries = 0
            continue_on_error = true

            [[cases]]
            id = "integration.late"
            stage = "integration"
            title = "Late check"

            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """);
        AssertEx.Equal("Full plan", plan.Name);
        AssertEx.Equal("covers every structural field", plan.Description);
        AssertEx.Equal("out", plan.Settings.ArtifactsDirectory);
        AssertEx.Equal(true, plan.Settings.FailFast);
        AssertEx.Equal(TimeSpan.FromMinutes(2), plan.Settings.DefaultTimeout);
        AssertEx.Equal(2, plan.Settings.DefaultRetries);
        AssertEx.Equal("ext.dll", plan.Settings.Plugins[0]);
        AssertEx.Equal(2, plan.Settings.Reporters.Count);
        AssertEx.Equal("Release", plan.Variables["configuration"]);
        AssertEx.Equal("{{ configDir }}/out", plan.Variables["run_dir"]);
        AssertEx.Equal(2, plan.Stages.Count);
        AssertEx.Equal("Unit checks", plan.Stages[0].Title);
        AssertEx.Equal("fast tests", plan.Stages[0].Description);
        AssertEx.False(plan.Stages[1].Enabled, "second stage disabled");
        AssertEx.Equal("integration", plan.Stages[1].Title, "title falls back to id");

        TestCaseDefinition first = plan.Cases[0];
        AssertEx.Equal("unit", first.StageId);
        AssertEx.Equal("unit.one", first.Title, "case title falls back to id");
        AssertEx.Equal(2, first.Tags.Count);
        AssertEx.Equal(TimeSpan.FromMilliseconds(1500), first.Timeout);
        AssertEx.Equal(1, first.Retries);
        StepDefinition step = first.Steps[0];
        AssertEx.Equal("Run the child", step.Name);
        AssertEx.Equal("process", step.Kind);
        AssertEx.Equal(TimeSpan.FromMilliseconds(250), step.Timeout!.Value);
        AssertEx.Equal(0, step.Retries!.Value);
        AssertEx.Equal(true, step.ContinueOnError);
        AssertEx.Equal("echo", step.Options["command"]);
        AssertEx.Equal(1, plan.Cases[1].Steps.Count);
        AssertEx.Equal(TimeSpan.FromMinutes(2), plan.Cases[1].Timeout, "case timeout inherits default");
        AssertEx.Equal(2, plan.Cases[1].Retries, "case retries inherit default");
        AssertEx.Equal("step-1", plan.Cases[1].Steps[0].Id);
    }

    private static void UnknownKeys()
    {
        using var workspace = new TempWorkspace();
        var top = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, """
            surprise = true
            [[cases]]
            id = "x"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """));
        AssertEx.Contains("Unknown key 'surprise'", top.Message);
        workspace.Write("autotest.toml", """
            [[cases]]
            id = "x"
            unknown = true
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """);
        var caseError = AssertEx.Throws<ConfigurationException>(() => PlanLoader.LoadFile(workspace.PathOf("autotest.toml")));
        AssertEx.Contains("Unknown key 'unknown'", caseError.Message);
    }

    private static void ReferencesAndDuplicates()
    {
        using var workspace = new TempWorkspace();
        const string validStep = "[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        string missingStage = """
            [[stages]]
            id = "known"
            [[cases]]
            id = "x"
            stage = "missing"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        var reference = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, missingStage));
        AssertEx.Contains("unknown stage 'missing'", reference.Message);

        string duplicateCase = "[[cases]]\nid = \"x\"\n" + validStep + "[[cases]]\nid = \"X\"\n" + validStep;
        var duplicate = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, duplicateCase));
        AssertEx.Contains("Duplicate case id", duplicate.Message);

        string duplicateStage = "[[stages]]\nid = \"a\"\n[[stages]]\nid = \"A\"\n[[cases]]\nid = \"x\"\nstage = \"a\"\n" + validStep;
        AssertEx.Contains("Duplicate stage id", AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, duplicateStage)).Message);

        string duplicateStep = "[[cases]]\nid = \"x\"\n[[cases.steps]]\nid = \"same\"\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n[[cases.steps]]\nid = \"SAME\"\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        AssertEx.Contains("more than once", AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, duplicateStep)).Message);
    }

    private static void InvalidValues()
    {
        using var workspace = new TempWorkspace();
        void Bad(string toml, string expected)
        {
            var exception = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, toml));
            AssertEx.Contains(expected, exception.Message);
        }

        Bad("[[cases]]\nid = \"bad id\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n", "must match");
        Bad("[[cases]]\nid = \"no-steps\"\n", "has no steps");
        Bad("[[cases]]\nid = \"x\"\ntimeout = \"0s\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n", "must be positive");
        Bad("[[cases]]\nid = \"x\"\ntimeout = \"soon\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n", "must be a duration");
        Bad("[[cases]]\nid = \"x\"\nretries = -1\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n", "non-negative");
        Bad("[[cases]]\nid = \"x\"\n[[cases.steps]]\nuses = \"bad kind!\"\n", "not a valid handler kind");
        Bad("[[cases]]\nid = \"x\"\n[[cases.steps]]\nid = \"no-kind\"\n", "uses is required");
        Bad("name = 7\n[[cases]]\nid = \"x\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n", "must be a string");
    }

    private static void ReservedNamesAndWrongShape()
    {
        using var workspace = new TempWorkspace();
        string reserved = "[variables]\nrunId = \"mine\"\n[[cases]]\nid = \"x\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        AssertEx.Contains("reserved", AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, reserved)).Message);

        string wrongStages = "[stages]\nid = \"a\"\n[[cases]]\nid = \"x\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        var shape = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, wrongStages));
        AssertEx.Contains("[[stages]]", shape.Message);

        string noDefault = "[[stages]]\nid = \"other\"\n[[cases]]\nid = \"x\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        AssertEx.Contains("unknown stage 'default'", AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, noDefault)).Message);

        var noCases = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, "name = \"empty\"\n"));
        AssertEx.Contains("declares no cases", noCases.Message);
    }

    private static void ReservedAndEmptyCases()
    {
        using var workspace = new TempWorkspace();
        const string step = "[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        void Bad(string toml, string expected)
        {
            var exception = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, toml));
            AssertEx.Contains(expected, exception.Message);
        }

        Bad("[[cases]]\nid = \"NUL\"\n" + step, "reserved Windows device name");
        Bad("[[cases]]\nid = \"nul.txt\"\n" + step, "reserved Windows device name");
        Bad("[[cases]]\nid = \"COM1\"\n" + step, "reserved Windows device name");
        Bad("[[cases]]\nid = \"a.\"\n" + step, "must not end with '.'");
        // "a" and "a." used to pass validation and share the same cases/a directory on Windows.
        Bad("[[cases]]\nid = \"a\"\n" + step + "[[cases]]\nid = \"a.\"\n" + step, "must not end with '.'");
        Bad("[[cases]]\nid = \"x\"\n[[cases.steps]]\nid = \"LPT1\"\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n", "reserved Windows device name");

        var empty = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, "name = \"empty\"\ncases = []\n"));
        AssertEx.Contains("declares no cases", empty.Message);
    }

    private static void DurationSemanticsAndRetryCap()
    {
        using var workspace = new TempWorkspace();
        const string step = "[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        TestPlan plan = TestSupport.LoadToml(workspace,
            "[[cases]]\nid = \"string-thirty\"\ntimeout = \"30\"\n" + step
            + "[[cases]]\nid = \"number-thirty\"\ntimeout = 30\n" + step
            + "[[cases]]\nid = \"fractional\"\ntimeout = \"1.5\"\n" + step
            + "[[cases]]\nid = \"hms\"\ntimeout = \"00:01:30\"\n" + step
            + "[[cases]]\nid = \"capped\"\nretries = 1000\n[[cases.steps]]\nid = \"s\"\nretries = 1000\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n");
        AssertEx.Equal(TimeSpan.FromSeconds(30), plan.Cases[0].Timeout, "string \"30\" means 30 seconds");
        AssertEx.Equal(TimeSpan.FromSeconds(30), plan.Cases[1].Timeout, "numeric 30 means 30 seconds");
        AssertEx.Equal(TimeSpan.FromSeconds(1.5), plan.Cases[2].Timeout, "bare fractional string means seconds");
        AssertEx.Equal(TimeSpan.FromSeconds(90), plan.Cases[3].Timeout, "TimeSpan text is still accepted");
        AssertEx.Equal(1000, plan.Cases[4].Retries);
        AssertEx.Equal(1000, plan.Cases[4].Steps[0].Retries!.Value);

        void Bad(string toml, string expected)
        {
            var exception = AssertEx.Throws<ConfigurationException>(() => TestSupport.LoadToml(workspace, toml));
            AssertEx.Contains(expected, exception.Message);
        }

        Bad("[[cases]]\nid = \"x\"\nretries = 1001\n" + step, "no greater than 1000");
        Bad("[[cases]]\nid = \"x\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\nretries = 1001\n", "no greater than 1000");
        Bad("[settings]\ndefault_retries = 1001\n[[cases]]\nid = \"x\"\n" + step, "no greater than 1000");
    }
}
