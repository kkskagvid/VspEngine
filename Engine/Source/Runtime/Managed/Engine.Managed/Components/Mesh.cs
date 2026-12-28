using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// Raw P/Invoke bindings of the native mesh API (VspMesh_* and the mesh half
	/// of VspScene_* in Engine.Native). <see cref="Mesh"/> is the managed facade meant to
	/// be used.
	///
	/// The bindings of the composite objects that go with a mesh
	/// (<see cref="MeshFilter"/>, <see cref="MeshRenderer"/>) live in their own
	/// files, each next to the class it belongs to, so the whole native surface of
	/// one concept is readable in one place.
	/// </summary>
	internal static class MeshApi
	{

		// ---- Creation / lifetime ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_Create([MarshalAs(UnmanagedType.LPUTF8Str)] string nameUtf8);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_Destroy(uint meshHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_IsValid(uint meshHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveMeshCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetMeshHandle(uint liveMeshIndex);

		// ---- Counts / clearing ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_GetVertexCount(uint meshHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_GetTriangleCount(uint meshHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_Clear(uint meshHandle);

		// ---- One vertex at a time ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_GetVertexPosition(uint meshHandle, uint vertexIndex, [Out] float[] outPositionXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_SetVertexPosition(
			uint meshHandle, uint vertexIndex, float positionX, float positionY, float positionZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_GetVertexNormal(uint meshHandle, uint vertexIndex, [Out] float[] outNormalXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_SetVertexNormal(
			uint meshHandle, uint vertexIndex, float normalX, float normalY, float normalZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_GetVertexTextureCoordinate(
			uint meshHandle, uint vertexIndex, [Out] float[] outTextureCoordinateXy);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_SetVertexTextureCoordinate(
			uint meshHandle, uint vertexIndex, float textureCoordinateU, float textureCoordinateV);

		/// <summary>Appends a vertex; the result is its index, or -1 when it could not be added.</summary>
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_AddVertex(
			uint meshHandle,
			float positionX, float positionY, float positionZ,
			float normalX, float normalY, float normalZ,
			float textureCoordinateU, float textureCoordinateV);

		// ---- Triangles ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_GetTriangle(uint meshHandle, uint triangleIndex, [Out] uint[] outVertexIndices);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_SetTriangle(
			uint meshHandle, uint triangleIndex, uint vertexIndexA, uint vertexIndexB, uint vertexIndexC);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_AddTriangle(
			uint meshHandle, uint vertexIndexA, uint vertexIndexB, uint vertexIndexC);

		// ---- Bulk arrays: the whole mesh in one call ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CopyVertexPositions(
			uint meshHandle, [Out] float[] outPositionsXyz, uint maximumVertexCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CopyVertexNormals(
			uint meshHandle, [Out] float[] outNormalsXyz, uint maximumVertexCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CopyVertexTextureCoordinates(
			uint meshHandle, [Out] float[] outTextureCoordinatesXy, uint maximumVertexCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CopyTriangles(
			uint meshHandle, [Out] uint[] outVertexIndices, uint maximumTriangleCount);

		// ---- Derived data ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_RecalculateNormals(uint meshHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMesh_GetBounds(uint meshHandle, [Out] float[] outMinimumXyz, [Out] float[] outMaximumXyz);

		// ---- Generators ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CreateCube(float size);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CreatePlane(float width, float depth, uint subdivisionX, uint subdivisionZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMesh_CreateSphere(float radius, uint segmentCount, uint ringCount);
	}

	/// <summary>
	/// Reference handle for a native mesh: the geometry of an object, held by the
	/// engine as vertex positions, normals and texture coordinates plus triangles
	/// that address those vertices three at a time.
	///
	/// A mesh is an object of its own (like a <see cref="Shader"/> or a
	/// <see cref="Material"/>), not a component: a <see cref="MeshFilter"/>
	/// attached to a game object names which mesh that object is made of, and
	/// several objects may name the same one.
	///
	/// The engine can build three shapes itself - <see cref="CreateCube"/>,
	/// <see cref="CreatePlane"/>, <see cref="CreateSphere"/> - and a mesh a game
	/// builds vertex by vertex is filled with <see cref="AddVertex"/>/
	/// <see cref="AddTriangle"/> (or the setters) and finished with
	/// <see cref="RecalculateNormals"/> when it is easier to let the engine derive
	/// them.
	///
	/// Reading is BATCHED: <see cref="Vertices"/>, <see cref="Normals"/>,
	/// <see cref="Uv"/> and <see cref="Triangles"/> copy the whole array in one
	/// native call, because a per-vertex call across the interop boundary would be
	/// thousands of round trips for a single shape.
	/// </summary>
	public sealed class Mesh : Object
	{
		// Scratch buffers the one-element getters fill; kept on the instance so
		// reading a vertex does not allocate.
		private readonly float[] vectorScratch = new float[3];
		private readonly uint[] triangleScratch = new uint[3];

		internal Mesh(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>Creates an empty mesh (no vertices, no triangles) to fill.</summary>
		public static Mesh? Create(string name)
		{
			uint nativeHandle = MeshApi.VspMesh_Create(name ?? string.Empty);
			return nativeHandle != 0 ? new Mesh(nativeHandle) : null;
		}

		/// <summary>
		/// A cube of the given edge length, centred on its own origin: six faces of
		/// four vertices each, so every face carries its own normal and its own
		/// texture coordinates and the edges stay sharp.
		/// </summary>
		public static Mesh? CreateCube(float size)
		{
			uint nativeHandle = MeshApi.VspMesh_CreateCube(size);
			return nativeHandle != 0 ? new Mesh(nativeHandle) : null;
		}

		/// <summary>
		/// A plane of the given size in the engine's XZ plane, facing +Y and centred
		/// on its own origin, subdivided into a grid of cells (two triangles each).
		/// Texture coordinates run 0..1 across the whole plane.
		/// </summary>
		public static Mesh? CreatePlane(float width, float depth, uint subdivisionX, uint subdivisionZ)
		{
			uint nativeHandle = MeshApi.VspMesh_CreatePlane(width, depth, subdivisionX, subdivisionZ);
			return nativeHandle != 0 ? new Mesh(nativeHandle) : null;
		}

		/// <summary>
		/// A sphere of the given radius, centred on its own origin, built from
		/// longitude segments and latitude rings. Its normals are its directions, so
		/// it always shades smoothly.
		/// </summary>
		public static Mesh? CreateSphere(float radius, uint segmentCount, uint ringCount)
		{
			uint nativeHandle = MeshApi.VspMesh_CreateSphere(radius, segmentCount, ringCount);
			return nativeHandle != 0 ? new Mesh(nativeHandle) : null;
		}

		/// <summary>Every live mesh of the scene, in the order the scene stores them.</summary>
		public static Mesh[] All()
		{
			int meshCount = (int)MeshApi.VspScene_GetLiveMeshCount();
			List<Mesh> meshes = new List<Mesh>(meshCount);
			for (uint meshIndex = 0; meshIndex < meshCount; ++meshIndex)
			{
				uint meshHandle = MeshApi.VspScene_GetMeshHandle(meshIndex);
				if (meshHandle != 0)
				{
					meshes.Add(new Mesh(meshHandle));
				}
			}
			return meshes.ToArray();
		}

		// -----------------------------------------------------------------
		// Counts
		// -----------------------------------------------------------------

		/// <summary>Vertices the mesh holds.</summary>
		public int VertexCount => (int)MeshApi.VspMesh_GetVertexCount(NativeHandle);

		/// <summary>Triangles the mesh holds (three vertex indices each).</summary>
		public int TriangleCount => (int)MeshApi.VspMesh_GetTriangleCount(NativeHandle);

		// -----------------------------------------------------------------
		// Batched reads: one native call each
		// -----------------------------------------------------------------

		/// <summary>Every vertex position, in vertex order.</summary>
		public Vector3[] Vertices
		{
			get
			{
				int vertexCount = VertexCount;
				if (vertexCount <= 0)
				{
					return Array.Empty<Vector3>();
				}

				float[] positionsXyz = new float[vertexCount * 3];
				uint copiedVertexCount = MeshApi.VspMesh_CopyVertexPositions(NativeHandle, positionsXyz, (uint)vertexCount);

				Vector3[] vertices = new Vector3[copiedVertexCount];
				for (int vertexIndex = 0; vertexIndex < vertices.Length; ++vertexIndex)
				{
					vertices[vertexIndex] = new Vector3(
						positionsXyz[(vertexIndex * 3) + 0],
						positionsXyz[(vertexIndex * 3) + 1],
						positionsXyz[(vertexIndex * 3) + 2]);
				}
				return vertices;
			}
		}

		/// <summary>Every vertex normal, in vertex order.</summary>
		public Vector3[] Normals
		{
			get
			{
				int vertexCount = VertexCount;
				if (vertexCount <= 0)
				{
					return Array.Empty<Vector3>();
				}

				float[] normalsXyz = new float[vertexCount * 3];
				uint copiedVertexCount = MeshApi.VspMesh_CopyVertexNormals(NativeHandle, normalsXyz, (uint)vertexCount);

				Vector3[] normals = new Vector3[copiedVertexCount];
				for (int vertexIndex = 0; vertexIndex < normals.Length; ++vertexIndex)
				{
					normals[vertexIndex] = new Vector3(
						normalsXyz[(vertexIndex * 3) + 0],
						normalsXyz[(vertexIndex * 3) + 1],
						normalsXyz[(vertexIndex * 3) + 2]);
				}
				return normals;
			}
		}

		/// <summary>Every vertex texture coordinate, in vertex order.</summary>
		public Vector2[] Uv
		{
			get
			{
				int vertexCount = VertexCount;
				if (vertexCount <= 0)
				{
					return Array.Empty<Vector2>();
				}

				float[] textureCoordinatesXy = new float[vertexCount * 2];
				uint copiedVertexCount = MeshApi.VspMesh_CopyVertexTextureCoordinates(
					NativeHandle, textureCoordinatesXy, (uint)vertexCount);

				Vector2[] textureCoordinates = new Vector2[copiedVertexCount];
				for (int vertexIndex = 0; vertexIndex < textureCoordinates.Length; ++vertexIndex)
				{
					textureCoordinates[vertexIndex] = new Vector2(
						textureCoordinatesXy[(vertexIndex * 2) + 0],
						textureCoordinatesXy[(vertexIndex * 2) + 1]);
				}
				return textureCoordinates;
			}
		}

		/// <summary>
		/// Every triangle as three vertex indices, in triangle order: entry 3 * i,
		/// 3 * i + 1 and 3 * i + 2 belong to triangle i. This is the layout a vertex
		/// buffer's index array has, so it can be handed to the renderer as it is.
		/// </summary>
		public uint[] Triangles
		{
			get
			{
				int triangleCount = TriangleCount;
				if (triangleCount <= 0)
				{
					return Array.Empty<uint>();
				}

				uint[] vertexIndices = new uint[triangleCount * 3];
				uint copiedTriangleCount = MeshApi.VspMesh_CopyTriangles(
					NativeHandle, vertexIndices, (uint)triangleCount);

				if (copiedTriangleCount == (uint)triangleCount)
				{
					return vertexIndices;
				}

				// A short copy (a mesh that changed between the two calls) is trimmed
				// to what actually arrived, so the array never describes a triangle
				// that is not there.
				uint[] trimmedIndices = new uint[copiedTriangleCount * 3];
				Array.Copy(vertexIndices, trimmedIndices, trimmedIndices.Length);
				return trimmedIndices;
			}
		}

		// -----------------------------------------------------------------
		// One vertex / one triangle at a time
		// -----------------------------------------------------------------

		/// <summary>Reads one vertex position.</summary>
		public bool TryGetVertex(int vertexIndex, out Vector3 position)
		{
			if (MeshApi.VspMesh_GetVertexPosition(NativeHandle, (uint)vertexIndex, vectorScratch) == 0)
			{
				position = Vector3.Zero;
				return false;
			}

			position = new Vector3(vectorScratch[0], vectorScratch[1], vectorScratch[2]);
			return true;
		}

		/// <summary>Writes one vertex position, leaving the normal and the UV alone.</summary>
		public bool SetVertexPosition(int vertexIndex, Vector3 position) =>
			MeshApi.VspMesh_SetVertexPosition(NativeHandle, (uint)vertexIndex, position.X, position.Y, position.Z) != 0;

		/// <summary>Writes one vertex normal, leaving the position and the UV alone.</summary>
		public bool SetVertexNormal(int vertexIndex, Vector3 normal) =>
			MeshApi.VspMesh_SetVertexNormal(NativeHandle, (uint)vertexIndex, normal.X, normal.Y, normal.Z) != 0;

		/// <summary>Writes one vertex texture coordinate.</summary>
		public bool SetVertexUv(int vertexIndex, Vector2 textureCoordinate) =>
			MeshApi.VspMesh_SetVertexTextureCoordinate(
				NativeHandle, (uint)vertexIndex, textureCoordinate.X, textureCoordinate.Y) != 0;

		/// <summary>
		/// Appends a vertex and returns its index, or a negative value when the mesh
		/// is full (or the handle is gone). Zero is a valid index, which is why the
		/// failure is negative rather than zero.
		/// </summary>
		public int AddVertex(Vector3 position, Vector3 normal, Vector2 textureCoordinate) =>
			MeshApi.VspMesh_AddVertex(
				NativeHandle,
				position.X, position.Y, position.Z,
				normal.X, normal.Y, normal.Z,
				textureCoordinate.X, textureCoordinate.Y);

		/// <summary>Reads the three vertex indices of one triangle.</summary>
		public bool TryGetTriangle(int triangleIndex, out uint vertexIndexA, out uint vertexIndexB, out uint vertexIndexC)
		{
			if (MeshApi.VspMesh_GetTriangle(NativeHandle, (uint)triangleIndex, triangleScratch) == 0)
			{
				vertexIndexA = 0;
				vertexIndexB = 0;
				vertexIndexC = 0;
				return false;
			}

			vertexIndexA = triangleScratch[0];
			vertexIndexB = triangleScratch[1];
			vertexIndexC = triangleScratch[2];
			return true;
		}

		/// <summary>
		/// Replaces one triangle. An index that addresses no vertex of this mesh is
		/// refused, so the mesh can never describe a triangle it cannot draw.
		/// </summary>
		public bool SetTriangle(int triangleIndex, int vertexIndexA, int vertexIndexB, int vertexIndexC) =>
			MeshApi.VspMesh_SetTriangle(
				NativeHandle, (uint)triangleIndex, (uint)vertexIndexA, (uint)vertexIndexB, (uint)vertexIndexC) != 0;

		/// <summary>Appends one triangle of three vertex indices.</summary>
		public bool AddTriangle(int vertexIndexA, int vertexIndexB, int vertexIndexC) =>
			MeshApi.VspMesh_AddTriangle(
				NativeHandle, (uint)vertexIndexA, (uint)vertexIndexB, (uint)vertexIndexC) != 0;

		// -----------------------------------------------------------------
		// Derived data
		// -----------------------------------------------------------------

		/// <summary>
		/// Recomputes every normal from the triangles: the area-weighted average of
		/// the faces a vertex belongs to, which is what makes a smooth mesh shade
		/// smoothly and a faceted one keep its creases.
		/// </summary>
		public bool RecalculateNormals() => MeshApi.VspMesh_RecalculateNormals(NativeHandle) != 0;

		/// <summary>
		/// Axis-aligned bounds of the vertices, in the mesh's own space. An empty
		/// mesh has zero bounds.
		/// </summary>
		public void GetBounds(out Vector3 minimum, out Vector3 maximum)
		{
			float[] minimumXyz = new float[3];
			float[] maximumXyz = new float[3];
			if (MeshApi.VspMesh_GetBounds(NativeHandle, minimumXyz, maximumXyz) == 0)
			{
				minimum = Vector3.Zero;
				maximum = Vector3.Zero;
				return;
			}

			minimum = new Vector3(minimumXyz[0], minimumXyz[1], minimumXyz[2]);
			maximum = new Vector3(maximumXyz[0], maximumXyz[1], maximumXyz[2]);
		}

		/// <summary>Empties the mesh: no vertices, no triangles. The mesh itself stays.</summary>
		public bool Clear() => MeshApi.VspMesh_Clear(NativeHandle) != 0;

		/// <summary>Releases the native mesh; every filter that named it stops resolving.</summary>
		public void Destroy()
		{
			MeshApi.VspMesh_Destroy(NativeHandle);
			NativeHandle = 0;
		}
	}
}
