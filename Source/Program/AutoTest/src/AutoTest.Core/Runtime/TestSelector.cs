using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>
/// Resolves optional stages and test filters. Order is always plan order. Explicitly naming a disabled
/// stage or case opts it in; disabled items are otherwise left out.
/// </summary>
public static class TestSelector
{
    public static SelectedPlan Select(TestPlan plan, TestSelectionRequest? request = null)
    {
        request ??= new TestSelectionRequest();
        var stageById = plan.Stages.ToDictionary(stage => stage.Id, StringComparer.OrdinalIgnoreCase);
        foreach (string stageId in request.Stages.Concat(request.SkipStages))
        {
            if (!stageById.ContainsKey(stageId))
                throw new SelectionException($"Unknown stage '{stageId}'. Declared stages: {string.Join(", ", plan.Stages.Select(stage => stage.Id))}.");
        }

        foreach (string pattern in request.Cases.Concat(request.ExcludeCases)) ValidateGlob(pattern);

        var requestedStages = new HashSet<string>(request.Stages, StringComparer.OrdinalIgnoreCase);
        var skippedStages = new HashSet<string>(request.SkipStages, StringComparer.OrdinalIgnoreCase);
        var requiredTags = new HashSet<string>(request.Tags, StringComparer.OrdinalIgnoreCase);
        var skippedTags = new HashSet<string>(request.ExcludeTags, StringComparer.OrdinalIgnoreCase);
        var selectedCases = new List<SelectedTestCase>();

        foreach (TestCaseDefinition testCase in plan.Cases)
        {
            StageDefinition stage = stageById[testCase.StageId];
            if (skippedStages.Contains(stage.Id)) continue;
            bool stageExplicit = requestedStages.Contains(stage.Id);
            if (request.Stages.Count > 0 && !stageExplicit) continue;

            bool caseExplicit = request.Cases.Count > 0 && request.Cases.Any(pattern => MatchesCase(pattern, testCase));
            if (request.Cases.Count > 0 && !caseExplicit) continue;
            if (!stage.Enabled && !stageExplicit && !caseExplicit) continue;
            if (!testCase.Enabled && !caseExplicit) continue;
            if (requiredTags.Any(tag => !testCase.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))) continue;
            if (testCase.Tags.Any(tag => skippedTags.Contains(tag))) continue;
            if (request.ExcludeCases.Any(pattern => MatchesCase(pattern, testCase))) continue;

            selectedCases.Add(new SelectedTestCase(stage, testCase));
        }

        StageDefinition[] selectedStages = plan.Stages
            .Where(stage => selectedCases.Any(selected => string.Equals(selected.Stage.Id, stage.Id, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (selectedCases.Count == 0)
            throw new SelectionException("No test cases matched the selection. Use 'list' to inspect stages, cases and tags.");
        return new SelectedPlan(selectedStages, selectedCases);
    }

    private static bool MatchesCase(string pattern, TestCaseDefinition testCase)
        => GlobPattern.IsMatch(pattern, testCase.Id)
           || GlobPattern.IsMatch(pattern, $"{testCase.StageId}/{testCase.Id}");

    private static void ValidateGlob(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) throw new SelectionException("A --case/--exclude pattern must not be empty.");
        try
        {
            _ = new System.Text.RegularExpressions.Regex(GlobPattern.ToRegex(pattern), System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }
        catch (ArgumentException exception)
        {
            throw new SelectionException($"Invalid selection pattern '{pattern}': {exception.Message}");
        }
    }
}
