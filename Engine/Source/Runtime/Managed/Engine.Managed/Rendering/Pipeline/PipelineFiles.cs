using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VspEngine.Rendering;

/// <summary>The selection is a single asset stem. Edits take effect at the next frame boundary.</summary>
public static class PipelineFiles
{
	private static string? directoryPath;
	public static string DirectoryPath
	{
		get => directoryPath ??= Path.Combine(Application.ExecutableDirectory, "Assets", "Rendering");
		set => directoryPath = Path.GetFullPath(value);
	}
	internal static string Selection => Path.Combine(DirectoryPath, "Active.txt");

	internal static bool ValidName(string name) => name.Length > 0 &&
		name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.')
		&& !name.StartsWith('.') && !name.EndsWith('.');

	public static IEnumerable<string> Available() => Directory.Exists(DirectoryPath)
		? Directory.EnumerateFiles(DirectoryPath, "*.yaml").Select(p => Path.GetFileNameWithoutExtension(p))
			.Where(ValidName).OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
		: Array.Empty<string>();

	public static string AssetPath(string name)
	{
		if (!ValidName(name)) throw new InvalidDataException($"Invalid pipeline name '{name}'.");
		return Path.Combine(DirectoryPath, name + ".yaml");
	}

	public static void Select(string name)
	{
		RenderPipelineAsset.Parse(name, File.ReadAllText(AssetPath(name)));
		string temporary = Selection + "." + Guid.NewGuid().ToString("N");
		try
		{
			File.WriteAllText(temporary, name + Environment.NewLine);
			File.Move(temporary, Selection, true);
		}
		finally { File.Delete(temporary); }
	}
}
