namespace BuildTool;

internal static class PackagePublisher
{
	public static void Publish(string scratch, string output, Action<string>? log)
	{
		PackageLayout.CheckReplaceable(output);
		string backup = output + ".previous-" + Guid.NewGuid().ToString("N");
		bool previous = Directory.Exists(output);
		if (previous) Directory.Move(output, backup);
		try
		{
			Directory.Move(scratch, output);
		}
		catch
		{
			if (previous) Directory.Move(backup, output);
			throw;
		}

		if (!previous) return;
		try
		{
			Directory.Delete(backup, recursive: true);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			log?.Invoke($"Packager: could not remove previous package '{backup}'. {error.Message}");
		}
	}
}
