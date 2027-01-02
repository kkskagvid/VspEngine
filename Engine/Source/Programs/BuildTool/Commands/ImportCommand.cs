using VspEngine.Assets;

namespace BuildTool;

internal sealed class ImportCommand : IBuildCommand
{
	public string Name => "import";

	public void Execute(BuildContext context)
	{
		context.Log.WriteLine($"BuildTool importing {context.Assets}");
		if (context.Options.SceneStdin || context.Options.MetadataStdin || File.Exists(context.Assets))
		{
			ImportFile(context);
			return;
		}
		var result = SourceImporter.Import(context.Assets, context.Options.DryRun,
			context.Options.Verbose ? context.Log.WriteLine : null);
		if (!result.Success) throw new IOException(result.ErrorText);
		context.Log.WriteLine($"Import finished. {result.Created} created, {result.Updated} updated, {result.Unchanged} unchanged.");
	}

	private static void ImportFile(BuildContext context)
	{
		var options = context.Options;
		string source = options.Assets ?? throw new ArgumentException("Specify --assets FILE.");
		if (options.SceneStdin && options.MetadataStdin) throw new ArgumentException("Choose one stdin format.");
		bool packaged = options.SceneStdin && source.EndsWith(MetaDocument.FileExtension, StringComparison.OrdinalIgnoreCase);
		if (!packaged && source.EndsWith(MetaDocument.FileExtension, StringComparison.OrdinalIgnoreCase))
			throw new InvalidDataException("Import the source file, not its .uassets sidecar.");
		string path = packaged ? source : source + MetaDocument.FileExtension;
		var previous = File.Exists(path) ? UAssets.Load(path) : null;
		var meta = MetaDocument.CreateFor(packaged ? source + ".assets" : source);
		using var input = new StreamReader(Console.OpenStandardInput(), UAssets.Utf8);
		string? metadata = options.MetadataStdin ? input.ReadToEnd() : previous?.Metadata;
		if (metadata != null && !MetaReader.TryParse(metadata, path, out meta, out var error))
			throw new InvalidDataException(error);
		if (!meta.HasIdentity || previous != null && Guid.Parse(meta.AssetGuid) != previous.AssetId)
			throw new InvalidDataException("Asset ID mismatch.");
		if (options.SceneStdin && meta.AssetType != "Scene") throw new InvalidDataException("Expected a scene.");
		var asset = options.SceneStdin ? UAssetsWriter.Scene(meta, input.ReadToEnd()) : UAssetsWriter.Import(meta, source);
		if (previous != null && !options.MetadataStdin) asset = asset with { Dependencies = previous.Dependencies };
		if (!options.DryRun)
		{
			if (options.SceneStdin && !packaged) UAssets.WriteAtomic(source, asset.Data.Span.ToArray());
			UAssets.Save(path, asset);
		}
		context.Log.WriteLine($"Import finished. {path}");
	}
}
