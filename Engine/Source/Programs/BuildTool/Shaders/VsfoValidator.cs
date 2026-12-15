namespace BuildTool;

internal sealed class VsfoValidator : IShaderValidator
{
	private const uint Magic = 0x4F465356;

	public void Validate(string sourceFile, string outputDirectory)
	{
		string container = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(sourceFile) + ".vsfo");
		using var reader = new BinaryReader(File.OpenRead(container));
		if (reader.BaseStream.Length <= sizeof(uint) || reader.ReadUInt32() != Magic)
			throw new InvalidDataException($"HLSLCC produced an invalid VSFO container for '{sourceFile}'.");
	}
}
