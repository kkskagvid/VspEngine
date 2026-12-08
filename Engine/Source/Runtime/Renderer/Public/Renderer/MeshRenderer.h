#pragma once

#include "Resource/Scene/Component.h"
#include "Resource/Scene/Object.h"
#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// MeshRenderer
	// -------------------------------------------------------------------------
	// The DRAWING side of a drawable object: the material it is drawn with, the
	// mesh it draws and the state the frame needs to draw it.
	//
	// It is a COMPONENT - an entry of the scene's one component table, with
	// ComponentKind::MeshRenderer - and it is a RENDERABLE one: the engine marks
	// it renderable when it is created, so the frame's draw list
	// (Scene::GetRenderableComponentCount / GetRenderableComponentHandle) gathers
	// it exactly like the script components the engine already draws, and a
	// pipeline reads its material from the render state the component carries.
	//
	// It draws THROUGH a MeshFilter of the same game object: the renderer holds
	// that filter's handle and answers the mesh question by asking the filter, so
	// the object's geometry has one owner and a game cannot leave the two pointing
	// at different meshes by accident. A renderer whose filter names no mesh is
	// still gathered - it simply has nothing to draw, which
	// ResolveMeshHandle() reports as the invalid handle.
	//
	// Like MeshFilter, this class is the TYPED VIEW of its component: every
	// accessor resolves the handle through the scene, so a renderer that outlives
	// its object reports itself invalid rather than reaching into freed memory.
	// An operation that cannot be carried out is logged and reported as false.
	// Nothing here throws.
	// -------------------------------------------------------------------------
	class RUNTIME_API MeshRenderer
	{
	public:
		// Attaches a MeshRenderer to the game object and returns the component
		// handle, or the invalid handle (with the reason logged) when the game
		// object is not live. A MeshFilter the object already carries is bound to
		// the new renderer, so the usual "filter first, renderer second" order
		// needs no extra call.
		static NativeObjectHandle Create(NativeObjectHandle uGameObjectHandle);

		// Detaches and releases the component. The game object, its mesh filter and
		// the material stay.
		static bool Destroy(NativeObjectHandle uMeshRendererHandle);

		// The MeshFilter attached to the given game object, or the invalid handle
		// when it has none. This is the lookup the "same game object" rule is made
		// of, and what Create uses.
		static NativeObjectHandle FindMeshFilterOfGameObject(NativeObjectHandle uGameObjectHandle);

		explicit MeshRenderer(NativeObjectHandle uMeshRendererHandle = k_nInvalidObjectHandle);

		// The component this view addresses.
		NativeObjectHandle GetHandle() const { return m_uMeshRendererHandle; }

		// True while the handle addresses a live component of this kind.
		bool IsValid() const;

		// Game object the component is attached to (the invalid handle once it was
		// detached or destroyed).
		NativeObjectHandle GetOwnerGameObjectHandle() const;

		// -------- Material --------
		// Material the object is drawn with, out of the component's render state -
		// the same value a pipeline reads for every renderable component.
		NativeObjectHandle GetMaterialHandle() const;
		bool SetMaterialHandle(NativeObjectHandle uMaterialHandle);

		// -------- Mesh --------
		// MeshFilter this renderer draws through; the invalid handle when it has
		// none.
		NativeObjectHandle GetMeshFilterHandle() const;

		// Points the renderer at a MeshFilter. The filter must be a live
		// MeshFilter of the SAME game object - a renderer and a filter on two
		// different objects would draw geometry placed by a transform the renderer
		// does not own - so a foreign filter is refused (logged) and the renderer
		// is left as it was.
		bool SetMeshFilterHandle(NativeObjectHandle uMeshFilterHandle);

		// The mesh a pipeline draws: the mesh of this renderer's filter, or the
		// invalid handle when the renderer has no filter or the filter names no
		// mesh. This is what a pipeline reads next to GetMaterialHandle().
		NativeObjectHandle ResolveMeshHandle() const;

		// -------- Render state --------
		// True while the frame gathers this renderer (its own flag AND the enable
		// state AND an active game object, which is the rule the scene applies).
		bool IsRenderable() const;
		bool SetRenderable(bool bIsRenderable);

		bool IsEnabled() const;
		bool SetEnabled(bool bIsEnabled);

	private:
		// The component behind the handle: null when the handle is invalid, was
		// released, or addresses another kind of component.
		Component* ResolveComponent() const;

		NativeObjectHandle m_uMeshRendererHandle = k_nInvalidObjectHandle;
	};
}
