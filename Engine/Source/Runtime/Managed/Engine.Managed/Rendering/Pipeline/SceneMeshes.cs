using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering;

internal sealed class SceneMeshes : IDisposable
{
	internal const int VertexStride = 24;

	/// <summary>The colour a mesh is drawn in when nothing says what it is made of (render.managed.yaml).</summary>
	private static readonly Vector4 DefaultMeshColor = EngineConfiguration.GetVector4(
		EngineConfiguration.ManagedRenderFileName, "builtinPipeline.defaultMeshColor");

	/// <summary>One mesh's geometry on the device, and the shape it was built from.</summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	private struct MeshVertex
	{
		public Vector3 Position;
		public Vector3 Normal;
	}

	private sealed class MeshBuffers
	{
		public VertexBuffer? Vertices;
		public IndexBuffer? Indices;
		public int VertexCount;
		public int TriangleCount;
	}

	private readonly Dictionary<uint, MeshBuffers> buffersByMesh = new Dictionary<uint, MeshBuffers>();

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
		commands.BindPipeline(pipeline);
		var items = context.DrawItems;
		for (int i = 0; i < items.Count; i++)
		{
			var item = items[i];
			if (pass is { Layer: >= 0 } && SceneImpl.VspGameObject_GetLayer(
				SceneImpl.VspComponent_GetOwnerGameObject(item.ComponentHandle)) != pass.Layer) continue;
			var mesh = MeshRenderer.ResolveMesh(item.ComponentHandle);
			if (mesh == null || !mesh.IsValid) continue;
			var buffers = GetOrCreateMeshBuffers(mesh);
			if (buffers.Vertices == null || buffers.Indices == null) continue;
			var data = new DrawData { World = item.WorldMatrix };
			if (pass != null)
			{
				var material = item.Material;
				Vector4 color = material?.GetVector("_BaseColor", DefaultMeshColor) ?? DefaultMeshColor;
				data.Color = color * new Vector4(pass.Red, pass.Green, pass.Blue, pass.Alpha);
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
			commands.DrawIndexed((uint)(buffers.TriangleCount * 3));
		}
	}

	public void Dispose()
	{
		foreach (var buffers in buffersByMesh.Values)
		{
			buffers.Vertices?.Dispose();
			buffers.Indices?.Dispose();
		}
		buffersByMesh.Clear();
	}

	private MeshBuffers GetOrCreateMeshBuffers(Mesh mesh)
	{
		uint meshHandle = mesh.NativeHandle;
		int vertexCount = mesh.VertexCount;
		int triangleCount = mesh.TriangleCount;

		if (buffersByMesh.TryGetValue(meshHandle, out MeshBuffers? cached))
		{
			if (cached.VertexCount == vertexCount && cached.TriangleCount == triangleCount)
			{
				return cached;
			}

			cached.Vertices?.Dispose();
			cached.Indices?.Dispose();
			buffersByMesh.Remove(meshHandle);
		}

		if (vertexCount <= 0 || triangleCount <= 0)
		{
			return new MeshBuffers();
		}

		Vector3[] positions = mesh.Vertices;
		Vector3[] normals = mesh.Normals;
		uint[] triangles = mesh.Triangles;
		if (positions.Length != vertexCount || triangles.Length != triangleCount * 3)
		{
			Debug.LogError("BuiltinRenderPipeline: mesh " + meshHandle + " reports " + vertexCount
				+ " vertex(es) and " + triangleCount + " triangle(s) but handed over " + positions.Length
				+ " and " + (triangles.Length / 3) + "; the draw is skipped rather than read past its data.");
			return new MeshBuffers();
		}

		MeshVertex[] vertices = new MeshVertex[vertexCount];
		for (int vertexIndex = 0; vertexIndex < vertexCount; ++vertexIndex)
		{
			vertices[vertexIndex].Position = positions[vertexIndex];
			vertices[vertexIndex].Normal = vertexIndex < normals.Length ? normals[vertexIndex] : Vector3.UnitY;
		}

		VertexBuffer? vertexBuffer = new VertexBuffer((uint)(vertexCount * VertexStride));
		IndexBuffer? indexBuffer = new IndexBuffer((uint)triangles.Length);
		if (!vertexBuffer.IsValid || !indexBuffer.IsValid)
		{
			vertexBuffer.Dispose();
			indexBuffer.Dispose();
			Debug.LogError("BuiltinRenderPipeline: the buffers of mesh " + meshHandle
				+ " could not be created; the mesh is not drawn.");
			return new MeshBuffers();
		}

		if (!vertexBuffer.Update<MeshVertex>(vertices) || !indexBuffer.Update(triangles))
		{
			vertexBuffer.Dispose();
			indexBuffer.Dispose();
			Debug.LogError("BuiltinRenderPipeline: the buffers of mesh " + meshHandle
				+ " could not be filled; the mesh is not drawn.");
			return new MeshBuffers();
		}

		MeshBuffers created = new MeshBuffers();
		created.Vertices = vertexBuffer;
		created.Indices = indexBuffer;
		created.VertexCount = vertexCount;
		created.TriangleCount = triangleCount;
		buffersByMesh[meshHandle] = created;
		return created;
	}

}
