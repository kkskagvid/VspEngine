using System;
using System.Collections.Generic;

namespace VspEngine.Rendering;

/// <summary>Device resources owned by one revision of a pipeline asset.</summary>
internal sealed class CompiledPipeline : IDisposable
{
	private readonly RenderGraph graph;
	private readonly List<GraphicsPipeline> pipelines = new();
	private readonly ShadowMapRenderer? shadows;
	private readonly GraphicsPipeline? caster;
	private readonly SceneMeshes meshes = new();
	public Material? Skybox { get; }
	public PostProcessStack Effects { get; } = new();

	public CompiledPipeline(string name, RenderPipelineAsset asset, IReadOnlyList<MeshPass> passes)
	{
		graph = new RenderGraph(name);
		try
		{
			if (asset.Skybox != null) Skybox = SkyboxRenderer.Load(asset.Skybox);
			foreach (var pass in passes)
			{
				var pipeline = MeshPassCompiler.Build(pass);
				pipelines.Add(pipeline);
				graph.AddPass(pass.Name).SetKind(RenderGraphPassKind.Raster).WriteBackBuffer()
					.SetExecute(ctx => meshes.Draw(ctx.ScriptableRenderContext, pipeline, pass,
						ctx.BackbufferWidth, ctx.BackbufferHeight)).Done();
			}
			if (!graph.Compile()) throw new InvalidOperationException("Render graph compilation failed.");

			if (asset.ShadowResolution > 0)
			{
				shadows = ShadowMapRenderer.Create(asset.ShadowResolution)
					?? throw new InvalidOperationException("Cannot create the shadow map.");
				caster = shadows.GetOrCreateCasterPipeline(Shader.Load("ShadowMap"), SceneMeshes.VertexStride)
					?? throw new InvalidOperationException("Cannot create the shadow caster.");
			}
			if (asset.BloomIntensity > 0)
			{
				var bloom = BloomEffect.Create() ?? throw new InvalidOperationException("Cannot create bloom.");
				bloom.Intensity = asset.BloomIntensity;
				bloom.Threshold = asset.BloomThreshold;
				Effects.Add(bloom);
			}
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public void RenderShadows(ScriptableRenderContext context)
	{
		var commands = context.CommandBuffer;
		commands.SetShadowMap(null);
		if (shadows == null || RenderSettings.FrameLight.W <= 0 || !shadows.BeginShadowPass(commands)) return;
		try { meshes.Draw(context, caster!, null, shadows.Resolution, shadows.Resolution); }
		finally { shadows.EndShadowPass(commands); }
	}

	public void Render(ScriptableRenderContext context) => graph.Execute(context);

	public void Dispose()
	{
		meshes.Dispose();
		Skybox?.Destroy();
		Effects.Dispose();
		shadows?.Dispose();
		foreach (var pipeline in pipelines) pipeline.Dispose();
	}
}
