#include "Core/RuntimePCH.h"

#include "Resource/Scene/Component.h"
#include "Physics/PhysicsSystem.h"
#include "Resource/Scene/GameObject.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Scene/Transform.h"
#include "ScriptBackend/InteropExport.h"
#include "ScriptBackend/ScriptHost.h"

// -------------------------------------------------------------------------
// Scene exports consumed by managed code (C# -> C++ direction).
// VspEngine's Object / GameObject / Component / Transform classes P/Invoke
// these exact names from Engine.Native.dll. A managed engine object stores nothing
// but the handle it was created with, so every accessor here is the real
// implementation of the corresponding managed property.
// Everything is plain data in/out - no exceptions cross the boundary.
// -------------------------------------------------------------------------

namespace
{
	// Copies UTF-8 text into a caller buffer, always terminating it. Returns
	// the number of bytes written without the terminator (0 when the handle or
	// the buffer is unusable).
	int32 CopyTextToBuffer(const Vsp::String& sText, char* pBufferUtf8, int32 nBufferCapacityBytes)
	{
		if (pBufferUtf8 == nullptr || nBufferCapacityBytes <= 0)
		{
			return 0;
		}

		const size_t nTextByteCount = sText.GetByteLength();
		const size_t nMaxCopyByteCount = static_cast<size_t>(nBufferCapacityBytes) - 1u;
		const size_t nCopyByteCount = nTextByteCount < nMaxCopyByteCount ? nTextByteCount : nMaxCopyByteCount;

		if (nCopyByteCount > 0)
		{
			memcpy(pBufferUtf8, sText.GetData(), nCopyByteCount);
		}
		pBufferUtf8[nCopyByteCount] = '\0';
		return static_cast<int32>(nCopyByteCount);
	}

	// Builds a String from caller UTF-8 text, tolerating a null pointer.
	Vsp::String MakeText(const char* pTextUtf8)
	{
		return pTextUtf8 != nullptr ? Vsp::String(pTextUtf8) : Vsp::String();
	}
}

// -------- Generic object access (VspEngine.Object) --------

CSHARP_EXPORT int32 VspObject_IsValid(uint32 uHandle)
{
	return Vsp::Scene::Get().IsValidHandle(uHandle) ? 1 : 0;
}

CSHARP_EXPORT int32 VspObject_GetName(uint32 uHandle, char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	const Vsp::Scene& scene = Vsp::Scene::Get();
	if (!scene.IsValidHandle(uHandle))
	{
		return CopyTextToBuffer(Vsp::String(), pBufferUtf8, nBufferCapacityBytes);
	}
	return CopyTextToBuffer(scene.GetObjectName(uHandle), pBufferUtf8, nBufferCapacityBytes);
}

CSHARP_EXPORT int32 VspObject_SetName(uint32 uHandle, const char* pNameUtf8)
{
	return Vsp::Scene::Get().SetObjectName(uHandle, MakeText(pNameUtf8)) ? 1 : 0;
}

CSHARP_EXPORT uint32 VspGameObject_FindComponent(uint32 owner, uint32 kind, uint32 index)
{
	const auto& scene = Vsp::Scene::Get();
	const auto* object = scene.FindGameObject(owner);
	if (!object) return 0;
	const auto& handles = object->GetComponentHandles();
	for (size_t i = 0; i < handles.GetSize(); ++i)
	{
		const auto* component = scene.FindComponent(handles[i]);
		if (component && static_cast<uint32>(component->GetComponentKind()) == kind && index-- == 0)
			return handles[i];
	}
	return 0;
}

CSHARP_EXPORT int32 VspComponent_GetScriptType(uint32 handle, char* buffer, int32 capacity)
{
	const auto* component = Vsp::Scene::Get().FindComponent(handle);
	if (!component) return 0;
	const auto& name = component->GetScriptTypeName();
	return buffer ? CopyTextToBuffer(name, buffer, capacity) : static_cast<int32>(name.GetByteLength());
}

CSHARP_EXPORT uint32 VspGameObject_AttachScript(uint32 owner, const char* typeName)
{
	return Vsp::ScriptHost::Get().AttachScript(owner, MakeText(typeName));
}

CSHARP_EXPORT int32 VspGameObject_DetachScript(uint32 owner, uint32 index)
{
	const auto handle = VspGameObject_FindComponent(owner, static_cast<uint32>(Vsp::ComponentKind::Script), index);
	// ScriptHost retires the instance on its next update, just as for a deleted owner.
	return handle && Vsp::Scene::Get().DestroyComponent(handle) ? 1 : 0;
}

CSHARP_EXPORT void VspScene_ResetScriptInstances()
{
	Vsp::ScriptHost::Get().ResetScriptInstances();
	Vsp::PhysicsSystem::Get().Clear();
}

CSHARP_EXPORT void VspScene_SetAttachedScriptsRunning(int32 running)
{
	Vsp::ScriptHost::Get().SetAttachedScriptsRunning(running != 0);
}

// -------- Game objects --------

CSHARP_EXPORT uint32 VspGameObject_Create(const char* pNameUtf8)
{
	return Vsp::Scene::Get().CreateGameObject(MakeText(pNameUtf8));
}

CSHARP_EXPORT int32 VspGameObject_Destroy(uint32 uGameObjectHandle)
{
	return Vsp::Scene::Get().DestroyGameObject(uGameObjectHandle) ? 1 : 0;
}

CSHARP_EXPORT uint32 VspGameObject_GetTransform(uint32 uGameObjectHandle)
{
	return Vsp::Scene::Get().FindGameObjectTransformHandle(uGameObjectHandle);
}

CSHARP_EXPORT int32 VspGameObject_GetActiveSelf(uint32 uGameObjectHandle)
{
	const Vsp::GameObject* pGameObject = Vsp::Scene::Get().FindGameObject(uGameObjectHandle);
	return (pGameObject != nullptr && pGameObject->IsActiveSelf()) ? 1 : 0;
}

CSHARP_EXPORT void VspGameObject_SetActiveSelf(uint32 uGameObjectHandle, int32 bIsActive)
{
	Vsp::GameObject* pGameObject = Vsp::Scene::Get().FindGameObject(uGameObjectHandle);
	if (pGameObject != nullptr)
	{
		pGameObject->SetActiveSelf(bIsActive != 0);
	}
}

CSHARP_EXPORT int32 VspGameObject_GetLayer(uint32 uGameObjectHandle)
{
	const Vsp::GameObject* pGameObject = Vsp::Scene::Get().FindGameObject(uGameObjectHandle);
	return pGameObject != nullptr ? pGameObject->GetLayer() : 0;
}

CSHARP_EXPORT void VspGameObject_SetLayer(uint32 uGameObjectHandle, int32 nLayer)
{
	Vsp::GameObject* pGameObject = Vsp::Scene::Get().FindGameObject(uGameObjectHandle);
	if (pGameObject != nullptr)
	{
		pGameObject->SetLayer(nLayer);
	}
}

// -------- Transforms --------

CSHARP_EXPORT uint32 VspTransform_GetOwnerGameObject(uint32 uTransformHandle)
{
	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	return pTransform != nullptr ? pTransform->GetOwnerGameObjectHandle() : Vsp::k_nInvalidObjectHandle;
}

CSHARP_EXPORT void VspTransform_GetLocalPosition(uint32 uTransformHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr)
	{
		pOutXyz[0] = 0.0f;
		pOutXyz[1] = 0.0f;
		pOutXyz[2] = 0.0f;
		return;
	}
	pTransform->GetLocalPosition(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

CSHARP_EXPORT void VspTransform_SetLocalPosition(uint32 uTransformHandle, float fPositionX, float fPositionY, float fPositionZ)
{
	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->SetLocalPosition(fPositionX, fPositionY, fPositionZ);
	}
}

CSHARP_EXPORT void VspTransform_GetLocalRotation(uint32 uTransformHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr)
	{
		pOutXyz[0] = 0.0f;
		pOutXyz[1] = 0.0f;
		pOutXyz[2] = 0.0f;
		return;
	}
	pTransform->GetLocalRotation(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

CSHARP_EXPORT void VspTransform_SetLocalRotation(uint32 uTransformHandle, float fRotationX, float fRotationY, float fRotationZ)
{
	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->SetLocalRotation(fRotationX, fRotationY, fRotationZ);
	}
}

CSHARP_EXPORT void VspTransform_GetLocalScale(uint32 uTransformHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr)
	{
		pOutXyz[0] = 1.0f;
		pOutXyz[1] = 1.0f;
		pOutXyz[2] = 1.0f;
		return;
	}
	pTransform->GetLocalScale(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

CSHARP_EXPORT void VspTransform_SetLocalScale(uint32 uTransformHandle, float fScaleX, float fScaleY, float fScaleZ)
{
	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->SetLocalScale(fScaleX, fScaleY, fScaleZ);
	}
}

CSHARP_EXPORT int32 VspTransform_IsDirty(uint32 uTransformHandle)
{
	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	return (pTransform != nullptr && pTransform->IsDirty()) ? 1 : 0;
}

// -------- World transforms (derived from the parent chain) --------

CSHARP_EXPORT void VspTransform_GetWorldPosition(uint32 uTransformHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr)
	{
		pOutXyz[0] = 0.0f;
		pOutXyz[1] = 0.0f;
		pOutXyz[2] = 0.0f;
		return;
	}
	pTransform->GetWorldPosition(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

CSHARP_EXPORT void VspTransform_SetWorldPosition(uint32 uTransformHandle, float fPositionX, float fPositionY, float fPositionZ)
{
	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->SetWorldPosition(fPositionX, fPositionY, fPositionZ);
	}
}

CSHARP_EXPORT void VspTransform_GetWorldRotation(uint32 uTransformHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr)
	{
		pOutXyz[0] = 0.0f;
		pOutXyz[1] = 0.0f;
		pOutXyz[2] = 0.0f;
		return;
	}
	pTransform->GetWorldRotation(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

CSHARP_EXPORT void VspTransform_GetWorldScale(uint32 uTransformHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr)
	{
		pOutXyz[0] = 1.0f;
		pOutXyz[1] = 1.0f;
		pOutXyz[2] = 1.0f;
		return;
	}
	pTransform->GetWorldScale(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

// -------- Matrices (column-major, 16 floats) --------

CSHARP_EXPORT void VspTransform_GetLocalMatrix(uint32 uTransformHandle, float* pOutMatrix16)
{
	if (pOutMatrix16 == nullptr)
	{
		return;
	}

	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->GetLocalMatrix(pOutMatrix16);
	}
}

CSHARP_EXPORT void VspTransform_GetWorldMatrix(uint32 uTransformHandle, float* pOutMatrix16)
{
	if (pOutMatrix16 == nullptr)
	{
		return;
	}

	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->GetWorldMatrix(pOutMatrix16);
	}
}

CSHARP_EXPORT void VspTransform_GetWorldToLocalMatrix(uint32 uTransformHandle, float* pOutMatrix16)
{
	if (pOutMatrix16 == nullptr)
	{
		return;
	}

	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->GetWorldToLocalMatrix(pOutMatrix16);
	}
}

// -------- Hierarchy --------

CSHARP_EXPORT uint32 VspTransform_GetParent(uint32 uTransformHandle)
{
	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	return pTransform != nullptr ? pTransform->GetParentTransformHandle() : Vsp::k_nInvalidObjectHandle;
}

CSHARP_EXPORT int32 VspTransform_SetParent(uint32 uTransformHandle, uint32 uParentTransformHandle)
{
	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	return (pTransform != nullptr && pTransform->SetParentTransformHandle(uParentTransformHandle)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspTransform_GetChildCount(uint32 uTransformHandle)
{
	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	return pTransform != nullptr ? static_cast<int32>(pTransform->GetChildTransformCount()) : 0;
}

CSHARP_EXPORT uint32 VspTransform_GetChild(uint32 uTransformHandle, int32 nChildIndex)
{
	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform == nullptr || nChildIndex < 0)
	{
		return Vsp::k_nInvalidObjectHandle;
	}
	return pTransform->GetChildTransformHandle(static_cast<uint32>(nChildIndex));
}

CSHARP_EXPORT void VspTransform_ClearDirtyFlag(uint32 uTransformHandle)
{
	Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(uTransformHandle);
	if (pTransform != nullptr)
	{
		pTransform->ClearDirtyFlag();
	}
}

// -------- Components --------

CSHARP_EXPORT uint32 VspComponent_GetOwnerGameObject(uint32 uComponentHandle)
{
	const Vsp::Component* pComponent = Vsp::Scene::Get().FindComponent(uComponentHandle);
	return pComponent != nullptr ? pComponent->GetOwnerGameObjectHandle() : Vsp::k_nInvalidObjectHandle;
}

CSHARP_EXPORT int32 VspComponent_IsEnabled(uint32 uComponentHandle)
{
	const Vsp::Component* pComponent = Vsp::Scene::Get().FindComponent(uComponentHandle);
	return (pComponent != nullptr && pComponent->IsEnabled()) ? 1 : 0;
}

CSHARP_EXPORT void VspComponent_SetEnabled(uint32 uComponentHandle, int32 bIsEnabled)
{
	Vsp::Component* pComponent = Vsp::Scene::Get().FindComponent(uComponentHandle);
	if (pComponent != nullptr)
	{
		pComponent->SetEnabled(bIsEnabled != 0);
	}
}

CSHARP_EXPORT int32 VspComponent_IsRenderable(uint32 uComponentHandle)
{
	const Vsp::Component* pComponent = Vsp::Scene::Get().FindComponent(uComponentHandle);
	return (pComponent != nullptr && pComponent->GetRenderState().bIsRenderable) ? 1 : 0;
}

CSHARP_EXPORT void VspComponent_SetRenderable(uint32 uComponentHandle, int32 bIsRenderable)
{
	Vsp::Component* pComponent = Vsp::Scene::Get().FindComponent(uComponentHandle);
	if (pComponent != nullptr)
	{
		pComponent->GetMutableRenderState().bIsRenderable = (bIsRenderable != 0);
	}
}

// -------- Frame iteration (the draw list source) --------

CSHARP_EXPORT uint32 VspComponent_GetRenderableCount()
{
	return Vsp::Scene::Get().GetRenderableComponentCount();
}

CSHARP_EXPORT uint32 VspComponent_GetRenderableHandle(uint32 uRenderableIndex)
{
	return Vsp::Scene::Get().GetRenderableComponentHandle(uRenderableIndex);
}

// -------- Scene diagnostics --------

CSHARP_EXPORT uint32 VspScene_GetLiveGameObjectCount()
{
	return Vsp::Scene::Get().GetLiveGameObjectCount();
}

CSHARP_EXPORT uint32 VspScene_GetGameObjectHandle(uint32 uGameObjectIndex)
{
	return Vsp::Scene::Get().GetLiveGameObjectHandle(uGameObjectIndex);
}

CSHARP_EXPORT uint32 VspScene_GetLiveTransformCount()
{
	return Vsp::Scene::Get().GetLiveTransformCount();
}

CSHARP_EXPORT uint32 VspScene_GetLiveComponentCount()
{
	return Vsp::Scene::Get().GetLiveComponentCount();
}
