using System.Reflection;

namespace AutoTest.Tests;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--child-", StringComparison.Ordinal))
            return await ChildMode.RunAsync(args);

        string? filter = args.Length > 0 ? args[0] : null;
        TestEntry[] tests = TestCatalog.All().Where(test => filter is null || test.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (tests.Length == 0)
        {
            Console.Error.WriteLine($"No tests match the filter '{filter}'.");
            return 2;
        }

        int failed = 0;
        var started = System.Diagnostics.Stopwatch.StartNew();
        foreach (TestEntry test in tests)
        {
            try
            {
                await test.Body();
                Console.WriteLine($"[PASS] {test.Name}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.WriteLine($"[FAIL] {test.Name}: {exception.GetType().Name}: {exception.Message}");
                Console.WriteLine(exception.StackTrace);
            }
        }
        started.Stop();
        Console.WriteLine();
        Console.WriteLine($"AutoTest.Tests: {tests.Length - failed}/{tests.Length} passed in {started.Elapsed.TotalSeconds:0.00}s");
        return failed == 0 ? 0 : 1;
    }
}

internal sealed record TestEntry(string Name, Func<Task> Body)
{
    public TestEntry(string name, Action body) : this(name, () => { body(); return Task.CompletedTask; }) { }
}
