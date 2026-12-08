#include "Core/RuntimePCH.h"

#include "Resource/Scene/Mesh.h"
#include "Renderer/MeshFilter.h"
#include "Resource/Scene/Scene.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "MeshFilter";

	// -------------------------------------------------------------------------
	// Creation / destruction
	// -------------------------------------------------------------------------

	NativeObjectHandle MeshFilter::Create(NativeObjectHandle uGameObjectHandle)
	{
		// The component table, the slot recycling, the handle generation and the
		// attachment to the game object are all the Scene's: a MeshFilter is a
		// component like any other, not a mechanism of its own.
		return Scene::Get().CreateComponent(uGameObjectHandle, ComponentKind::MeshFilter);
	}

	bool MeshFilter::Destroy(NativeObjectHandle uMeshFilterHandle)
	{
		if (Scene::Get().DestroyComponent(uMeshFilterHandle))
		{
			return true;
		}

		LOG_ERROR(kLogTag, "Destroy: the mesh filter handle {} is not live.", static_cast<uint32>(uMeshFilterHandle));
		return false;
	}

	// -------------------------------------------------------------------------
	// The component behind the handle
	// -------------------------------------------------------------------------

	MeshFilter::MeshFilter(NativeObjectHandle uMeshFilterHandle)
		: m_uMeshFilterHandle(uMeshFilterHandle)
	{
	}

	Component* MeshFilter::ResolveComponent() const
	{
		Component* pComponent = Scene::Get().FindComponent(m_uMeshFilterHandle);
		if (pComponent == nullptr || pComponent->GetComponentKind() != ComponentKind::MeshFilter)
		{
			// Either the component is gone or the handle names a component of
			// another kind; both mean "this view has nothing behind it".
			return nullptr;
		}
		return pComponent;
	}

	bool MeshFilter::IsValid() const
	{
		return ResolveComponent() != nullptr;
	}

	NativeObjectHandle MeshFilter::GetOwnerGameObjectHandle() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr ? pComponent->GetOwnerGameObjectHandle() : k_nInvalidObjectHandle;
	}

	// -------------------------------------------------------------------------
	// The mesh
	// -------------------------------------------------------------------------

	NativeObjectHandle MeshFilter::GetMeshHandle() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr ? pComponent->GetMeshHandle() : k_nInvalidObjectHandle;
	}

	bool MeshFilter::SetMeshHandle(NativeObjectHandle uMeshHandle)
	{
		Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			LOG_ERROR(kLogTag, "SetMesh: the mesh filter handle {} is not live.",
				static_cast<uint32>(m_uMeshFilterHandle));
			return false;
		}

		// Naming a mesh that does not exist would leave the object with geometry
		// nobody can draw and no way to notice, so it is refused; clearing the
		// filter (the invalid handle) is always allowed.
		if (uMeshHandle != k_nInvalidObjectHandle && Scene::Get().FindMesh(uMeshHandle) == nullptr)
		{
			LOG_ERROR(kLogTag, "SetMesh: the mesh handle {} is not a live mesh.", static_cast<uint32>(uMeshHandle));
			return false;
		}

		pComponent->SetMeshHandle(uMeshHandle);
		return true;
	}

	// -------------------------------------------------------------------------
	// Enable state
	// -------------------------------------------------------------------------

	bool MeshFilter::IsEnabled() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr && pComponent->IsEnabled();
	}

	bool MeshFilter::SetEnabled(bool bIsEnabled)
	{
		Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			LOG_ERROR(kLogTag, "SetEnabled: the mesh filter handle {} is not live.",
				static_cast<uint32>(m_uMeshFilterHandle));
			return false;
		}

		pComponent->SetEnabled(bIsEnabled);
		return true;
	}
}
