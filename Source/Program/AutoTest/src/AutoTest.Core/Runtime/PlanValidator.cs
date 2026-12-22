using AutoTest.Core.Abstractions;
using AutoTest.Core.Extensions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>Static checks that need the loaded handler/reporter registries.</summary>
public static class PlanValidator
{
    public static void Validate(TestPlan plan, ExtensionRegistry registry)
    {
        var problems = new List<string>();
        foreach (TestCaseDefinition testCase in plan.Cases)
        {
            foreach (StepDefinition step in testCase.Steps)
            {
                if (registry.FindHandler(step.Kind) is null)
                    problems.Add($"Case '{testCase.Id}' step '{step.Id}' uses unregistered kind '{step.Kind}'.");
            }
        }
        foreach (string reporter in plan.Settings.Reporters)
        {
            if (!registry.HasReporter(reporter))
                problems.Add($"settings.reporters names unregistered report writer '{reporter}'.");
        }
        if (problems.Count > 0)
            throw new ConfigurationException(string.Join(Environment.NewLine, problems));
    }
}
