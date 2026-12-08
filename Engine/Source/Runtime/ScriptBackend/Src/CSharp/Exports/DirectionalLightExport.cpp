#include "Core/RuntimePCH.h"

#include "Resource/Scene/DirectionalLight.h"
#include "Resource/Scene/GameObject.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Scene/Transform.h"
#include "Core/Logging/Log.h"
#include "ScriptBackend/InteropExport.h"

// -------------------------------------------------------------------------
// Directional-light exports consumed by managed code (C# -> C++).
// VspEngine.DirectionalLight P/Invokes these exact names from Engine.Native.dll.
//
// A directional light is a COMPONENT of a game object, so the component
// exports of SceneExport.cpp are what attach and release it; this file is what
// reads and writes what a light IS - the direction every ray travels, the
// colour, the intensity and whether it is the scene's main light - and what
// resolves the light a frame is lit by.
//
// The light follows the rotation of its owner while
// VspDirectionalLight_SetUseTransformRotation is on, and the owner is found
// here, through the scene, rather than passed in: managed code holds handles,
// never pointers. Everything is plain data in/out - no exceptions cross the
// boundary, every failure is logged in the function that refused it.
// -------------------------------------------------------------------------

namespace
{
	constexpr const char* kLogTag = "DirectionalLightExport";

	// The component a handle addresses AS a light, or nullptr (already logged).
	Vsp::Component* FindLightOrReport(uint32 uDirectionalLightHandle)
	{
		Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
		if (pLight == nullptr)
		{
			LOG_ERROR(kLogTag, "The handle {} does not address a live directional light.",
				static_cast<uint32>(uDirectionalLightHandle));
		}
		return pLight;
	}

	// The world forward of the light's owner: the object's local -Z, taken from
	// its world matrix. False when the light has no owner with a usable
	// transform, which is a state a caller must expect (a light whose object was
	// destroyed keeps its stored direction).
	bool ResolveOwnerForward(Vsp::Component& light, float& outForwardX, float& outForwardY, float& outForwardZ)
	{
		Vsp::Scene& scene = Vsp::Scene::Get();
		const Vsp::GameObject* pOwner = scene.FindGameObject(light.GetOwnerGameObjectHandle());
		if (pOwner == nullptr)
		{
			return false;
		}

		Vsp::Transform* pTransform = scene.FindTransform(pOwner->GetTransformHandle());
		if (pTransform == nullptr)
		{
			return false;
		}

		float fWorldMatrix[16] = {};
		pTransform->GetWorldMatrix(fWorldMatrix);
		return Vsp::ResolveForwardFromWorldMatrix(fWorldMatrix, outForwardX, outForwardY, outForwardZ);
	}
}

CSHARP_EXPORT uint32 VspDirectionalLight_Create(uint32 uGameObjectHandle)
{
	return Vsp::Scene::Get().CreateDirectionalLight(uGameObjectHandle);
}

CSHARP_EXPORT int32 VspDirectionalLight_Destroy(uint32 uDirectionalLightHandle)
{
	return Vsp::Scene::Get().DestroyDirectionalLight(uDirectionalLightHandle) ? 1 : 0;
}

CSHARP_EXPORT int32 VspDirectionalLight_IsValid(uint32 uDirectionalLightHandle)
{
	return Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle) != nullptr ? 1 : 0;
}

CSHARP_EXPORT uint32 VspDirectionalLight_GetGameObject(uint32 uDirectionalLightHandle)
{
	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	return pLight != nullptr ? pLight->GetOwnerGameObjectHandle() : Vsp::k_nInvalidObjectHandle;
}

CSHARP_EXPORT int32 VspDirectionalLight_IsEnabled(uint32 uDirectionalLightHandle)
{
	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	return (pLight != nullptr && pLight->IsEnabled()) ? 1 : 0;
}

CSHARP_EXPORT void VspDirectionalLight_SetEnabled(uint32 uDirectionalLightHandle, int32 bIsEnabled)
{
	Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	if (pLight != nullptr)
	{
		pLight->SetEnabled(bIsEnabled != 0);
	}
}

CSHARP_EXPORT void VspDirectionalLight_SetDirection(uint32 uDirectionalLightHandle, float fDirectionX, float fDirectionY, float fDirectionZ)
{
	Vsp::Component* pLight = FindLightOrReport(uDirectionalLightHandle);
	if (pLight != nullptr)
	{
		pLight->GetMutableDirectionalLightState().SetDirection(fDirectionX, fDirectionY, fDirectionZ);
	}
}

CSHARP_EXPORT void VspDirectionalLight_GetDirection(uint32 uDirectionalLightHandle, float* pOutXyz)
{
	if (pOutXyz == nullptr)
	{
		return;
	}

	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	if (pLight == nullptr)
	{
		pOutXyz[0] = 0.0f;
		pOutXyz[1] = 0.0f;
		pOutXyz[2] = 0.0f;
		return;
	}

	pLight->GetDirectionalLightState().GetDirection(pOutXyz[0], pOutXyz[1], pOutXyz[2]);
}

CSHARP_EXPORT void VspDirectionalLight_SetUseTransformRotation(uint32 uDirectionalLightHandle, int32 bUseTransformRotation)
{
	Vsp::Component* pLight = FindLightOrReport(uDirectionalLightHandle);
	if (pLight != nullptr)
	{
		pLight->GetMutableDirectionalLightState().SetUseTransformRotation(bUseTransformRotation != 0);
	}
}

CSHARP_EXPORT int32 VspDirectionalLight_IsUsingTransformRotation(uint32 uDirectionalLightHandle)
{
	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	return (pLight != nullptr && pLight->GetDirectionalLightState().IsUsingTransformRotation()) ? 1 : 0;
}

CSHARP_EXPORT void VspDirectionalLight_SetColor(uint32 uDirectionalLightHandle, float fColorRed, float fColorGreen, float fColorBlue)
{
	Vsp::Component* pLight = FindLightOrReport(uDirectionalLightHandle);
	if (pLight != nullptr)
	{
		pLight->GetMutableDirectionalLightState().SetColor(fColorRed, fColorGreen, fColorBlue);
	}
}

CSHARP_EXPORT void VspDirectionalLight_GetColor(uint32 uDirectionalLightHandle, float* pOutRgb)
{
	if (pOutRgb == nullptr)
	{
		return;
	}

	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	if (pLight == nullptr)
	{
		pOutRgb[0] = 0.0f;
		pOutRgb[1] = 0.0f;
		pOutRgb[2] = 0.0f;
		return;
	}

	pLight->GetDirectionalLightState().GetColor(pOutRgb[0], pOutRgb[1], pOutRgb[2]);
}

CSHARP_EXPORT void VspDirectionalLight_SetIntensity(uint32 uDirectionalLightHandle, float fIntensity)
{
	Vsp::Component* pLight = FindLightOrReport(uDirectionalLightHandle);
	if (pLight != nullptr)
	{
		pLight->GetMutableDirectionalLightState().SetIntensity(fIntensity);
	}
}

CSHARP_EXPORT float VspDirectionalLight_GetIntensity(uint32 uDirectionalLightHandle)
{
	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	return pLight != nullptr ? pLight->GetDirectionalLightState().GetIntensity() : 0.0f;
}

CSHARP_EXPORT void VspDirectionalLight_SetMain(uint32 uDirectionalLightHandle, int32 bIsMain)
{
	if (bIsMain == 0)
	{
		Vsp::Scene::Get().SetMainDirectionalLight(Vsp::k_nInvalidObjectHandle);
		return;
	}

	Vsp::Scene::Get().SetMainDirectionalLight(uDirectionalLightHandle);
}

CSHARP_EXPORT int32 VspDirectionalLight_IsMain(uint32 uDirectionalLightHandle)
{
	const Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	return (pLight != nullptr && pLight->GetDirectionalLightState().IsMainLight()) ? 1 : 0;
}

// The light a frame is lit by, resolved the way the engine's VspLighting block
// reads it: xyz of the direction the light travels plus its intensity, and the
// linear RGB colour. Returns 1 when the light contributes, 0 when it does not
// (an intensity of none, a missing light) - and then both outputs are zero.
CSHARP_EXPORT int32 VspDirectionalLight_ResolveFrameLight(
	uint32 uDirectionalLightHandle,
	float* pOutDirectionIntensity4,
	float* pOutColorRgb3)
{
	if (pOutDirectionIntensity4 != nullptr)
	{
		pOutDirectionIntensity4[0] = 0.0f;
		pOutDirectionIntensity4[1] = 0.0f;
		pOutDirectionIntensity4[2] = 0.0f;
		pOutDirectionIntensity4[3] = 0.0f;
	}

	if (pOutColorRgb3 != nullptr)
	{
		pOutColorRgb3[0] = 0.0f;
		pOutColorRgb3[1] = 0.0f;
		pOutColorRgb3[2] = 0.0f;
	}

	Vsp::Component* pLight = Vsp::Scene::Get().FindDirectionalLight(uDirectionalLightHandle);
	if (pLight == nullptr)
	{
		LOG_ERROR(kLogTag, "Cannot resolve the frame light: the handle {} does not address a live directional light.",
			static_cast<uint32>(uDirectionalLightHandle));
		return 0;
	}

	float fOwnerForwardX = 0.0f;
	float fOwnerForwardY = 0.0f;
	float fOwnerForwardZ = 0.0f;
	const bool bHasOwnerForward = ResolveOwnerForward(*pLight, fOwnerForwardX, fOwnerForwardY, fOwnerForwardZ);

	float fDirectionX = 0.0f;
	float fDirectionY = 0.0f;
	float fDirectionZ = 0.0f;
	float fColorRed = 0.0f;
	float fColorGreen = 0.0f;
	float fColorBlue = 0.0f;
	float fIntensity = 0.0f;
	const bool bResolved = pLight->GetDirectionalLightState().ResolveFrameLight(
		bHasOwnerForward,
		fOwnerForwardX, fOwnerForwardY, fOwnerForwardZ,
		fDirectionX, fDirectionY, fDirectionZ,
		fColorRed, fColorGreen, fColorBlue,
		fIntensity);
	if (!bResolved)
	{
		return 0;
	}

	if (pOutDirectionIntensity4 != nullptr)
	{
		pOutDirectionIntensity4[0] = fDirectionX;
		pOutDirectionIntensity4[1] = fDirectionY;
		pOutDirectionIntensity4[2] = fDirectionZ;
		pOutDirectionIntensity4[3] = fIntensity;
	}

	if (pOutColorRgb3 != nullptr)
	{
		pOutColorRgb3[0] = fColorRed;
		pOutColorRgb3[1] = fColorGreen;
		pOutColorRgb3[2] = fColorBlue;
	}
	return 1;
}

CSHARP_EXPORT uint32 VspScene_GetLiveDirectionalLightCount()
{
	return Vsp::Scene::Get().GetLiveDirectionalLightCount();
}

CSHARP_EXPORT uint32 VspScene_GetDirectionalLightHandle(uint32 uLightIndex)
{
	return Vsp::Scene::Get().GetLiveDirectionalLightHandle(uLightIndex);
}

CSHARP_EXPORT uint32 VspScene_GetMainDirectionalLight()
{
	return Vsp::Scene::Get().GetMainDirectionalLightHandle();
}

CSHARP_EXPORT int32 VspScene_SetMainDirectionalLight(uint32 uDirectionalLightHandle)
{
	return Vsp::Scene::Get().SetMainDirectionalLight(uDirectionalLightHandle) ? 1 : 0;
}
