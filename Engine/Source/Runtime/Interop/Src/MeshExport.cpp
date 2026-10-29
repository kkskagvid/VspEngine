#include "Core/RuntimePCH.h"

#include "World/Mesh.h"
#include "Render/MeshFilter.h"
#include "Render/MeshRenderer.h"
#include "World/Scene.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Interop/InteropExport.h"

// -------------------------------------------------------------------------
// Mesh exports consumed by managed code (C# -> C++ direction).
// VspEngine's Mesh / MeshFilter / MeshRenderer classes P/Invoke these exact
// names from EngineHost.dll.
//
// They are the thin, plain-data half of the three classes: a mesh is created
// here, filled vertex by vertex (or built by one of the three generators), and
// read back either one vertex at a time or - the way a caller usually wants it -
// as whole arrays through the Copy* functions, so reading a mesh is one call
// rather than one per vertex.
//
// Every function validates what it was handed, reports what is wrong INSIDE
// itself (VSP_LOG_ERROR) and answers with false, 0 or the empty value; nothing
// throws and no buffer is ever read or written past what the caller said it
// holds.
// -------------------------------------------------------------------------

static constexpr const char* kLogTag = "MeshExports";

namespace
{
	// The mesh behind a handle for an operation that WRITES it, or null (with the
	// reason logged) when the handle is not a live mesh.
	Vsp::Mesh* ResolveMeshForWrite(uint32 uMeshHandle, const char* pFunctionName)
	{
		Vsp::Mesh* pMesh = Vsp::Scene::Get().FindMesh(uMeshHandle);
		if (pMesh == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the mesh handle {} is not a live mesh.",
				pFunctionName, static_cast<uint32>(uMeshHandle));
		}
		return pMesh;
	}

	// The same lookup for an operation that only READS the mesh.
	const Vsp::Mesh* ResolveMeshForRead(uint32 uMeshHandle, const char* pFunctionName)
	{
		const Vsp::Mesh* pMesh = Vsp::Scene::Get().FindMesh(uMeshHandle);
		if (pMesh == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the mesh handle {} is not a live mesh.",
				pFunctionName, static_cast<uint32>(uMeshHandle));
		}
		return pMesh;
	}

	// True when the caller handed in a buffer to receive a value.
	bool IsOutputBufferUsable(const void* pBuffer, const char* pFunctionName, const char* pWhat)
	{
		if (pBuffer == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: no buffer was given for the {}.", pFunctionName, pWhat);
			return false;
		}
		return true;
	}

	// Builds a VspString from caller UTF-8 text, tolerating a null pointer.
	Vsp::VspString MakeText(const char* pTextUtf8)
	{
		return pTextUtf8 != nullptr ? Vsp::VspString(pTextUtf8) : Vsp::VspString();
	}
}

// -------- Mesh: creation / lifetime --------

CSHARP_EXPORT uint32 VspMesh_Create(const char* pNameUtf8)
{
	return Vsp::Scene::Get().CreateMesh(MakeText(pNameUtf8));
}

CSHARP_EXPORT int32 VspMesh_Destroy(uint32 uMeshHandle)
{
	return Vsp::Scene::Get().DestroyMesh(uMeshHandle) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMesh_IsValid(uint32 uMeshHandle)
{
	return Vsp::Scene::Get().FindMesh(uMeshHandle) != nullptr ? 1 : 0;
}

CSHARP_EXPORT uint32 VspScene_GetLiveMeshCount()
{
	return Vsp::Scene::Get().GetLiveMeshCount();
}

CSHARP_EXPORT uint32 VspScene_GetMeshHandle(uint32 uLiveMeshIndex)
{
	return Vsp::Scene::Get().GetLiveMeshHandle(uLiveMeshIndex);
}

// -------- Mesh: counts and clearing --------

CSHARP_EXPORT uint32 VspMesh_GetVertexCount(uint32 uMeshHandle)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetVertexCount");
	return pMesh != nullptr ? pMesh->GetVertexCount() : 0u;
}

CSHARP_EXPORT uint32 VspMesh_GetTriangleCount(uint32 uMeshHandle)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetTriangleCount");
	return pMesh != nullptr ? pMesh->GetTriangleCount() : 0u;
}

CSHARP_EXPORT int32 VspMesh_Clear(uint32 uMeshHandle)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_Clear");
	if (pMesh == nullptr)
	{
		return 0;
	}

	pMesh->Clear();
	return 1;
}

// -------- Mesh: vertices --------

CSHARP_EXPORT int32 VspMesh_GetVertexPosition(uint32 uMeshHandle, uint32 uVertexIndex, float* pOutPositionXyz)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetVertexPosition");
	if (pMesh == nullptr || !IsOutputBufferUsable(pOutPositionXyz, "VspMesh_GetVertexPosition", "position"))
	{
		return 0;
	}

	Vsp::Vector3 position;
	if (!pMesh->GetVertexPosition(uVertexIndex, position))
	{
		return 0;
	}

	pOutPositionXyz[0] = position.fX;
	pOutPositionXyz[1] = position.fY;
	pOutPositionXyz[2] = position.fZ;
	return 1;
}

CSHARP_EXPORT int32 VspMesh_SetVertexPosition(
	uint32 uMeshHandle,
	uint32 uVertexIndex,
	float fPositionX,
	float fPositionY,
	float fPositionZ)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_SetVertexPosition");
	if (pMesh == nullptr)
	{
		return 0;
	}

	return pMesh->SetVertexPosition(uVertexIndex, Vsp::Vector3(fPositionX, fPositionY, fPositionZ)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMesh_GetVertexNormal(uint32 uMeshHandle, uint32 uVertexIndex, float* pOutNormalXyz)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetVertexNormal");
	if (pMesh == nullptr || !IsOutputBufferUsable(pOutNormalXyz, "VspMesh_GetVertexNormal", "normal"))
	{
		return 0;
	}

	Vsp::Vector3 normal;
	if (!pMesh->GetVertexNormal(uVertexIndex, normal))
	{
		return 0;
	}

	pOutNormalXyz[0] = normal.fX;
	pOutNormalXyz[1] = normal.fY;
	pOutNormalXyz[2] = normal.fZ;
	return 1;
}

CSHARP_EXPORT int32 VspMesh_SetVertexNormal(
	uint32 uMeshHandle,
	uint32 uVertexIndex,
	float fNormalX,
	float fNormalY,
	float fNormalZ)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_SetVertexNormal");
	if (pMesh == nullptr)
	{
		return 0;
	}

	return pMesh->SetVertexNormal(uVertexIndex, Vsp::Vector3(fNormalX, fNormalY, fNormalZ)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMesh_GetVertexTextureCoordinate(
	uint32 uMeshHandle,
	uint32 uVertexIndex,
	float* pOutTextureCoordinateXy)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetVertexTextureCoordinate");
	if (pMesh == nullptr ||
		!IsOutputBufferUsable(pOutTextureCoordinateXy, "VspMesh_GetVertexTextureCoordinate", "texture coordinate"))
	{
		return 0;
	}

	Vsp::Vector2 textureCoordinate;
	if (!pMesh->GetVertexTextureCoordinate(uVertexIndex, textureCoordinate))
	{
		return 0;
	}

	pOutTextureCoordinateXy[0] = textureCoordinate.fX;
	pOutTextureCoordinateXy[1] = textureCoordinate.fY;
	return 1;
}

CSHARP_EXPORT int32 VspMesh_SetVertexTextureCoordinate(
	uint32 uMeshHandle,
	uint32 uVertexIndex,
	float fTextureCoordinateU,
	float fTextureCoordinateV)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_SetVertexTextureCoordinate");
	if (pMesh == nullptr)
	{
		return 0;
	}

	return pMesh->SetVertexTextureCoordinate(
		uVertexIndex, Vsp::Vector2(fTextureCoordinateU, fTextureCoordinateV)) ? 1 : 0;
}

// Returns the index of the new vertex, or -1 when it could not be added (no live
// mesh, or the mesh is full); 0 is a valid index, which is why the failure is
// negative rather than zero here.
CSHARP_EXPORT int32 VspMesh_AddVertex(
	uint32 uMeshHandle,
	float fPositionX,
	float fPositionY,
	float fPositionZ,
	float fNormalX,
	float fNormalY,
	float fNormalZ,
	float fTextureCoordinateU,
	float fTextureCoordinateV)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_AddVertex");
	if (pMesh == nullptr)
	{
		return -1;
	}

	const uint32 uVertexIndex = pMesh->AddVertex(
		Vsp::Vector3(fPositionX, fPositionY, fPositionZ),
		Vsp::Vector3(fNormalX, fNormalY, fNormalZ),
		Vsp::Vector2(fTextureCoordinateU, fTextureCoordinateV));

	if (uVertexIndex == Vsp::Mesh::k_nInvalidVertexIndex)
	{
		return -1;
	}
	return static_cast<int32>(uVertexIndex);
}

// -------- Mesh: triangles --------

CSHARP_EXPORT int32 VspMesh_GetTriangle(
	uint32 uMeshHandle,
	uint32 uTriangleIndex,
	uint32* pOutVertexIndices)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetTriangle");
	if (pMesh == nullptr || !IsOutputBufferUsable(pOutVertexIndices, "VspMesh_GetTriangle", "three vertex indices"))
	{
		return 0;
	}

	uint32 uVertexIndexA = 0u;
	uint32 uVertexIndexB = 0u;
	uint32 uVertexIndexC = 0u;
	if (!pMesh->GetTriangle(uTriangleIndex, uVertexIndexA, uVertexIndexB, uVertexIndexC))
	{
		return 0;
	}

	pOutVertexIndices[0] = uVertexIndexA;
	pOutVertexIndices[1] = uVertexIndexB;
	pOutVertexIndices[2] = uVertexIndexC;
	return 1;
}

CSHARP_EXPORT int32 VspMesh_SetTriangle(
	uint32 uMeshHandle,
	uint32 uTriangleIndex,
	uint32 uVertexIndexA,
	uint32 uVertexIndexB,
	uint32 uVertexIndexC)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_SetTriangle");
	if (pMesh == nullptr)
	{
		return 0;
	}

	return pMesh->SetTriangle(uTriangleIndex, uVertexIndexA, uVertexIndexB, uVertexIndexC) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMesh_AddTriangle(
	uint32 uMeshHandle,
	uint32 uVertexIndexA,
	uint32 uVertexIndexB,
	uint32 uVertexIndexC)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_AddTriangle");
	if (pMesh == nullptr)
	{
		return 0;
	}

	return pMesh->AddTriangle(uVertexIndexA, uVertexIndexB, uVertexIndexC) ? 1 : 0;
}

// -------- Mesh: bulk arrays --------

CSHARP_EXPORT uint32 VspMesh_CopyVertexPositions(
	uint32 uMeshHandle,
	float* pOutPositionsXyz,
	uint32 uMaximumVertexCount)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_CopyVertexPositions");
	if (pMesh == nullptr || !IsOutputBufferUsable(pOutPositionsXyz, "VspMesh_CopyVertexPositions", "positions"))
	{
		return 0u;
	}

	return pMesh->CopyVertexPositions(pOutPositionsXyz, uMaximumVertexCount);
}

CSHARP_EXPORT uint32 VspMesh_CopyVertexNormals(
	uint32 uMeshHandle,
	float* pOutNormalsXyz,
	uint32 uMaximumVertexCount)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_CopyVertexNormals");
	if (pMesh == nullptr || !IsOutputBufferUsable(pOutNormalsXyz, "VspMesh_CopyVertexNormals", "normals"))
	{
		return 0u;
	}

	return pMesh->CopyVertexNormals(pOutNormalsXyz, uMaximumVertexCount);
}

CSHARP_EXPORT uint32 VspMesh_CopyVertexTextureCoordinates(
	uint32 uMeshHandle,
	float* pOutTextureCoordinatesXy,
	uint32 uMaximumVertexCount)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_CopyVertexTextureCoordinates");
	if (pMesh == nullptr ||
		!IsOutputBufferUsable(pOutTextureCoordinatesXy, "VspMesh_CopyVertexTextureCoordinates", "texture coordinates"))
	{
		return 0u;
	}

	return pMesh->CopyVertexTextureCoordinates(pOutTextureCoordinatesXy, uMaximumVertexCount);
}

CSHARP_EXPORT uint32 VspMesh_CopyTriangles(
	uint32 uMeshHandle,
	uint32* pOutVertexIndices,
	uint32 uMaximumTriangleCount)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_CopyTriangles");
	if (pMesh == nullptr || !IsOutputBufferUsable(pOutVertexIndices, "VspMesh_CopyTriangles", "triangle indices"))
	{
		return 0u;
	}

	return pMesh->CopyTriangles(pOutVertexIndices, uMaximumTriangleCount);
}

// -------- Mesh: derived data --------

CSHARP_EXPORT int32 VspMesh_RecalculateNormals(uint32 uMeshHandle)
{
	Vsp::Mesh* pMesh = ResolveMeshForWrite(uMeshHandle, "VspMesh_RecalculateNormals");
	if (pMesh == nullptr)
	{
		return 0;
	}

	pMesh->RecalculateNormals();
	return 1;
}

CSHARP_EXPORT int32 VspMesh_GetBounds(uint32 uMeshHandle, float* pOutMinimumXyz, float* pOutMaximumXyz)
{
	const Vsp::Mesh* pMesh = ResolveMeshForRead(uMeshHandle, "VspMesh_GetBounds");
	if (pMesh == nullptr ||
		!IsOutputBufferUsable(pOutMinimumXyz, "VspMesh_GetBounds", "minimum") ||
		!IsOutputBufferUsable(pOutMaximumXyz, "VspMesh_GetBounds", "maximum"))
	{
		return 0;
	}

	Vsp::Vector3 minimum;
	Vsp::Vector3 maximum;
	pMesh->CalculateBounds(minimum, maximum);

	pOutMinimumXyz[0] = minimum.fX;
	pOutMinimumXyz[1] = minimum.fY;
	pOutMinimumXyz[2] = minimum.fZ;
	pOutMaximumXyz[0] = maximum.fX;
	pOutMaximumXyz[1] = maximum.fY;
	pOutMaximumXyz[2] = maximum.fZ;
	return 1;
}

// -------- Mesh: generators --------

CSHARP_EXPORT uint32 VspMesh_CreateCube(float fSize)
{
	return Vsp::Mesh::CreateCube(fSize);
}

CSHARP_EXPORT uint32 VspMesh_CreatePlane(float fWidth, float fDepth, uint32 uSubdivisionX, uint32 uSubdivisionZ)
{
	return Vsp::Mesh::CreatePlane(fWidth, fDepth, uSubdivisionX, uSubdivisionZ);
}

CSHARP_EXPORT uint32 VspMesh_CreateSphere(float fRadius, uint32 uSegmentCount, uint32 uRingCount)
{
	return Vsp::Mesh::CreateSphere(fRadius, uSegmentCount, uRingCount);
}

// -------- MeshFilter --------

CSHARP_EXPORT uint32 VspMeshFilter_Create(uint32 uGameObjectHandle)
{
	return Vsp::MeshFilter::Create(uGameObjectHandle);
}

CSHARP_EXPORT int32 VspMeshFilter_Destroy(uint32 uMeshFilterHandle)
{
	return Vsp::MeshFilter::Destroy(uMeshFilterHandle) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshFilter_IsValid(uint32 uMeshFilterHandle)
{
	return Vsp::MeshFilter(uMeshFilterHandle).IsValid() ? 1 : 0;
}

CSHARP_EXPORT uint32 VspMeshFilter_GetOwnerGameObject(uint32 uMeshFilterHandle)
{
	return Vsp::MeshFilter(uMeshFilterHandle).GetOwnerGameObjectHandle();
}

CSHARP_EXPORT uint32 VspMeshFilter_GetMesh(uint32 uMeshFilterHandle)
{
	return Vsp::MeshFilter(uMeshFilterHandle).GetMeshHandle();
}

CSHARP_EXPORT int32 VspMeshFilter_SetMesh(uint32 uMeshFilterHandle, uint32 uMeshHandle)
{
	return Vsp::MeshFilter(uMeshFilterHandle).SetMeshHandle(uMeshHandle) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshFilter_IsEnabled(uint32 uMeshFilterHandle)
{
	return Vsp::MeshFilter(uMeshFilterHandle).IsEnabled() ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshFilter_SetEnabled(uint32 uMeshFilterHandle, int32 bIsEnabled)
{
	return Vsp::MeshFilter(uMeshFilterHandle).SetEnabled(bIsEnabled != 0) ? 1 : 0;
}

// -------- MeshRenderer --------

CSHARP_EXPORT uint32 VspMeshRenderer_Create(uint32 uGameObjectHandle)
{
	return Vsp::MeshRenderer::Create(uGameObjectHandle);
}

CSHARP_EXPORT int32 VspMeshRenderer_Destroy(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer::Destroy(uMeshRendererHandle) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshRenderer_IsValid(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).IsValid() ? 1 : 0;
}

CSHARP_EXPORT uint32 VspMeshRenderer_GetOwnerGameObject(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).GetOwnerGameObjectHandle();
}

CSHARP_EXPORT uint32 VspMeshRenderer_FindMeshFilter(uint32 uGameObjectHandle)
{
	return Vsp::MeshRenderer::FindMeshFilterOfGameObject(uGameObjectHandle);
}

CSHARP_EXPORT uint32 VspMeshRenderer_GetMaterial(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).GetMaterialHandle();
}

CSHARP_EXPORT int32 VspMeshRenderer_SetMaterial(uint32 uMeshRendererHandle, uint32 uMaterialHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).SetMaterialHandle(uMaterialHandle) ? 1 : 0;
}

CSHARP_EXPORT uint32 VspMeshRenderer_GetMeshFilter(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).GetMeshFilterHandle();
}

CSHARP_EXPORT int32 VspMeshRenderer_SetMeshFilter(uint32 uMeshRendererHandle, uint32 uMeshFilterHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).SetMeshFilterHandle(uMeshFilterHandle) ? 1 : 0;
}

CSHARP_EXPORT uint32 VspMeshRenderer_GetMesh(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).ResolveMeshHandle();
}

CSHARP_EXPORT int32 VspMeshRenderer_IsRenderable(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).IsRenderable() ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshRenderer_SetRenderable(uint32 uMeshRendererHandle, int32 bIsRenderable)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).SetRenderable(bIsRenderable != 0) ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshRenderer_IsEnabled(uint32 uMeshRendererHandle)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).IsEnabled() ? 1 : 0;
}

CSHARP_EXPORT int32 VspMeshRenderer_SetEnabled(uint32 uMeshRendererHandle, int32 bIsEnabled)
{
	return Vsp::MeshRenderer(uMeshRendererHandle).SetEnabled(bIsEnabled != 0) ? 1 : 0;
}
