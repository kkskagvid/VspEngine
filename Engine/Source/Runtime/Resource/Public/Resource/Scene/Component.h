#pragma once

#include "Resource/Scene/DirectionalLight.h"
#include "Resource/Scene/Object.h"
#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// What kind of behaviour a component carries. The scene stores every
	// component in one table and uses the kind to decide which systems pick it
	// up.
	enum class ComponentKind : uint32
	{
		None = 0,
		Script = 1,             // Backs one managed VspEngine.ScriptBehaviour instance.
		MeshFilter = 2,         // Holds the mesh the object's renderer draws (Classes/MeshFilter.h).
		MeshRenderer = 3,       // Draws the mesh its MeshFilter names (Classes/MeshRenderer.h).
		DirectionalLight = 4,   // Lights the whole scene with parallel rays (Classes/DirectionalLight.h).
	};

	// -------------------------------------------------------------------------
	// ComponentRenderState
	// -------------------------------------------------------------------------
	// The per-object state a render pipeline reads when it builds a frame. It
	// lives on the component because the component is what a pipeline draws.
	//
	// The engine keeps only what every pipeline needs: whether the component
	// takes part in the frame and which material it draws with. How a game's
	// shader turns that material into pixels is the game's business - anything
	// else a pipeline reads is a property of the material.
	// -------------------------------------------------------------------------
	struct ComponentRenderState
	{
		bool bIsRenderable = false;                                    // True when a pipeline should draw this component.
		NativeObjectHandle uMaterialHandle = k_nInvalidObjectHandle;   // Material the component draws with.
	};

	// -------------------------------------------------------------------------
	// Component
	// -------------------------------------------------------------------------
	// Native storage of one component attached to a game object. Managed code
	// reaches it through a component reference handle (VspEngine.Component and
	// its derived classes own nothing but that handle).
	// -------------------------------------------------------------------------
	class RUNTIME_API Component : public NativeObject
	{
	public:
		ComponentKind GetComponentKind() const { return m_eComponentKind; }
		void SetComponentKind(ComponentKind eComponentKind) { m_eComponentKind = eComponentKind; }

		// The game object this component is attached to.
		NativeObjectHandle GetOwnerGameObjectHandle() const { return m_uOwnerGameObjectHandle; }
		void SetOwnerGameObjectHandle(NativeObjectHandle uGameObjectHandle) { m_uOwnerGameObjectHandle = uGameObjectHandle; }

		// Type name of the managed script behind a Script component.
		const String& GetScriptTypeName() const { return m_sScriptTypeName; }
		void SetScriptTypeName(const String& sScriptTypeName) { m_sScriptTypeName = sScriptTypeName; }

		// -------- Enable state --------
		bool IsEnabled() const { return m_bIsEnabled; }
		void SetEnabled(bool bIsEnabled) { m_bIsEnabled = bIsEnabled; }

		// -------- Render state --------
		const ComponentRenderState& GetRenderState() const { return m_RenderState; }
		ComponentRenderState& GetMutableRenderState() { return m_RenderState; }

		// -------- Mesh payload --------
		// A MeshFilter component stores the mesh it filters; a MeshRenderer
		// component stores the mesh filter of the same game object it draws
		// through. Both are HANDLES rather than pointers, so a destroyed mesh (or
		// filter) simply stops resolving for whichever component pointed at it, and
		// the two kinds share the one component table every other component uses.
		NativeObjectHandle GetMeshHandle() const { return m_uMeshHandle; }
		void SetMeshHandle(NativeObjectHandle uMeshHandle) { m_uMeshHandle = uMeshHandle; }

		NativeObjectHandle GetMeshFilterHandle() const { return m_uMeshFilterHandle; }
		void SetMeshFilterHandle(NativeObjectHandle uMeshFilterHandle) { m_uMeshFilterHandle = uMeshFilterHandle; }

		// -------- Directional-light payload --------
		// The direction, the colour and the intensity of a light component. It is
		// stored beside the mesh payload for the same reason the mesh is: the
		// component is what a system reads, so one component table serves every
		// kind and a light needs no table of its own.
		const DirectionalLightState& GetDirectionalLightState() const { return m_DirectionalLightState; }
		DirectionalLightState& GetMutableDirectionalLightState() { return m_DirectionalLightState; }

		// Clears every reference the scene owns on this component's behalf.
		void ResetSceneLinks();

		// Puts every PAYLOAD field back to the value the constructor gives it,
		// including the enabled flag (which ResetSceneLinks deliberately leaves
		// alone), so a recycled slot starts as a brand-new component; the slot
		// generation is kept (see NativeObject).
		void Reset();

	private:
		NativeObjectHandle m_uOwnerGameObjectHandle = k_nInvalidObjectHandle;
		ComponentKind m_eComponentKind = ComponentKind::None;
		String m_sScriptTypeName;
		ComponentRenderState m_RenderState;

		// Mesh the component names: the filtered mesh for a MeshFilter, the mesh
		// filter for a MeshRenderer (see the accessors above).
		NativeObjectHandle m_uMeshHandle = k_nInvalidObjectHandle;
		NativeObjectHandle m_uMeshFilterHandle = k_nInvalidObjectHandle;

		// What a DirectionalLight component is: the payload of the light it lights
		// the scene with (see Classes/DirectionalLight.h). It is empty for every
		// other component kind.
		DirectionalLightState m_DirectionalLightState;

		bool m_bIsEnabled = true;
	};
}
