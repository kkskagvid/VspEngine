using System;
using System.IO;

namespace VspEngine.Rendering;

/// <summary>Project-configured 3D renderer. Replace a complete graph only between frames.</summary>
public sealed class BuiltinRenderPipeline : RenderPipeline
{
	private readonly SceneMeshes meshes = new();
	private CompiledPipeline? current;
	private long nextCheck;
	private string? lastSelection;
	private string? lastDirectory;
	private DateTime lastWrite;
	private DateTime selectionWrite;
	private string? lastError;
	public bool IsReady => current != null;
	public string ActiveName => current?.Asset.Name ?? "Default";
	public override Camera? Camera => VspEngine.Camera.GetMainCamera();
	public override PostProcessStack? PostProcess => current?.Effects;
	public override bool DrawSky => current?.Asset.Sky ?? true;

	public void RequestReload() => nextCheck = 0;

	public override void PrepareFrame()
	{
		long now = Environment.TickCount64;
		if (nextCheck != 0 && now < nextCheck) return;
		bool force = nextCheck == 0 || lastDirectory != PipelineFiles.DirectoryPath;
		lastDirectory = PipelineFiles.DirectoryPath;
		nextCheck = now + 250;
		try
		{
			var selection = PipelineFiles.Selection;
			var stamp = File.GetLastWriteTimeUtc(selection);
			string name = !force && stamp == selectionWrite && lastSelection != null
				? lastSelection : File.Exists(selection) ? File.ReadAllText(selection).Trim() : "Default";
			string path = PipelineFiles.AssetPath(name);
			var write = File.GetLastWriteTimeUtc(path);
			if (!force && name == lastSelection && write == lastWrite && stamp == selectionWrite) return;
			lastSelection = name;
			selectionWrite = stamp;
			lastWrite = write;
			var asset = name == "Default" && !File.Exists(path)
				? RenderPipelineAsset.Default : RenderPipelineAsset.Parse(name, File.ReadAllText(path));
			Install(asset);
			lastError = null;
		}
		catch (Exception error)
		{
			if (lastError != error.Message) Debug.LogWarning($"Pipeline reload failed. {error.Message}");
			lastError = error.Message;
			if (current == null) Install(RenderPipelineAsset.Default);
		}
	}

	private void Install(RenderPipelineAsset asset)
	{
		var replacement = new CompiledPipeline(asset, meshes);
		var old = current;
		current = replacement;
		old?.Dispose();
		RenderSettings.ShadowDistance = asset.ShadowResolution > 0 ? asset.ShadowDistance : 0;
		Debug.Log($"3D pipeline '{asset.Name}' active ({asset.Passes.Count} mesh passes).");
	}

	public override void RenderPrepasses(ScriptableRenderContext context)
	{
		if (RenderPipelineManager.HasPreviewView || Camera != null) current?.RenderShadows(context);
	}

	public override void Render(ScriptableRenderContext context)
	{
		if (RenderPipelineManager.HasPreviewView || Camera != null) current?.Render(context);
	}

	public override void Dispose()
	{
		current?.Dispose();
		current = null;
		meshes.Dispose();
		nextCheck = 0;
	}
}
