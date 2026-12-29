// Moved from Engine/Source/Runtime/Physics/Src/PhysicsWorld.cpp so test code lives under Engine/Source/Tests.
#include <cmath>
#include <cstring>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "Physics/PhysicsSystem.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Scene/Object.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "PhysicsTests";

	// -------------------------------------------------------------------------
	// Self-test (M-07)
	// -------------------------------------------------------------------------

	namespace
	{
		// Appends one line to the self-test report and counts it.
		void AppendPhysicsSelfTestCheck(
			String& outReport,
			bool bHasPassed,
			const char* pDescription,
			int32& nCheckCount,
			int32& nFailedCheckCount)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}

			outReport.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			outReport.Append(pDescription);
			outReport.Append("\n");
		}

		bool NearlyEqualPhysicsSelfTest(float fLeft, float fRight, float fTolerance = 0.001f)
		{
			return std::fabs(fLeft - fRight) <= fTolerance;
		}
	}

	int32 RunPhysicsWorldSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunPhysicsWorldSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		PhysicsSystem& world = PhysicsSystem::Get();
		// A run configures the step budget from engine.yaml; the standalone test image
		// states it here so Step() advances the probes it sets up.
		world.SetMaximumStepSeconds(1.0f);
		Scene& scene = Scene::Get();
		String sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		auto finishReport = [&]() -> int32
		{
			sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

			const size_t nReportByteCount = sReport.GetByteLength();
			if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
			{
				LOG_ERROR(kLogTag, "RunPhysicsWorldSelfTest: the report needs {} byte(s); the buffer holds {}.",
					nReportByteCount + 1u, nCapacityBytes);
				return -1;
			}

			std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
			pOutUtf8[nReportByteCount] = '\0';
			return nFailedCheckCount;
		};

		const uint32 uGameObjectsBefore = scene.GetLiveGameObjectCount();
		const uint32 uTransformsBefore = scene.GetLiveTransformCount();
		const uint32 uRigidbodiesBefore = scene.GetLiveRigidbodyCount();
		const uint32 uCollidersBefore = scene.GetLiveColliderCount();

		// The probes ask arithmetic questions, so they run under one known gravity
		// and far from the scene's own objects - nothing else can touch them.
		const Vector3 previousGravity = world.GetGravity();
		world.SetGravity(Vector3(0.0f, -9.81f, 0.0f));

		// Semi-implicit Euler over 60 steps of 1/60 s starting from rest under gravity
		// g: v_n = g * n * dt and y_n = y_0 + g * dt^2 * n * (n + 1) / 2.
		const float fStepSeconds = 1.0f / 60.0f;
		const uint32 uStepCount = 60u;
		const float fExpectedOneSecondFall =
			9.81f * fStepSeconds * fStepSeconds * static_cast<float>(uStepCount * (uStepCount + 1u)) * 0.5f;

		// ---- Check 1: a body under a translated AND rotated parent ----
		// The parent is turned 90 degrees about Z, so its own local Y points along
		// world -X: a simulation that integrated in LOCAL space would move the body
		// sideways. A world-space simulation drops it straight down.
		const NativeObjectHandle uParentObject = scene.CreateGameObject("PhysicsSelfTest_Parent");
		const NativeObjectHandle uChildObject = scene.CreateGameObject("PhysicsSelfTest_Child");
		GameObject* pChildGameObject = scene.FindGameObject(uChildObject);
		const NativeObjectHandle uChildTransformHandle =
			(pChildGameObject != nullptr) ? pChildGameObject->GetTransformHandle() : k_nInvalidObjectHandle;
		Transform* pParentTransform = scene.FindTransform(scene.FindGameObjectTransformHandle(uParentObject));
		Transform* pChildTransform = scene.FindTransform(uChildTransformHandle);
		const NativeObjectHandle uChildBody = scene.CreateRigidbody(uChildObject, {1, 0.0001f, 1, 0, 0.05f, 1});
		const NativeObjectHandle uChildCollider = scene.CreateCollider(uChildObject, {0.5f, 0.5f, 0.5f, 0.5f, 0, 0.5f});
		Rigidbody* pChildBody = scene.FindRigidbody(uChildBody);
		Collider* pChildCollider = scene.FindCollider(uChildCollider);

		const bool bParentedSetup =
			pParentTransform != nullptr && pChildTransform != nullptr &&
			pChildBody != nullptr && pChildCollider != nullptr;
		AppendPhysicsSelfTestCheck(sReport, bParentedSetup,
			"a rigidbody under a translated/rotated parent could be set up", nCheckCount, nFailedCheckCount);

		if (bParentedSetup)
		{
			const Vector3 parentPosition(5000.0f, 10000.0f, 5000.0f);
			pParentTransform->SetLocalPosition(parentPosition.fX, parentPosition.fY, parentPosition.fZ);
			pParentTransform->SetLocalRotation(0.0f, 0.0f, 90.0f);

			pChildTransform->SetParentTransformHandle(scene.FindGameObjectTransformHandle(uParentObject));
			pChildTransform->SetLocalPosition(1.0f, 0.0f, 0.0f);

			pChildBody->SetMass(1.0f);
			pChildBody->SetUseGravity(true);
			pChildBody->SetGravityScale(1.0f);
			pChildBody->SetLinearDrag(0.0f);
			pChildBody->SetAngularDrag(0.0f);
			pChildCollider->SetShape(ColliderShape::Box);
			pChildCollider->SetBoxHalfExtents(Vector3(0.1f, 0.1f, 0.1f));

			float fStartX = 0.0f;
			float fStartY = 0.0f;
			float fStartZ = 0.0f;
			pChildTransform->GetWorldPosition(fStartX, fStartY, fStartZ);

			for (uint32 uStepIndex = 0u; uStepIndex < uStepCount; ++uStepIndex)
			{
				world.Step(fStepSeconds);
			}

			float fEndX = 0.0f;
			float fEndY = 0.0f;
			float fEndZ = 0.0f;
			pChildTransform->GetWorldPosition(fEndX, fEndY, fEndZ);

			AppendPhysicsSelfTestCheck(sReport,
				NearlyEqualPhysicsSelfTest(fEndX, fStartX) &&
				NearlyEqualPhysicsSelfTest(fEndZ, fStartZ) &&
				NearlyEqualPhysicsSelfTest(fStartY - fEndY, fExpectedOneSecondFall, 0.01f),
				"a body under a translated+rotated parent falls STRAIGHT DOWN in world space",
				nCheckCount, nFailedCheckCount);

			// The world place the simulation produced must be the one the LOCAL
			// transform produces through the parent chain: that is what proves the
			// write-back went through the inverse parent transform instead of being
			// stored as if it were local.
			float parentWorldMatrix[16] = {};
			pParentTransform->GetWorldMatrix(parentWorldMatrix);
			float fLocalX = 0.0f;
			float fLocalY = 0.0f;
			float fLocalZ = 0.0f;
			pChildTransform->GetLocalPosition(fLocalX, fLocalY, fLocalZ);
			const float fRebuiltX =
				(parentWorldMatrix[0] * fLocalX) + (parentWorldMatrix[4] * fLocalY) + (parentWorldMatrix[8] * fLocalZ) + parentWorldMatrix[12];
			const float fRebuiltY =
				(parentWorldMatrix[1] * fLocalX) + (parentWorldMatrix[5] * fLocalY) + (parentWorldMatrix[9] * fLocalZ) + parentWorldMatrix[13];
			const float fRebuiltZ =
				(parentWorldMatrix[2] * fLocalX) + (parentWorldMatrix[6] * fLocalY) + (parentWorldMatrix[10] * fLocalZ) + parentWorldMatrix[14];

			AppendPhysicsSelfTestCheck(sReport,
				NearlyEqualPhysicsSelfTest(fRebuiltX, fEndX) &&
				NearlyEqualPhysicsSelfTest(fRebuiltY, fEndY) &&
				NearlyEqualPhysicsSelfTest(fRebuiltZ, fEndZ),
				"the world place is written back into the LOCAL transform through the parent chain",
				nCheckCount, nFailedCheckCount);
		}

		scene.DestroyGameObject(uChildObject);
		scene.DestroyGameObject(uParentObject);

		// ---- Check 2: root-body regression ----
		// A root body has no parent chain to undo, so its arithmetic must be exactly
		// what it was before the world-space contract: the same semi-implicit fall.
		const NativeObjectHandle uRootObject = scene.CreateGameObject("PhysicsSelfTest_Root");
		Transform* pRootTransform = scene.FindTransform(scene.FindGameObjectTransformHandle(uRootObject));
		const NativeObjectHandle uRootBody = scene.CreateRigidbody(uRootObject, {1, 0.0001f, 1, 0, 0.05f, 1});
		Rigidbody* pRootBody = scene.FindRigidbody(uRootBody);
		const bool bRootSetup = pRootTransform != nullptr && pRootBody != nullptr;
		AppendPhysicsSelfTestCheck(sReport, bRootSetup,
			"a root rigidbody could be set up", nCheckCount, nFailedCheckCount);

		if (bRootSetup)
		{
			const float fRootStartY = 10000.0f;
			pRootTransform->SetLocalPosition(6000.0f, fRootStartY, 6000.0f);
			pRootBody->SetMass(1.0f);
			pRootBody->SetUseGravity(true);
			pRootBody->SetGravityScale(1.0f);
			pRootBody->SetLinearDrag(0.0f);
			pRootBody->SetAngularDrag(0.0f);

			for (uint32 uStepIndex = 0u; uStepIndex < uStepCount; ++uStepIndex)
			{
				world.Step(fStepSeconds);
			}

			float fLocalX = 0.0f;
			float fLocalY = 0.0f;
			float fLocalZ = 0.0f;
			pRootTransform->GetLocalPosition(fLocalX, fLocalY, fLocalZ);

			AppendPhysicsSelfTestCheck(sReport,
				NearlyEqualPhysicsSelfTest(fLocalX, 6000.0f) &&
				NearlyEqualPhysicsSelfTest(fLocalZ, 6000.0f) &&
				NearlyEqualPhysicsSelfTest(fLocalY, fRootStartY - fExpectedOneSecondFall, 0.01f),
				"a ROOT body's fall is the same semi-implicit arithmetic it was before the contract",
				nCheckCount, nFailedCheckCount);
		}

		scene.DestroyGameObject(uRootObject);

		// ---- Check 3: two dynamic bodies exchange spin ----
		// A dynamic box and a dynamic sphere, gravity off, the sphere falling onto the
		// box OFF-CENTRE: the contact point is away from the box's centre, so the
		// normal impulse has a lever arm and the box has to turn.
		const NativeObjectHandle uBoxObject = scene.CreateGameObject("PhysicsSelfTest_ContactBox");
		const NativeObjectHandle uSphereObject = scene.CreateGameObject("PhysicsSelfTest_ContactSphere");
		Transform* pBoxTransform = scene.FindTransform(scene.FindGameObjectTransformHandle(uBoxObject));
		Transform* pSphereTransform = scene.FindTransform(scene.FindGameObjectTransformHandle(uSphereObject));
		const NativeObjectHandle uBoxCollider = scene.CreateCollider(uBoxObject, {0.5f, 0.5f, 0.5f, 0.5f, 0, 0.5f});
		const NativeObjectHandle uBoxBody = scene.CreateRigidbody(uBoxObject, {1, 0.0001f, 1, 0, 0.05f, 1});
		const NativeObjectHandle uSphereCollider = scene.CreateCollider(uSphereObject, {0.5f, 0.5f, 0.5f, 0.5f, 0, 0.5f});
		const NativeObjectHandle uSphereBody = scene.CreateRigidbody(uSphereObject, {1, 0.0001f, 1, 0, 0.05f, 1});
		Collider* pBoxCollider = scene.FindCollider(uBoxCollider);
		Rigidbody* pBoxBody = scene.FindRigidbody(uBoxBody);
		Collider* pSphereCollider = scene.FindCollider(uSphereCollider);
		Rigidbody* pSphereBody = scene.FindRigidbody(uSphereBody);

		const bool bContactSetup =
			pBoxTransform != nullptr && pSphereTransform != nullptr &&
			pBoxCollider != nullptr && pBoxBody != nullptr &&
			pSphereCollider != nullptr && pSphereBody != nullptr;
		AppendPhysicsSelfTestCheck(sReport, bContactSetup,
			"two dynamic probes for the two-body contact could be set up", nCheckCount, nFailedCheckCount);

		if (bContactSetup)
		{
			const Vector3 contactBoxPosition(7000.0f, 10000.0f, 7000.0f);
			pBoxTransform->SetLocalPosition(contactBoxPosition.fX, contactBoxPosition.fY, contactBoxPosition.fZ);
			pBoxTransform->SetLocalRotation(0.0f, 0.0f, 0.0f);
			pBoxCollider->SetShape(ColliderShape::Box);
			pBoxCollider->SetBoxHalfExtents(Vector3(0.5f, 0.5f, 0.5f));
			pBoxCollider->SetRestitution(0.0f);
			pBoxCollider->SetFriction(0.5f);
			pBoxBody->SetMass(1.0f);
			pBoxBody->SetUseGravity(false);
			pBoxBody->SetLinearDrag(0.0f);
			pBoxBody->SetAngularDrag(0.0f);
			pBoxBody->ApplySimulationResult(Vector3::Zero, Vector3::Zero, 0.0f, false, false);

			pSphereTransform->SetLocalPosition(
				contactBoxPosition.fX + 0.25f, contactBoxPosition.fY + 1.5f, contactBoxPosition.fZ);
			pSphereCollider->SetShape(ColliderShape::Sphere);
			pSphereCollider->SetSphereRadius(0.5f);
			pSphereCollider->SetRestitution(0.0f);
			pSphereCollider->SetFriction(0.5f);
			pSphereBody->SetMass(1.0f);
			pSphereBody->SetUseGravity(false);
			pSphereBody->SetLinearDrag(0.0f);
			pSphereBody->SetAngularDrag(0.0f);
			pSphereBody->SetVelocity(Vector3(0.0f, -4.0f, 0.0f));

			for (uint32 uStepIndex = 0u; uStepIndex < 12u; ++uStepIndex)
			{
				world.Step(fStepSeconds);
			}

			AppendPhysicsSelfTestCheck(sReport,
				pBoxBody->GetAngularVelocity().GetLength() > 5.0f,
				"a two-body contact applies its impulse at the contact point, so the box is turned",
				nCheckCount, nFailedCheckCount);
		}

		scene.DestroyGameObject(uSphereObject);
		scene.DestroyGameObject(uBoxObject);

		// The probes are gone and the world is set back the way the run found it.
		world.SetGravity(previousGravity);

		AppendPhysicsSelfTestCheck(sReport,
			scene.GetLiveGameObjectCount() == uGameObjectsBefore &&
			scene.GetLiveTransformCount() == uTransformsBefore &&
			scene.GetLiveRigidbodyCount() == uRigidbodiesBefore &&
			scene.GetLiveColliderCount() == uCollidersBefore,
			"the physics probes left no object behind and the world's gravity was restored",
			nCheckCount, nFailedCheckCount);

		return finishReport();
	}
}
