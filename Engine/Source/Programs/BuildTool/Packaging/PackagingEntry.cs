namespace BuildTool;

/// <summary>One thing a package ships, and where it lands.</summary>
public sealed class PackagingEntry
{
	public PackagingEntry()
	{
	}

	public PackagingEntry(string source, string destination)
	{
		Source = source;
		Destination = destination;
	}

	/// <summary>The file or directory, relative to the RUN directory (or rooted).</summary>
	public string Source { get; set; } = string.Empty;

	/// <summary>Where it lands inside the package, relative to the package directory.</summary>
	public string Destination { get; set; } = string.Empty;
}
