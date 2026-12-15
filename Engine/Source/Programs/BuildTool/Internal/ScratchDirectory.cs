namespace BuildTool;

internal sealed class ScratchDirectory(string parent, string prefix) : IDisposable
{
	public string Location { get; } = Directory.CreateDirectory(
		Path.Combine(parent, $".{prefix}-{Guid.NewGuid():N}")).FullName;

	public void Dispose()
	{
		if (Directory.Exists(Location)) Directory.Delete(Location, recursive: true);
	}
}
