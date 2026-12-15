using System.Security.Cryptography;

namespace BuildTool;

internal sealed record ManifestFileEntry(string Path, long Bytes, string Sha256)
{
	public static ManifestFileEntry Read(string root, string file)
	{
		using var stream = File.OpenRead(file);
		string relative = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
		return new ManifestFileEntry(relative, stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream)));
	}
}
