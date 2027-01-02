using VspEngine.Rendering;

namespace Assembly.Rendering;

public sealed class PBRRenderPipeline : RenderPipeline
{
	protected override MeshPass[] Configure(RenderPipelineAsset asset) =>
	[
		new("CookTorrance", "TestSurface", "PBR", Roughness: 0.36f, Metallic: 0.48f, Ambient: 0.48f,
			Red: 0.72f, Green: 0.91f, Blue: 1.16f, UseMaterialShader: false)
	];
}
