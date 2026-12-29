#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Globalization;
using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Ported from the numeric half of the removed legacy RunAcceptance.ps1: the fixed-clock capture lines,
/// the lifecycle hook rates and the PlayerController state lines recomputed against the
/// demo's own camera and simulation maths. The log is read as a black box (text only).
/// </summary>
public sealed class GameBehaviourStepHandler : StepHandlerBase
{
    public override string Kind => "vsp_game_behaviour_assert";

    private const string Number = @"-?[0-9]+(?:\.[0-9]+)?";
    private const string StatePattern =
        @"Player simulation at \((" + Number + @"), (" + Number + @"), (" + Number + @")\) " +
        @"velocity \((" + Number + @"), (" + Number + @"), (" + Number + @")\) " +
        @"grounded (True|False) spins (counter-clockwise|clockwise) about Y; " +
        @"camera yaw (" + Number + @") pitch (" + Number + @") distance (" + Number + @") " +
        @"at \((" + Number + @"), (" + Number + @"), (" + Number + @")\)";
    private const string LifecyclePattern =
        @"Player lifecycle - frames ([0-9]+), late updates ([0-9]+), " +
        @"physics steps ([0-9]+) at (" + Number + @") s each";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "fixed_step_ms");
        string path = options.ResolvePath(options.GetString("path"));
        double fixedStepMs = options.GetDouble("fixed_step_ms", 16.6667);
        if (!File.Exists(path))
            return Task.FromResult(StepOutcome.Failure("Log file not found.", [new CheckResult("log file exists", false, path)]));
        string text = File.ReadAllText(path);

        var checks = new List<CheckResult>();

        // ---- the engine clock (capture diagnostics) ----
        MatchCollection clockLines = Regex.Matches(text, @"Capture at frame (\d+): .* elapsed=(\d+) ms");
        checks.Add(new CheckResult("the engine clock reported its elapsed time per capture", clockLines.Count >= 6,
            clockLines.Count >= 6 ? null : "Only " + clockLines.Count + " capture line(s) carried elapsed time."));
        var clockProblems = new List<string>();
        foreach (Match line in clockLines)
        {
            int frameIndex = int.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture);
            int elapsed = int.Parse(line.Groups[2].Value, CultureInfo.InvariantCulture);
            double expected = (frameIndex + 1) * fixedStepMs;
            if (Math.Abs(elapsed - expected) > 2.0)
                clockProblems.Add("frame " + frameIndex + " reported " + elapsed + " ms instead of " + Math.Round(expected) + " ms");
        }
        checks.Add(new CheckResult("the engine clock's elapsed time matches the frame count", clockProblems.Count == 0,
            clockProblems.Count == 0 ? null : string.Join("; ", clockProblems.Take(3))));

        // ---- lifecycle hook rates ----
        MatchCollection lifecycleLines = Regex.Matches(text, LifecyclePattern);
        checks.Add(new CheckResult("the demo reported its lifecycle hook rates", lifecycleLines.Count >= 6,
            lifecycleLines.Count >= 6 ? null : "Only " + lifecycleLines.Count + " lifecycle line(s)."));
        if (lifecycleLines.Count >= 6)
        {
            Match lastLifecycle = lifecycleLines[^1];
            double frames = double.Parse(lastLifecycle.Groups[1].Value, CultureInfo.InvariantCulture);
            double lateUpdates = double.Parse(lastLifecycle.Groups[2].Value, CultureInfo.InvariantCulture);
            double physicsSteps = double.Parse(lastLifecycle.Groups[3].Value, CultureInfo.InvariantCulture);
            double fixedStep = double.Parse(lastLifecycle.Groups[4].Value, CultureInfo.InvariantCulture);
            checks.Add(new CheckResult("OnLateUpdate ran once per rendered frame", Math.Abs(lateUpdates - frames) <= 1));
            checks.Add(new CheckResult("OnPhysicsUpdate ran once per fixed physics step", Math.Abs(physicsSteps - frames) <= 2));
            checks.Add(new CheckResult("the fixed physics step is 1/60 s", Math.Abs(fixedStep - 1.0 / 60.0) < 0.0005));
        }

        // ---- what only the demo state lines can say ----
        MatchCollection stateMatches = Regex.Matches(text, StatePattern);
        var states = new List<DemoState>();
        foreach (Match line in stateMatches)
        {
            states.Add(new DemoState
            {
                X = D(line.Groups[1].Value), Y = D(line.Groups[2].Value), Z = D(line.Groups[3].Value),
                VelocityY = D(line.Groups[5].Value),
                Grounded = line.Groups[7].Value == "True",
                Spin = line.Groups[8].Value,
                Yaw = D(line.Groups[9].Value), Pitch = D(line.Groups[10].Value), Distance = D(line.Groups[11].Value),
                CameraX = D(line.Groups[12].Value), CameraY = D(line.Groups[13].Value), CameraZ = D(line.Groups[14].Value),
            });
        }
        checks.Add(new CheckResult("the demo reported its state throughout the run", states.Count >= 12,
            states.Count >= 12 ? null : "Only " + states.Count + " state line(s)."));

        if (states.Count >= 12)
        {
            DemoState first = states[0];
            DemoState last = states[^1];
            checks.Add(new CheckResult("the player starts above the ground and falls",
                first.Y > 0 && first.VelocityY < -1.0 && !first.Grounded));
            checks.Add(new CheckResult("the player landed on the ground plate",
                states.Count(state => state.Grounded) >= 3));
            var restingStates = states.Where(state => Math.Abs(state.Y) < 0.05 && Math.Abs(state.VelocityY) < 0.05 && state.Grounded).ToList();
            checks.Add(new CheckResult("the player came to rest on the plate at y = 0.00",
                restingStates.Count >= 4 && Math.Abs(last.Y) < 0.05 && last.Grounded));

            int firstRestIndex = states.FindIndex(state => state.Grounded && Math.Abs(state.Y) < 0.05);
            int reDropIndex = -1;
            if (firstRestIndex >= 0)
                for (int index = firstRestIndex + 1; index < states.Count; index++)
                    if (states[index].Y > 0.9) { reDropIndex = index; break; }
            bool restedAgain = false;
            if (reDropIndex >= 0)
                for (int index = reDropIndex + 1; index < states.Count; index++)
                    if (states[index].Grounded && Math.Abs(states[index].Y) < 0.05) { restedAgain = true; break; }
            checks.Add(new CheckResult("R dropped the player again and it landed a second time",
                firstRestIndex >= 0 && reDropIndex >= 0 && restedAgain));

            checks.Add(new CheckResult("W pushed the player away from the camera (world -Z)",
                states.Any(state => state.Z < -1.5)));
            checks.Add(new CheckResult("D pushed the player to +X", states.Any(state => state.X > 2.0)));
            checks.Add(new CheckResult("A pushed the player back towards the origin",
                last.X < 1.0 && Math.Abs(last.Z) < 1.0));

            checks.Add(new CheckResult("the player opens spinning clockwise about Y", first.Spin == "clockwise"));
            checks.Add(new CheckResult("T flipped the spin to counter-clockwise",
                states.Any(state => state.Spin == "counter-clockwise")));
            checks.Add(new CheckResult("the second T flipped the spin back to clockwise",
                last.Spin == "clockwise" && states.Count(state => state.Spin == "clockwise") >= 2));

            var cameraProblems = new List<string>();
            foreach (DemoState state in states)
            {
                double offsetX = state.CameraX - state.X;
                double offsetY = state.CameraY - state.Y;
                double offsetZ = state.CameraZ - state.Z;
                double spatialDistance = Math.Sqrt(offsetX * offsetX + offsetY * offsetY + offsetZ * offsetZ);
                double heightForPitch = -state.Distance * Math.Sin(state.Pitch * Math.PI / 180.0);
                if (Math.Abs(spatialDistance - state.Distance) > 0.05)
                    cameraProblems.Add("the camera is " + Math.Round(spatialDistance, 3) + " from the player but reports " + state.Distance);
                else if (Math.Abs(offsetY - heightForPitch) > 0.05)
                    cameraProblems.Add("the camera is " + Math.Round(offsetY, 3) + " above the player where pitch " + state.Pitch + " asks for " + Math.Round(heightForPitch, 3));
            }
            checks.Add(new CheckResult("the camera sits exactly where its yaw, pitch and distance put it",
                cameraProblems.Count == 0, cameraProblems.Count == 0 ? null : string.Join("; ", cameraProblems.Take(3))));

            checks.Add(new CheckResult("the camera opens 45 degrees above the player",
                Math.Abs(first.Pitch + 45.0) < 0.5));
            bool yawWithinRange = states.All(state => state.Yaw >= -180.0 && state.Yaw <= 180.0);
            bool yawPastHalfTurn = states.Any(state => state.Yaw < -100.0);
            checks.Add(new CheckResult("the yaw covers a full turn and wraps instead of growing",
                yawWithinRange && yawPastHalfTurn && states.Any(state => state.Yaw > 40.0)));
            checks.Add(new CheckResult("the pitch reaches its 89-degree stop looking down",
                states.Any(state => Math.Abs(state.Pitch + 89.0) < 0.5)));
            checks.Add(new CheckResult("the pitch reaches its 89-degree stop looking up",
                states.Any(state => Math.Abs(state.Pitch - 89.0) < 0.5)));
            checks.Add(new CheckResult("a horizontal mouse move leaves the pitch alone",
                states.Count(state => Math.Abs(state.Yaw - 45.0) < 1.0 && Math.Abs(state.Pitch + 45.0) < 0.5) >= 2));
            var tiltedOnlyStates = states.Where(state => Math.Abs(state.Pitch - 89.0) < 0.5).ToList();
            checks.Add(new CheckResult("a vertical mouse move leaves the yaw alone",
                tiltedOnlyStates.Count >= 1 && tiltedOnlyStates.All(state => Math.Abs(state.Yaw + 135.0) <= 1.0)));
            var lookingUpStates = states.Where(state => state.Pitch > 5.0 && state.Pitch < 15.0).ToList();
            checks.Add(new CheckResult("the camera was pulled in by the ground it looked through",
                lookingUpStates.Count >= 1 && lookingUpStates.All(state => state.Distance < 6.4)));
            checks.Add(new CheckResult("the pulled-in camera stayed above the ground plate",
                lookingUpStates.Count >= 1 && lookingUpStates.All(state => state.CameraY > -0.5)));
        }

        return Task.FromResult(FromChecks(checks.Count + " game behaviour check(s) passed.", checks,
            new Dictionary<string, object?>
            {
                ["path"] = path, ["state_lines"] = states.Count, ["lifecycle_lines"] = lifecycleLines.Count,
                ["capture_lines"] = clockLines.Count,
            }));
    }

    private static double D(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    private sealed class DemoState
    {
        public double X, Y, Z, VelocityY, Yaw, Pitch, Distance, CameraX, CameraY, CameraZ;
        public bool Grounded;
        public string Spin = "";
    }
}
