using System.Globalization;
using System.Numerics;
using Assimp;
using VspEngine.Assets;
using Matrix = System.Numerics.Matrix4x4;

namespace BuildTool;

internal static class MeshImporter
{
	private static Vector3 Vector(Vector3D v) => new(v.X, v.Y, v.Z);
	private static float[] Values(Vector3 v) => [v.X, v.Y, v.Z];
	private static Matrix Transform(Assimp.Matrix4x4 m) => new(
		m.A1, m.B1, m.C1, m.D1, m.A2, m.B2, m.C2, m.D2,
		m.A3, m.B3, m.C3, m.D3, m.A4, m.B4, m.C4, m.D4);
	private static float[] Values(Matrix m) =>
		[m.M11,m.M12,m.M13,m.M14, m.M21,m.M22,m.M23,m.M24,
		 m.M31,m.M32,m.M33,m.M34, m.M41,m.M42,m.M43,m.M44];

	public static (ResourceType, object, byte[]) Decode(string path, Dictionary<string, string> settings)
	{
		using var importer = new AssimpContext();
		var scene = importer.ImportFile(path, PostProcessSteps.Triangulate | PostProcessSteps.JoinIdenticalVertices |
			PostProcessSteps.GenerateSmoothNormals | PostProcessSteps.CalculateTangentSpace | PostProcessSteps.ValidateDataStructure);
		float scale = float.Parse(settings.GetValueOrDefault("scale", "1"), CultureInfo.InvariantCulture);
		if (!float.IsFinite(scale) || scale <= 0) throw new InvalidDataException("Invalid mesh scale.");
		using var bytes = new MemoryStream();
		using var writer = new BinaryWriter(bytes);
		var indices = new List<uint>();
		var submeshes = new List<object>();
		var skeleton = new List<object>();
		var jointIndices = new List<int>();
		var skinWeights = new List<float>();
		var skinVertices = new List<int>();
		var morphTargets = new List<object>();
		var blendShapes = new List<string>();
		var uvChannels = new List<object>();
		var nodes = new List<object>();
		var min = new Vector3(float.MaxValue);
		var max = new Vector3(float.MinValue);
		int vertexCount = 0;

		void Visit(Node node, Matrix parent, int parentIndex)
		{
			int nodeIndex = nodes.Count;
			var local = Transform(node.Transform);
			nodes.Add(new { node.Name, parentIndex, transform = Values(local) });
			var world = local * parent;
			foreach (int meshIndex in node.MeshIndices)
			{
				var mesh = scene.Meshes[meshIndex];
				if (!Matrix.Invert(world, out var inverse)) throw new InvalidDataException("Singular mesh transform.");
				var normalMatrix = Matrix.Transpose(inverse);
				bool mirrored = world.GetDeterminant() < 0;
				int firstVertex = vertexCount, firstIndex = indices.Count;
				foreach (var face in mesh.Faces)
				{
					if (face.IndexCount != 3) continue;
					foreach (int index in face.Indices)
					{
						if ((uint)index >= mesh.VertexCount) throw new InvalidDataException("Invalid mesh index.");
						indices.Add((uint)(index + firstVertex));
					}
					if (mirrored) (indices[^1], indices[^2]) = (indices[^2], indices[^1]);
				}
				if (indices.Count == firstIndex) continue;

				Vector3 Position(Vector3D v) => Vector3.Transform(Vector(v), world);
				for (int i = 0; i < mesh.VertexCount; i++)
				{
					var p = Position(mesh.Vertices[i]);
					var n = mesh.HasNormals ? Vector3.TransformNormal(Vector(mesh.Normals[i]), normalMatrix) : Vector3.UnitY;
					n = n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY;
					var tangent = mesh.HasTangentBasis ? Vector3.TransformNormal(Vector(mesh.Tangents[i]), world) : Vector3.Zero;
					tangent = tangent.LengthSquared() > 0 ? Vector3.Normalize(tangent) : Vector3.Zero;
					float sign = mesh.HasTangentBasis && Vector3.Dot(Vector3.Cross(n, tangent),
						Vector3.TransformNormal(Vector(mesh.BiTangents[i]), world)) < 0 ? -1 : 1;
					var uv = mesh.HasTextureCoords(0) ? mesh.TextureCoordinateChannels[0][i] : default;
					var color = mesh.HasVertexColors(0) ? mesh.VertexColorChannels[0][i] : new Color4D(1, 1, 1, 1);
					min = Vector3.Min(min, p);
					max = Vector3.Max(max, p);
					writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z);
					writer.Write(n.X); writer.Write(n.Y); writer.Write(n.Z);
					writer.Write(tangent.X); writer.Write(tangent.Y); writer.Write(tangent.Z); writer.Write(sign);
					writer.Write(uv.X); writer.Write(uv.Y);
					writer.Write(color.R); writer.Write(color.G); writer.Write(color.B); writer.Write(color.A);
				}
				vertexCount += mesh.VertexCount;
				for (int channel = 1; channel < mesh.TextureCoordinateChannelCount; channel++)
					uvChannels.Add(new { firstVertex, channel, values = mesh.TextureCoordinateChannels[channel].Select(v => new[] { v.X, v.Y }) });
				foreach (var bone in mesh.Bones)
				{
					int joint = skeleton.Count;
					skeleton.Add(new { bone.Name, inverseBind = Values(inverse * Transform(bone.OffsetMatrix)) });
					foreach (var weight in bone.VertexWeights)
					{
						skinVertices.Add(firstVertex + weight.VertexID);
						jointIndices.Add(joint);
						skinWeights.Add(weight.Weight);
					}
				}
				foreach (var shape in mesh.MeshAnimationAttachments)
				{
					blendShapes.Add(shape.Name);
					morphTargets.Add(new { firstVertex, shape.Name, shape.Weight,
						positions = shape.Vertices.Select(v => Values(Position(v))).ToArray() });
				}
				submeshes.Add(new { mesh.Name, nodeIndex, firstVertex, mesh.VertexCount, firstIndex,
					indexCount = indices.Count - firstIndex, materialSlot = mesh.MaterialIndex });
			}
			foreach (var child in node.Children) Visit(child, world, nodeIndex);
		}

		Visit(scene.RootNode, Matrix.CreateScale(scale), -1);
		if (indices.Count == 0) throw new InvalidDataException("The model contains no triangles.");
		long indexOffset = bytes.Position;
		foreach (uint index in indices) writer.Write(index);
		return (ResourceType.Mesh, new
		{
			vertexCount, vertexStride = 64, indexCount = indices.Count, indexOffset, indexFormat = "uint32",
			attributes = new { position = 0, normal = 12, tangent = 24, uv0 = 40, color = 48 },
			uvChannels, submeshes, materialSlots = scene.Materials.Select(m => m.Name).ToArray(),
			boundingBox = new { min = Values(min), max = Values(max) },
			coordinateSystem = "right-handed Y-up", unit = "engine", windingOrder = "CCW",
			nodes, skeleton, skinVertices, skinWeights, jointIndices, morphTargets, blendShapes,
			lod = new[] { new { level = 0, firstIndex = 0, indexCount = indices.Count } }
		}, bytes.ToArray());
	}
}
