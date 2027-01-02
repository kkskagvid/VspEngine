using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.Rendering;

public static partial class RenderPipelineManager
{
	private static readonly Dictionary<string, DateTime> dependencies = new();
	private static long nextCheck;
	private static string? lastError;

	public static RenderPipeline? ActivePipeline { get; private set; }
	public static string ActiveName { get; private set; } = string.Empty;
	public static void RequestReload() => nextCheck = 0;

	/// <summary>Resolve the selected asset before recording any commands for this frame.</summary>
	public static void PreparePipeline()
	{
		long now = Environment.TickCount64;
		if (nextCheck != 0 && now < nextCheck) return;
		bool force = nextCheck == 0;
		nextCheck = now + 250;
		if (!force && !Changed()) return;
		dependencies.Clear();
		try
		{
			Watch(PipelineFiles.SettingsPath);
			string name = PipelineFiles.ReadSelection();
			string path = PipelineFiles.AssetPath(name);
			Watch(path);
			var asset = RenderPipelineAsset.Parse(File.ReadAllText(path));
			if (asset.Skybox != null) Watch(PipelineFiles.SkyboxPath(asset.Skybox));
			Install(name, asset);
			lastError = null;
		}
		catch (Exception error)
		{
			if (lastError != error.Message) Debug.LogWarning($"Pipeline reload failed. {error.Message}");
			lastError = error.Message;
			// An incomplete project should still be editable. Never discard a working revision.
			if (ActivePipeline == null)
			{
				try
				{
					Install("Fallback", RenderPipelineAsset.Default with
						{ Skybox = null, ShadowResolution = 0, BloomIntensity = 0 });
				}
				catch (Exception fallback) { Debug.LogWarning($"Default pipeline unavailable. {fallback.Message}"); }
			}
		}
	}

	private static void Watch(string path) => dependencies[path] = File.GetLastWriteTimeUtc(path);

	private static bool Changed()
	{
		foreach (var (path, stamp) in dependencies)
			if (File.GetLastWriteTimeUtc(path) != stamp) return true;
		return false;
	}

	private static void Install(string name, RenderPipelineAsset asset)
	{
		var replacement = PipelineFiles.Create(asset);
		try { replacement.Initialize(name, asset); }
		catch
		{
			replacement.Dispose();
			throw;
		}
		var old = ActivePipeline;
		ActivePipeline = replacement;
		ActiveName = name;
		old?.Dispose();
	}
}
