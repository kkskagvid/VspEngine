namespace AutoTest.Tests;

internal static class TestCatalog
{
    public static IEnumerable<TestEntry> All()
    {
        foreach (TestEntry test in TomlTests.All()) yield return test;
        foreach (TestEntry test in PlanLoaderTests.All()) yield return test;
        foreach (TestEntry test in SelectionAndTemplateTests.All()) yield return test;
        foreach (TestEntry test in StepHandlerTests.All()) yield return test;
        foreach (TestEntry test in MigrationHandlerTests.All()) yield return test;
        foreach (TestEntry test in BackgroundProcessTests.All()) yield return test;
        foreach (TestEntry test in RunnerTests.All()) yield return test;
        foreach (TestEntry test in PluginTests.All()) yield return test;
        foreach (TestEntry test in LauncherTests.All()) yield return test;
        foreach (TestEntry test in CliAllTests.All()) yield return test;
        foreach (TestEntry test in VspChecksTests.All()) yield return test;
    }
}
