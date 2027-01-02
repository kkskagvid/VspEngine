using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

using VspEngine.Assets;

namespace VspEngine.Rendering;

internal sealed class SceneMeshes : IDisposable
{
	internal const int VertexStride = MeshGpuBuffers.VertexStride;

	/// <summary>The colour a mesh is drawn in when nothing says what it is made of (render.managed.yaml).</summary>
	private static readonly Vector4 DefaultMeshColor = EngineConfiguration.GetVector4(
		EngineConfiguration.ManagedRenderFileName, "rendering.defaultMeshColor");

	private readonly Dictionary<uint, MeshGpuBuffers> buffersByMesh = new();
	private readonly List<uint> releasedMeshes = new();
	private readonly Dictionary<(MeshPass, uint, int), GraphicsPipeline?> materialPipelines = new();

	private GraphicsPipeline SelectPipeline(GraphicsPipeline fallback, MeshPass pass, Material material, Shader shader)
	{
		int variant = Math.Max(0, material.ResolveVariantIndex());
		var key = (pass, shader.NativeHandle, variant);
		if (materialPipelines.TryGetValue(key, out var cached)) return cached ?? fallback;
		string file = shader.FileName;
		GraphicsPipeline? pipeline = null;
		try
		{
			if (file != pass.Shader || variant != pass.Variant)
			{
				int index = shader.FindPassByLightMode(variant, "Forward");
				if (index >= 0)
					pipeline = MeshPassCompiler.Build(pass with
					{
						Shader = file, PassName = shader.GetPassName(variant, index), Variant = variant
					});
			}
		}
		catch (InvalidOperationException error) { Debug.LogError(error.Message); }
		materialPipelines[key] = pipeline;
		return pipeline ?? fallback;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	private struct DrawData
	{
		public Matrix4x4 World;
		public Vector4 Color;
		public Vector4 Surface;
		public Vector4 Style;
		public Matrix4x4 NormalMatrix;
	}

	public void Draw(ScriptableRenderContext context, GraphicsPipeline pipeline, MeshPass? pass, int width, int height)
	{
		var commands = context.CommandBuffer;
		commands.SetViewport(0, 0, width, height);
		commands.SetScissor(0, 0, (uint)width, (uint)height);
		GraphicsPipeline? bound = null;
		var items = context.DrawItems;
		for (int i = 0; i < items.Count; i++)
		{
			var item = items[i];
			if (pass is { Layer: >= 0 } && SceneImpl.VspGameObject_GetLayer(
				SceneImpl.VspComponent_GetOwnerGameObject(item.ComponentHandle)) != pass.Layer) continue;
			var mesh = MeshRenderer.ResolveMesh(item.ComponentHandle);
			if (mesh == null || !mesh.IsValid) continue;
			var buffers = GetOrCreateMeshBuffers(mesh);
			if (buffers == null) continue;
			var material = item.Material;
			var selected = pass is { UseMaterialShader: true } && material?.Shader is { } shader
				? SelectPipeline(pipeline, pass, material, shader) : pipeline;
			if (bound != selected)
			{
				commands.BindPipeline(selected);
				bound = selected;
			}
			var data = new DrawData { World = item.WorldMatrix };
			if (pass != null)
			{
				Vector4 color = material?.GetVector("_BaseColor", material.GetVector("_Color", DefaultMeshColor))
					?? DefaultMeshColor;
				data.Color = color * new Vector4(pass.Red, pass.Green, pass.Blue, pass.Alpha);
				if (material != null)
				{
					commands.SetMaterialConstants(in color);
					float ambient = material.GetFloat("_Ambient", -1);
					if (ambient >= 0) data.Color = new Vector4(ambient, ambient, ambient, 1);
				}
				float metallic = material?.GetFloat("_Metallic", pass.Metallic) ?? pass.Metallic;
				float roughness = material?.GetFloat("_Roughness", pass.Roughness) ?? pass.Roughness;
				data.Surface = new Vector4(metallic < 0 ? pass.Metallic : metallic,
					roughness < 0 ? pass.Roughness : roughness, pass.Ambient, pass.Bands);
				data.Style = new Vector4(pass.Extrusion, pass.Rim, 0, 0);
				data.NormalMatrix = Matrix4x4.Invert(item.WorldMatrix, out var inverse)
					? Matrix4x4.Transpose(inverse) : Matrix4x4.Identity;
			}
			commands.BindVertexBuffer(buffers.Vertices);
			commands.BindIndexBuffer(buffers.Indices);
			commands.SetDrawConstants(in data);
			commands.DrawIndexed((uint)buffers.IndexCount);
		}
	}

	public void Dispose()
	{
		foreach (var pipeline in materialPipelines.Values) pipeline?.Dispose();
		materialPipelines.Clear();
		foreach (var buffers in buffersByMesh.Values) buffers.Dispose();
		buffersByMesh.Clear();
	}

	private MeshGpuBuffers? GetOrCreateMeshBuffers(Mesh mesh)
	{
		int count = mesh.VertexCount;
		int indexCount = mesh.TriangleCount * 3;
		if (buffersByMesh.TryGetValue(mesh.NativeHandle, out var cached))
		{
			if (cached.VertexCount == count && cached.IndexCount == indexCount) return cached;
			cached.Dispose();
			buffersByMesh.Remove(mesh.NativeHandle);
		}
		if (count <= 0 || indexCount <= 0) return null;
		// On a cache miss reclaim geometry from the previous scene.
		foreach (uint handle in buffersByMesh.Keys)
			if (MeshApi.VspMesh_IsValid(handle) == 0) releasedMeshes.Add(handle);
		foreach (uint handle in releasedMeshes)
		{
			buffersByMesh[handle].Dispose();
			buffersByMesh.Remove(handle);
		}
		releasedMeshes.Clear();
		var positions = mesh.Vertices;
		var normals = mesh.Normals;
		var uv = mesh.Uv;
		var indices = mesh.Triangles;
		if (positions.Length != count || indices.Length != indexCount) return null;
		var vertices = new MeshVertex[count];
		for (int i = 0; i < count; ++i)
			vertices[i] = new(positions[i], i < normals.Length ? normals[i] : Vector3.UnitY,
				Vector4.Zero, i < uv.Length ? uv[i] : Vector2.Zero, Vector4.One);
		try
		{
			return buffersByMesh[mesh.NativeHandle] = new MeshGpuBuffers(vertices, indices);
		}
		catch (InvalidOperationException error)
		{
			Debug.LogError(error.Message);
			return null;
		}
	}
}
