using System;
using System.Collections.Generic;

namespace VspEngine.Rendering;

/// <summary>A validated sequence of 3D mesh passes, loaded independently of the graphics device.</summary>
public sealed record RenderPipelineAsset(string Name, bool Sky, int ShadowResolution, float ShadowDistance,
	float BloomIntensity, float BloomThreshold, IReadOnlyList<MeshPass> Passes)
{
	public static RenderPipelineAsset Default { get; } = new("Default", true, 0, 0, 0, 0.62f,
		Array.AsReadOnly(new[] { new MeshPass("Forward", "SceneView", "Forward") }));

	public static RenderPipelineAsset Parse(string name, string yaml) => PipelineReader.Parse(name, yaml);
}
