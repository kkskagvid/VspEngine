#include "Core/RuntimePCH.h"

#include "World/Component.h"

namespace Vsp
{
	void Component::ResetSceneLinks()
	{
		m_uOwnerGameObjectHandle = k_nInvalidObjectHandle;
		m_eComponentKind = ComponentKind::None;
		m_sScriptTypeName.Clear();
		m_RenderState = ComponentRenderState();
		m_RenderState.uMaterialHandle = k_nInvalidObjectHandle;

		// The mesh links belong to the component too: a released component must not
		// keep the next occupant of its slot pointing at a mesh.
		m_uMeshHandle = k_nInvalidObjectHandle;
		m_uMeshFilterHandle = k_nInvalidObjectHandle;

		// A released light must not keep the next occupant of its slot pointing
		// along the previous light's direction either.
		m_DirectionalLightState = DirectionalLightState();
	}
}
