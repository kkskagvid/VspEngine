#pragma once

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Math/Vector3.h"
#include "Physics/CollisionDetection.h"
#include "Resource/Scene/PhysicsTypes.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// PhysicsStepStats
	// -------------------------------------------------------------------------
	// What the last step did, in numbers. A test asserts on them, a diagnostics
	// overlay prints them, and a scene that is slower than it should be is
	// diagnosed from them.
	// -------------------------------------------------------------------------
	struct PhysicsStepStats
	{
		// Colliders the step considered.
		uint32 uColliderCount = 0;

		// Bodies the step integrated (dynamic, awake ones).
		uint32 uDynamicBodyCount = 0;

		// Collider pairs whose world bounds overlapped and that the narrowphase
		// therefore tested.
		uint32 uPairCount = 0;

		// Contacts the narrowphase found and the solver resolved.
		uint32 uContactCount = 0;

		// Pairs skipped because no narrowphase answers them (see Step).
		uint32 uSkippedPairCount = 0;

		// Steps the world has run since it was created.
		uint32 uStepCount = 0;
	};

	// -------------------------------------------------------------------------
	// PhysicsSystem
	// -------------------------------------------------------------------------
	// The simulation: one step turns the bodies the scene holds into the places
	// they move to, and the contacts that stopped them.
	//
	// A step is five passes over data the scene already owns:
	//
	//   gather     every collider and every rigidbody of the scene, with the
	//              world shape the collider's transform produces
	//   integrate  gravity, accumulated forces and drag, then the positions and
	//              the rotations that follow from the velocities
	//   broadphase collider pairs whose world BOUNDS overlap; everything else is
	//              provably apart and never reaches the narrowphase
	//   narrowphase the shape tests of CollisionDetection, producing contacts
	//   solve      positional correction plus sequential impulses, then the
	//              sleeping bookkeeping
	//
	// The world owns no objects of its own: it is a service over Classes/Scene,
	// and a collider or a body that was destroyed simply stops being gathered.
	//
	// BODY SPACE (M-07). A body is SIMULATED IN WORLD SPACE: the gather reads the
	// body's world position and world rotation out of the transform's parent chain,
	// the integrate step moves that world place, and WriteBodyTransform /
	// WriteBodyRotation turn the result back into the LOCAL values a scene and a
	// renderer read by applying the inverse of the parent's world transform. A body
	// under a translated, rotated or scaled parent therefore falls straight down in
	// the world instead of along the parent's own axes. A scene ROOT body has no
	// chain to undo, so it is read and written in local space directly: that is
	// exactly the values it always had, and it keeps the root path free of a matrix
	// round trip.
	//
	// DOCUMENTED SIMPLIFICATIONS of this simulation step, so a reader knows where
	// the model ends:
	//   * a contact resolves ROTATION only when BOTH sides are dynamic bodies: the
	//     impulse is then applied at the contact POINT, so two movable objects
	//     exchange spin. A contact against static geometry (a level mesh, a
	//     collider with no body) is resolved LINEARLY: the level cannot receive the
	//     equal and opposite torque, and keeping those contacts linear is what
	//     lets a body rest on the level without spinning itself awake (it is also
	//     what keeps the demo's spinning cube stable on the ground plate);
	//   * a body's angular inertia is the solid-sphere approximation of its
	//     largest gathered collider, because a box's real inertia is a tensor and
	//     this solver keeps one scalar per body. It bounds the response by the
	//     body's size rather than reproducing its exact tensor;
	//   * a mesh collider is level geometry: mesh-against-mesh pairs have no
	//     narrowphase and are counted in uSkippedPairCount instead;
	//   * the broadphase is a plain sweep over all pairs, which is right for the
	//     scenes this engine renders and wants a spatial partition beyond that.
	//
	// Every function is a plain data operation; nothing here throws, and a step
	// that cannot do something (a body whose object disappeared, a shape with no
	// volume) skips it and keeps going.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only template.
	// Sequential layout shared with PhysicsSettings.World. Supplied before simulation starts.
	struct WorldSettings
	{
		float gravityX, gravityY, gravityZ;
		uint32 iterations, maxSubsteps, maxPairs, maxContacts, automatic;
		float maxStep, fixedStep, bounceSpeed, minTangentSpeed, wakeSpeed, groundedNormal;
		float sleepSpeed, sleepAngularSpeed, sleepDelay, minDirection;
	};

	class RUNTIME_API PhysicsSystem
	{
	public:

		static PhysicsSystem& Get();

		void Configure(const WorldSettings& settings);
		const Vector3& GetGravity() const { return m_Gravity; }
		void SetGravity(const Vector3& Gravity) { m_Gravity = Gravity; }

		uint32 GetSolverIterationCount() const { return m_uSolverIterationCount; }
		void SetSolverIterationCount(uint32 uSolverIterationCount);

		// True while the engine host advances the world once per frame, after the
		// scripts have run. A game that wants to drive the simulation itself - a
		// fixed-step accumulator, a replay, a paused editor - turns it off and
		// calls Step() where it wants the step to happen.
		bool IsAutoSimulationEnabled() const { return m_bAutoSimulationEnabled; }
		void SetAutoSimulationEnabled(bool bAutoSimulationEnabled) { m_bAutoSimulationEnabled = bAutoSimulationEnabled; }

		float GetMaximumStepSeconds() const { return m_fMaximumStepSeconds; }
		void SetMaximumStepSeconds(float fMaximumStepSeconds);

		// -------- Simulation --------
		// Advances the world by fDeltaSeconds. A step of zero or less, or a world
		// with nothing in it, is a no-op that still counts the step.
		void Step(float fDeltaSeconds);

		// -------- Fixed time step --------
		// The rigid-body solver is semi-implicit Euler with a sequential-impulse
		// contact solve, and both are only STABLE at a bounded step: a fixed step is
		// what makes a stack settle the same way on a fast machine and on a slow one,
		// and what makes a run reproducible.
		//
		// The frame the host runs is NOT that step: a frame that took 30 ms owes the
		// simulation two 1/60 s steps, and a frame that took 4 ms owes it none yet.
		// The accumulator below is that debt, and the host collects it one step at a
		// time so a per-step callback (a script's OnPhysicsUpdate) runs at exactly
		// the fixed rate.
		// Steps one frame may run (physics.maxSubstepsPerFrame).
		float GetFixedTimeStepSeconds() const { return m_fFixedTimeStepSeconds; }

		// 0 turns the fixed step off: the world then runs ONE step per frame, of the
		// frame's own delta (clamped by the stall guard), which is what a caller that
		// wants the frame's length reflected exactly asks for.
		void SetFixedTimeStepSeconds(float fFixedTimeStepSeconds);

		// Starts a new frame's accumulation of simulation time.
		void AccumulateFrameTime(float fFrameDeltaSeconds);

		// Runs ONE fixed step if the accumulated time holds one, and reports whether
		// it did. The host calls it until it returns false, which is what lets a
		// per-step callback run between the steps.
		bool TryConsumeFixedStep();

		// Convenience for a caller that wants the whole frame simulated at once and
		// has no per-step callback; returns the number of steps it ran.
		uint32 AdvanceFrame(float fFrameDeltaSeconds);

		// Steps the last frame ran, and steps dropped because a frame asked for more
		// than k_nMaximumFixedStepsPerFrame (diagnostics for a test).
		uint32 GetLastFrameStepCount() const { return m_uLastFrameStepCount; }
		uint32 GetDroppedStepCount() const { return m_uDroppedStepCount; }
		float GetAccumulatedTimeSeconds() const { return m_fAccumulatedSeconds; }

		// Forgets the contacts, the caches and the statistics (a scene reset).
		void Clear();

		// -------- Queries --------
		// The nearest collider the ray enters within fMaximumDistance.
		//
		// Every collider of the game object named by uIgnoredGameObjectHandle is
		// skipped, which is how a third-person camera looks past the object it
		// follows: the ray towards the camera leaves that object from the inside.
		//
		// The direction is normalized here, so a caller may pass any non-zero
		// vector.
		bool Raycast(
			const Vector3& Origin,
			const Vector3& Direction,
			float fMaximumDistance,
			PhysicsRaycastHit& outHit,
			NativeObjectHandle uIgnoredGameObjectHandle = k_nInvalidObjectHandle);

		// Contacts the last step resolved, in the order they were found.
		uint32 GetContactCount() const { return static_cast<uint32>(m_Contacts.GetSize()); }
		const PhysicsContact& GetContact(uint32 uContactIndex) const { return m_Contacts[uContactIndex]; }

		const PhysicsStepStats& GetStats() const { return m_Stats; }

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		PhysicsSystem() = default;
		WorldSettings m_Settings{};

		// One body, as the step works on it. The values are read from the
		// Rigidbody at the start of the step and written back at its end, so the
		// simulation never holds a scene pointer across a table lookup.
		struct BodyState
		{
			NativeObjectHandle uRigidbodyHandle = k_nInvalidObjectHandle;
			NativeObjectHandle uTransformHandle = k_nInvalidObjectHandle;

			Vector3 Position = Vector3::Zero;
			Vector3 EulerDegrees = Vector3::Zero;
			Vector3 Velocity = Vector3::Zero;
			Vector3 AngularVelocity = Vector3::Zero;
			Vector3 AccumulatedForce = Vector3::Zero;

			float fInverseMass = 0.0f;
			float fGravityScale = 0.0f;
			float fLinearDrag = 0.0f;
			float fAngularDrag = 0.0f;
			float fRestingSeconds = 0.0f;

			// Inertia about the body's own centre: the sum of the gathered
			// colliders' approximations (fBodyInertia) and its reciprocal, which is
			// what the contact response multiplies an angular impulse by. Zero means
			// the body takes no torque (no collider, no mass, or a frozen rotation).
			float fBodyInertia = 0.0f;
			float fInverseInertia = 0.0f;

			// True when the transform has a live parent, i.e. the values above are in
			// WORLD space and the write-back goes through the parent chain.
			bool bHasParent = false;

			bool bUseGravity = false;
			bool bIsKinematic = false;
			bool bFreezeRotation = false;
			bool bIsSleeping = false;
			bool bIsGrounded = false;
		};

		// One collider of the step: its world shape, its bounds and the body that
		// moves it (none, for level geometry).
		struct ColliderState
		{
			NativeObjectHandle uColliderHandle = k_nInvalidObjectHandle;
			NativeObjectHandle uOwnerGameObjectHandle = k_nInvalidObjectHandle;
			uint32 uBodyIndex = 0;

			ColliderShape eShape = ColliderShape::Box;
			CollisionBox Box;
			CollisionSphere Sphere;

			// Range the mesh of a mesh collider occupies in the world-space pools.
			uint32 uMeshVertexFirst = 0;
			uint32 uMeshVertexCount = 0;
			uint32 uMeshIndexFirst = 0;
			uint32 uMeshIndexCount = 0;

			Vector3 BoundsMinimum = Vector3::Zero;
			Vector3 BoundsMaximum = Vector3::Zero;

			float fRestitution = 0.0f;
			float fFriction = 0.0f;

			bool bHasBody = false;
		};

		void ResetStepCaches();
		void GatherBodies();
		void IntegrateBodies(float fDeltaSeconds);
		void GatherColliders();

		// Rebuilds the collider cache on its own, for a query asked outside a step.
		void RefreshColliderCache();
		void FindContacts();
		void ResolveContacts();
		void FinishBodies(float fDeltaSeconds);

		// Writes a body's place into the transform it drives. Called as soon as a
		// position changes, so a later collider lookup sees where the body is. A
		// body under a parent is integrated in world space and written back through
		// the parent's world-to-local matrix (M-07).
		void WriteBodyTransform(const BodyState& state);

		// Writes a body's rotation into the transform it drives, through the parent
		// chain for a parented body and directly for a root; a body with frozen
		// rotation keeps the rotation it was given.
		void WriteBodyRotation(const BodyState& state);

		// True when the transform belongs to a game object with a live parent, i.e.
		// the body has to be gathered and written in world space.
		bool DoesTransformHaveParent(NativeObjectHandle uTransformHandle) const;

		// Derives each body's fInverseInertia from the colliders gathered this step.
		// A body with no collider keeps an inertia of zero, which turns the angular
		// response off for it exactly as before this contract existed.
		void FinishBodyInertia();

		// The state of one collider, by handle; an empty state when the step did
		// not gather it.
		const ColliderState& FindColliderState(NativeObjectHandle uColliderHandle) const;

		// Builds the world-space mesh of one mesh collider into the shared pools
		// and returns the state that addresses it.
		void AppendMeshCollider(ColliderState& outState, const class Collider& collider);

		// The collider state the narrowphase needs for one state, as the borrowed
		// view CollisionDetection takes.
		CollisionMesh GetCollisionMesh(const ColliderState& state) const;

		// Applies the contact's impulse to the two bodies it involves; the
		// positional correction is a separate pass so that iterating the impulses
		// cannot push a body out four times over.
		void ApplyContactImpulse(const PhysicsContact& contact, const ColliderState& stateA, const ColliderState& stateB);
		void ApplyContactCorrection(const PhysicsContact& contact, const ColliderState& stateA, const ColliderState& stateB);

		// Index of the body that drives a game object, or 0 with bHasBody false.
		uint32 FindBodyIndex(NativeObjectHandle uGameObjectHandle, bool& bHasBody) const;

		Vector3 m_Gravity = Vector3::Zero;
		uint32 m_uSolverIterationCount = 0;
		float m_fMaximumStepSeconds = 0.0f;

		// Fixed-step state: the step, the debt the frame built up, and the counters a
		// test reads back. The step is configured (physics.fixedStepSeconds).
		float m_fFixedTimeStepSeconds = 0.0f;
		float m_fAccumulatedSeconds = 0.0f;
		uint32 m_uLastFrameStepCount = 0;
		uint32 m_uDroppedStepCount = 0;
		bool m_bAutoSimulationEnabled = false;

		ArrayList<BodyState> m_BodyStates;
		ArrayList<ColliderState> m_ColliderStates;
		ArrayList<PhysicsContact> m_Contacts;

		// World-space geometry of every mesh collider of the step. The states
		// address their own range, so gathering allocates nothing after warmup.
		ArrayList<Vector3> m_MeshWorldVertices;
		ArrayList<uint32> m_MeshWorldIndices;

		PhysicsStepStats m_Stats;
	};
#pragma warning(pop)
}
