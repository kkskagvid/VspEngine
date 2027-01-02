using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.Rendering;

/// <summary>A pipeline asset creates one script instance for each successfully loaded revision.</summary>
public abstract class RenderPipeline : IDisposable
{
	private CompiledPipeline? compiled;

	/// <summary>Describe the ordered mesh passes. The editor also calls this during validation.</summary>
	protected abstract MeshPass[] Configure(RenderPipelineAsset asset);

	internal MeshPass[] GetPasses(RenderPipelineAsset asset)
	{
		var passes = Configure(asset);
		if (passes is not { Length: > 0 and <= 64 })
			throw new InvalidDataException("Expected 1 to 64 mesh passes.");
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var pass in passes)
		{
			if (pass == null || string.IsNullOrWhiteSpace(pass.Name) || !names.Add(pass.Name))
				throw new InvalidDataException("Mesh passes require unique, non-empty names.");
			if (string.IsNullOrEmpty(pass.Shader) || !PipelineFiles.ValidName(pass.Shader) ||
				string.IsNullOrWhiteSpace(pass.PassName) || pass.Layer is < -1 or > 31 ||
				!Enum.IsDefined(pass.Cull) || !Enum.IsDefined(pass.Depth) ||
				!InRange(pass.Metallic, 0, 1) || !InRange(pass.Roughness, 0.04f, 1) ||
				!InRange(pass.Ambient, 0, 4) || !InRange(pass.Bands, 2, 16) ||
				!InRange(pass.Extrusion, 0, 1) || !InRange(pass.Rim, 0, 4) ||
				!InRange(pass.Red, 0, 8) || !InRange(pass.Green, 0, 8) ||
				!InRange(pass.Blue, 0, 8) || !InRange(pass.Alpha, 0, 1))
				throw new InvalidDataException($"Invalid mesh pass '{pass.Name}'.");
		}
		return passes;

		static bool InRange(float value, float min, float max) => value >= min && value <= max;
	}

	internal void Initialize(string name, RenderPipelineAsset asset)
	{
		var passes = GetPasses(asset);
		compiled = new CompiledPipeline(name, asset, passes);
		RenderSettings.ShadowDistance = asset.ShadowResolution > 0 ? asset.ShadowDistance : 0;
		RenderSettings.BackgroundColor = asset.ClearColor;
		RenderSettings.PipelineSkybox = compiled.Skybox;
		Debug.Log($"3D pipeline '{name}' active ({passes.Length} mesh passes). Script '{asset.Script}', skybox '{asset.Skybox ?? "None"}'.");
	}

	public virtual Camera? Camera => VspEngine.Camera.GetMainCamera();
	public virtual bool DrawSky => true;
	public virtual PostProcessStack? PostProcess => compiled?.Effects;

	/// <summary>Called before gathering the draw list, choosing the camera and allocating frame targets.</summary>
	public virtual void PrepareFrame() { }

	public virtual void RenderPrepasses(ScriptableRenderContext context)
	{
		if (RenderPipelineManager.HasPreviewView || Camera != null) compiled?.RenderShadows(context);
	}

	public virtual void Render(ScriptableRenderContext context)
	{
		if (RenderPipelineManager.HasPreviewView || Camera != null) compiled?.Render(context);
	}

	public virtual void Dispose()
	{
		if (compiled == null) return;
		if (ReferenceEquals(RenderSettings.PipelineSkybox, compiled.Skybox)) RenderSettings.PipelineSkybox = null;
		compiled.Dispose();
		compiled = null;
	}
}
