namespace BuildTool;

internal sealed class ShaderPublisher
{
	public void Publish(string source, string scratch, string output)
	{
		Directory.CreateDirectory(output);
		if (!PathUtilities.IsSamePath(source, output))
		{
			foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
			{
				string extension = Path.GetExtension(file);
				if (!extension.Equals(".vsf", StringComparison.OrdinalIgnoreCase) &&
					!extension.Equals(".hlsl", StringComparison.OrdinalIgnoreCase)) continue;
				string destination = Path.Combine(output, Path.GetRelativePath(source, file));
				Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
				File.Copy(file, destination, true);
			}
		}

		foreach (string file in Directory.EnumerateFiles(scratch))
			File.Move(file, Path.Combine(output, Path.GetFileName(file)), true);
	}
}
