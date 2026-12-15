namespace BuildTool;

internal sealed class CommandRegistry(IEnumerable<IBuildCommand> commands)
{
	private readonly Dictionary<string, IBuildCommand> byName = commands.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

	public IBuildCommand Resolve(string name) => byName.TryGetValue(name, out var command)
		? command : throw new ArgumentException($"Unknown command '{name}'.");
}
