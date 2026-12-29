#pragma once

#include "Resource/Scene/Camera.h"
#include "Resource/Scene/Collider.h"
#include "Resource/Scene/Component.h"
#include "Resource/Scene/GameObject.h"
#include "Resource/Scene/Material.h"
#include "Resource/Scene/Mesh.h"
#include "Resource/Scene/Object.h"
#include "Resource/Scene/Rigidbody.h"
#include "Resource/Scene/Shader.h"
#include "Resource/Scene/Transform.h"
#include "Core/Core.h"
#include "Core/String/String.h"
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
		NativeObjectHandle CreateGameObject(const String& sName);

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

		// -------- Directional lights --------
		// Creates a directional light component on a game object: the object's
		// rotation AIMS the light (its forward is the direction every ray travels)
		// until the light stops following its object. Returns the component handle
		// (0 on failure).
		//
		// The FIRST light of an empty selection becomes the scene's main light, so a
		// scene that has a light IS lit without anybody having to select one.
		NativeObjectHandle CreateDirectionalLight(NativeObjectHandle uGameObjectHandle);

		// Releases one directional light (which is one component). Returns false when
		// the handle is not a live light.
		bool DestroyDirectionalLight(NativeObjectHandle uDirectionalLightHandle);

		// A component handle resolved AS a light, or nullptr when it is not one.
		Component* FindDirectionalLight(NativeObjectHandle uDirectionalLightHandle);
		const Component* FindDirectionalLight(NativeObjectHandle uDirectionalLightHandle) const;

		// Lights of the scene that take part in a frame: the light components of
		// ENABLED components on ACTIVE game objects, in table order. The index is a
		// position in the live walk, not a slot index.
		uint32 GetLiveDirectionalLightCount() const;
		NativeObjectHandle GetLiveDirectionalLightHandle(uint32 uLiveLightIndex) const;

		// The ONE main directional light of the scene, or 0 while it has none.
		// Selecting a light clears the selection on the previous one: a scene has one
		// sun, and a frame is lit by that one.
		NativeObjectHandle GetMainDirectionalLightHandle() const { return m_uMainDirectionalLightHandle; }
		bool SetMainDirectionalLight(NativeObjectHandle uDirectionalLightHandle);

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

		// The ONE main camera of the scene, or 0 while none was selected: it is the
		// camera a render of the scene is drawn through, and "no main camera" is a
		// frame nobody looks at. Selecting a camera clears the previous selection.
		NativeObjectHandle GetMainCameraHandle() const { return m_uMainCameraHandle; }
		bool SetMainCamera(NativeObjectHandle uCameraHandle);

		// -------- Physics --------
		// Creates a rigidbody on a game object: the object's transform becomes the
		// place the simulation moves. Returns the body handle (0 on failure).
		NativeObjectHandle CreateRigidbody(NativeObjectHandle uGameObjectHandle, const BodySettings& settings);

		// Releases one rigidbody. Returns false when the handle does not address
		// a live body.
		bool DestroyRigidbody(NativeObjectHandle uRigidbodyHandle);

		Rigidbody* FindRigidbody(NativeObjectHandle uRigidbodyHandle);
		const Rigidbody* FindRigidbody(NativeObjectHandle uRigidbodyHandle) const;

		// Creates a collider on a game object, which is the shape the physics
		// simulation tests against everything else. Returns the collider handle
		// (0 on failure).
		NativeObjectHandle CreateCollider(NativeObjectHandle uGameObjectHandle, const ColliderSettings& settings);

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
		NativeObjectHandle CreateMesh(const String& sMeshName);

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
		NativeObjectHandle CreateShader(const String& sShaderName);

		// Releases one shader: its modules, metadata and name are dropped before
		// the slot is freed, so a recycled slot cannot inherit them. Returns false
		// when the handle does not address a live shader (a double destroy, or a
		// handle that already went stale, is answered rather than crashed on).
		bool DestroyShader(NativeObjectHandle uShaderHandle);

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
		const String& GetObjectName(NativeObjectHandle uHandle) const;
		bool SetObjectName(NativeObjectHandle uHandle, const String& sName);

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
		ObjectType* AcquireObjectSlot(NativeObjectKind eKind, ArrayList<ObjectType>& Table, const String& sName);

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

		// True when the component is a light that takes part in a frame: a live,
		// enabled directional light on an active game object.
		bool IsLiveDirectionalLight(const Component& component) const;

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

		// The scene's own selections. Destroying the object a selection points at
		// clears it, so a stale handle is never the scene's answer.
		NativeObjectHandle m_uMainCameraHandle = k_nInvalidObjectHandle;
		NativeObjectHandle m_uMainDirectionalLightHandle = k_nInvalidObjectHandle;

		// Returned by GetObjectName for handles that do not resolve.
		String m_sEmptyName;
	};
#pragma warning(pop)
}
