namespace AutoTest.Core.Model;

/// <summary>Immutable definition of one configurable test plan.</summary>
public sealed record TestPlan(
    string Name,
    string Description,
    string ConfigPath,
    string ConfigDirectory,
    PlanSettings Settings,
    IReadOnlyDictionary<string, object?> Variables,
    IReadOnlyList<StageDefinition> Stages,
    IReadOnlyList<TestCaseDefinition> Cases);

/// <summary>Plan-wide settings. Durations are validated while loading.</summary>
public sealed record PlanSettings
{
    public string ArtifactsDirectory { get; init; } = "artifacts";
    public bool FailFast { get; init; }
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromSeconds(60);
    public int DefaultRetries { get; init; }
    public IReadOnlyList<string> Plugins { get; init; } = [];
    public IReadOnlyList<string> Reporters { get; init; } = ["json", "junit", "markdown"];
}

/// <summary>A selectable group of test cases (a test phase).</summary>
public sealed record StageDefinition(
    string Id,
    string Title,
    string Description,
    bool Enabled);

/// <summary>One test case: an ordered, composable sequence of steps.</summary>
public sealed record TestCaseDefinition(
    string Id,
    string StageId,
    string Title,
    string Description,
    bool Enabled,
    IReadOnlyList<string> Tags,
    TimeSpan Timeout,
    int Retries,
    IReadOnlyList<StepDefinition> Steps);

/// <summary>One configured step. <see cref="Options"/> belongs to its handler.</summary>
public sealed record StepDefinition(
    string Id,
    string Name,
    string Kind,
    TimeSpan? Timeout,
    int? Retries,
    bool ContinueOnError,
    IReadOnlyDictionary<string, object?> Options);

/// <summary>Selection criteria supplied by the CLI or an embedding application.</summary>
public sealed record TestSelectionRequest
{
    public IReadOnlyList<string> Stages { get; init; } = [];
    public IReadOnlyList<string> SkipStages { get; init; } = [];
    public IReadOnlyList<string> Cases { get; init; } = [];
    public IReadOnlyList<string> ExcludeCases { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> ExcludeTags { get; init; } = [];
}

/// <summary>An ordered selection. A test case always belongs to one stage.</summary>
public sealed record SelectedPlan(
    IReadOnlyList<StageDefinition> Stages,
    IReadOnlyList<SelectedTestCase> Cases);

public sealed record SelectedTestCase(StageDefinition Stage, TestCaseDefinition Case);
