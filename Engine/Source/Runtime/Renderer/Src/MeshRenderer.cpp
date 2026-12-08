#include "Core/RuntimePCH.h"

#include "Resource/Scene/GameObject.h"
#include "Resource/Scene/Mesh.h"
#include "Renderer/MeshFilter.h"
#include "Renderer/MeshRenderer.h"
#include "Resource/Scene/Scene.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "MeshRenderer";

	// -------------------------------------------------------------------------
	// Creation / destruction
	// -------------------------------------------------------------------------

	NativeObjectHandle MeshRenderer::FindMeshFilterOfGameObject(NativeObjectHandle uGameObjectHandle)
	{
		const GameObject* pGameObject = Scene::Get().FindGameObject(uGameObjectHandle);
		if (pGameObject == nullptr)
		{
			return k_nInvalidObjectHandle;
		}

		// Walk the components the object carries - the list it already keeps - and
		// take the first one whose kind is a MeshFilter. A game object normally has
		// one; a second filter is simply not the one the renderer draws through.
		const ArrayList<NativeObjectHandle>& componentHandles = pGameObject->GetComponentHandles();
		for (size_t nComponentIndex = 0; nComponentIndex < componentHandles.GetSize(); ++nComponentIndex)
		{
			const Component* pComponent = Scene::Get().FindComponent(componentHandles[nComponentIndex]);
			if (pComponent != nullptr && pComponent->GetComponentKind() == ComponentKind::MeshFilter)
			{
				return pComponent->GetHandle();
			}
		}
		return k_nInvalidObjectHandle;
	}

	NativeObjectHandle MeshRenderer::Create(NativeObjectHandle uGameObjectHandle)
	{
		const NativeObjectHandle uMeshRendererHandle =
			Scene::Get().CreateComponent(uGameObjectHandle, ComponentKind::MeshRenderer);
		if (uMeshRendererHandle == k_nInvalidObjectHandle)
		{
			// Scene::CreateComponent logged why (the game object is not live).
			return k_nInvalidObjectHandle;
		}

		// Bind the object's filter when it already has one, so the common order -
		// give the object a mesh, then a renderer - needs no second call.
		const NativeObjectHandle uMeshFilterHandle = FindMeshFilterOfGameObject(uGameObjectHandle);
		if (uMeshFilterHandle != k_nInvalidObjectHandle)
		{
			MeshRenderer renderer(uMeshRendererHandle);
			renderer.SetMeshFilterHandle(uMeshFilterHandle);
		}
		return uMeshRendererHandle;
	}

	bool MeshRenderer::Destroy(NativeObjectHandle uMeshRendererHandle)
	{
		if (Scene::Get().DestroyComponent(uMeshRendererHandle))
		{
			return true;
		}

		LOG_ERROR(kLogTag, "Destroy: the mesh renderer handle {} is not live.",
			static_cast<uint32>(uMeshRendererHandle));
		return false;
	}

	// -------------------------------------------------------------------------
	// The component behind the handle
	// -------------------------------------------------------------------------

	MeshRenderer::MeshRenderer(NativeObjectHandle uMeshRendererHandle)
		: m_uMeshRendererHandle(uMeshRendererHandle)
	{
	}

	Component* MeshRenderer::ResolveComponent() const
	{
		Component* pComponent = Scene::Get().FindComponent(m_uMeshRendererHandle);
		if (pComponent == nullptr || pComponent->GetComponentKind() != ComponentKind::MeshRenderer)
		{
			return nullptr;
		}
		return pComponent;
	}

	bool MeshRenderer::IsValid() const
	{
		return ResolveComponent() != nullptr;
	}

	NativeObjectHandle MeshRenderer::GetOwnerGameObjectHandle() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr ? pComponent->GetOwnerGameObjectHandle() : k_nInvalidObjectHandle;
	}

	// -------------------------------------------------------------------------
	// Material
	// -------------------------------------------------------------------------

	NativeObjectHandle MeshRenderer::GetMaterialHandle() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr ? pComponent->GetRenderState().uMaterialHandle : k_nInvalidObjectHandle;
	}

	bool MeshRenderer::SetMaterialHandle(NativeObjectHandle uMaterialHandle)
	{
		Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			LOG_ERROR(kLogTag, "SetMaterial: the mesh renderer handle {} is not live.",
				static_cast<uint32>(m_uMeshRendererHandle));
			return false;
		}

		// The material is what the wrapped graphics API is handed when the frame is
		// recorded, so it has to be a live material; clearing it (the invalid
		// handle) is allowed and leaves the object with nothing to draw it.
		if (uMaterialHandle != k_nInvalidObjectHandle && Scene::Get().FindMaterial(uMaterialHandle) == nullptr)
		{
			LOG_ERROR(kLogTag, "SetMaterial: the material handle {} is not a live material.",
				static_cast<uint32>(uMaterialHandle));
			return false;
		}

		pComponent->GetMutableRenderState().uMaterialHandle = uMaterialHandle;
		return true;
	}

	// -------------------------------------------------------------------------
	// Mesh (through the filter of the same game object)
	// -------------------------------------------------------------------------

	NativeObjectHandle MeshRenderer::GetMeshFilterHandle() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr ? pComponent->GetMeshFilterHandle() : k_nInvalidObjectHandle;
	}

	bool MeshRenderer::SetMeshFilterHandle(NativeObjectHandle uMeshFilterHandle)
	{
		Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			LOG_ERROR(kLogTag, "SetMeshFilter: the mesh renderer handle {} is not live.",
				static_cast<uint32>(m_uMeshRendererHandle));
			return false;
		}

		if (uMeshFilterHandle == k_nInvalidObjectHandle)
		{
			pComponent->SetMeshFilterHandle(k_nInvalidObjectHandle);
			return true;
		}

		// The filter has to exist, be a MeshFilter, and belong to the object this
		// renderer is attached to: a mesh is placed by the transform of the object
		// whose filter names it, so a foreign filter would draw someone else's
		// geometry at someone else's transform.
		const MeshFilter meshFilter(uMeshFilterHandle);
		const NativeObjectHandle uOwnerGameObjectHandle = pComponent->GetOwnerGameObjectHandle();
		if (!meshFilter.IsValid() || meshFilter.GetOwnerGameObjectHandle() != uOwnerGameObjectHandle)
		{
			LOG_ERROR(kLogTag,
				"SetMeshFilter: the mesh filter handle {} is not a live filter of the game object this renderer "
				"belongs to ({}).",
				static_cast<uint32>(uMeshFilterHandle), static_cast<uint32>(uOwnerGameObjectHandle));
			return false;
		}

		pComponent->SetMeshFilterHandle(uMeshFilterHandle);
		return true;
	}

	NativeObjectHandle MeshRenderer::ResolveMeshHandle() const
	{
		const Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			return k_nInvalidObjectHandle;
		}

		// Through the filter: the geometry of this object is what its filter names,
		// and a renderer whose filter was destroyed or cleared has none.
		const MeshFilter meshFilter(pComponent->GetMeshFilterHandle());
		return meshFilter.GetMeshHandle();
	}

	// -------------------------------------------------------------------------
	// Render state
	// -------------------------------------------------------------------------

	bool MeshRenderer::IsRenderable() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr && pComponent->GetRenderState().bIsRenderable;
	}

	bool MeshRenderer::SetRenderable(bool bIsRenderable)
	{
		Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			LOG_ERROR(kLogTag, "SetRenderable: the mesh renderer handle {} is not live.",
				static_cast<uint32>(m_uMeshRendererHandle));
			return false;
		}

		pComponent->GetMutableRenderState().bIsRenderable = bIsRenderable;
		return true;
	}

	bool MeshRenderer::IsEnabled() const
	{
		const Component* pComponent = ResolveComponent();
		return pComponent != nullptr && pComponent->IsEnabled();
	}

	bool MeshRenderer::SetEnabled(bool bIsEnabled)
	{
		Component* pComponent = ResolveComponent();
		if (pComponent == nullptr)
		{
			LOG_ERROR(kLogTag, "SetEnabled: the mesh renderer handle {} is not live.",
				static_cast<uint32>(m_uMeshRendererHandle));
			return false;
		}

		pComponent->SetEnabled(bIsEnabled);
		return true;
	}
}
