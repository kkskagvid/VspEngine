#pragma once

#include "Resource/Scene/Component.h"
#include "Resource/Scene/Object.h"
#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// MeshFilter
	// -------------------------------------------------------------------------
	// The MESH side of a drawable object: the geometry the object is made of.
	//
	// It is a COMPONENT - an entry of the scene's one component table, with
	// ComponentKind::MeshFilter, attached to a game object like any other - and it
	// owns exactly one thing: the handle of the mesh it filters. The mesh itself
	// is a Mesh object of its own kind (Classes/Mesh.h), so several objects can
	// filter the same geometry without copying it, and a destroyed mesh simply
	// stops resolving here.
	//
	// This class is the TYPED VIEW of that component: it holds the component
	// handle and forwards every accessor to the scene, so a MeshFilter that
	// outlives the object it was attached to reports itself invalid instead of
	// pointing at a freed component.
	//
	// Reading through a handle that is no longer live answers with the empty value
	// (that is what IsValid is for, and what the engine's other accessors do); an
	// OPERATION that cannot be carried out - creating, destroying, naming a mesh
	// that does not exist - is logged where it is detected and reported as false.
	// Nothing here throws.
	// -------------------------------------------------------------------------
	class RUNTIME_API MeshFilter
	{
	public:
		// Attaches a MeshFilter to the game object and returns the component handle,
		// or the invalid handle (with the reason logged) when the game object is not
		// live.
		static NativeObjectHandle Create(NativeObjectHandle uGameObjectHandle);

		// Detaches and releases the component. The game object and the MESH stay:
		// the mesh is an object of its own that other filters may name too.
		static bool Destroy(NativeObjectHandle uMeshFilterHandle);

		explicit MeshFilter(NativeObjectHandle uMeshFilterHandle = k_nInvalidObjectHandle);

		// The component this view addresses.
		NativeObjectHandle GetHandle() const { return m_uMeshFilterHandle; }

		// True while the handle addresses a live component of this kind.
		bool IsValid() const;

		// Game object the component is attached to (the invalid handle once it was
		// detached or destroyed).
		NativeObjectHandle GetOwnerGameObjectHandle() const;

		// The mesh the object is made of; the invalid handle when it names none.
		NativeObjectHandle GetMeshHandle() const;

		// Names the mesh to filter. The invalid handle clears the filter; any other
		// handle must be a live mesh, so a filter can never name geometry that
		// cannot be drawn. Returns false - leaving the filter as it was - when the
		// component is gone or the mesh does not exist.
		bool SetMeshHandle(NativeObjectHandle uMeshHandle);

		// Whether the component takes part in updates and rendering.
		bool IsEnabled() const;
		bool SetEnabled(bool bIsEnabled);

	private:
		// The component behind the handle: null when the handle is invalid, was
		// released, or addresses another kind of component. Silent on purpose -
		// IsValid() asks the same question and is not an error.
		Component* ResolveComponent() const;

		NativeObjectHandle m_uMeshFilterHandle = k_nInvalidObjectHandle;
	};
}
