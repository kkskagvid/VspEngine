#pragma once

#include "Core/Core.h"
#include "Core/Math/Vector3.h"
#include "Resource/Scene/CollisionTypes.h"
#include "Resource/Scene/PhysicsTypes.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// CollisionDetection
	// -------------------------------------------------------------------------
	// The narrowphase: given two shapes, does one overlap the other, and how
	// would they have to move to stop overlapping.
	//
	// Nothing here knows about the scene, the renderer or the platform. A shape
	// is a handful of vectors in WORLD space, produced by Classes/Collider from
	// the transform of the object it belongs to, and every function is a plain
	// calculation that allocates nothing and throws nothing. That is what makes
	// the narrowphase testable on its own and identical on every platform.
	//
	// The pair convention is the one PhysicsContact documents: a function fills a
	// contact whose normal points from its FIRST shape towards its SECOND, so a
	// caller that has the shapes the other way round swaps the result
	// (CollisionDetection::SwapContact).
	// -------------------------------------------------------------------------

	// The geometry types below live in World (Core+World only), so the scene data
	// model and the physics implementation share one definition without World
	// depending on Physics.
	// (CollisionBox / CollisionSphere / CollisionMesh: World/CollisionTypes.h)

	class RUNTIME_API CollisionDetection
	{
	public:
		// -------- Shape pairs --------
		// Each function returns true when the shapes overlap and then fills
		// outContact with the normal (from the first shape towards the second),
		// a point inside the overlap and the depth along that normal.

		static bool CollideSphereSphere(const CollisionSphere& SphereA, const CollisionSphere& SphereB, PhysicsContact& outContact);
		static bool CollideSphereBox(const CollisionSphere& Sphere, const CollisionBox& Box, PhysicsContact& outContact);
		static bool CollideBoxBox(const CollisionBox& BoxA, const CollisionBox& BoxB, PhysicsContact& outContact);
		static bool CollideSphereMesh(const CollisionSphere& Sphere, const CollisionMesh& Mesh, PhysicsContact& outContact);
		static bool CollideBoxMesh(const CollisionBox& Box, const CollisionMesh& Mesh, PhysicsContact& outContact);

		// Turns a contact of (A, B) into one of (B, A): the normal flips and the
		// two collider handles change places.
		static void SwapContact(PhysicsContact& contact);

		// -------- Rays --------
		// A ray is an origin and a UNIT direction; fMaximumDistance bounds it. The
		// functions return true when the ray enters the shape within that range.

		static bool RaycastSphere(const CollisionSphere& Sphere, const Vector3& Origin, const Vector3& Direction, float fMaximumDistance, PhysicsRaycastHit& outHit);
		static bool RaycastBox(const CollisionBox& Box, const Vector3& Origin, const Vector3& Direction, float fMaximumDistance, PhysicsRaycastHit& outHit);
		static bool RaycastMesh(const CollisionMesh& Mesh, const Vector3& Origin, const Vector3& Direction, float fMaximumDistance, PhysicsRaycastHit& outHit);

	private:
		// Box against one triangle, using the separating-axis test: three box
		// axes, the triangle's normal and the nine cross products of the box axes
		// with the triangle's edges. Returns the overlap along the axis of least
		// separation, which is the direction the box leaves the triangle by.
		static bool CollideBoxTriangle(const CollisionBox& Box, const Vector3& Vertex0, const Vector3& Vertex1, const Vector3& Vertex2, PhysicsContact& outContact);
	};
}
