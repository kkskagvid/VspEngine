using System;

namespace VspEngine.Rendering;

internal static class MeshPassCompiler
{
	internal static (Shader Shader, int Index) Resolve(MeshPass pass)
	{
		var shader = Shader.Load(pass.Shader) ?? throw new InvalidOperationException($"Missing shader '{pass.Shader}'.");
		if (pass.Variant < 0 || pass.Variant >= shader.VariantCount) throw new InvalidOperationException($"Unknown variant for '{pass.Name}'.");
		int index = -1;
		for (int i = 0; i < shader.GetPassCount(pass.Variant); i++)
		{
			if (shader.GetPassName(pass.Variant, i) != pass.PassName) continue;
			index = i;
			break;
		}
		if (index < 0) throw new InvalidOperationException($"'{pass.Shader}' has no '{pass.PassName}' pass.");

		if (shader.GetPassStageReflection(pass.Variant, index, ShaderStage.Vertex).InputCount is not (2 or 3))
			throw new InvalidOperationException($"'{pass.Name}' does not accept the scene mesh layout.");
		return (shader, index);
	}

	public static GraphicsPipeline Build(MeshPass pass)
	{
		var (shader, index) = Resolve(pass);
		using var vertex = Stage(ShaderStage.Vertex);
		using var fragment = Stage(ShaderStage.Fragment);
		using var builder = new GraphicsPipelineBuilder();
		if (!builder.IsValid) throw new InvalidOperationException("Cannot allocate a graphics pipeline builder.");
		VertexAttribute[] layout = shader.GetPassStageReflection(pass.Variant, index, ShaderStage.Vertex).InputCount == 3
			? [new(0, 3, 0), new(1, 3, 12), new(2, 4, 48)]
			: [new(0, 3, 0), new(1, 3, 12)];
		return builder.SetShader(ShaderStage.Vertex, vertex)
			.SetShader(ShaderStage.Fragment, fragment)
			.SetVertexLayout(SceneMeshes.VertexStride, layout)
			.SetTopology(PrimitiveTopology.TriangleList)
			.SetCullMode(pass.Cull)
			.SetDepthTest(true, pass.WriteDepth, pass.Depth)
			.SetBlendEnabled(pass.Blend)
			.Build() ?? throw new InvalidOperationException($"Cannot build pass '{pass.Name}'.");

		ShaderModule Stage(ShaderStage stage)
		{
			int size = shader.GetPassStageSpirvSize(pass.Variant, index, stage);
			if (size <= 0) throw new InvalidOperationException($"Missing {stage} in '{pass.Name}'.");
			var bytes = new byte[size];
			if (!shader.CopyPassStageSpirv(pass.Variant, index, stage, bytes))
				throw new InvalidOperationException($"Cannot read {stage} in '{pass.Name}'.");
			var module = new ShaderModule(stage, shader.GetPassEntryPointName(pass.Variant, index, stage), bytes);
			if (!module.IsValid) throw new InvalidOperationException($"Rejected {stage} in '{pass.Name}'.");
			return module;
		}
	}
}
