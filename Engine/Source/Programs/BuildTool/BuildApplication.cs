namespace BuildTool;

internal sealed class BuildApplication(CommandRegistry commands, TextWriter output, TextWriter errors)
{
	public int Run(string[] args)
	{
		try
		{
			if (args.Any(a => a is "--help" or "-h" or "/?"))
			{
				output.WriteLine(CommandLineParser.Usage);
				return 0;
			}

			var options = CommandLineParser.Parse(args);
			var command = commands.Resolve(options.Command);
			output.WriteLine($"BuildTool [{Environment.ProcessId}] {command.Name} ({options.Configuration})");
			command.Execute(BuildContextResolver.Resolve(options, output));
			return 0;
		}
		catch (ArgumentException error)
		{
			errors.WriteLine($"{error.Message}\n{CommandLineParser.Usage}");
			return 2;
		}
		catch (Exception error)
		{
			errors.WriteLine($"BuildTool failed. {error.Message}");
			return 1;
		}
	}
}
