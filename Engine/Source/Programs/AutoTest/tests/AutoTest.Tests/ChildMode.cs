namespace AutoTest.Tests;

/// <summary>Small subprocess entry points used by process-handler tests; no shell or external tool is required.</summary>
internal static class ChildMode
{
    public static async Task<int> RunAsync(string[] args)
    {
        switch (args[0])
        {
            case "--child-echo":
                Console.WriteLine("echo:" + string.Join("|", args.Skip(1)));
                Console.Error.WriteLine("stderr:child");
                return 0;
            case "--child-exit":
                int exitCode = int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
                Console.WriteLine($"exiting:{exitCode}");
                return exitCode;
            case "--child-env":
                Console.WriteLine($"{args[1]}={Environment.GetEnvironmentVariable(args[1]) ?? "<unset>"}");
                return 0;
            case "--child-cat":
                string input = await Console.In.ReadToEndAsync();
                Console.Write("cat:" + input);
                return 0;
            case "--child-cwd":
                Console.WriteLine(Directory.GetCurrentDirectory());
                return 0;
            case "--child-sleep":
                await Task.Delay(int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture));
                Console.WriteLine("awake");
                return 0;
            case "--child-flush":
                Console.Error.WriteLine("stderr-before-out");
                Console.WriteLine("flushed-out");
                Console.Error.Flush();
                Console.Out.Flush();
                return 0;
            case "--child-bytes":
                byte[] payload = Convert.FromHexString(args[1]);
                using (Stream stdout = Console.OpenStandardOutput())
                {
                    stdout.Write(payload, 0, payload.Length);
                    stdout.Flush();
                }
                return 0;
            case "--child-hold":
                // Used by the grandchild-cleanup test: record this pid, hold an exclusive file lock, then sleep.
                File.WriteAllText(args[1], Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                using (var held = new FileStream(args[2], FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    await Task.Delay(int.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture));
                }
                return 0;
            default:
                Console.Error.WriteLine("unknown child mode");
                return 99;
        }
    }
}
