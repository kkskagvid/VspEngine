#include "Core/RuntimePCH.h"

#include "Resource/Scene/Component.h"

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

	void Component::Reset()
	{
		// What ResetSceneLinks leaves alone is reset here too: a disabled component
		// or a render flag must not survive into the slot's next occupant.
		const Component defaults;
		m_uOwnerGameObjectHandle = defaults.m_uOwnerGameObjectHandle;
		m_eComponentKind = defaults.m_eComponentKind;
		m_sScriptTypeName = defaults.m_sScriptTypeName;
		m_RenderState = defaults.m_RenderState;
		m_uMeshHandle = defaults.m_uMeshHandle;
		m_uMeshFilterHandle = defaults.m_uMeshFilterHandle;
		m_DirectionalLightState = defaults.m_DirectionalLightState;
		m_bIsEnabled = defaults.m_bIsEnabled;
	}
}
