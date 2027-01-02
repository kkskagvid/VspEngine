using System.Numerics;
using VspEngine.Assets;
using VspEngine.Serialization;

namespace VspEngine.Rendering;

/// <summary>Frame settings and references to a RenderPipeline script and an optional sky material.</summary>
public sealed record RenderPipelineAsset(string Script, string? Skybox, Color ClearColor,
	int ShadowResolution, float ShadowDistance, float BloomIntensity, float BloomThreshold)
{
	public static RenderPipelineAsset Default { get; } = new(typeof(DefaultRenderPipeline).FullName!, MaterialAsset.DefaultSkybox,
		new Color(0.06f, 0.06f, 0.1f), 1024, 24, 0.35f, 0.72f);

	public static RenderPipelineAsset Parse(string yaml) => PipelineReader.Parse(yaml);

	public string ToYaml() => YamlWriter.ToYaml(YamlValue.NewMapping()
		.Set("script", YamlValue.NewString(Script))
		.Set("skybox", Skybox == null ? YamlValue.NewNull() : YamlValue.NewString(Skybox))
		.Set("clearColor", MaterialAsset.WriteVector(new Vector4(ClearColor.R, ClearColor.G, ClearColor.B, ClearColor.A)))
		.Set("shadowResolution", YamlValue.NewInteger(ShadowResolution))
		.Set("shadowDistance", YamlValue.NewNumber(ShadowDistance))
		.Set("bloomIntensity", YamlValue.NewNumber(BloomIntensity))
		.Set("bloomThreshold", YamlValue.NewNumber(BloomThreshold)));
}
