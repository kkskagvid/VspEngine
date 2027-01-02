namespace VspEngine.Rendering;

public sealed class DefaultRenderPipeline : RenderPipeline
{
	protected override MeshPass[] Configure(RenderPipelineAsset asset) =>
	[
		new("Opaque", "Surface3D", "Forward", Ambient: 0.32f)
	];
}
