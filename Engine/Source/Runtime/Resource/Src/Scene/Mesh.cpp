#include "Core/RuntimePCH.h"

#include <cmath>

#include "Resource/Scene/Mesh.h"
#include "Resource/Scene/Scene.h"
#include "Core/Logging/Log.h"
#include "Core/Math/Mathf.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Mesh";

	// -------------------------------------------------------------------------
	// Bookkeeping
	// -------------------------------------------------------------------------

	void Mesh::Clear()
	{
		m_VertexPositions.Clear();
		m_VertexNormals.Clear();
		m_VertexTextureCoordinates.Clear();
		m_TriangleIndices.Clear();
	}

	void Mesh::Reset()
	{
		// The payload of a brand-new mesh is no geometry at all; the slot
		// generation and the name are kept (see NativeObject).
		Clear();
	}

	// -------------------------------------------------------------------------
	// Vertices
	// -------------------------------------------------------------------------

	bool Mesh::GetVertexPosition(uint32 uVertexIndex, Vector3& outPosition) const
	{
		if (!IsVertexIndexValid(uVertexIndex))
		{
			LOG_ERROR(kLogTag, "GetVertexPosition: vertex {} is out of the {}-vertex mesh.",
				uVertexIndex, GetVertexCount());
			return false;
		}

		outPosition = m_VertexPositions[uVertexIndex];
		return true;
	}

	bool Mesh::SetVertexPosition(uint32 uVertexIndex, const Vector3& Position)
	{
		if (!IsVertexIndexValid(uVertexIndex))
		{
			LOG_ERROR(kLogTag, "SetVertexPosition: vertex {} is out of the {}-vertex mesh.",
				uVertexIndex, GetVertexCount());
			return false;
		}

		m_VertexPositions[uVertexIndex] = Position;
		return true;
	}

	bool Mesh::GetVertexNormal(uint32 uVertexIndex, Vector3& outNormal) const
	{
		if (!IsVertexIndexValid(uVertexIndex) || uVertexIndex >= m_VertexNormals.GetSize())
		{
			LOG_ERROR(kLogTag, "GetVertexNormal: vertex {} is out of the {}-vertex mesh.",
				uVertexIndex, GetVertexCount());
			return false;
		}

		outNormal = m_VertexNormals[uVertexIndex];
		return true;
	}

	bool Mesh::SetVertexNormal(uint32 uVertexIndex, const Vector3& Normal)
	{
		if (!IsVertexIndexValid(uVertexIndex) || uVertexIndex >= m_VertexNormals.GetSize())
		{
			LOG_ERROR(kLogTag, "SetVertexNormal: vertex {} is out of the {}-vertex mesh.",
				uVertexIndex, GetVertexCount());
			return false;
		}

		m_VertexNormals[uVertexIndex] = Normal;
		return true;
	}

	bool Mesh::GetVertexTextureCoordinate(uint32 uVertexIndex, Vector2& outTextureCoordinate) const
	{
		if (!IsVertexIndexValid(uVertexIndex) || uVertexIndex >= m_VertexTextureCoordinates.GetSize())
		{
			LOG_ERROR(kLogTag, "GetVertexTextureCoordinate: vertex {} is out of the {}-vertex mesh.",
				uVertexIndex, GetVertexCount());
			return false;
		}

		outTextureCoordinate = m_VertexTextureCoordinates[uVertexIndex];
		return true;
	}

	bool Mesh::SetVertexTextureCoordinate(uint32 uVertexIndex, const Vector2& TextureCoordinate)
	{
		if (!IsVertexIndexValid(uVertexIndex) || uVertexIndex >= m_VertexTextureCoordinates.GetSize())
		{
			LOG_ERROR(kLogTag, "SetVertexTextureCoordinate: vertex {} is out of the {}-vertex mesh.",
				uVertexIndex, GetVertexCount());
			return false;
		}

		m_VertexTextureCoordinates[uVertexIndex] = TextureCoordinate;
		return true;
	}

	uint32 Mesh::AddVertex(const Vector3& Position, const Vector3& Normal, const Vector2& TextureCoordinate)
	{
		if (GetVertexCount() >= k_nMaxVertexCount)
		{
			LOG_ERROR(kLogTag, "AddVertex: the mesh already holds the maximum of {} vertices.",
				k_nMaxVertexCount);
			return k_nInvalidVertexIndex;
		}

		// The three arrays are kept in step by construction: a vertex exists in all
		// of them or in none, so no accessor has to guess whether a normal is there.
		m_VertexPositions.Add(Position);
		m_VertexNormals.Add(Normal);
		m_VertexTextureCoordinates.Add(TextureCoordinate);
		return GetVertexCount() - 1u;
	}

	// -------------------------------------------------------------------------
	// Triangles
	// -------------------------------------------------------------------------

	bool Mesh::GetTriangle(
		uint32 uTriangleIndex,
		uint32& outVertexIndexA,
		uint32& outVertexIndexB,
		uint32& outVertexIndexC) const
	{
		if (!IsTriangleIndexValid(uTriangleIndex))
		{
			LOG_ERROR(kLogTag, "GetTriangle: triangle {} is out of the {}-triangle mesh.",
				uTriangleIndex, GetTriangleCount());
			return false;
		}

		const size_t nIndexOffset = static_cast<size_t>(uTriangleIndex) * 3u;
		outVertexIndexA = m_TriangleIndices[nIndexOffset + 0u];
		outVertexIndexB = m_TriangleIndices[nIndexOffset + 1u];
		outVertexIndexC = m_TriangleIndices[nIndexOffset + 2u];
		return true;
	}

	bool Mesh::SetTriangle(uint32 uTriangleIndex, uint32 uVertexIndexA, uint32 uVertexIndexB, uint32 uVertexIndexC)
	{
		if (!IsTriangleIndexValid(uTriangleIndex))
		{
			LOG_ERROR(kLogTag, "SetTriangle: triangle {} is out of the {}-triangle mesh.",
				uTriangleIndex, GetTriangleCount());
			return false;
		}

		// A triangle may not address a vertex that does not exist: the mesh is what
		// a renderer uploads, and an index past the end of the vertex array is a
		// read outside the buffer rather than a shape.
		if (!IsVertexIndexValid(uVertexIndexA) ||
			!IsVertexIndexValid(uVertexIndexB) ||
			!IsVertexIndexValid(uVertexIndexC))
		{
			LOG_ERROR(kLogTag,
				"SetTriangle: the triangle ({}, {}, {}) addresses a vertex outside the {}-vertex mesh.",
				uVertexIndexA, uVertexIndexB, uVertexIndexC, GetVertexCount());
			return false;
		}

		const size_t nIndexOffset = static_cast<size_t>(uTriangleIndex) * 3u;
		m_TriangleIndices[nIndexOffset + 0u] = uVertexIndexA;
		m_TriangleIndices[nIndexOffset + 1u] = uVertexIndexB;
		m_TriangleIndices[nIndexOffset + 2u] = uVertexIndexC;
		return true;
	}

	bool Mesh::AddTriangle(uint32 uVertexIndexA, uint32 uVertexIndexB, uint32 uVertexIndexC)
	{
		if (GetTriangleCount() >= k_nMaxTriangleCount)
		{
			LOG_ERROR(kLogTag, "AddTriangle: the mesh already holds the maximum of {} triangles.",
				k_nMaxTriangleCount);
			return false;
		}

		if (!IsVertexIndexValid(uVertexIndexA) ||
			!IsVertexIndexValid(uVertexIndexB) ||
			!IsVertexIndexValid(uVertexIndexC))
		{
			LOG_ERROR(kLogTag,
				"AddTriangle: the triangle ({}, {}, {}) addresses a vertex outside the {}-vertex mesh.",
				uVertexIndexA, uVertexIndexB, uVertexIndexC, GetVertexCount());
			return false;
		}

		m_TriangleIndices.Add(uVertexIndexA);
		m_TriangleIndices.Add(uVertexIndexB);
		m_TriangleIndices.Add(uVertexIndexC);
		return true;
	}

	// -------------------------------------------------------------------------
	// Bulk access
	// -------------------------------------------------------------------------

	uint32 Mesh::CopyVertexPositions(float* pOutPositionsXyz, uint32 uMaximumVertexCount) const
	{
		if (pOutPositionsXyz == nullptr)
		{
			LOG_ERROR(kLogTag, "CopyVertexPositions: no buffer was given.");
			return 0u;
		}

		const uint32 uVertexCount = GetVertexCount();
		if (uMaximumVertexCount < uVertexCount)
		{
			LOG_ERROR(kLogTag, "CopyVertexPositions: the buffer holds {} of the mesh's {} vertices.",
				uMaximumVertexCount, uVertexCount);
		}

		const uint32 uCopyCount = (uMaximumVertexCount < uVertexCount) ? uMaximumVertexCount : uVertexCount;
		for (uint32 uVertexIndex = 0u; uVertexIndex < uCopyCount; ++uVertexIndex)
		{
			const Vector3& position = m_VertexPositions[uVertexIndex];
			pOutPositionsXyz[(uVertexIndex * 3u) + 0u] = position.fX;
			pOutPositionsXyz[(uVertexIndex * 3u) + 1u] = position.fY;
			pOutPositionsXyz[(uVertexIndex * 3u) + 2u] = position.fZ;
		}
		return uCopyCount;
	}

	uint32 Mesh::CopyVertexNormals(float* pOutNormalsXyz, uint32 uMaximumVertexCount) const
	{
		if (pOutNormalsXyz == nullptr)
		{
			LOG_ERROR(kLogTag, "CopyVertexNormals: no buffer was given.");
			return 0u;
		}

		const uint32 uVertexCount = GetVertexCount();
		if (uMaximumVertexCount < uVertexCount)
		{
			LOG_ERROR(kLogTag, "CopyVertexNormals: the buffer holds {} of the mesh's {} vertices.",
				uMaximumVertexCount, uVertexCount);
		}

		const uint32 uCopyCount = (uMaximumVertexCount < uVertexCount) ? uMaximumVertexCount : uVertexCount;
		for (uint32 uVertexIndex = 0u; uVertexIndex < uCopyCount; ++uVertexIndex)
		{
			const Vector3& normal = m_VertexNormals[uVertexIndex];
			pOutNormalsXyz[(uVertexIndex * 3u) + 0u] = normal.fX;
			pOutNormalsXyz[(uVertexIndex * 3u) + 1u] = normal.fY;
			pOutNormalsXyz[(uVertexIndex * 3u) + 2u] = normal.fZ;
		}
		return uCopyCount;
	}

	uint32 Mesh::CopyVertexTextureCoordinates(float* pOutTextureCoordinatesXy, uint32 uMaximumVertexCount) const
	{
		if (pOutTextureCoordinatesXy == nullptr)
		{
			LOG_ERROR(kLogTag, "CopyVertexTextureCoordinates: no buffer was given.");
			return 0u;
		}

		const uint32 uVertexCount = GetVertexCount();
		if (uMaximumVertexCount < uVertexCount)
		{
			LOG_ERROR(kLogTag, "CopyVertexTextureCoordinates: the buffer holds {} of the mesh's {} vertices.",
				uMaximumVertexCount, uVertexCount);
		}

		const uint32 uCopyCount = (uMaximumVertexCount < uVertexCount) ? uMaximumVertexCount : uVertexCount;
		for (uint32 uVertexIndex = 0u; uVertexIndex < uCopyCount; ++uVertexIndex)
		{
			const Vector2& textureCoordinate = m_VertexTextureCoordinates[uVertexIndex];
			pOutTextureCoordinatesXy[(uVertexIndex * 2u) + 0u] = textureCoordinate.fX;
			pOutTextureCoordinatesXy[(uVertexIndex * 2u) + 1u] = textureCoordinate.fY;
		}
		return uCopyCount;
	}

	uint32 Mesh::CopyTriangles(uint32* pOutVertexIndices, uint32 uMaximumTriangleCount) const
	{
		if (pOutVertexIndices == nullptr)
		{
			LOG_ERROR(kLogTag, "CopyTriangles: no buffer was given.");
			return 0u;
		}

		const uint32 uTriangleCount = GetTriangleCount();
		if (uMaximumTriangleCount < uTriangleCount)
		{
			LOG_ERROR(kLogTag, "CopyTriangles: the buffer holds {} of the mesh's {} triangles.",
				uMaximumTriangleCount, uTriangleCount);
		}

		const uint32 uCopyCount = (uMaximumTriangleCount < uTriangleCount) ? uMaximumTriangleCount : uTriangleCount;
		for (uint32 uIndexOffset = 0u; uIndexOffset < (uCopyCount * 3u); ++uIndexOffset)
		{
			pOutVertexIndices[uIndexOffset] = m_TriangleIndices[uIndexOffset];
		}
		return uCopyCount;
	}

	// -------------------------------------------------------------------------
	// Derived data
	// -------------------------------------------------------------------------

	void Mesh::RecalculateNormals()
	{
		const uint32 uVertexCount = GetVertexCount();
		if (uVertexCount == 0u)
		{
			// An empty mesh has nothing to average: the defined empty result.
			return;
		}

		// Accumulated first, normalized afterwards: a vertex that belongs to
		// several faces has to see all of them before its own normal is decided.
		ArrayList<Vector3> accumulatedNormals;
		accumulatedNormals.Reserve(uVertexCount);
		for (uint32 uVertexIndex = 0u; uVertexIndex < uVertexCount; ++uVertexIndex)
		{
			accumulatedNormals.Add(Vector3::Zero);
		}

		const uint32 uTriangleCount = GetTriangleCount();
		for (uint32 uTriangleIndex = 0u; uTriangleIndex < uTriangleCount; ++uTriangleIndex)
		{
			uint32 uVertexIndexA = 0u;
			uint32 uVertexIndexB = 0u;
			uint32 uVertexIndexC = 0u;
			if (!GetTriangle(uTriangleIndex, uVertexIndexA, uVertexIndexB, uVertexIndexC))
			{
				continue;   // Reported by GetTriangle; the other faces are still averaged.
			}

			const Vector3 edgeAB = m_VertexPositions[uVertexIndexB] - m_VertexPositions[uVertexIndexA];
			const Vector3 edgeAC = m_VertexPositions[uVertexIndexC] - m_VertexPositions[uVertexIndexA];

			// NOT normalized on purpose: the cross product's length is twice the
			// triangle's area, so a large face weighs more at a shared vertex than a
			// sliver does - which is the difference between a smooth shade and a
			// crease that leans towards whichever triangle happened to be listed
			// first. A degenerate face contributes nothing, which is what its zero
			// cross product already says.
			const Vector3 faceNormal = Vector3::Cross(edgeAB, edgeAC);
			accumulatedNormals[uVertexIndexA] += faceNormal;
			accumulatedNormals[uVertexIndexB] += faceNormal;
			accumulatedNormals[uVertexIndexC] += faceNormal;
		}

		m_VertexNormals.Clear();
		m_VertexNormals.Reserve(uVertexCount);
		for (uint32 uVertexIndex = 0u; uVertexIndex < uVertexCount; ++uVertexIndex)
		{
			const Vector3& accumulatedNormal = accumulatedNormals[uVertexIndex];
			if (accumulatedNormal.GetLengthSquared() > 0.0f)
			{
				m_VertexNormals.Add(accumulatedNormal.GetNormalized());
			}
			else
			{
				// No face uses this vertex (or every face that does is degenerate):
				// the engine's up is the defined value, so a normal is never zero
				// and a shader never has to special-case one.
				m_VertexNormals.Add(Vector3::UnitY);
			}
		}
	}

	void Mesh::CalculateBounds(Vector3& outMinimum, Vector3& outMaximum) const
	{
		outMinimum = Vector3::Zero;
		outMaximum = Vector3::Zero;

		if (m_VertexPositions.IsEmpty())
		{
			// An empty mesh has empty bounds; zero is the defined answer.
			return;
		}

		outMinimum = m_VertexPositions[0];
		outMaximum = outMinimum;
		for (size_t nVertexIndex = 1u; nVertexIndex < m_VertexPositions.GetSize(); ++nVertexIndex)
		{
			const Vector3& position = m_VertexPositions[nVertexIndex];
			outMinimum = Vector3::Min(outMinimum, position);
			outMaximum = Vector3::Max(outMaximum, position);
		}
	}

	// -------------------------------------------------------------------------
	// Generators
	// -------------------------------------------------------------------------

	namespace
	{
		// The mesh a generator works on. CreateMesh already logged when it could not
		// hand one out, so the generator only has to give up.
		Mesh* ResolveGeneratedMesh(NativeObjectHandle uMeshHandle, const char* pGeneratorName)
		{
			Mesh* pMesh = Scene::Get().FindMesh(uMeshHandle);
			if (pMesh == nullptr)
			{
				LOG_ERROR(kLogTag, "{}: the mesh could not be created.", pGeneratorName);
			}
			return pMesh;
		}

		// True when a shape of that many vertices and triangles fits the limits. The
		// counts arrive from callers, so the products behind them are checked in 64
		// bits: a caller asking for 4 billion subdivisions must be refused, not
		// wrapped around into a small number.
		bool IsShapeWithinLimits(
			const char* pGeneratorName,
			uint64 uVertexCount,
			uint64 uTriangleCount)
		{
			if (uVertexCount > static_cast<uint64>(Mesh::k_nMaxVertexCount))
			{
				LOG_ERROR(kLogTag, "{}: the shape needs {} vertices, more than the {} a mesh may hold.",
					pGeneratorName, uVertexCount, Mesh::k_nMaxVertexCount);
				return false;
			}
			if (uTriangleCount > static_cast<uint64>(Mesh::k_nMaxTriangleCount))
			{
				LOG_ERROR(kLogTag, "{}: the shape needs {} triangles, more than the {} a mesh may hold.",
					pGeneratorName, uTriangleCount, Mesh::k_nMaxTriangleCount);
				return false;
			}
			return true;
		}
	}

	NativeObjectHandle Mesh::CreateCube(float fSize)
	{
		if (!(fSize > 0.0f))
		{
			LOG_ERROR(kLogTag, "CreateCube: the size ({}) must be greater than zero.", fSize);
			return k_nInvalidObjectHandle;
		}

		// Six faces of four vertices each: 24 vertices, not 8, because a cube's
		// normals and texture coordinates are per FACE - a shared corner would give
		// every face the same normal and the cube would shade like a ball.
		if (!IsShapeWithinLimits("CreateCube", 24u, 12u))
		{
			return k_nInvalidObjectHandle;
		}

		Mesh* pMesh = ResolveGeneratedMesh(Scene::Get().CreateMesh("Cube"), "CreateCube");
		if (pMesh == nullptr)
		{
			return k_nInvalidObjectHandle;
		}

		// Each face is described by its outward normal and the two axes its corners
		// run along; right x up is the normal, so the corners below are wound
		// counter-clockwise seen from OUTSIDE the cube - the winding a back-face
		// culling pipeline expects.
		struct CubeFace
		{
			Vector3 Normal;
			Vector3 Right;
			Vector3 Up;
		};

		static const CubeFace k_CubeFaces[6] =
		{
			{ Vector3(1.0f, 0.0f, 0.0f),  Vector3(0.0f, 0.0f, -1.0f), Vector3(0.0f, 1.0f, 0.0f) },
			{ Vector3(-1.0f, 0.0f, 0.0f), Vector3(0.0f, 0.0f, 1.0f),  Vector3(0.0f, 1.0f, 0.0f) },
			{ Vector3(0.0f, 1.0f, 0.0f),  Vector3(1.0f, 0.0f, 0.0f),  Vector3(0.0f, 0.0f, -1.0f) },
			{ Vector3(0.0f, -1.0f, 0.0f), Vector3(1.0f, 0.0f, 0.0f),  Vector3(0.0f, 0.0f, 1.0f) },
			{ Vector3(0.0f, 0.0f, 1.0f),  Vector3(1.0f, 0.0f, 0.0f),  Vector3(0.0f, 1.0f, 0.0f) },
			{ Vector3(0.0f, 0.0f, -1.0f), Vector3(-1.0f, 0.0f, 0.0f), Vector3(0.0f, 1.0f, 0.0f) },
		};

		const float fHalfSize = fSize * 0.5f;
		for (uint32 uFaceIndex = 0u; uFaceIndex < 6u; ++uFaceIndex)
		{
			const CubeFace& face = k_CubeFaces[uFaceIndex];
			const Vector3 faceCenter = face.Normal * fHalfSize;
			const Vector3 rightOffset = face.Right * fHalfSize;
			const Vector3 upOffset = face.Up * fHalfSize;

			// (0,0) at the face's bottom-left corner, (1,1) at its top-right, with U
			// running along the face's right axis and V along its up axis.
			const uint32 uBaseVertex = pMesh->AddVertex(
				faceCenter - rightOffset - upOffset, face.Normal, Vector2(0.0f, 0.0f));
			pMesh->AddVertex(faceCenter + rightOffset - upOffset, face.Normal, Vector2(1.0f, 0.0f));
			pMesh->AddVertex(faceCenter + rightOffset + upOffset, face.Normal, Vector2(1.0f, 1.0f));
			pMesh->AddVertex(faceCenter - rightOffset + upOffset, face.Normal, Vector2(0.0f, 1.0f));

			pMesh->AddTriangle(uBaseVertex + 0u, uBaseVertex + 1u, uBaseVertex + 2u);
			pMesh->AddTriangle(uBaseVertex + 0u, uBaseVertex + 2u, uBaseVertex + 3u);
		}

		return pMesh->GetHandle();
	}

	NativeObjectHandle Mesh::CreatePlane(
		float fWidth,
		float fDepth,
		uint32 uSubdivisionX,
		uint32 uSubdivisionZ)
	{
		if (!(fWidth > 0.0f) || !(fDepth > 0.0f))
		{
			LOG_ERROR(kLogTag, "CreatePlane: the size ({} x {}) must be greater than zero.", fWidth, fDepth);
			return k_nInvalidObjectHandle;
		}
		if (uSubdivisionX == 0u || uSubdivisionZ == 0u)
		{
			LOG_ERROR(kLogTag, "CreatePlane: the subdivision ({} x {}) needs at least one cell per axis.",
				uSubdivisionX, uSubdivisionZ);
			return k_nInvalidObjectHandle;
		}

		// A grid of (x + 1) by (z + 1) vertices, two triangles per cell.
		const uint64 uVertexCount = (static_cast<uint64>(uSubdivisionX) + 1u) * (static_cast<uint64>(uSubdivisionZ) + 1u);
		const uint64 uTriangleCount = static_cast<uint64>(uSubdivisionX) * static_cast<uint64>(uSubdivisionZ) * 2u;
		if (!IsShapeWithinLimits("CreatePlane", uVertexCount, uTriangleCount))
		{
			return k_nInvalidObjectHandle;
		}

		Mesh* pMesh = ResolveGeneratedMesh(Scene::Get().CreateMesh("Plane"), "CreatePlane");
		if (pMesh == nullptr)
		{
			return k_nInvalidObjectHandle;
		}

		// The plane lies in the engine's XZ plane and faces +Y - the ground a game
		// stands on - centred on the object's origin.
		const uint32 uVertexCountX = uSubdivisionX + 1u;
		const float fHalfWidth = fWidth * 0.5f;
		const float fHalfDepth = fDepth * 0.5f;
		const float fStepX = fWidth / static_cast<float>(uSubdivisionX);
		const float fStepZ = fDepth / static_cast<float>(uSubdivisionZ);

		for (uint32 uVertexZ = 0u; uVertexZ < (uSubdivisionZ + 1u); ++uVertexZ)
		{
			for (uint32 uVertexX = 0u; uVertexX < uVertexCountX; ++uVertexX)
			{
				const float fPositionX = (-fHalfWidth) + (static_cast<float>(uVertexX) * fStepX);
				const float fPositionZ = (-fHalfDepth) + (static_cast<float>(uVertexZ) * fStepZ);
				pMesh->AddVertex(
					Vector3(fPositionX, 0.0f, fPositionZ),
					Vector3::UnitY,
					Vector2(
						static_cast<float>(uVertexX) / static_cast<float>(uSubdivisionX),
						static_cast<float>(uVertexZ) / static_cast<float>(uSubdivisionZ)));
			}
		}

		for (uint32 uCellZ = 0u; uCellZ < uSubdivisionZ; ++uCellZ)
		{
			for (uint32 uCellX = 0u; uCellX < uSubdivisionX; ++uCellX)
			{
				const uint32 uVertexA = (uCellZ * uVertexCountX) + uCellX;
				const uint32 uVertexB = uVertexA + 1u;
				const uint32 uVertexC = uVertexA + uVertexCountX;
				const uint32 uVertexD = uVertexC + 1u;

				// Wound so the geometric normal is +Y: seen from above (the side the
				// plane faces) the corners run counter-clockwise.
				pMesh->AddTriangle(uVertexA, uVertexC, uVertexB);
				pMesh->AddTriangle(uVertexB, uVertexC, uVertexD);
			}
		}

		return pMesh->GetHandle();
	}

	NativeObjectHandle Mesh::CreateSphere(float fRadius, uint32 uSegmentCount, uint32 uRingCount)
	{
		if (!(fRadius > 0.0f))
		{
			LOG_ERROR(kLogTag, "CreateSphere: the radius ({}) must be greater than zero.", fRadius);
			return k_nInvalidObjectHandle;
		}
		if (uSegmentCount < 3u || uRingCount < 2u)
		{
			LOG_ERROR(kLogTag,
				"CreateSphere: {} segment(s) and {} ring(s) cannot enclose a volume (3 and 2 are the minimums).",
				uSegmentCount, uRingCount);
			return k_nInvalidObjectHandle;
		}

		// UV sphere: (rings + 1) rows of (segments + 1) vertices - the extra row and
		// column are the duplicated seam, which is what lets the texture coordinates
		// run 0..1 instead of wrapping back to the first vertex.
		const uint64 uVertexCount =
			(static_cast<uint64>(uRingCount) + 1u) * (static_cast<uint64>(uSegmentCount) + 1u);
		const uint64 uTriangleCount =
			static_cast<uint64>(uSegmentCount) * static_cast<uint64>(uRingCount) * 2u;
		if (!IsShapeWithinLimits("CreateSphere", uVertexCount, uTriangleCount))
		{
			return k_nInvalidObjectHandle;
		}

		Mesh* pMesh = ResolveGeneratedMesh(Scene::Get().CreateMesh("Sphere"), "CreateSphere");
		if (pMesh == nullptr)
		{
			return k_nInvalidObjectHandle;
		}

		// The engine's own pi, so the sphere is built with the same constant every
		// other angle in the engine is.
		const float fPi = Mathf::PI;
		for (uint32 uRingIndex = 0u; uRingIndex <= uRingCount; ++uRingIndex)
		{
			// 0 at the +Y pole, pi at the -Y pole.
			const float fPolarAngle = fPi * (static_cast<float>(uRingIndex) / static_cast<float>(uRingCount));
			const float fRingRadius = std::sin(fPolarAngle);
			const float fRingHeight = std::cos(fPolarAngle);

			for (uint32 uSegmentIndex = 0u; uSegmentIndex <= uSegmentCount; ++uSegmentIndex)
			{
				const float fAzimuth = 2.0f * fPi * (static_cast<float>(uSegmentIndex) / static_cast<float>(uSegmentCount));
				const Vector3 direction(
					fRingRadius * std::cos(fAzimuth),
					fRingHeight,
					fRingRadius * std::sin(fAzimuth));

				// The direction IS the normal on a sphere, so no face has to be
				// averaged to shade it smoothly.
				pMesh->AddVertex(
					direction * fRadius,
					direction,
					Vector2(
						static_cast<float>(uSegmentIndex) / static_cast<float>(uSegmentCount),
						static_cast<float>(uRingIndex) / static_cast<float>(uRingCount)));
			}
		}

		const uint32 uRowVertexCount = uSegmentCount + 1u;
		for (uint32 uRingIndex = 0u; uRingIndex < uRingCount; ++uRingIndex)
		{
			for (uint32 uSegmentIndex = 0u; uSegmentIndex < uSegmentCount; ++uSegmentIndex)
			{
				const uint32 uVertexA = (uRingIndex * uRowVertexCount) + uSegmentIndex;
				const uint32 uVertexB = uVertexA + 1u;
				const uint32 uVertexC = uVertexA + uRowVertexCount;
				const uint32 uVertexD = uVertexC + 1u;

				// The quad (A, B over C, D) split into two triangles wound so the
				// geometric normal points AWAY from the centre. At the poles one of
				// the two collapses onto a point, so it is not added at all.
				if (uRingIndex > 0u)
				{
					pMesh->AddTriangle(uVertexA, uVertexB, uVertexC);
				}
				if ((uRingIndex + 1u) < uRingCount)
				{
					pMesh->AddTriangle(uVertexB, uVertexD, uVertexC);
				}
			}
		}

		return pMesh->GetHandle();
	}
}
