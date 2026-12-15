namespace BuildTool;

internal static class Program
{
	private static int Main(string[] args) =>
		CompositionRoot.Create(new ProcessRunner(), Console.Out, Console.Error).Run(args);
}
