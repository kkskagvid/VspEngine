#include "Core/RuntimePCH.h"

#include <cmath>
#include <cstring>

#include "Resource/Scene/Collider.h"
#include "Resource/Scene/GameObject.h"
#include "Resource/Scene/Rigidbody.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Scene/Transform.h"
#include "Core/EngineServices.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/String/StringFormat.h"
#include "Physics/PhysicsWorld.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "PhysicsWorld";

	namespace
	{
		// Index a collider state carries when no body drives it.
		constexpr uint32 k_nNoBodyIndex = UINT32_MAX;

		// Below this length a ray direction has no direction to cast along.

		// Tangential speed below which a contact applies no friction: at rest the
		// tangential velocity is numerical noise, and pushing against noise is
		// what makes a resting body creep.

		// How far a contact normal has to point up before the body it pushes is
		// reported as standing on something.

		// Speed above which a contact wakes a body that was asleep. Below it the
		// contact is a resting one, and waking on those would defeat sleeping.

		// Velocity multiplier a drag value produces over one step. Written as a
		// division rather than as (1 - drag * dt) so that a large drag or a long
		// step can never turn into a negative - i.e. reversed - velocity.
		float ComputeDragFactor(float fDrag, float fDeltaSeconds)
		{
			const float fDenominator = 1.0f + (fDrag * fDeltaSeconds);
			return (fDenominator > 0.0f) ? (1.0f / fDenominator) : 0.0f;
		}

		bool DoBoundsOverlap(const Vector3& MinimumA, const Vector3& MaximumA, const Vector3& MinimumB, const Vector3& MaximumB)
		{
			return (MinimumA.fX <= MaximumB.fX) && (MaximumA.fX >= MinimumB.fX) &&
				(MinimumA.fY <= MaximumB.fY) && (MaximumA.fY >= MinimumB.fY) &&
				(MinimumA.fZ <= MaximumB.fZ) && (MaximumA.fZ >= MinimumB.fZ);
		}

		// The surface two colliders present to each other. Restitution combines as
		// the bouncier of the two (a rubber ball on concrete bounces), friction as
		// the geometric mean (a slippery surface makes any pair slippery, without
		// either one alone deciding it).
		float CombineRestitution(float fRestitutionA, float fRestitutionB)
		{
			return (fRestitutionA > fRestitutionB) ? fRestitutionA : fRestitutionB;
		}

		float CombineFriction(float fFrictionA, float fFrictionB)
		{
			return std::sqrt(fFrictionA * fFrictionB);
		}

		// Rigidbody stores angular velocity in DEGREES per second (the unit a
		// script and Transform use), while a lever arm crossed with an angular
		// velocity produces a LINEAR world velocity in radians: these two constants
		// are where the contact-point velocity converts between the two.
		constexpr float k_fDegreesToRadians = 0.01745329251994329577f;
		constexpr float k_fRadiansToDegrees = 57.29577951308232087680f;

		// The inertia of one shape, approximated as a solid sphere of the shape's
		// largest extent: 2/5 * mass * radius^2. A box's real inertia is a tensor and
		// the solver keeps one scalar per body, so the approximation is the model's
		// documented simplification (see PhysicsWorld.h).
		float ComputeSolidSphereInertia(float fMass, float fRadius)
		{
			if (!(fMass > 0.0f) || !(fRadius > 0.0f))
			{
				return 0.0f;
			}
			return (2.0f / 5.0f) * fMass * fRadius * fRadius;
		}
	}

	PhysicsWorld& PhysicsWorld::Get()
	{
		// The registry owns this service: it is created here on first use,
		// reports a lookup from any thread but the one that created it, and is
		// destroyed explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<PhysicsWorld>("PhysicsWorld");
	}

	PhysicsWorld::PhysicsWorld()
	{
		// Every value comes from engine.yaml's "physics" section - nothing is
		// built in here (Core/EngineSettings.h).
		const PhysicsSettings& settings = EngineSettings::Get().Physics;
		m_Gravity = Vector3(settings.fGravityX, settings.fGravityY, settings.fGravityZ);
		m_uSolverIterationCount = settings.uSolverIterationCount;
		m_fMaximumStepSeconds = settings.fMaximumStepSeconds;
		m_fFixedTimeStepSeconds = settings.fFixedStepSeconds;
		m_bAutoSimulationEnabled = settings.bAutoSimulation;
	}

	void PhysicsWorld::SetSolverIterationCount(uint32 uSolverIterationCount)
	{
		// At least one pass is what "resolve the contacts" means; more than a
		// handful stops changing the result and costs linearly.
		m_uSolverIterationCount = (uSolverIterationCount > 0u) ? uSolverIterationCount : 1u;
	}

	void PhysicsWorld::SetMaximumStepSeconds(float fMaximumStepSeconds)
	{
		m_fMaximumStepSeconds = (fMaximumStepSeconds > 0.0f) ? fMaximumStepSeconds : EngineSettings::Get().Physics.fMaximumStepSeconds;
	}

	// -------------------------------------------------------------------------
	// The step
	// -------------------------------------------------------------------------

	void PhysicsWorld::Step(float fDeltaSeconds)
	{
		++m_Stats.uStepCount;
		ResetStepCaches();

		// A frame that did not advance time - the first one, a paused clock, a
		// delta a caller could not measure - simulates nothing and keeps the
		// scene exactly as it is.
		if (!(fDeltaSeconds > 0.0f))
		{
			return;
		}
		if (fDeltaSeconds > m_fMaximumStepSeconds)
		{
			fDeltaSeconds = m_fMaximumStepSeconds;
		}

		GatherBodies();
		IntegrateBodies(fDeltaSeconds);
		GatherColliders();
		m_Stats.uColliderCount = static_cast<uint32>(m_ColliderStates.GetSize());
		FindContacts();
		ResolveContacts();
		FinishBodies(fDeltaSeconds);
	}

	// -------------------------------------------------------------------------
	// Fixed time step
	// -------------------------------------------------------------------------

	void PhysicsWorld::SetFixedTimeStepSeconds(float fFixedTimeStepSeconds)
	{
		// Zero is legal: it means "one step per frame, of the frame's own delta".
		// Anything above the stall guard is refused: a step that long is not a step,
		// it is a teleport, and the guard would clamp it anyway.
		if (fFixedTimeStepSeconds < 0.0f || fFixedTimeStepSeconds > EngineSettings::Get().Physics.fMaximumStepSeconds)
		{
			LOG_ERROR(kLogTag, "SetFixedTimeStepSeconds: {} s is outside [0, {}]; the step is unchanged.",
				fFixedTimeStepSeconds, EngineSettings::Get().Physics.fMaximumStepSeconds);
			return;
		}

		m_fFixedTimeStepSeconds = fFixedTimeStepSeconds;
		m_fAccumulatedSeconds = 0.0f;
		LOG_INFO(kLogTag, "Fixed time step: {}.",
			(m_fFixedTimeStepSeconds > 0.0f)
				? VspFormat::Format("{} s ({} step(s) per second)", m_fFixedTimeStepSeconds,
					static_cast<uint32>(1.0f / m_fFixedTimeStepSeconds + 0.5f))
				: "off (one step per frame)");
	}

	void PhysicsWorld::AccumulateFrameTime(float fFrameDeltaSeconds)
	{
		m_uLastFrameStepCount = 0;

		if (!(fFrameDeltaSeconds > 0.0f))
		{
			// A frame that did not advance time owes the simulation nothing.
			return;
		}

		// The stall guard applies to the FRAME, not to the step: a breakpoint must not
		// hand the accumulator a second of simulation to catch up on.
		m_fAccumulatedSeconds += (fFrameDeltaSeconds < m_fMaximumStepSeconds) ? fFrameDeltaSeconds : m_fMaximumStepSeconds;
	}

	bool PhysicsWorld::TryConsumeFixedStep()
	{
		// The step this world runs: the fixed one, or - when the fixed step is turned
		// off - whatever the frame accumulated, which makes it one step per frame.
		const float fStepSeconds = (m_fFixedTimeStepSeconds > 0.0f)
			? m_fFixedTimeStepSeconds
			: m_fAccumulatedSeconds;

		if (!(fStepSeconds > 0.0f) || m_fAccumulatedSeconds < fStepSeconds)
		{
			return false;
		}

		if (m_uLastFrameStepCount >= EngineSettings::Get().Physics.uMaxSubstepsPerFrame)
		{
			// The frame is already simulating more than it can afford. The rest of the
			// debt is dropped - the simulation runs slower than the wall clock for one
			// frame instead of freezing the frame - and the count is kept so a test can
			// see it happened.
			const uint32 uDroppedStepCount = static_cast<uint32>(m_fAccumulatedSeconds / fStepSeconds);
			m_uDroppedStepCount += uDroppedStepCount;
			m_fAccumulatedSeconds = 0.0f;
			LOG_WARNING(kLogTag, "A frame asked for more than {} fixed step(s); {} step(s) were dropped.",
				EngineSettings::Get().Physics.uMaxSubstepsPerFrame, uDroppedStepCount);
			return false;
		}

		Step(fStepSeconds);
		m_fAccumulatedSeconds -= fStepSeconds;
		++m_uLastFrameStepCount;
		return true;
	}

	uint32 PhysicsWorld::AdvanceFrame(float fFrameDeltaSeconds)
	{
		AccumulateFrameTime(fFrameDeltaSeconds);
		while (TryConsumeFixedStep())
		{
			// Every step, one at a time - a caller with a per-step callback does the
			// same, with the callback between the steps.
		}
		return m_uLastFrameStepCount;
	}

	void PhysicsWorld::Clear()
	{
		ResetStepCaches();
		m_Stats = PhysicsStepStats();
		m_fAccumulatedSeconds = 0.0f;
		m_uLastFrameStepCount = 0;
	}

	void PhysicsWorld::ResetStepCaches()
	{
		m_BodyStates.Clear();
		m_ColliderStates.Clear();
		m_Contacts.Clear();
		m_MeshWorldVertices.Clear();
		m_MeshWorldIndices.Clear();

		m_Stats.uColliderCount = 0;
		m_Stats.uDynamicBodyCount = 0;
		m_Stats.uPairCount = 0;
		m_Stats.uContactCount = 0;
		m_Stats.uSkippedPairCount = 0;
	}

	// -------------------------------------------------------------------------
	// Gather
	// -------------------------------------------------------------------------

	void PhysicsWorld::GatherBodies()
	{
		Scene& scene = Scene::Get();
		const uint32 uLiveBodyCount = scene.GetLiveRigidbodyCount();
		m_BodyStates.Reserve(uLiveBodyCount);

		for (uint32 uBodyIndex = 0u; uBodyIndex < uLiveBodyCount; ++uBodyIndex)
		{
			Rigidbody* pRigidbody = scene.FindRigidbody(scene.GetLiveRigidbodyHandle(uBodyIndex));
			if (pRigidbody == nullptr)
			{
				continue;
			}

			const NativeObjectHandle uTransformHandle = pRigidbody->GetTransformHandle();
			Transform* pTransform = scene.FindTransform(uTransformHandle);
			if (pTransform == nullptr)
			{
				continue;   // The object the body belonged to is gone.
			}

			BodyState state;
			state.uRigidbodyHandle = pRigidbody->GetHandle();
			state.uTransformHandle = uTransformHandle;
			state.Velocity = pRigidbody->GetVelocity();
			state.AngularVelocity = pRigidbody->GetAngularVelocity();
			state.AccumulatedForce = pRigidbody->GetAccumulatedForce();
			state.fGravityScale = pRigidbody->GetGravityScale();
			state.fLinearDrag = pRigidbody->GetLinearDrag();
			state.fAngularDrag = pRigidbody->GetAngularDrag();
			state.fRestingSeconds = pRigidbody->GetRestingSeconds();
			state.bUseGravity = pRigidbody->GetUseGravity();
			state.bIsKinematic = pRigidbody->IsKinematic();
			state.bFreezeRotation = pRigidbody->GetFreezeRotation();
			state.bIsSleeping = pRigidbody->IsSleeping();

			// A kinematic body is placed by its transform, never by the solver, so
			// it acts on contacts as an object of infinite mass.
			state.fInverseMass = state.bIsKinematic ? 0.0f : pRigidbody->GetInverseMass();

			// A body is SIMULATED IN WORLD SPACE. The transform's parent chain is
			// what places it in the world, and the simulation has to agree with the
			// transform renderers and colliders see, so the gather reads the world
			// place under a parent and the LOCAL place for a scene root (where the
			// two coincide - which keeps a root body's numbers exactly what they
			// always were). WriteBodyTransform/WriteBodyRotation undo the chain on
			// the way back (M-07).
			state.bHasParent = DoesTransformHaveParent(uTransformHandle);
			if (state.bHasParent)
			{
				pTransform->GetWorldPosition(state.Position.fX, state.Position.fY, state.Position.fZ);
				pTransform->GetWorldRotation(state.EulerDegrees.fX, state.EulerDegrees.fY, state.EulerDegrees.fZ);
			}
			else
			{
				pTransform->GetLocalPosition(state.Position.fX, state.Position.fY, state.Position.fZ);
				pTransform->GetLocalRotation(state.EulerDegrees.fX, state.EulerDegrees.fY, state.EulerDegrees.fZ);
			}

			state.bIsGrounded = false;
			m_BodyStates.Add(state);
		}
	}

	void PhysicsWorld::IntegrateBodies(float fDeltaSeconds)
	{
		for (size_t nBodyIndex = 0; nBodyIndex < m_BodyStates.GetSize(); ++nBodyIndex)
		{
			BodyState& state = m_BodyStates[nBodyIndex];
			if (state.fInverseMass <= 0.0f || state.bIsSleeping)
			{
				// Static, kinematic and sleeping bodies keep the place their
				// transform (or the step that put them to sleep) gave them.
				continue;
			}

			// Acceleration from the forces a script accumulated, plus gravity.
			Vector3 acceleration = state.AccumulatedForce * state.fInverseMass;
			if (state.bUseGravity)
			{
				acceleration += m_Gravity * state.fGravityScale;
			}

			// Semi-implicit Euler: the velocity is updated first and the position
			// follows the NEW velocity, which is what makes a body fall the way
			// gravity says rather than one step behind it.
			state.Velocity += acceleration * fDeltaSeconds;
			state.Velocity *= ComputeDragFactor(state.fLinearDrag, fDeltaSeconds);
			state.AngularVelocity *= ComputeDragFactor(state.fAngularDrag, fDeltaSeconds);

			state.Position += state.Velocity * fDeltaSeconds;
			if (!state.bFreezeRotation)
			{
				state.EulerDegrees += state.AngularVelocity * fDeltaSeconds;
			}

			++m_Stats.uDynamicBodyCount;
		}

		// The transforms are written before the colliders are gathered, so every
		// shape this step tests is where the body just moved it to.
		for (size_t nBodyIndex = 0; nBodyIndex < m_BodyStates.GetSize(); ++nBodyIndex)
		{
			const BodyState& state = m_BodyStates[nBodyIndex];
			if (state.fInverseMass <= 0.0f || state.bIsSleeping)
			{
				continue;
			}

			if (Scene::Get().FindTransform(state.uTransformHandle) == nullptr)
			{
				continue;
			}

			WriteBodyTransform(state);
			WriteBodyRotation(state);
		}
	}

	void PhysicsWorld::GatherColliders()
	{
		Scene& scene = Scene::Get();
		const uint32 uLiveColliderCount = scene.GetLiveColliderCount();
		m_ColliderStates.Reserve(uLiveColliderCount);

		// The angular response needs an inertia per body, and it comes from the
		// shapes gathered here: the sums start at zero on every gather so a refresh
		// (a raycast outside a step) cannot accumulate a body's inertia twice.
		for (size_t nBodyIndex = 0; nBodyIndex < m_BodyStates.GetSize(); ++nBodyIndex)
		{
			m_BodyStates[nBodyIndex].fBodyInertia = 0.0f;
			m_BodyStates[nBodyIndex].fInverseInertia = 0.0f;
		}

		for (uint32 uColliderIndex = 0u; uColliderIndex < uLiveColliderCount; ++uColliderIndex)
		{
			Collider* pCollider = scene.FindCollider(scene.GetLiveColliderHandle(uColliderIndex));
			if (pCollider == nullptr)
			{
				continue;
			}

			// A collider whose object is gone or switched off is not part of the
			// simulation, exactly as it is not part of the frame.
			const GameObject* pOwner = scene.FindGameObject(pCollider->GetOwnerGameObjectHandle());
			if (pOwner == nullptr || !pOwner->IsActiveSelf())
			{
				continue;
			}

			ColliderState state;
			state.uColliderHandle = pCollider->GetHandle();
			state.uOwnerGameObjectHandle = pOwner->GetHandle();
			state.eShape = pCollider->GetShape();
			state.fRestitution = pCollider->GetRestitution();
			state.fFriction = pCollider->GetFriction();
			state.Box = pCollider->GetWorldBox();
			state.Sphere = pCollider->GetWorldSphere();
			if (state.eShape == ColliderShape::Mesh)
			{
				AppendMeshCollider(state, *pCollider);
			}
			pCollider->GetWorldBounds(state.BoundsMinimum, state.BoundsMaximum);

			state.uBodyIndex = FindBodyIndex(state.uOwnerGameObjectHandle, state.bHasBody);
			if (state.bHasBody)
			{
				BodyState& body = m_BodyStates[state.uBodyIndex];
				if (body.fInverseMass > 0.0f)
				{
					// The radius the inertia approximation uses: a sphere's own
					// radius, a box's half-extent diagonal, half a mesh's world
					// bounds diagonal. The shapes of one body add up, so a body made
					// of several colliders takes torque roughly like one blob.
					float fCharacteristicRadius = 0.0f;
					switch (state.eShape)
					{
					case ColliderShape::Sphere:
						fCharacteristicRadius = state.Sphere.fRadius;
						break;

					case ColliderShape::Mesh:
						fCharacteristicRadius = (state.BoundsMaximum - state.BoundsMinimum).GetLength() * 0.5f;
						break;

					case ColliderShape::Box:
					default:
						fCharacteristicRadius = state.Box.HalfExtents.GetLength();
						break;
					}

					body.fBodyInertia += ComputeSolidSphereInertia(1.0f / body.fInverseMass, fCharacteristicRadius);
				}
			}

			m_ColliderStates.Add(state);
		}

		FinishBodyInertia();
	}

	void PhysicsWorld::RefreshColliderCache()
	{
		// Only the colliders are rebuilt: the bodies, the contacts and the statistics
		// of the last step stay exactly as the step left them, so a query cannot
		// change what the frame reports about itself.
		m_ColliderStates.Clear();
		m_MeshWorldVertices.Clear();
		m_MeshWorldIndices.Clear();
		GatherColliders();
	}

	void PhysicsWorld::AppendMeshCollider(ColliderState& outState, const Collider& collider)
	{
		const ArrayList<Vector3>& localVertices = collider.GetMeshVertices();
		const ArrayList<uint32>& localIndices = collider.GetMeshIndices();
		if (localVertices.IsEmpty() || localIndices.IsEmpty())
		{
			return;
		}

		// The mesh is placed in the world ONCE per step, here, so the narrowphase
		// can test triangles without touching the scene graph again.
		Matrix4x4 worldMatrix;
		collider.GetOwnerWorldMatrix(worldMatrix.fElements);

		outState.uMeshVertexFirst = static_cast<uint32>(m_MeshWorldVertices.GetSize());
		outState.uMeshVertexCount = static_cast<uint32>(localVertices.GetSize());
		outState.uMeshIndexFirst = static_cast<uint32>(m_MeshWorldIndices.GetSize());
		outState.uMeshIndexCount = static_cast<uint32>(localIndices.GetSize());

		for (size_t nVertexIndex = 0; nVertexIndex < localVertices.GetSize(); ++nVertexIndex)
		{
			m_MeshWorldVertices.Add(worldMatrix.TransformPoint(localVertices[nVertexIndex]));
		}
		for (size_t nIndexIndex = 0; nIndexIndex < localIndices.GetSize(); ++nIndexIndex)
		{
			m_MeshWorldIndices.Add(localIndices[nIndexIndex]);
		}
	}

	uint32 PhysicsWorld::FindBodyIndex(NativeObjectHandle uGameObjectHandle, bool& bHasBody) const
	{
		for (size_t nBodyIndex = 0; nBodyIndex < m_BodyStates.GetSize(); ++nBodyIndex)
		{
			const Rigidbody* pRigidbody = Scene::Get().FindRigidbody(m_BodyStates[nBodyIndex].uRigidbodyHandle);
			if (pRigidbody != nullptr && pRigidbody->GetOwnerGameObjectHandle() == uGameObjectHandle)
			{
				bHasBody = true;
				return static_cast<uint32>(nBodyIndex);
			}
		}

		bHasBody = false;
		return k_nNoBodyIndex;
	}

	CollisionMesh PhysicsWorld::GetCollisionMesh(const ColliderState& state) const
	{
		CollisionMesh mesh;
		if (state.uMeshVertexCount == 0u || state.uMeshIndexCount == 0u)
		{
			return mesh;
		}

		mesh.pVertices = m_MeshWorldVertices.GetData() + state.uMeshVertexFirst;
		mesh.uVertexCount = state.uMeshVertexCount;
		mesh.pIndices = m_MeshWorldIndices.GetData() + state.uMeshIndexFirst;
		mesh.uIndexCount = state.uMeshIndexCount;
		return mesh;
	}

	// -------------------------------------------------------------------------
	// Contacts
	// -------------------------------------------------------------------------

	void PhysicsWorld::FindContacts()
	{
		const size_t nColliderCount = m_ColliderStates.GetSize();

		for (size_t nColliderIndexA = 0; nColliderIndexA < nColliderCount; ++nColliderIndexA)
		{
			const ColliderState& stateA = m_ColliderStates[nColliderIndexA];

			for (size_t nColliderIndexB = nColliderIndexA + 1; nColliderIndexB < nColliderCount; ++nColliderIndexB)
			{
				if (m_Stats.uPairCount >= k_nMaximumCollisionPairCount)
				{
					return;
				}

				const ColliderState& stateB = m_ColliderStates[nColliderIndexB];

				// Two bodies that cannot move have nothing to resolve, so the
				// narrowphase is not even asked.
				const bool bCanMoveA = stateA.bHasBody && m_BodyStates[stateA.uBodyIndex].fInverseMass > 0.0f;
				const bool bCanMoveB = stateB.bHasBody && m_BodyStates[stateB.uBodyIndex].fInverseMass > 0.0f;
				if (!bCanMoveA && !bCanMoveB)
				{
					continue;
				}

				if (!DoBoundsOverlap(stateA.BoundsMinimum, stateA.BoundsMaximum, stateB.BoundsMinimum, stateB.BoundsMaximum))
				{
					continue;
				}

				++m_Stats.uPairCount;

				const ColliderShape eShapeA = stateA.eShape;
				const ColliderShape eShapeB = stateB.eShape;

				// Two triangle soups have no narrowphase here: a mesh collider is
				// level geometry, and level geometry does not move into itself.
				if (eShapeA == ColliderShape::Mesh && eShapeB == ColliderShape::Mesh)
				{
					++m_Stats.uSkippedPairCount;
					continue;
				}

				PhysicsContact contact;
				bool bHasContact = false;
				bool bSwapNormal = false;

				if (eShapeA == ColliderShape::Box && eShapeB == ColliderShape::Box)
				{
					bHasContact = CollisionDetection::CollideBoxBox(stateA.Box, stateB.Box, contact);
				}
				else if (eShapeA == ColliderShape::Sphere && eShapeB == ColliderShape::Sphere)
				{
					bHasContact = CollisionDetection::CollideSphereSphere(stateA.Sphere, stateB.Sphere, contact);
				}
				else if (eShapeA == ColliderShape::Sphere && eShapeB == ColliderShape::Box)
				{
					bHasContact = CollisionDetection::CollideSphereBox(stateA.Sphere, stateB.Box, contact);
				}
				else if (eShapeA == ColliderShape::Box && eShapeB == ColliderShape::Sphere)
				{
					bHasContact = CollisionDetection::CollideSphereBox(stateB.Sphere, stateA.Box, contact);
					bSwapNormal = true;
				}
				else if (eShapeA == ColliderShape::Sphere && eShapeB == ColliderShape::Mesh)
				{
					bHasContact = CollisionDetection::CollideSphereMesh(stateA.Sphere, GetCollisionMesh(stateB), contact);
				}
				else if (eShapeA == ColliderShape::Mesh && eShapeB == ColliderShape::Sphere)
				{
					bHasContact = CollisionDetection::CollideSphereMesh(stateB.Sphere, GetCollisionMesh(stateA), contact);
					bSwapNormal = true;
				}
				else if (eShapeA == ColliderShape::Box && eShapeB == ColliderShape::Mesh)
				{
					bHasContact = CollisionDetection::CollideBoxMesh(stateA.Box, GetCollisionMesh(stateB), contact);
				}
				else if (eShapeA == ColliderShape::Mesh && eShapeB == ColliderShape::Box)
				{
					bHasContact = CollisionDetection::CollideBoxMesh(stateB.Box, GetCollisionMesh(stateA), contact);
					bSwapNormal = true;
				}

				if (!bHasContact)
				{
					continue;
				}

				// A swapped test answered "from B to A", so its normal is turned
				// back round before the handles are attached.
				if (bSwapNormal)
				{
					contact.Normal = -contact.Normal;
				}

				contact.uColliderHandleA = stateA.uColliderHandle;
				contact.uColliderHandleB = stateB.uColliderHandle;

				if (m_Contacts.GetSize() >= k_nMaximumContactCount)
				{
					return;
				}
				m_Contacts.Add(contact);
			}
		}
	}

	void PhysicsWorld::ResolveContacts()
	{
		m_Stats.uContactCount = static_cast<uint32>(m_Contacts.GetSize());
		if (m_Contacts.IsEmpty())
		{
			return;
		}

		// Sequential impulses: every pass walks the contacts in the same order and
		// each one sees the velocities the previous ones left behind, which is
		// what lets a stack of bodies settle instead of sinking into itself.
		for (uint32 uIteration = 0u; uIteration < m_uSolverIterationCount; ++uIteration)
		{
			for (size_t nContactIndex = 0; nContactIndex < m_Contacts.GetSize(); ++nContactIndex)
			{
				const PhysicsContact& contact = m_Contacts[nContactIndex];
				const ColliderState& stateA = FindColliderState(contact.uColliderHandleA);
				const ColliderState& stateB = FindColliderState(contact.uColliderHandleB);
				ApplyContactImpulse(contact, stateA, stateB);
			}
		}

		// The positional correction is a single pass: applying the same overlap
		// once per impulse pass would push a body out of the surface it rests on
		// several times over.
		for (size_t nContactIndex = 0; nContactIndex < m_Contacts.GetSize(); ++nContactIndex)
		{
			const PhysicsContact& contact = m_Contacts[nContactIndex];
			const ColliderState& stateA = FindColliderState(contact.uColliderHandleA);
			const ColliderState& stateB = FindColliderState(contact.uColliderHandleB);
			ApplyContactCorrection(contact, stateA, stateB);
		}
	}

	void PhysicsWorld::ApplyContactImpulse(const PhysicsContact& contact, const ColliderState& stateA, const ColliderState& stateB)
	{
		BodyState* pBodyA = (stateA.bHasBody ? &m_BodyStates[stateA.uBodyIndex] : nullptr);
		BodyState* pBodyB = (stateB.bHasBody ? &m_BodyStates[stateB.uBodyIndex] : nullptr);

		const float fInverseMassA = (pBodyA != nullptr) ? pBodyA->fInverseMass : 0.0f;
		const float fInverseMassB = (pBodyB != nullptr) ? pBodyB->fInverseMass : 0.0f;
		const float fInverseMassSum = fInverseMassA + fInverseMassB;
		if (fInverseMassSum <= 0.0f)
		{
			return;   // Neither side can move.
		}

		// ANGULAR RESPONSE CONTRACT (see PhysicsWorld.h): a contact between TWO
		// dynamic bodies resolves its impulse at the contact POINT, so each side
		// receives the equal and opposite torque a collision physically has. A
		// contact against static geometry stays linear - the level cannot take the
		// counter-torque, and keeping resting contacts linear is what stops a body
		// from being spun awake by the ground it rests on.
		const bool bHasAngularResponse = fInverseMassA > 0.0f && fInverseMassB > 0.0f;
		const float fInverseInertiaA = bHasAngularResponse ? pBodyA->fInverseInertia : 0.0f;
		const float fInverseInertiaB = bHasAngularResponse ? pBodyB->fInverseInertia : 0.0f;

		// Offset from each body's centre to the point the impulse acts at. The body's
		// Position IS a world position (see BodyState), which is exactly the space a
		// contact point is reported in.
		const Vector3 contactOffsetA = bHasAngularResponse ? (contact.Point - pBodyA->Position) : Vector3::Zero;
		const Vector3 contactOffsetB = bHasAngularResponse ? (contact.Point - pBodyB->Position) : Vector3::Zero;

		// Velocity AT THE CONTACT POINT: a spinning body's surface moves even when
		// its centre does not. The stored angular velocity is degrees per second, so
		// it is converted to radians before the cross product with the lever arm.
		const Vector3 velocityA = (pBodyA != nullptr)
			? pBodyA->Velocity + ((fInverseInertiaA > 0.0f)
				? Vector3::Cross(pBodyA->AngularVelocity * k_fDegreesToRadians, contactOffsetA)
				: Vector3::Zero)
			: Vector3::Zero;
		const Vector3 velocityB = (pBodyB != nullptr)
			? pBodyB->Velocity + ((fInverseInertiaB > 0.0f)
				? Vector3::Cross(pBodyB->AngularVelocity * k_fDegreesToRadians, contactOffsetB)
				: Vector3::Zero)
			: Vector3::Zero;

		// The normal points from A to B, so a body moving towards the other one
		// closes the gap at a negative speed along it.
		const Vector3 relativeVelocity = velocityB - velocityA;
		const float fNormalSpeed = relativeVelocity.Dot(contact.Normal);
		if (fNormalSpeed >= 0.0f)
		{
			return;   // Already moving apart: the contact has been resolved.
		}

		// Bounce only above the threshold. A body that came to rest is pressed
		// into the ground by gravity every frame with a small speed, and giving
		// that speed back would leave it trembling forever.
		float fRestitution = 0.0f;
		if (-fNormalSpeed > EngineSettings::Get().Physics.fBounceSpeedThreshold)
		{
			fRestitution = CombineRestitution(stateA.fRestitution, stateB.fRestitution);
		}

		// The impulse that removes the approach speed. A lever arm turns part of the
		// impulse into rotation instead of motion, so the angular terms join the
		// denominator: the same contact turns a body whose point is far from its
		// centre less than one whose point is near it.
		float fEffectiveInverseMass = fInverseMassSum;
		if (fInverseInertiaA > 0.0f)
		{
			fEffectiveInverseMass +=
				fInverseInertiaA * Vector3::Cross(contactOffsetA, contact.Normal).GetLengthSquared();
		}
		if (fInverseInertiaB > 0.0f)
		{
			fEffectiveInverseMass +=
				fInverseInertiaB * Vector3::Cross(contactOffsetB, contact.Normal).GetLengthSquared();
		}
		if (!(fEffectiveInverseMass > 0.0f))
		{
			return;
		}

		const float fNormalImpulse = (-(1.0f + fRestitution) * fNormalSpeed) / fEffectiveInverseMass;
		const Vector3 normalImpulseVector = contact.Normal * fNormalImpulse;

		if (pBodyA != nullptr && fInverseMassA > 0.0f)
		{
			pBodyA->Velocity -= normalImpulseVector * fInverseMassA;
			if (fInverseInertiaA > 0.0f)
			{
				const Vector3 angularImpulse = Vector3::Cross(contactOffsetA, -normalImpulseVector);
				pBodyA->AngularVelocity += angularImpulse * (fInverseInertiaA * k_fRadiansToDegrees);
			}
		}
		if (pBodyB != nullptr && fInverseMassB > 0.0f)
		{
			pBodyB->Velocity += normalImpulseVector * fInverseMassB;
			if (fInverseInertiaB > 0.0f)
			{
				const Vector3 angularImpulse = Vector3::Cross(contactOffsetB, normalImpulseVector);
				pBodyB->AngularVelocity += angularImpulse * (fInverseInertiaB * k_fRadiansToDegrees);
			}
		}

		// Friction along the surface: the tangential part of the motion at the
		// contact point is resisted by an impulse proportional to the normal one,
		// capped by the combined friction - Coulomb's law, in impulse form.
		const Vector3 tangentVelocity = relativeVelocity - (contact.Normal * fNormalSpeed);
		const float fTangentSpeed = tangentVelocity.GetLength();
		if (fTangentSpeed > EngineSettings::Get().Physics.fMinimumTangentialSpeed)
		{
			const Vector3 tangent = tangentVelocity / fTangentSpeed;

			float fTangentEffectiveInverseMass = fInverseMassSum;
			if (fInverseInertiaA > 0.0f)
			{
				fTangentEffectiveInverseMass +=
					fInverseInertiaA * Vector3::Cross(contactOffsetA, tangent).GetLengthSquared();
			}
			if (fInverseInertiaB > 0.0f)
			{
				fTangentEffectiveInverseMass +=
					fInverseInertiaB * Vector3::Cross(contactOffsetB, tangent).GetLengthSquared();
			}

			float fFrictionImpulse = (fTangentEffectiveInverseMass > 0.0f)
				? (-fTangentSpeed / fTangentEffectiveInverseMass)
				: 0.0f;

			const float fMaximumFrictionImpulse = fNormalImpulse * CombineFriction(stateA.fFriction, stateB.fFriction);
			if (fFrictionImpulse > fMaximumFrictionImpulse)
			{
				fFrictionImpulse = fMaximumFrictionImpulse;
			}
			else if (fFrictionImpulse < -fMaximumFrictionImpulse)
			{
				fFrictionImpulse = -fMaximumFrictionImpulse;
			}

			const Vector3 frictionImpulseVector = tangent * fFrictionImpulse;
			if (pBodyA != nullptr && fInverseMassA > 0.0f)
			{
				pBodyA->Velocity -= frictionImpulseVector * fInverseMassA;
				if (fInverseInertiaA > 0.0f)
				{
					const Vector3 angularImpulse = Vector3::Cross(contactOffsetA, -frictionImpulseVector);
					pBodyA->AngularVelocity += angularImpulse * (fInverseInertiaA * k_fRadiansToDegrees);
				}
			}
			if (pBodyB != nullptr && fInverseMassB > 0.0f)
			{
				pBodyB->Velocity += frictionImpulseVector * fInverseMassB;
				if (fInverseInertiaB > 0.0f)
				{
					const Vector3 angularImpulse = Vector3::Cross(contactOffsetB, frictionImpulseVector);
					pBodyB->AngularVelocity += angularImpulse * (fInverseInertiaB * k_fRadiansToDegrees);
				}
			}
		}

		// A contact that actually pushed a sleeping body is what wakes it; a
		// resting contact (no approach speed) never does.
		const float fApproachSpeed = -fNormalSpeed;
		if (pBodyA != nullptr && pBodyA->bIsSleeping && pBodyA->fInverseMass > 0.0f && fApproachSpeed > EngineSettings::Get().Physics.fWakeSpeedThreshold)
		{
			pBodyA->bIsSleeping = false;
			pBodyA->fRestingSeconds = 0.0f;
		}
		if (pBodyB != nullptr && pBodyB->bIsSleeping && pBodyB->fInverseMass > 0.0f && fApproachSpeed > EngineSettings::Get().Physics.fWakeSpeedThreshold)
		{
			pBodyB->bIsSleeping = false;
			pBodyB->fRestingSeconds = 0.0f;
		}

		// "Standing on something" is a contact whose normal pushes the body up,
		// which is what a script asks about before it lets a character jump.
		if (contact.Normal.fY > EngineSettings::Get().Physics.fGroundedNormalThreshold && pBodyB != nullptr && pBodyB->fInverseMass > 0.0f)
		{
			pBodyB->bIsGrounded = true;
		}
		if (contact.Normal.fY < -EngineSettings::Get().Physics.fGroundedNormalThreshold && pBodyA != nullptr && pBodyA->fInverseMass > 0.0f)
		{
			pBodyA->bIsGrounded = true;
		}
	}

	void PhysicsWorld::ApplyContactCorrection(const PhysicsContact& contact, const ColliderState& stateA, const ColliderState& stateB)
	{
		if (contact.fPenetration <= 0.0f)
		{
			return;
		}

		BodyState* pBodyA = (stateA.bHasBody ? &m_BodyStates[stateA.uBodyIndex] : nullptr);
		BodyState* pBodyB = (stateB.bHasBody ? &m_BodyStates[stateB.uBodyIndex] : nullptr);

		const float fInverseMassA = (pBodyA != nullptr) ? pBodyA->fInverseMass : 0.0f;
		const float fInverseMassB = (pBodyB != nullptr) ? pBodyB->fInverseMass : 0.0f;
		const float fInverseMassSum = fInverseMassA + fInverseMassB;
		if (fInverseMassSum <= 0.0f)
		{
			return;
		}

		// Each body gives way in proportion to how easily it moves: a heavy body
		// moves a little, a light one a lot, and a static one not at all.
		const Vector3 correction = contact.Normal * contact.fPenetration;
		if (pBodyA != nullptr && fInverseMassA > 0.0f)
		{
			pBodyA->Position -= correction * (fInverseMassA / fInverseMassSum);
			WriteBodyTransform(*pBodyA);
		}
		if (pBodyB != nullptr && fInverseMassB > 0.0f)
		{
			pBodyB->Position += correction * (fInverseMassB / fInverseMassSum);
			WriteBodyTransform(*pBodyB);
		}
	}

	void PhysicsWorld::WriteBodyTransform(const BodyState& state)
	{
		Transform* pTransform = Scene::Get().FindTransform(state.uTransformHandle);
		if (pTransform == nullptr)
		{
			return;
		}

		if (state.bHasParent)
		{
			// Simulated in world space: the parent chain turns that place back into
			// the LOCAL value a scene (and a renderer) reads (M-07).
			pTransform->SetWorldPosition(state.Position.fX, state.Position.fY, state.Position.fZ);
		}
		else
		{
			pTransform->SetLocalPosition(state.Position.fX, state.Position.fY, state.Position.fZ);
		}
	}

	void PhysicsWorld::WriteBodyRotation(const BodyState& state)
	{
		if (state.bFreezeRotation)
		{
			// A frozen body keeps whatever rotation its transform (or a script) gave
			// it; only its position is the simulation's business.
			return;
		}

		Transform* pTransform = Scene::Get().FindTransform(state.uTransformHandle);
		if (pTransform == nullptr)
		{
			return;
		}

		if (state.bHasParent)
		{
			pTransform->SetWorldRotation(state.EulerDegrees.fX, state.EulerDegrees.fY, state.EulerDegrees.fZ);
		}
		else
		{
			pTransform->SetLocalRotation(state.EulerDegrees.fX, state.EulerDegrees.fY, state.EulerDegrees.fZ);
		}
	}

	bool PhysicsWorld::DoesTransformHaveParent(NativeObjectHandle uTransformHandle) const
	{
		const Transform* pTransform = Scene::Get().FindTransform(uTransformHandle);
		if (pTransform == nullptr)
		{
			return false;
		}

		// A released parent counts as no parent, which is exactly how
		// Transform::ResolveParent reads the chain.
		const NativeObjectHandle uParentTransformHandle = pTransform->GetParentTransformHandle();
		return uParentTransformHandle != k_nInvalidObjectHandle &&
			Scene::Get().FindTransform(uParentTransformHandle) != nullptr;
	}

	void PhysicsWorld::FinishBodyInertia()
	{
		for (size_t nBodyIndex = 0; nBodyIndex < m_BodyStates.GetSize(); ++nBodyIndex)
		{
			BodyState& body = m_BodyStates[nBodyIndex];
			body.fInverseInertia = (body.fBodyInertia > 0.000001f) ? (1.0f / body.fBodyInertia) : 0.0f;

			// A frozen rotation takes no torque: zeroing the inverse inertia here is
			// what makes the contact response honour the setting without a branch in
			// the solver loop.
			if (body.bFreezeRotation)
			{
				body.fInverseInertia = 0.0f;
			}
		}
	}

	void PhysicsWorld::FinishBodies(float fDeltaSeconds)
	{
		Scene& scene = Scene::Get();

		for (size_t nBodyIndex = 0; nBodyIndex < m_BodyStates.GetSize(); ++nBodyIndex)
		{
			BodyState& state = m_BodyStates[nBodyIndex];
			Rigidbody* pRigidbody = scene.FindRigidbody(state.uRigidbodyHandle);
			if (pRigidbody == nullptr)
			{
				continue;
			}

			// Sleeping: a body that stays slow for long enough stops being
			// integrated, which is what keeps a resting object perfectly still
			// instead of drifting on the noise of its own contacts.
			if (state.fInverseMass > 0.0f && !state.bIsSleeping)
			{
				const bool bIsSlow = (state.Velocity.GetLength() < EngineSettings::Get().Physics.fSleepSpeedThreshold) &&
					(state.AngularVelocity.GetLength() < EngineSettings::Get().Physics.fSleepAngularSpeedThreshold);
				if (bIsSlow && state.bIsGrounded)
				{
					state.fRestingSeconds += fDeltaSeconds;
				}
				else
				{
					state.fRestingSeconds = 0.0f;
				}

				if (state.fRestingSeconds >= EngineSettings::Get().Physics.fSleepDelaySeconds)
				{
					state.Velocity = Vector3::Zero;
					state.AngularVelocity = Vector3::Zero;
					state.bIsSleeping = true;
				}
			}

			pRigidbody->ApplySimulationResult(
				state.Velocity,
				state.AngularVelocity,
				state.fRestingSeconds,
				state.bIsSleeping,
				state.bIsGrounded);
		}
	}

	const PhysicsWorld::ColliderState& PhysicsWorld::FindColliderState(NativeObjectHandle uColliderHandle) const
	{
		for (size_t nColliderIndex = 0; nColliderIndex < m_ColliderStates.GetSize(); ++nColliderIndex)
		{
			if (m_ColliderStates[nColliderIndex].uColliderHandle == uColliderHandle)
			{
				return m_ColliderStates[nColliderIndex];
			}
		}

		// A handle the step did not gather cannot be resolved; an empty state has
		// no body, so a solver that reaches here resolves nothing - which is the
		// right answer for a collider that was destroyed during the step.
		static const ColliderState s_EmptyState;
		return s_EmptyState;
	}

	// -------------------------------------------------------------------------
	// Queries
	// -------------------------------------------------------------------------

	bool PhysicsWorld::Raycast(
		const Vector3& Origin,
		const Vector3& Direction,
		float fMaximumDistance,
		PhysicsRaycastHit& outHit,
		NativeObjectHandle uIgnoredGameObjectHandle)
	{
		outHit = PhysicsRaycastHit();

		const float fDirectionLength = Direction.GetLength();
		if (fDirectionLength <= EngineSettings::Get().Physics.fMinimumDirectionLength || !(fMaximumDistance > 0.0f))
		{
			return false;
		}
		const Vector3 unitDirection = Direction / fDirectionLength;

		// A query answers about the scene as it is NOW: an object created, moved or
		// destroyed since the last step is part of the answer, which is what makes a
		// ray usable from anywhere - a script, a camera rig, a tool - and not only
		// from the code that just ran a step.
		RefreshColliderCache();

		bool bHasHit = false;
		float fNearestDistance = fMaximumDistance;

		for (size_t nColliderIndex = 0; nColliderIndex < m_ColliderStates.GetSize(); ++nColliderIndex)
		{
			const ColliderState& state = m_ColliderStates[nColliderIndex];
			if (uIgnoredGameObjectHandle != k_nInvalidObjectHandle &&
				state.uOwnerGameObjectHandle == uIgnoredGameObjectHandle)
			{
				continue;   // The object the caller follows is looked past.
			}

			PhysicsRaycastHit hit;
			bool bColliderHit = false;
			switch (state.eShape)
			{
			case ColliderShape::Sphere:
				bColliderHit = CollisionDetection::RaycastSphere(state.Sphere, Origin, unitDirection, fNearestDistance, hit);
				break;
			case ColliderShape::Mesh:
				bColliderHit = CollisionDetection::RaycastMesh(GetCollisionMesh(state), Origin, unitDirection, fNearestDistance, hit);
				break;
			case ColliderShape::Box:
			default:
				bColliderHit = CollisionDetection::RaycastBox(state.Box, Origin, unitDirection, fNearestDistance, hit);
				break;
			}

			if (!bColliderHit || hit.fDistance > fNearestDistance)
			{
				continue;
			}

			fNearestDistance = hit.fDistance;
			outHit = hit;
			outHit.bHasHit = true;
			outHit.uColliderHandle = state.uColliderHandle;
			bHasHit = true;
		}

		return bHasHit;
	}
}
