using VspEngine.Rendering;

namespace Assembly.Rendering;

public sealed class CartoonRenderPipeline : RenderPipeline
{
	protected override MeshPass[] Configure(RenderPipelineAsset asset) =>
	[
		new("Ink", "TestSurface", "Outline", Cull: CullMode.Front, Extrusion: 0.035f,
			Red: 0.026f, Green: 0.016f, Blue: 0.058f, UseMaterialShader: false),
		new("Cel", "TestSurface", "Toon", Bands: 3, Rim: 0.42f, Ambient: 0.24f,
			Red: 1.28f, Green: 0.82f, Blue: 0.58f, UseMaterialShader: false)
	];
}
