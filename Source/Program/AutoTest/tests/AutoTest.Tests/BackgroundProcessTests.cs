using System.Diagnostics;
using AutoTest.Core.Model;

namespace AutoTest.Tests;

internal static class BackgroundProcessTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("start_process and wait_process drive a background child and save its output", StartWaitSuccess);
        yield return new("start_process applies its environment map and working directory", StartProcessContext);
        yield return new("wait_process reports a wrong exit code and failed output expectations", WaitProcessFailures);
        yield return new("wait_process without a session, duplicate sessions and an unknown stop are handled", BackgroundErrors);
        yield return new("stop_process kills a running child and case cleanup kills a leftover process", StopAndCleanup);
    }

    private const string Settings = "[settings]\nreporters = []\n";

    private static async Task StartWaitSuccess()
    {
        using var workspace = new TempWorkspace();
        string start = "id = \"start\"\nuses = \"start_process\"\nsession = \"echo\"\n" + TestSupport.ChildArgs("--child-echo", "background", "worker");
        string toml = Settings
            + "[[cases]]\nid = \"bg\"\n"
            + "[[cases.steps]]\n" + start + "\n"
            + "[[cases.steps]]\nid = \"wait\"\nuses = \"wait_process\"\nsession = \"echo\"\nexpected_exit_codes = [0]\nstdout = { contains = [\"echo:background|worker\"], matches = [\"^echo:\"] }\nstderr = { contains = [\"stderr:child\"] }\n"
            + "[[cases.steps]]\nid = \"stop\"\nuses = \"stop_process\"\nsession = \"echo\"\n";
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(3, steps.Length);
        AssertEx.Equal("echo", steps[0].Data["id"]);
        AssertEx.True(Convert.ToInt32(steps[0].Data["pid"]) > 0, "start_process captured a real pid");
        AssertEx.True(steps[1].Passed, "wait_process passed");
        AssertEx.Equal("echo", steps[1].Data["id"]);
        AssertEx.Equal(0, Convert.ToInt32(steps[1].Data["exit_code"]));
        AssertEx.Equal("echo:background|worker", ((string)steps[1].Data["stdout"]!).Trim());
        AssertEx.Equal("stderr:child", ((string)steps[1].Data["stderr"]!).Trim());
        AssertEx.Equal(4, steps[1].Checks.Count, "exit code, two stdout and one stderr checks");
        string stdoutFile = (string)steps[1].Data["stdout_file"]!;
        string stderrFile = (string)steps[1].Data["stderr_file"]!;
        AssertEx.True(File.Exists(stdoutFile), "the stdout artifact exists");
        AssertEx.True(File.Exists(stderrFile), "the stderr artifact exists");
        AssertEx.Equal((string)steps[1].Data["stdout"]!, File.ReadAllText(stdoutFile));
        AssertEx.Equal(Path.GetDirectoryName(stdoutFile), observation.Result.Cases[0].ArtifactDirectory, "the artifacts live in the case directory");
        AssertEx.True(steps[2].Passed, "stop_process tolerates an already exited session");
        AssertEx.Equal("echo", steps[2].Data["id"]);
    }

    private static async Task StartProcessContext()
    {
        using var workspace = new TempWorkspace();
        string work = workspace.PathOf("work");
        Directory.CreateDirectory(work);
        string envStart = "id = \"env\"\nuses = \"start_process\"\nsession = \"env-session\"\n" + TestSupport.ChildArgs("--child-env", "AUTOTEST_BG_VALUE") + "\nenv = { AUTOTEST_BG_VALUE = \"from-plan\" }\n";
        string cwdStart = "id = \"cwd\"\nuses = \"start_process\"\nsession = \"cwd-session\"\nworking_directory = \"work\"\n" + TestSupport.ChildArgs("--child-cwd");
        string toml = Settings
            + "[[cases]]\nid = \"env-case\"\n[[cases.steps]]\n" + envStart
            + "[[cases.steps]]\nid = \"env-wait\"\nuses = \"wait_process\"\nsession = \"env-session\"\nstdout = { contains = [\"AUTOTEST_BG_VALUE=from-plan\"] }\n"
            + "[[cases]]\nid = \"cwd-case\"\n[[cases.steps]]\n" + cwdStart + "\n"
            + "[[cases.steps]]\nid = \"cwd-wait\"\nuses = \"wait_process\"\nsession = \"cwd-session\"\nstdout = { contains = [" + TestSupport.Q(work) + "] }\n";
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] envSteps = observation.Result.Cases.Single(testCase => testCase.CaseId == "env-case").Steps.ToArray();
        AssertEx.Equal("AUTOTEST_BG_VALUE=from-plan", ((string)envSteps[1].Data["stdout"]!).Trim());
        StepResult[] cwdSteps = observation.Result.Cases.Single(testCase => testCase.CaseId == "cwd-case").Steps.ToArray();
        AssertEx.Equal(Path.GetFullPath(work), ((string)cwdSteps[1].Data["stdout"]!).Trim(), "the child ran in the configured working directory");
    }

    private static async Task WaitProcessFailures()
    {
        using var workspace = new TempWorkspace();
        string start = "id = \"start\"\nuses = \"start_process\"\nsession = \"exit7\"\n" + TestSupport.ChildArgs("--child-exit", "7");
        string toml = Settings
            + "[[cases]]\nid = \"fail\"\n[[cases.steps]]\n" + start + "\n"
            + "[[cases.steps]]\nid = \"wait\"\nuses = \"wait_process\"\nsession = \"exit7\"\nexpected_exit_codes = [0]\nstdout = { contains = [\"missing line\"] }\n";
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = observation.Result.Cases[0].Steps[1];
        AssertEx.Equal(TestStatus.Failed, observation.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Assertion, step.FailureKind);
        AssertEx.Equal(7, Convert.ToInt32(step.Data["exit_code"]));
        AssertEx.Equal("exiting:7", ((string)step.Data["stdout"]!).Trim());
        AssertEx.Equal(2, step.FailedChecks.Count(), "the exit code and the stdout expectation both failed");
        AssertEx.Equal("exit code is one of [0]", step.FailedChecks.ElementAt(0).Name);
        AssertEx.Contains("Process exited with code 7", step.FailedChecks.ElementAt(0).Message!);
        AssertEx.Contains("Expected substring was not found", step.FailedChecks.ElementAt(1).Message!);
        AssertEx.True(File.Exists((string)step.Data["stdout_file"]!), "the stdout artifact is still saved when wait_process fails");
    }

    private static async Task BackgroundErrors()
    {
        using var workspace = new TempWorkspace();
        var noSession = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, Settings + "[[cases]]\nid = \"none\"\n[[cases.steps]]\nid = \"wait\"\nuses = \"wait_process\"\n", "none.toml"), reports: false);
        AssertEx.Equal(1, noSession.Result.ExitCode);
        AssertEx.Equal(TestStatus.Error, noSession.Result.Cases[0].Status);
        AssertEx.Contains("was not started in this attempt", TestSupport.OnlyStep(noSession).Error!);

        string start = "id = \"first\"\nuses = \"start_process\"\nsession = \"same\"\n" + TestSupport.ChildArgs("--child-sleep", "30000");
        string duplicateToml = Settings
            + "[[cases]]\nid = \"dupe\"\n[[cases.steps]]\n" + start + "\n"
            + "[[cases.steps]]\nid = \"second\"\nuses = \"start_process\"\nsession = \"same\"\n" + TestSupport.ChildArgs("--child-sleep", "30000") + "\ncontinue_on_error = true\n";
        var duplicate = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, duplicateToml, "duplicate.toml"), reports: false);
        AssertEx.Equal(1, duplicate.Result.ExitCode, duplicate.ConsoleText);
        StepResult second = duplicate.Result.Cases[0].Steps[1];
        AssertEx.Equal(StepFailureKind.Error, second.FailureKind);
        AssertEx.Contains("already running", second.Error!);

        var ghost = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, Settings + "[[cases]]\nid = \"ghost\"\n[[cases.steps]]\nid = \"stop\"\nuses = \"stop_process\"\nsession = \"ghost\"\n", "ghost.toml"), reports: false);
        AssertEx.Equal(0, ghost.Result.ExitCode, ghost.ConsoleText);
        StepResult ghostStep = TestSupport.OnlyStep(ghost);
        AssertEx.True(ghostStep.Passed, "stop_process on an unknown session is a no-op success");
        AssertEx.Contains("was not started", ghostStep.Summary);
    }

    private static async Task StopAndCleanup()
    {
        using var workspace = new TempWorkspace();
        string stopper = "id = \"start\"\nuses = \"start_process\"\nsession = \"stopper\"\n" + TestSupport.ChildArgs("--child-sleep", "30000");
        string leftover = "id = \"start\"\nuses = \"start_process\"\nsession = \"leftover\"\n" + TestSupport.ChildArgs("--child-sleep", "30000");
        string toml = Settings
            + "[[cases]]\nid = \"stop\"\n[[cases.steps]]\n" + stopper + "\n"
            + "[[cases.steps]]\nid = \"stop\"\nuses = \"stop_process\"\nsession = \"stopper\"\n"
            + "[[cases]]\nid = \"cleanup\"\n[[cases.steps]]\n" + leftover + "\n";
        int[] pids = [];
        try
        {
            var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
            AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
            int stoppedPid = Convert.ToInt32(observation.Result.Cases.Single(testCase => testCase.CaseId == "stop").Steps[0].Data["pid"]);
            int leftoverPid = Convert.ToInt32(observation.Result.Cases.Single(testCase => testCase.CaseId == "cleanup").Steps[0].Data["pid"]);
            pids = [stoppedPid, leftoverPid];
            AssertEx.True(WaitFor(() => !IsProcessAlive(stoppedPid), TimeSpan.FromSeconds(5)), $"stop_process ended pid {stoppedPid}");
            AssertEx.True(WaitFor(() => !IsProcessAlive(leftoverPid), TimeSpan.FromSeconds(5)), $"case cleanup ended pid {leftoverPid}");
        }
        finally
        {
            foreach (int pid in pids) KillQuietly(pid);
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (condition()) return true;
            Thread.Sleep(50);
        }
        return condition();
    }

    private static void KillQuietly(int pid)
    {
        try
        {
            using Process leftover = Process.GetProcessById(pid);
            if (!leftover.HasExited) leftover.Kill(entireProcessTree: true);
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
