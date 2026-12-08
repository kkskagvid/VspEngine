#pragma once

#include "Resource/Scene/Object.h"
#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Math/Vector2.h"
#include "Core/Math/Vector3.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Mesh
	// -------------------------------------------------------------------------
	// The GEOMETRY of an object: vertex positions, normals and texture
	// coordinates, plus triangles that address the vertices three at a time.
	//
	// A mesh is a NativeObject of its own kind - like a Shader or a Material it
	// is scene data a game creates and a component points at, not a component
	// itself - so one mesh can be shared by several objects and a destroyed mesh
	// simply stops resolving for whichever filter pointed at it.
	//
	// The data is held as ARRAYS (one entry per vertex, three indices per
	// triangle) rather than as one packed float blob, so a caller reads and writes
	// one vertex without touching its neighbours and a generator builds a shape in
	// the order it thinks in. The two capacity limits below are what keep a
	// runaway generator from turning a frame into a minute; an operation that
	// would exceed one is refused, with the reason logged, never grown without
	// bound.
	//
	// A vertex is added with its own normal and texture coordinate, and a mesh
	// whose normals nobody set gets them from RecalculateNormals(). The three
	// generators at the bottom build the shapes the engine can produce itself.
	//
	// Nothing here throws: an out-of-range index, an unusable buffer or a shape
	// that would exceed a limit is logged and answered with false, 0 or the empty
	// value.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only template.
	class RUNTIME_API Mesh : public NativeObject
	{
	public:
		// Most vertices one mesh may carry. A mesh is built once and drawn many
		// times, so this is a sanity bound on what a generator or a file may
		// describe rather than a memory budget.
		static constexpr uint32 k_nMaxVertexCount = 65536;

		// Most triangles one mesh may carry (three vertex indices each).
		static constexpr uint32 k_nMaxTriangleCount = 65536;

		// Index AddVertex answers with when the vertex could not be added.
		static constexpr uint32 k_nInvalidVertexIndex = 0xFFFFFFFFu;

		// -------- Bookkeeping --------
		// Empties the mesh: no vertices, no triangles.
		void Clear();

		// Puts every PAYLOAD field back to the value the constructor gives it, i.e.
		// empties the geometry of a recycled slot; the slot generation is kept (see
		// NativeObject).
		void Reset();

		uint32 GetVertexCount() const { return static_cast<uint32>(m_VertexPositions.GetSize()); }
		uint32 GetTriangleCount() const { return static_cast<uint32>(m_TriangleIndices.GetSize()) / 3u; }

		// -------- Vertices --------
		// One vertex at a time. Every getter and setter validates the index, so an
		// out-of-range one is reported instead of reading outside the arrays.
		bool GetVertexPosition(uint32 uVertexIndex, Vector3& outPosition) const;
		bool SetVertexPosition(uint32 uVertexIndex, const Vector3& Position);

		bool GetVertexNormal(uint32 uVertexIndex, Vector3& outNormal) const;
		bool SetVertexNormal(uint32 uVertexIndex, const Vector3& Normal);

		bool GetVertexTextureCoordinate(uint32 uVertexIndex, Vector2& outTextureCoordinate) const;
		bool SetVertexTextureCoordinate(uint32 uVertexIndex, const Vector2& TextureCoordinate);

		// Appends one vertex and returns its index, or k_nInvalidVertexIndex when
		// the mesh is full. The normal and the texture coordinate are stored as
		// they are given.
		uint32 AddVertex(const Vector3& Position, const Vector3& Normal, const Vector2& TextureCoordinate);

		// -------- Triangles --------
		// One triangle at a time: three vertex indices. A setter refuses an index
		// that addresses no vertex of this mesh, so it can never describe a
		// triangle it cannot draw.
		bool GetTriangle(
			uint32 uTriangleIndex,
			uint32& outVertexIndexA,
			uint32& outVertexIndexB,
			uint32& outVertexIndexC) const;
		bool SetTriangle(uint32 uTriangleIndex, uint32 uVertexIndexA, uint32 uVertexIndexB, uint32 uVertexIndexC);
		bool AddTriangle(uint32 uVertexIndexA, uint32 uVertexIndexB, uint32 uVertexIndexC);

		// -------- Bulk access --------
		// The whole array in ONE call, which is what a caller that reads or uploads
		// a mesh wants: a per-vertex call across the interop boundary would be
		// thousands of round trips for one shape. Each returns the number of
		// elements written; a buffer smaller than the mesh is reported, because the
		// caller was told the count by GetVertexCount/GetTriangleCount and sized it
		// wrong.
		uint32 CopyVertexPositions(float* pOutPositionsXyz, uint32 uMaximumVertexCount) const;
		uint32 CopyVertexNormals(float* pOutNormalsXyz, uint32 uMaximumVertexCount) const;
		uint32 CopyVertexTextureCoordinates(float* pOutTextureCoordinatesXy, uint32 uMaximumVertexCount) const;
		uint32 CopyTriangles(uint32* pOutVertexIndices, uint32 uMaximumTriangleCount) const;

		// -------- Derived data --------
		// Recomputes every normal from the triangles: the area-weighted average of
		// the faces a vertex belongs to. A vertex no triangle uses gets the
		// engine's up, which is a defined value rather than a zero normal.
		void RecalculateNormals();

		// Axis-aligned bounds of the vertices, in the mesh's own space. An empty
		// mesh has zero bounds.
		void CalculateBounds(Vector3& outMinimum, Vector3& outMaximum) const;

		// -------- Generators --------
		// The shapes the engine can build itself. Each returns the handle of a new
		// mesh, or the invalid handle - with the reason logged - when a parameter is
		// unusable or the shape would exceed one of the limits above.
		static NativeObjectHandle CreateCube(float fSize);
		static NativeObjectHandle CreatePlane(float fWidth, float fDepth, uint32 uSubdivisionX, uint32 uSubdivisionZ);
		static NativeObjectHandle CreateSphere(float fRadius, uint32 uSegmentCount, uint32 uRingCount);

	private:
		// True when the index addresses a vertex of this mesh.
		bool IsVertexIndexValid(uint32 uVertexIndex) const { return uVertexIndex < GetVertexCount(); }

		// True when the index addresses a triangle of this mesh.
		bool IsTriangleIndexValid(uint32 uTriangleIndex) const { return uTriangleIndex < GetTriangleCount(); }

		ArrayList<Vector3> m_VertexPositions;
		ArrayList<Vector3> m_VertexNormals;
		ArrayList<Vector2> m_VertexTextureCoordinates;

		// Three entries per triangle, in triangle order.
		ArrayList<uint32> m_TriangleIndices;
	};
#pragma warning(pop)
}
