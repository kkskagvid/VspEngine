#pragma once

#include "Classes/Camera.h"
#include "Classes/Collider.h"
#include "Classes/Component.h"
#include "Classes/GameObject.h"
#include "Classes/Material.h"
#include "Classes/Mesh.h"
#include "Classes/Object.h"
#include "Classes/Rigidbody.h"
#include "Classes/Shader.h"
#include "Classes/Transform.h"
#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Scene
	// -------------------------------------------------------------------------
	// The native object storage behind every managed engine class. Managed
	// GameObjects, Transforms, Components, Shaders and Materials are reference
	// handles: they hold a NativeObjectHandle and forward every read and write to
	// the tables owned by this class.
	//
	// The scene owns one append-only table per object kind. A slot whose object
	// was released is marked free and its generation is bumped, so handles into
	// released objects stop resolving instead of addressing whichever object
	// recycles the slot. Destroying a game object also releases its transform and
	// every component attached to it.
	//
	// Game objects, transforms and components form the scene graph; meshes,
	// shaders and materials are the assets that graph draws with. They share the
	// registry because they share the handle scheme.
	//
	// Every function is a plain data operation on the tables; nothing throws
	// and nothing allocates outside the table arrays.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only template.
	class RUNTIME_API Scene
	{
	public:
		static Scene& Get();

		// Releases every object and resets the scene (engine shutdown).
		void Clear();

		// -------- Game objects --------
		// Creates a game object with its own transform and returns the game
		// object handle (0 when no slot could be acquired).
		NativeObjectHandle CreateGameObject(const VspString& sName);

		// Releases the game object, its transform and every attached
		// component. Returns false when the handle does not address a live
		// game object.
		bool DestroyGameObject(NativeObjectHandle uGameObjectHandle);

		GameObject* FindGameObject(NativeObjectHandle uGameObjectHandle);
		const GameObject* FindGameObject(NativeObjectHandle uGameObjectHandle) const;

		// -------- Transforms --------
		Transform* FindTransform(NativeObjectHandle uTransformHandle);
		const Transform* FindTransform(NativeObjectHandle uTransformHandle) const;

		// Transform handle of a game object (0 when the handle is not a live
		// game object).
		NativeObjectHandle FindGameObjectTransformHandle(NativeObjectHandle uGameObjectHandle) const;

		// -------- Components --------
		// Creates a component of the given kind and attaches it to the game
		// object. Returns the component handle (0 on failure).
		NativeObjectHandle CreateComponent(NativeObjectHandle uGameObjectHandle, ComponentKind eComponentKind);

		// Detaches and releases one component. Returns false when the handle
		// does not address a live component.
		bool DestroyComponent(NativeObjectHandle uComponentHandle);

		Component* FindComponent(NativeObjectHandle uComponentHandle);
		const Component* FindComponent(NativeObjectHandle uComponentHandle) const;

		// -------- Cameras --------
		// Creates a camera on a game object: the object's transform is where the
		// camera sits and which way it looks. Returns the camera handle (0 on
		// failure).
		NativeObjectHandle CreateCamera(NativeObjectHandle uGameObjectHandle);

		// Releases one camera. Returns false when the handle does not address a
		// live camera.
		bool DestroyCamera(NativeObjectHandle uCameraHandle);

		Camera* FindCamera(NativeObjectHandle uCameraHandle);
		const Camera* FindCamera(NativeObjectHandle uCameraHandle) const;

		// Cameras of the scene, in table order.
		uint32 GetLiveCameraCount() const;
		NativeObjectHandle GetLiveCameraHandle(uint32 uLiveCameraIndex) const;

		// -------- Physics --------
		// Creates a rigidbody on a game object: the object's transform becomes the
		// place the simulation moves. Returns the body handle (0 on failure).
		NativeObjectHandle CreateRigidbody(NativeObjectHandle uGameObjectHandle);

		// Releases one rigidbody. Returns false when the handle does not address
		// a live body.
		bool DestroyRigidbody(NativeObjectHandle uRigidbodyHandle);

		Rigidbody* FindRigidbody(NativeObjectHandle uRigidbodyHandle);
		const Rigidbody* FindRigidbody(NativeObjectHandle uRigidbodyHandle) const;

		// Creates a collider on a game object, which is the shape the physics
		// simulation tests against everything else. Returns the collider handle
		// (0 on failure).
		NativeObjectHandle CreateCollider(NativeObjectHandle uGameObjectHandle);

		// Releases one collider. Returns false when the handle does not address a
		// live collider.
		bool DestroyCollider(NativeObjectHandle uColliderHandle);

		Collider* FindCollider(NativeObjectHandle uColliderHandle);
		const Collider* FindCollider(NativeObjectHandle uColliderHandle) const;

		// Rigidbodies and colliders of the scene, in table order: what a physics
		// step walks. The index is a position in the live walk, not a slot index.
		uint32 GetLiveRigidbodyCount() const;
		NativeObjectHandle GetLiveRigidbodyHandle(uint32 uLiveRigidbodyIndex) const;
		uint32 GetLiveColliderCount() const;
		NativeObjectHandle GetLiveColliderHandle(uint32 uLiveColliderIndex) const;

		// -------- Meshes --------
		// Creates an empty mesh (no vertices, no triangles) a game or a generator
		// fills in. Returns the mesh handle (0 on failure).
		NativeObjectHandle CreateMesh(const VspString& sMeshName);

		// Releases one mesh, which makes every MeshFilter that named it report no
		// mesh. Returns false when the handle does not address a live mesh.
		bool DestroyMesh(NativeObjectHandle uMeshHandle);

		Mesh* FindMesh(NativeObjectHandle uMeshHandle);
		const Mesh* FindMesh(NativeObjectHandle uMeshHandle) const;

		// Meshes of the scene, in table order: what a tool walks. The index is a
		// position in the live walk, not a slot index.
		uint32 GetLiveMeshCount() const;
		NativeObjectHandle GetLiveMeshHandle(uint32 uLiveMeshIndex) const;

		// -------- Shaders --------
		// Creates an empty shader the ShaderLibrary fills in while it loads.
		NativeObjectHandle CreateShader(const VspString& sShaderName);

		Shader* FindShader(NativeObjectHandle uShaderHandle);
		const Shader* FindShader(NativeObjectHandle uShaderHandle) const;

		// -------- Materials --------
		// Creates a material for the given shader; its property values start out
		// as the shader's defaults.
		NativeObjectHandle CreateMaterial(NativeObjectHandle uShaderHandle);

		bool DestroyMaterial(NativeObjectHandle uMaterialHandle);

		Material* FindMaterial(NativeObjectHandle uMaterialHandle);
		const Material* FindMaterial(NativeObjectHandle uMaterialHandle) const;

		// -------- Generic object access --------
		// Serves the managed Object base class: one entry point resolves any
		// handle regardless of its kind.
		bool IsValidHandle(NativeObjectHandle uHandle) const;
		const VspString& GetObjectName(NativeObjectHandle uHandle) const;
		bool SetObjectName(NativeObjectHandle uHandle, const VspString& sName);

		// -------- Frame iteration --------
		// Renderable components of active game objects, in table order. The
		// managed render pipeline walks this list to build its draw list.
		uint32 GetRenderableComponentCount() const;
		NativeObjectHandle GetRenderableComponentHandle(uint32 uRenderableIndex) const;

		// Live game objects, in table order: what a scene serializer walks. The
		// index is a position in that walk, not a slot index, so a caller can
		// enumerate a scene without knowing about slots.
		uint32 GetLiveGameObjectCount() const;
		NativeObjectHandle GetLiveGameObjectHandle(uint32 uLiveGameObjectIndex) const;

		// Number of live objects per kind (diagnostics and tests).
		uint32 GetLiveTransformCount() const;
		uint32 GetLiveComponentCount() const;
		uint32 GetLiveShaderCount() const;
		uint32 GetLiveMaterialCount() const;

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		Scene() = default;

		// Returns the slot of a free (recycled or brand new) entry, binding the
		// object to it. Never returns nullptr: the tables grow on demand.
		template <typename ObjectType>
		ObjectType* AcquireObjectSlot(NativeObjectKind eKind, ArrayList<ObjectType>& Table, const VspString& sName);

		// Releases the object stored in the given slot (no-op when it is free).
		template <typename ObjectType>
		void ReleaseObjectSlot(ArrayList<ObjectType>& Table, uint32 uSlotIndex);

		// Resolves a handle against one table, validating kind, slot range and
		// generation.
		template <typename ObjectType>
		ObjectType* ResolveHandle(ArrayList<ObjectType>& Table, NativeObjectHandle uHandle, NativeObjectKind eKind);

		template <typename ObjectType>
		const ObjectType* ResolveHandle(const ArrayList<ObjectType>& Table, NativeObjectHandle uHandle, NativeObjectKind eKind) const;

		bool IsActiveGameObject(NativeObjectHandle uGameObjectHandle) const;

		// Releases every collider and rigidbody the given game object owns;
		// called while the object itself is being destroyed.
		void DestroyOwnedPhysicsObjects(NativeObjectHandle uGameObjectHandle);

		ArrayList<GameObject> m_GameObjects;
		ArrayList<Transform> m_Transforms;
		ArrayList<Component> m_Components;
		ArrayList<Mesh> m_Meshes;
		ArrayList<Shader> m_Shaders;
		ArrayList<Material> m_Materials;
		ArrayList<Camera> m_Cameras;
		ArrayList<Rigidbody> m_Rigidbodies;
		ArrayList<Collider> m_Colliders;

		// Returned by GetObjectName for handles that do not resolve.
		VspString m_sEmptyName;
	};
#pragma warning(pop)
}
