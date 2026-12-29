// Moved from Engine/Source/Runtime/Resource/Src/Scene/Scene.cpp so test code lives under Engine/Source/Tests.
#include <cmath>
#include <cstring>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Scene/Object.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "SceneSlotTests";

	// -------------------------------------------------------------------------
	// Self-test (M-05 slot recycle + M-08 shader lifetime)
	// -------------------------------------------------------------------------

	namespace
	{
		// Appends one line to the self-test report and counts it.
		void AppendSlotSelfTestCheck(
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

		bool NearlyEqualSlotSelfTest(float fLeft, float fRight)
		{
			return std::fabs(fLeft - fRight) <= 0.0001f;
		}

		bool NearlyEqualSlotSelfTest(const Vector3& Left, const Vector3& Right)
		{
			return NearlyEqualSlotSelfTest(Left.fX, Right.fX) &&
				NearlyEqualSlotSelfTest(Left.fY, Right.fY) &&
				NearlyEqualSlotSelfTest(Left.fZ, Right.fZ);
		}
	}

	int32 RunSceneSlotSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSceneSlotSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		Scene& scene = Scene::Get();
		String sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		// The report is written the same way every native self-test writes it: one
		// PASS/FAIL line per check, a summary line, and the number of FAILED checks
		// as the answer. Here it is a local lambda, so every early exit below (a
		// scratch object that could not be created) still produces it.
		auto finishReport = [&]() -> int32
		{
			sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

			const size_t nReportByteCount = sReport.GetByteLength();
			if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
			{
				LOG_ERROR(kLogTag, "RunSceneSlotSelfTest: the report needs {} byte(s); the buffer holds {}.",
					nReportByteCount + 1u, nCapacityBytes);
				return -1;
			}

			std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
			pOutUtf8[nReportByteCount] = '\0';
			return nFailedCheckCount;
		};

		// What the scene looked like before the test: every check below ends at
		// these numbers, because a scratch object that outlives a check would make
		// the "stable counts" claim meaningless.
		const uint32 uGameObjectsBefore = scene.GetLiveGameObjectCount();
		const uint32 uTransformsBefore = scene.GetLiveTransformCount();
		const uint32 uComponentsBefore = scene.GetLiveComponentCount();
		const uint32 uMeshesBefore = scene.GetLiveMeshCount();
		const uint32 uShadersBefore = scene.GetLiveShaderCount();
		const uint32 uMaterialsBefore = scene.GetLiveMaterialCount();
		const uint32 uCamerasBefore = scene.GetLiveCameraCount();
		const uint32 uRigidbodiesBefore = scene.GetLiveRigidbodyCount();
		const uint32 uCollidersBefore = scene.GetLiveColliderCount();

		// The defaults each object's CONSTRUCTOR produces, which is what a recycled
		// slot has to hold after it is handed out again. Reading them from a
		// default-constructed instance is what keeps the test from hard-coding a
		// value engine.yaml is allowed to change.
		const GameObject defaultGameObject;
		const Transform defaultTransform;
		const Component defaultComponent;
		const Camera defaultCamera;
		const Rigidbody defaultRigidbody;
		const Collider defaultCollider;
		const Shader defaultShader;

		// ---- Generation 1: one object of every kind, every field off its default ----
		const NativeObjectHandle uObjectA = scene.CreateGameObject("SlotSelfTest_A");
		GameObject* pObjectA = scene.FindGameObject(uObjectA);
		const NativeObjectHandle uTransformA =
			(pObjectA != nullptr) ? pObjectA->GetTransformHandle() : k_nInvalidObjectHandle;
		Transform* pTransformA = scene.FindTransform(uTransformA);
		const NativeObjectHandle uComponentA = scene.CreateComponent(uObjectA, ComponentKind::MeshFilter);
		const NativeObjectHandle uCameraA = scene.CreateCamera(uObjectA);
		const NativeObjectHandle uBodyA = scene.CreateRigidbody(uObjectA, {});
		const NativeObjectHandle uColliderA = scene.CreateCollider(uObjectA, {});
		const NativeObjectHandle uMeshA = scene.CreateMesh("SlotSelfTestMesh_A");
		const NativeObjectHandle uShaderA = scene.CreateShader("SlotSelfTestShader_A");

		Component* pComponentA = scene.FindComponent(uComponentA);
		Camera* pCameraA = scene.FindCamera(uCameraA);
		Rigidbody* pBodyA = scene.FindRigidbody(uBodyA);
		Collider* pColliderA = scene.FindCollider(uColliderA);
		Mesh* pMeshA = scene.FindMesh(uMeshA);
		Shader* pShaderA = scene.FindShader(uShaderA);

		// A shader needs metadata before a material can be created FROM it, so the
		// shader is filled in first and the material is created below.
		if (pShaderA != nullptr)
		{
			Shader::Property property;
			std::snprintf(property.Name, sizeof(property.Name), "Color");
			std::snprintf(property.DisplayName, sizeof(property.DisplayName), "Colour");
			property.eType = Shader::PropertyType::Float;
			property.fDefaultValues[0] = 0.25f;
			pShaderA->AddProperty(property);

			Shader::KeywordGroup keywordGroup;
			std::snprintf(keywordGroup.Name, sizeof(keywordGroup.Name), "QUALITY");
			keywordGroup.eKind = Shader::KeywordKind::Variant;
			keywordGroup.uKeywordStateCount = 2;
			std::snprintf(keywordGroup.KeywordStates[0], sizeof(keywordGroup.KeywordStates[0]), "QUALITY_LOW");
			std::snprintf(keywordGroup.KeywordStates[1], sizeof(keywordGroup.KeywordStates[1]), "QUALITY_HIGH");
			pShaderA->AddKeywordGroup(keywordGroup);

			if (Shader::VariantModule* pVariant = pShaderA->AddVariant())
			{
				pVariant->uVariantIndex = 0;
			}
			pShaderA->SetRenderQueue(1234u);
			pShaderA->SetShaderName("SlotSelfTestShader_A");
		}

		const NativeObjectHandle uMaterialA = scene.CreateMaterial(uShaderA);
		Material* pMaterialA = scene.FindMaterial(uMaterialA);

		const bool bGenerationOneCreated =
			pObjectA != nullptr && pTransformA != nullptr && pComponentA != nullptr &&
			pCameraA != nullptr && pBodyA != nullptr && pColliderA != nullptr &&
			pMeshA != nullptr && pShaderA != nullptr && pMaterialA != nullptr;
		AppendSlotSelfTestCheck(sReport, bGenerationOneCreated,
			"generation 1: one object of every kind could be created", nCheckCount, nFailedCheckCount);

		if (bGenerationOneCreated)
		{
			pObjectA->SetActiveSelf(false);
			pObjectA->SetLayer(7);

			pTransformA->SetLocalPosition(1.0f, 2.0f, 3.0f);
			pTransformA->SetLocalRotation(10.0f, 20.0f, 30.0f);
			pTransformA->SetLocalScale(2.0f, 3.0f, 4.0f);

			pComponentA->SetEnabled(false);
			pComponentA->SetMeshHandle(uMeshA);
			pComponentA->GetMutableRenderState().uMaterialHandle = uMaterialA;
			pComponentA->GetMutableDirectionalLightState().SetDirection(1.0f, 0.0f, 0.0f);
			pComponentA->GetMutableDirectionalLightState().SetIntensity(8.0f);

			pCameraA->SetProjectionMode(CameraProjectionMode::Orthographic);
			pCameraA->SetFieldOfView(35.0f);
			pCameraA->SetOrthographicSize(3.0f);
			pCameraA->SetNearClipPlane(0.2f);
			pCameraA->SetFarClipPlane(200.0f);
			pCameraA->SetAspect(2.0f);
			pCameraA->SetFocalLength(85.0f);
			pCameraA->SetSensorWidth(50.0f);
			pCameraA->SetSensorHeight(30.0f);
			pCameraA->SetAperture(1.8f);
			pCameraA->SetFocusDistance(4.0f);
			scene.SetMainCamera(uCameraA);

			pBodyA->SetMass(3.0f);
			pBodyA->SetKinematic(false);
			pBodyA->SetUseGravity(false);
			pBodyA->SetGravityScale(2.0f);
			pBodyA->SetFreezeRotation(true);
			pBodyA->SetLinearDrag(1.0f);
			pBodyA->SetAngularDrag(2.0f);
			pBodyA->AddForce(Vector3(9.0f, 9.0f, 9.0f));
			pBodyA->ApplySimulationResult(Vector3(1.0f, 2.0f, 3.0f), Vector3(4.0f, 5.0f, 6.0f), 5.0f, true, true);

			pColliderA->SetBoxHalfExtents(Vector3(3.0f, 4.0f, 5.0f));
			pColliderA->SetSphereRadius(2.5f);
			pColliderA->SetRestitution(0.9f);
			pColliderA->SetFriction(0.1f);
			pColliderA->SetCenter(Vector3(1.0f, 1.0f, 1.0f));
			const float aColliderPositions[6] = { 0.0f, 0.0f, 0.0f, 1.0f, 0.0f, 0.0f };
			const uint32 aColliderIndices[3] = { 0u, 1u, 0u };
			pColliderA->SetMesh(aColliderPositions, 2u, aColliderIndices, 3u);

			const Vector3 vertexPosition0(0.0f, 0.0f, 0.0f);
			const Vector3 vertexPosition1(1.0f, 0.0f, 0.0f);
			const Vector3 vertexPosition2(0.0f, 1.0f, 0.0f);
			const Vector2 vertexTextureCoordinate(0.0f, 0.0f);
			pMeshA->AddVertex(vertexPosition0, Vector3::UnitY, vertexTextureCoordinate);
			pMeshA->AddVertex(vertexPosition1, Vector3::UnitY, vertexTextureCoordinate);
			pMeshA->AddVertex(vertexPosition2, Vector3::UnitY, vertexTextureCoordinate);
			pMeshA->AddTriangle(0u, 1u, 2u);

			pMaterialA->SetFloat("Color", 0.5f);
			pMaterialA->SetKeywordEnabled("QUALITY_HIGH", true);
		}

		// ---- Destroy generation 1, then check the counts came back ----
		scene.DestroyMaterial(uMaterialA);
		scene.DestroyShader(uShaderA);
		scene.DestroyMesh(uMeshA);
		scene.DestroyCamera(uCameraA);
		scene.DestroyRigidbody(uBodyA);
		scene.DestroyCollider(uColliderA);
		scene.DestroyComponent(uComponentA);
		scene.DestroyGameObject(uObjectA);

		AppendSlotSelfTestCheck(sReport,
			scene.GetLiveGameObjectCount() == uGameObjectsBefore &&
			scene.GetLiveTransformCount() == uTransformsBefore &&
			scene.GetLiveComponentCount() == uComponentsBefore &&
			scene.GetLiveMeshCount() == uMeshesBefore &&
			scene.GetLiveShaderCount() == uShadersBefore &&
			scene.GetLiveMaterialCount() == uMaterialsBefore &&
			scene.GetLiveCameraCount() == uCamerasBefore &&
			scene.GetLiveRigidbodyCount() == uRigidbodiesBefore &&
			scene.GetLiveColliderCount() == uCollidersBefore,
			"generation 1: every live count returned to its baseline after destroy",
			nCheckCount, nFailedCheckCount);

		// ---- Generation 2: the recycled slots must hold CONSTRUCTED DEFAULTS ----
		const NativeObjectHandle uObjectB = scene.CreateGameObject("SlotSelfTest_B");
		GameObject* pObjectB = scene.FindGameObject(uObjectB);
		const NativeObjectHandle uTransformB =
			(pObjectB != nullptr) ? pObjectB->GetTransformHandle() : k_nInvalidObjectHandle;
		Transform* pTransformB = scene.FindTransform(uTransformB);
		const NativeObjectHandle uComponentB = scene.CreateComponent(uObjectB, ComponentKind::MeshFilter);
		const NativeObjectHandle uCameraB = scene.CreateCamera(uObjectB);
		const NativeObjectHandle uBodyB = scene.CreateRigidbody(uObjectB, {});
		const NativeObjectHandle uColliderB = scene.CreateCollider(uObjectB, {});
		const NativeObjectHandle uMeshB = scene.CreateMesh("SlotSelfTestMesh_B");
		const NativeObjectHandle uShaderB = scene.CreateShader("SlotSelfTestShader_B");
		const NativeObjectHandle uMaterialB = scene.CreateMaterial(uShaderB);

		GameObject* pGameObjectB = scene.FindGameObject(uObjectB);
		Component* pComponentB = scene.FindComponent(uComponentB);
		Camera* pCameraB = scene.FindCamera(uCameraB);
		Rigidbody* pBodyB = scene.FindRigidbody(uBodyB);
		Collider* pColliderB = scene.FindCollider(uColliderB);
		Mesh* pMeshB = scene.FindMesh(uMeshB);
		Shader* pShaderB = scene.FindShader(uShaderB);
		Material* pMaterialB = scene.FindMaterial(uMaterialB);

		const bool bGenerationTwoCreated =
			pGameObjectB != nullptr && pTransformB != nullptr && pComponentB != nullptr &&
			pCameraB != nullptr && pBodyB != nullptr && pColliderB != nullptr &&
			pMeshB != nullptr && pShaderB != nullptr && pMaterialB != nullptr;
		AppendSlotSelfTestCheck(sReport, bGenerationTwoCreated,
			"generation 2: one object of every kind could be created from the recycled slots",
			nCheckCount, nFailedCheckCount);

		if (bGenerationTwoCreated)
		{
			// The generation counter is the whole point of the handle scheme: every
			// kind has to hand out a handle DISTINCT from generation 1's.
			AppendSlotSelfTestCheck(sReport,
				uObjectB != uObjectA && uTransformB != uTransformA && uComponentB != uComponentA &&
				uCameraB != uCameraA && uBodyB != uBodyA && uColliderB != uColliderA &&
				uMeshB != uMeshA && uShaderB != uShaderA && uMaterialB != uMaterialA,
				"generation 2: every recycled slot published a fresh handle",
				nCheckCount, nFailedCheckCount);

			// -------- GameObject --------
			AppendSlotSelfTestCheck(sReport,
				pGameObjectB->IsActiveSelf() == defaultGameObject.IsActiveSelf() &&
				pGameObjectB->GetLayer() == defaultGameObject.GetLayer() &&
				pGameObjectB->GetComponentHandles().GetSize() == 1u &&
				pGameObjectB->GetComponentHandles()[0] == uComponentB &&
				pGameObjectB->GetTransformHandle() == uTransformB,
				"generation 2: the game object starts active, on the default layer, with only its own component",
				nCheckCount, nFailedCheckCount);

			// -------- Transform --------
			float fPositionX = 0.0f;
			float fPositionY = 0.0f;
			float fPositionZ = 0.0f;
			pTransformB->GetLocalPosition(fPositionX, fPositionY, fPositionZ);
			float fRotationX = 0.0f;
			float fRotationY = 0.0f;
			float fRotationZ = 0.0f;
			pTransformB->GetLocalRotation(fRotationX, fRotationY, fRotationZ);
			float fScaleX = 0.0f;
			float fScaleY = 0.0f;
			float fScaleZ = 0.0f;
			pTransformB->GetLocalScale(fScaleX, fScaleY, fScaleZ);
			float fDefaultPositionX = 0.0f;
			float fDefaultPositionY = 0.0f;
			float fDefaultPositionZ = 0.0f;
			defaultTransform.GetLocalPosition(fDefaultPositionX, fDefaultPositionY, fDefaultPositionZ);
			float fDefaultRotationX = 0.0f;
			float fDefaultRotationY = 0.0f;
			float fDefaultRotationZ = 0.0f;
			defaultTransform.GetLocalRotation(fDefaultRotationX, fDefaultRotationY, fDefaultRotationZ);
			float fDefaultScaleX = 0.0f;
			float fDefaultScaleY = 0.0f;
			float fDefaultScaleZ = 0.0f;
			defaultTransform.GetLocalScale(fDefaultScaleX, fDefaultScaleY, fDefaultScaleZ);
			AppendSlotSelfTestCheck(sReport,
				NearlyEqualSlotSelfTest(fPositionX, fDefaultPositionX) &&
				NearlyEqualSlotSelfTest(fPositionY, fDefaultPositionY) &&
				NearlyEqualSlotSelfTest(fPositionZ, fDefaultPositionZ) &&
				NearlyEqualSlotSelfTest(fRotationX, fDefaultRotationX) &&
				NearlyEqualSlotSelfTest(fRotationY, fDefaultRotationY) &&
				NearlyEqualSlotSelfTest(fRotationZ, fDefaultRotationZ) &&
				NearlyEqualSlotSelfTest(fScaleX, fDefaultScaleX) &&
				NearlyEqualSlotSelfTest(fScaleY, fDefaultScaleY) &&
				NearlyEqualSlotSelfTest(fScaleZ, fDefaultScaleZ) &&
				pTransformB->GetParentTransformHandle() == defaultTransform.GetParentTransformHandle() &&
				pTransformB->GetChildTransformCount() == defaultTransform.GetChildTransformCount(),
				"generation 2: the transform starts at the origin, unrotated, unit scale and unattached",
				nCheckCount, nFailedCheckCount);

			// -------- Component --------
			AppendSlotSelfTestCheck(sReport,
				pComponentB->GetOwnerGameObjectHandle() == uObjectB &&
				pComponentB->IsEnabled() == defaultComponent.IsEnabled() &&
				pComponentB->GetMeshHandle() == defaultComponent.GetMeshHandle() &&
				pComponentB->GetMeshFilterHandle() == defaultComponent.GetMeshFilterHandle() &&
				pComponentB->GetRenderState().uMaterialHandle == defaultComponent.GetRenderState().uMaterialHandle &&
				NearlyEqualSlotSelfTest(pComponentB->GetDirectionalLightState().GetIntensity(),
					defaultComponent.GetDirectionalLightState().GetIntensity()),
				"generation 2: the component starts enabled with no mesh, material or light payload",
				nCheckCount, nFailedCheckCount);

			// -------- Camera --------
			AppendSlotSelfTestCheck(sReport,
				pCameraB->GetOwnerGameObjectHandle() == uObjectB &&
				pCameraB->IsMainCamera() == defaultCamera.IsMainCamera() &&
				pCameraB->GetProjectionMode() == defaultCamera.GetProjectionMode() &&
				NearlyEqualSlotSelfTest(pCameraB->GetFieldOfView(), defaultCamera.GetFieldOfView()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetOrthographicSize(), defaultCamera.GetOrthographicSize()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetNearClipPlane(), defaultCamera.GetNearClipPlane()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetFarClipPlane(), defaultCamera.GetFarClipPlane()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetAspect(), defaultCamera.GetAspect()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetFocalLength(), defaultCamera.GetFocalLength()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetSensorWidth(), defaultCamera.GetSensorWidth()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetSensorHeight(), defaultCamera.GetSensorHeight()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetAperture(), defaultCamera.GetAperture()) &&
				NearlyEqualSlotSelfTest(pCameraB->GetFocusDistance(), defaultCamera.GetFocusDistance()),
				"generation 2: the camera starts with the configured lens and is not the main camera",
				nCheckCount, nFailedCheckCount);

			// -------- Rigidbody --------
			AppendSlotSelfTestCheck(sReport,
				pBodyB->GetOwnerGameObjectHandle() == uObjectB &&
				NearlyEqualSlotSelfTest(pBodyB->GetMass(), defaultRigidbody.GetMass()) &&
				pBodyB->IsKinematic() == defaultRigidbody.IsKinematic() &&
				pBodyB->GetUseGravity() == defaultRigidbody.GetUseGravity() &&
				NearlyEqualSlotSelfTest(pBodyB->GetGravityScale(), defaultRigidbody.GetGravityScale()) &&
				NearlyEqualSlotSelfTest(pBodyB->GetVelocity(), Vector3::Zero) &&
				NearlyEqualSlotSelfTest(pBodyB->GetAngularVelocity(), Vector3::Zero) &&
				NearlyEqualSlotSelfTest(pBodyB->GetAccumulatedForce(), Vector3::Zero) &&
				pBodyB->GetFreezeRotation() == defaultRigidbody.GetFreezeRotation() &&
				NearlyEqualSlotSelfTest(pBodyB->GetLinearDrag(), defaultRigidbody.GetLinearDrag()) &&
				NearlyEqualSlotSelfTest(pBodyB->GetAngularDrag(), defaultRigidbody.GetAngularDrag()) &&
				pBodyB->IsSleeping() == defaultRigidbody.IsSleeping() &&
				pBodyB->IsGrounded() == defaultRigidbody.IsGrounded() &&
				NearlyEqualSlotSelfTest(pBodyB->GetRestingSeconds(), defaultRigidbody.GetRestingSeconds()),
				"generation 2: the rigidbody starts with the configured mass, no motion and no sleep/grounded state",
				nCheckCount, nFailedCheckCount);

			// -------- Collider --------
			AppendSlotSelfTestCheck(sReport,
				pColliderB->GetOwnerGameObjectHandle() == uObjectB &&
				pColliderB->GetShape() == defaultCollider.GetShape() &&
				NearlyEqualSlotSelfTest(pColliderB->GetBoxHalfExtents(), defaultCollider.GetBoxHalfExtents()) &&
				NearlyEqualSlotSelfTest(pColliderB->GetSphereRadius(), defaultCollider.GetSphereRadius()) &&
				NearlyEqualSlotSelfTest(pColliderB->GetCenter(), defaultCollider.GetCenter()) &&
				NearlyEqualSlotSelfTest(pColliderB->GetRestitution(), defaultCollider.GetRestitution()) &&
				NearlyEqualSlotSelfTest(pColliderB->GetFriction(), defaultCollider.GetFriction()) &&
				pColliderB->GetMeshVertexCount() == 0u &&
				pColliderB->GetMeshTriangleCount() == 0u,
				"generation 2: the collider starts with the configured shape and surface and no mesh",
				nCheckCount, nFailedCheckCount);

			// -------- Mesh --------
			AppendSlotSelfTestCheck(sReport,
				pMeshB->GetVertexCount() == 0u && pMeshB->GetTriangleCount() == 0u,
				"generation 2: the mesh starts empty", nCheckCount, nFailedCheckCount);

			// -------- Shader --------
			AppendSlotSelfTestCheck(sReport,
				pShaderB->GetShaderName().Equals("SlotSelfTestShader_B") &&
				pShaderB->GetRenderQueue() == defaultShader.GetRenderQueue() &&
				pShaderB->GetPropertyCount() == 0u &&
				pShaderB->GetKeywordGroupCount() == 0u &&
				pShaderB->GetVariantCount() == 0u,
				"generation 2: the shader starts with no modules and the default render queue",
				nCheckCount, nFailedCheckCount);

			// -------- Material --------
			AppendSlotSelfTestCheck(sReport,
				pMaterialB->GetShaderHandle() == uShaderB &&
				pMaterialB->GetPropertyValueCount() == 0u &&
				!pMaterialB->IsKeywordEnabled("QUALITY_HIGH"),
				"generation 2: the material starts with only its shader and no property values or keywords",
				nCheckCount, nFailedCheckCount);
		}

		// ---- M-08: the missing shader release path ----
		AppendSlotSelfTestCheck(sReport, scene.DestroyShader(uShaderB),
			"a live shader is destroyed by the scene", nCheckCount, nFailedCheckCount);
		AppendSlotSelfTestCheck(sReport, !scene.DestroyShader(uShaderB),
			"a second destroy of the same shader handle is refused instead of crashing",
			nCheckCount, nFailedCheckCount);
		AppendSlotSelfTestCheck(sReport, scene.FindShader(uShaderB) == nullptr,
			"a destroyed shader handle stops resolving", nCheckCount, nFailedCheckCount);

		const NativeObjectHandle uShaderRecreated = scene.CreateShader("SlotSelfTestShader_Recreated");
		AppendSlotSelfTestCheck(sReport,
			uShaderRecreated != k_nInvalidObjectHandle && uShaderRecreated != uShaderB,
			"a shader created after a destroy gets a distinct handle", nCheckCount, nFailedCheckCount);
		scene.DestroyShader(uShaderRecreated);

		// ---- Clean up generation 2 ----
		scene.DestroyMaterial(uMaterialB);
		scene.DestroyMesh(uMeshB);
		scene.DestroyCamera(uCameraB);
		scene.DestroyRigidbody(uBodyB);
		scene.DestroyCollider(uColliderB);
		scene.DestroyComponent(uComponentB);
		scene.DestroyGameObject(uObjectB);

		// ---- Repeated create/destroy: counts must not creep ----
		bool bLoopStable = true;
		NativeObjectHandle uPreviousLoopObject = k_nInvalidObjectHandle;
		for (uint32 uIteration = 0u; uIteration < 8u; ++uIteration)
		{
			const NativeObjectHandle uLoopObject = scene.CreateGameObject("SlotSelfTest_Loop");
			const NativeObjectHandle uLoopCamera = scene.CreateCamera(uLoopObject);
			const NativeObjectHandle uLoopBody = scene.CreateRigidbody(uLoopObject, {});
			const NativeObjectHandle uLoopCollider = scene.CreateCollider(uLoopObject, {});
			const NativeObjectHandle uLoopMesh = scene.CreateMesh("SlotSelfTest_LoopMesh");
			const NativeObjectHandle uLoopShader = scene.CreateShader("SlotSelfTest_LoopShader");

			if (uLoopObject == k_nInvalidObjectHandle || uLoopCamera == k_nInvalidObjectHandle ||
				uLoopBody == k_nInvalidObjectHandle || uLoopCollider == k_nInvalidObjectHandle ||
				uLoopMesh == k_nInvalidObjectHandle || uLoopShader == k_nInvalidObjectHandle)
			{
				bLoopStable = false;
			}
			if (uPreviousLoopObject != k_nInvalidObjectHandle && uLoopObject == uPreviousLoopObject)
			{
				bLoopStable = false;   // The generation was not bumped on recycle.
			}
			uPreviousLoopObject = uLoopObject;

			if (GameObject* pLoopObject = scene.FindGameObject(uLoopObject))
			{
				pLoopObject->SetActiveSelf(false);
				pLoopObject->SetLayer(3);
			}
			if (Transform* pLoopTransform = scene.FindTransform(scene.FindGameObjectTransformHandle(uLoopObject)))
			{
				pLoopTransform->SetLocalPosition(5.0f, 6.0f, 7.0f);
				pLoopTransform->SetLocalScale(2.0f, 2.0f, 2.0f);
			}

			scene.DestroyShader(uLoopShader);
			scene.DestroyMesh(uLoopMesh);
			scene.DestroyCamera(uLoopCamera);
			scene.DestroyRigidbody(uLoopBody);
			scene.DestroyCollider(uLoopCollider);
			scene.DestroyGameObject(uLoopObject);
		}

		AppendSlotSelfTestCheck(sReport,
			bLoopStable &&
			scene.GetLiveGameObjectCount() == uGameObjectsBefore &&
			scene.GetLiveTransformCount() == uTransformsBefore &&
			scene.GetLiveComponentCount() == uComponentsBefore &&
			scene.GetLiveMeshCount() == uMeshesBefore &&
			scene.GetLiveShaderCount() == uShadersBefore &&
			scene.GetLiveMaterialCount() == uMaterialsBefore &&
			scene.GetLiveCameraCount() == uCamerasBefore &&
			scene.GetLiveRigidbodyCount() == uRigidbodiesBefore &&
			scene.GetLiveColliderCount() == uCollidersBefore,
			"repeated create/destroy shows a fresh handle every time and stable live counts",
			nCheckCount, nFailedCheckCount);

		return finishReport();
	}
}
