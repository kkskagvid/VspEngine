#pragma once

#include "Core/Core.h"
#include "Core/Math/Vector3.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Collision geometry types
	// -------------------------------------------------------------------------
	// Plain world-space geometry the scene data model describes and the physics
	// implementation tests. They live in World because a Collider (scene data)
	// is built out of them; Physics consumes the same definitions from here.
	// -------------------------------------------------------------------------

	// -------------------------------------------------------------------------
	// CollisionBox
	// -------------------------------------------------------------------------
	// An oriented box: a world centre, three ORTHONORMAL axes and the half extent
	// along each of them. Storing the axes rather than a matrix keeps the
	// separating-axis tests free of any convention: an axis IS the direction it
	// is asked about.
	struct CollisionBox
	{
		Vector3 Center = Vector3::Zero;
		Vector3 AxisX = Vector3::UnitX;
		Vector3 AxisY = Vector3::UnitY;
		Vector3 AxisZ = Vector3::UnitZ;
		Vector3 HalfExtents = Vector3::Zero;

		// The axis with the given index (0 = X, 1 = Y, 2 = Z).
		Vector3 GetAxis(uint32 uAxisIndex) const;

		// One of the eight corners: the sign bits of uCornerIndex pick the side
		// along each axis (bit 0 = X, bit 1 = Y, bit 2 = Z).
		Vector3 GetCorner(uint32 uCornerIndex) const;

		// How far the box reaches along an arbitrary axis: the support radius of
		// the box, which is what a separating-axis test compares distances with.
		float GetProjectionRadius(const Vector3& Axis) const;

		// A point of the box's own space (each component in [-1, 1] at the box's
		// surface) placed in the world.
		Vector3 GetWorldPoint(const Vector3& LocalPoint) const;

		// Volume in cubic world units; a measure of how big the shape is, used to
		// order a pair so the smaller shape is the one that moves.
		float GetVolume() const;
	};

	// -------------------------------------------------------------------------
	// CollisionSphere
	// -------------------------------------------------------------------------
	struct CollisionSphere
	{
		Vector3 Center = Vector3::Zero;
		float fRadius = 0.0f;
	};

	// -------------------------------------------------------------------------
	// CollisionMesh
	// -------------------------------------------------------------------------
	// A triangle soup in WORLD space. It borrows the arrays it is built from, so
	// a caller that already holds world-space vertices (PhysicsWorld does, once
	// per step) pays no copy to hand them to the narrowphase.
	struct CollisionMesh
	{
		const Vector3* pVertices = nullptr;
		uint32 uVertexCount = 0;
		const uint32* pIndices = nullptr;
		uint32 uIndexCount = 0;

		// Number of whole triangles the index list describes.
		uint32 GetTriangleCount() const { return uIndexCount / 3u; }

		// The three vertices of one triangle; the indices are clamped into range,
		// so a malformed list degenerates instead of reading out of bounds.
		void GetTriangleVertices(uint32 uTriangleIndex, Vector3& outVertex0, Vector3& outVertex1, Vector3& outVertex2) const;

		// Bounding box of every vertex; both outputs stay at zero for an empty
		// mesh, which a caller reads as "no bounds".
		void GetBounds(Vector3& outMinimum, Vector3& outMaximum) const;
	};

}
