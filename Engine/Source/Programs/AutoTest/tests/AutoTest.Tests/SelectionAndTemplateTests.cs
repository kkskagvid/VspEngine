using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Tests;

internal static class SelectionAndTemplateTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("selector uses enabled defaults and declaration order", DefaultSelection);
        yield return new("selector opts disabled stages and cases in explicitly", ExplicitOptIn);
        yield return new("selector combines stage, case, tag and exclusion filters", CombinedFilters);
        yield return new("selector reports helpful empty and unknown selections", SelectionErrors);
        yield return new("templates resolve built-ins, nested variables, environment and overrides", TemplateBasics);
        yield return new("templates resolve step data and list indexes then clear for a new attempt", TemplateStepData);
        yield return new("templates reject missing values, cycles and non-scalars", TemplateErrors);
        yield return new("path options resolve against the plan directory", PathResolution);
    }

    private static TestPlan SelectionPlan(TempWorkspace workspace) => TestSupport.LoadToml(workspace, """
        name = "Selection fixture"
        [[stages]]
        id = "fast"
        title = "Fast checks"
        [[stages]]
        id = "slow"
        title = "Slow checks"
        enabled = false
        [[stages]]
        id = "more"
        title = "More checks"
        [[cases]]
        id = "fast.a"
        stage = "fast"
        tags = ["smoke", "unit"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        [[cases]]
        id = "fast.b"
        stage = "fast"
        tags = ["integration"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        [[cases]]
        id = "fast.off"
        stage = "fast"
        enabled = false
        tags = ["smoke"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        [[cases]]
        id = "slow.c"
        stage = "slow"
        tags = ["slow"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        [[cases]]
        id = "slow.d"
        stage = "slow"
        enabled = false
        tags = ["slow", "smoke"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        [[cases]]
        id = "more.e"
        stage = "more"
        tags = ["smoke"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        [[cases]]
        id = "more.f"
        stage = "more"
        tags = ["other"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        """);

    private static string[] Ids(SelectedPlan selection) => selection.Cases.Select(entry => entry.Case.Id).ToArray();

    private static void DefaultSelection()
    {
        using var workspace = new TempWorkspace();
        TestPlan plan = SelectionPlan(workspace);
        SelectedPlan selected = TestSelector.Select(plan);
        AssertEx.Equal("fast.a,fast.b,more.e,more.f", string.Join(",", Ids(selected)));
        AssertEx.Equal("fast,more", string.Join(",", selected.Stages.Select(stage => stage.Id)));
        var reversed = TestSelector.Select(plan, new TestSelectionRequest { Stages = ["more", "fast"] });
        AssertEx.Equal("fast.a,fast.b,more.e,more.f", string.Join(",", Ids(reversed)), "selection keeps plan order");
    }

    private static void ExplicitOptIn()
    {
        using var workspace = new TempWorkspace();
        TestPlan plan = SelectionPlan(workspace);
        AssertEx.Equal("slow.c", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Stages = ["slow"] }))));
        AssertEx.Equal("slow.d", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Cases = ["slow.d"] }))));
        AssertEx.Equal("fast.a,fast.b,fast.off", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Cases = ["fast.*"] }))));
        AssertEx.Equal("slow.d", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Cases = ["slow/slow.d"] }))));
    }

    private static void CombinedFilters()
    {
        using var workspace = new TempWorkspace();
        TestPlan plan = SelectionPlan(workspace);
        AssertEx.Equal("more.e", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Tags = ["smoke"], ExcludeTags = ["unit"] }))));
        AssertEx.Equal("fast.a", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Tags = ["smoke", "unit"] }))));
        AssertEx.Equal("more.e,more.f", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { ExcludeCases = ["fast.*"] }))));
        AssertEx.Equal("more.e,more.f", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { SkipStages = ["fast"] }))));
        AssertEx.Equal("fast.a", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Stages = ["fast"], ExcludeCases = ["fast.b"] }))));
        AssertEx.Equal("fast.a,more.e", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Cases = ["fast.a", "more.e"] }))));
        AssertEx.Equal("slow.d", string.Join(",", Ids(TestSelector.Select(plan, new TestSelectionRequest { Stages = ["slow"], Cases = ["slow.d"] }))));
    }

    private static void SelectionErrors()
    {
        using var workspace = new TempWorkspace();
        TestPlan plan = SelectionPlan(workspace);
        var unknown = AssertEx.Throws<SelectionException>(() => TestSelector.Select(plan, new TestSelectionRequest { Stages = ["nope"] }));
        AssertEx.Contains("Unknown stage 'nope'", unknown.Message);
        var empty = AssertEx.Throws<SelectionException>(() => TestSelector.Select(plan, new TestSelectionRequest { Tags = ["no-such-tag"] }));
        AssertEx.Contains("No test cases matched", empty.Message);
        AssertEx.Contains("No test cases matched", AssertEx.Throws<SelectionException>(() => TestSelector.Select(plan, new TestSelectionRequest { Stages = ["fast"], SkipStages = ["fast"] })).Message);
    }

    private static (TestPlan Plan, TestExecutionContext Context) TemplateFixture(TempWorkspace workspace, string variables, IReadOnlyDictionary<string, string>? overrides = null)
    {
        string toml = "[variables]\n" + variables + "\n[[cases]]\nid = \"probe\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        string runDirectory = workspace.PathOf("artifacts/run-one");
        var context = new TestExecutionContext(plan, plan.Stages[0], plan.Cases[0], "run-one", runDirectory, Path.Combine(runDirectory, "cases", "probe"), overrides);
        return (plan, context);
    }

    private static void TemplateBasics()
    {
        using var workspace = new TempWorkspace();
        string envName = "AUTOTEST_TEMPLATE_TEST";
        string? previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, "from-environment");
        try
        {
            var (_, context) = TemplateFixture(workspace, """
                name = "world"
                nested = { greeting = "hello {{ name }}" }
                joined = "{{ nested.greeting }}!"
                from_env = "{{ env.AUTOTEST_TEMPLATE_TEST }}"
                rooted = "{{ configDir }}/data"
                """, new Dictionary<string, string> { ["name"] = "override" });
            AssertEx.Equal("hello override!", context.Render("{{ joined }}"), "nested variable and override");
            AssertEx.Equal("from-environment", context.Render("{{ from_env }}"));
            AssertEx.Equal(workspace.Root.Replace('\\', '/') + "/data", context.Render("{{ rooted }}").Replace('\\', '/'));
            AssertEx.Equal("probe", context.Render("{{ caseId }}"));
            AssertEx.Equal("default", context.Render("{{ stageId }}"));
            AssertEx.Equal("run-one", context.Render("{{ runId }}"));
            AssertEx.Equal("Default", context.Render("{{ stageTitle }}"));
            AssertEx.Equal(workspace.Root, context.Render("{{ configDir }}"));
            AssertEx.Equal("no placeholders", context.Render("no placeholders"));
            AssertEx.Equal("override", context.Render("{{ name }}"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    private static void TemplateStepData()
    {
        using var workspace = new TempWorkspace();
        var (_, context) = TemplateFixture(workspace, """
            name = "world"
            items = ["zero", "one"]
            """, new Dictionary<string, string> { ["answer"] = "42" });
        context.RegisterStepData("one", new Dictionary<string, object?> { ["stdout"] = "hello", ["nested"] = new Dictionary<string, object?> { ["count"] = 3L } });
        AssertEx.Equal("hello", context.Render("{{ steps.one.stdout }}"));
        AssertEx.Equal("hello", context.Render("{{ steps.ONE.stdout }}"), "step id lookup is case-insensitive");
        AssertEx.Equal("3", context.Render("{{ steps.one.nested.count }}"));
        AssertEx.Equal("one", context.Render("{{ items.1 }}"));
        AssertEx.Equal("42", context.Render("{{ answer }}"));
        context.BeginAttempt();
        AssertEx.Throws<TemplateException>(() => context.Render("{{ steps.one.stdout }}"));
    }

    private static void TemplateErrors()
    {
        using var workspace = new TempWorkspace();
        var (_, missing) = TemplateFixture(workspace, "known = \"yes\"\nnested = { a = 1 }\n");
        AssertEx.Contains("Unknown variable", AssertEx.Throws<TemplateException>(() => missing.Render("{{ absent }}")).Message);
        AssertEx.Contains("not a scalar", AssertEx.Throws<TemplateException>(() => missing.Render("{{ nested }}")).Message);

        var (_, cycle) = TemplateFixture(workspace, "a = \"{{ b }}\"\nb = \"{{ a }}\"\n");
        var cycleError = AssertEx.Throws<TemplateException>(() => cycle.Render("{{ a }}"));
        AssertEx.Contains("cycle", cycleError.Message);
        AssertEx.Contains("a -> b -> a", cycleError.Message);

        string envName = "AUTOTEST_TEMPLATE_ABSENT_9F12";
        Environment.SetEnvironmentVariable(envName, null);
        var (_, env) = TemplateFixture(workspace, "x = \"{{ env.AUTOTEST_TEMPLATE_ABSENT_9F12 }}\"\n");
        AssertEx.Contains("is not set", AssertEx.Throws<TemplateException>(() => env.Render("{{ x }}")).Message);
    }

    private static void PathResolution()
    {
        using var workspace = new TempWorkspace();
        var (_, context) = TemplateFixture(workspace, "known = \"yes\"\n");
        AssertEx.Equal(Path.Combine(workspace.Root, "data", "file.txt"), context.ResolvePath("data/file.txt"));
        string absolute = Path.Combine(Path.GetTempPath(), "autotest-absolute.txt");
        AssertEx.Equal(Path.GetFullPath(absolute), context.ResolvePath(absolute));
        AssertEx.Throws<TemplateException>(() => context.ResolvePath("   "));
    }
}
