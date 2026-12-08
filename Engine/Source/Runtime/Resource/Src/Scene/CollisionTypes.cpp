#include "Core/RuntimePCH.h"

#include <cmath>

#include "Resource/Scene/CollisionTypes.h"

namespace Vsp
{
	namespace
	{
		float AbsoluteFloat(float fValue)
		{
			return (fValue < 0.0f) ? -fValue : fValue;
		}

		Vector3 BoxLocalToWorld(const CollisionBox& box, const Vector3& localPoint)
		{
			return box.Center +
				(box.AxisX * localPoint.fX) +
				(box.AxisY * localPoint.fY) +
				(box.AxisZ * localPoint.fZ);
		}
	}

	// -------------------------------------------------------------------------
	// CollisionBox
	// -------------------------------------------------------------------------

	Vector3 CollisionBox::GetAxis(uint32 uAxisIndex) const
	{
		if (uAxisIndex == 0)
		{
			return AxisX;
		}
		return (uAxisIndex == 1) ? AxisY : AxisZ;
	}

	Vector3 CollisionBox::GetCorner(uint32 uCornerIndex) const
	{
		const float fSignX = ((uCornerIndex & 1u) != 0u) ? 1.0f : -1.0f;
		const float fSignY = ((uCornerIndex & 2u) != 0u) ? 1.0f : -1.0f;
		const float fSignZ = ((uCornerIndex & 4u) != 0u) ? 1.0f : -1.0f;
		return BoxLocalToWorld(*this, Vector3(
			HalfExtents.fX * fSignX,
			HalfExtents.fY * fSignY,
			HalfExtents.fZ * fSignZ));
	}

	float CollisionBox::GetProjectionRadius(const Vector3& Axis) const
	{
		return (AbsoluteFloat(Axis.Dot(AxisX)) * HalfExtents.fX) +
			(AbsoluteFloat(Axis.Dot(AxisY)) * HalfExtents.fY) +
			(AbsoluteFloat(Axis.Dot(AxisZ)) * HalfExtents.fZ);
	}

	Vector3 CollisionBox::GetWorldPoint(const Vector3& LocalPoint) const
	{
		return BoxLocalToWorld(*this, LocalPoint);
	}

	float CollisionBox::GetVolume() const
	{
		return 8.0f * HalfExtents.fX * HalfExtents.fY * HalfExtents.fZ;
	}

	// -------------------------------------------------------------------------
	// CollisionMesh
	// -------------------------------------------------------------------------

	void CollisionMesh::GetTriangleVertices(
		uint32 uTriangleIndex,
		Vector3& outVertex0,
		Vector3& outVertex1,
		Vector3& outVertex2) const
	{
		outVertex0 = Vector3::Zero;
		outVertex1 = Vector3::Zero;
		outVertex2 = Vector3::Zero;

		if (pIndices == nullptr || pVertices == nullptr)
		{
			return;
		}

		const uint32 uFirstIndex = uTriangleIndex * 3u;
		if ((uFirstIndex + 2u) >= uIndexCount)
		{
			return;
		}

		// A malformed index list degenerates to the first vertex rather than
		// reading outside the array: a collider built from bad data must not be
		// able to crash a frame.
		const uint32 uIndex0 = (pIndices[uFirstIndex + 0u] < uVertexCount) ? pIndices[uFirstIndex + 0u] : 0u;
		const uint32 uIndex1 = (pIndices[uFirstIndex + 1u] < uVertexCount) ? pIndices[uFirstIndex + 1u] : 0u;
		const uint32 uIndex2 = (pIndices[uFirstIndex + 2u] < uVertexCount) ? pIndices[uFirstIndex + 2u] : 0u;

		outVertex0 = pVertices[uIndex0];
		outVertex1 = pVertices[uIndex1];
		outVertex2 = pVertices[uIndex2];
	}

	void CollisionMesh::GetBounds(Vector3& outMinimum, Vector3& outMaximum) const
	{
		outMinimum = Vector3::Zero;
		outMaximum = Vector3::Zero;

		if (pVertices == nullptr || uVertexCount == 0u)
		{
			return;
		}

		outMinimum = pVertices[0];
		outMaximum = pVertices[0];
		for (uint32 uVertexIndex = 1u; uVertexIndex < uVertexCount; ++uVertexIndex)
		{
			outMinimum = Vector3::Min(outMinimum, pVertices[uVertexIndex]);
			outMaximum = Vector3::Max(outMaximum, pVertices[uVertexIndex]);
		}
	}

}
