using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>Everything a step handler receives for one attempt.</summary>
public sealed class StepInvocation
{
    public StepInvocation(TestCaseDefinition testCase, StepDefinition definition, TestExecutionContext context)
    {
        TestCase = testCase;
        Definition = definition;
        Context = context;
        Options = new StepOptions(definition.Options, context);
    }

    public TestCaseDefinition TestCase { get; }
    public StepDefinition Definition { get; }
    public TestExecutionContext Context { get; }
    public StepOptions Options { get; }
    public string StepId => Definition.Id;
    public string DisplayName => Definition.Name;
    public string CaseArtifactDirectory => Context.CaseArtifactDirectory;

    public string Render(string template) => Context.Render(template);
    public string ResolvePath(string path) => Context.ResolvePath(path);
}
