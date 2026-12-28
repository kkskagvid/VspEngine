using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

using VspEngine.Assets;
using VspEngine.Rendering;

namespace VspEngine
{
	/// <summary>
	/// THE BACKEND every scene file is written and read through.
	///
	/// The engine captures and restores a scene itself (<see cref="SceneSerializer"/>),
	/// and this interface is the seam the ENCODING crosses: the codec published
	/// through <see cref="SceneAssetCodecs"/> turns a <see cref="SceneRecord"/> into
	/// the scene document text and back, and <c>SaveScene</c>/<c>TryLoadScene</c> use
	/// it without knowing what the document is written in.
	///
	/// The scene WALK and the RESTORE logic stay in the engine; only the encoding
	/// crosses this seam, so a second format cannot grow a second walk.
	/// </summary>
	public interface ISceneAssetCodec
	{
		/// <summary>Renders a captured scene as the file's text.</summary>
		bool TryWrite(SceneRecord record, out string documentText, out string errorText);

		/// <summary>Reads a captured scene back out of the file's text.</summary>
		bool TryRead(string documentText, out SceneRecord record, out string errorText);
	}

	/// <summary>
	/// The .assets codec every scene is written and read through.
	///
	/// THE BUILT-IN CODEC IS THE DEFAULT, and that is the point: the scene document
	/// is the ENGINE's format, not an editor feature. A game has no editor to
	/// register a codec first, and a game that loads the scene the editor saved is
	/// the ordinary case, so asking for the codec must answer with the codec the
	/// engine ships (<see cref="SceneAssetCodec"/>) when nothing else was set.
	///
	/// The seam stays open: the editor publishes its own instance when it starts,
	/// and a tool may publish a codec of its own. Setting null restores the default,
	/// which is what a test that wants to prove the engine alone can load a scene
	/// does.
	/// </summary>
	public static class SceneAssetCodecs
	{
		private static ISceneAssetCodec? current;

		/// <summary>The codec scenes are encoded through; it is never null.</summary>
		public static ISceneAssetCodec? Current
		{
			get => current ??= new SceneAssetCodec();
			set => current = value;
		}
	}

	/// <summary>
	/// One object's coordinates, in both spaces a transform lives in.
	///
	/// LOCAL is where the object sits relative to its parent - the values a scene
	/// file stores and a loader restores.
	/// WORLD is where the object ends up once the whole parent chain has been
	/// applied - the values a renderer and a camera read.
	/// </summary>
	public readonly struct TransformRecord
	{
		/// <summary>Position relative to the parent.</summary>
		public readonly Vector3 LocalPosition;

		/// <summary>Euler rotation relative to the parent, in degrees.</summary>
		public readonly Vector3 LocalEulerAngles;

		/// <summary>Scale relative to the parent.</summary>
		public readonly Vector3 LocalScale;

		/// <summary>Position in the scene.</summary>
		public readonly Vector3 WorldPosition;

		/// <summary>Euler rotation in the scene, in degrees.</summary>
		public readonly Vector3 WorldEulerAngles;

		/// <summary>Scale in the scene, with every parent's scale folded in.</summary>
		public readonly Vector3 WorldScale;

		/// <summary>Takes a point from local space into the scene.</summary>
		public readonly Matrix4x4 LocalToWorld;

		public TransformRecord(
			Vector3 localPosition, Vector3 localEulerAngles, Vector3 localScale,
			Vector3 worldPosition, Vector3 worldEulerAngles, Vector3 worldScale,
			Matrix4x4 localToWorld)
		{
			LocalPosition = localPosition;
			LocalEulerAngles = localEulerAngles;
			LocalScale = localScale;
			WorldPosition = worldPosition;
			WorldEulerAngles = worldEulerAngles;
			WorldScale = worldScale;
			LocalToWorld = localToWorld;
		}

		/// <summary>Reads both spaces off a live transform.</summary>
		public static TransformRecord FromTransform(Transform transform)
		{
			return new TransformRecord(
				transform.LocalPosition, transform.LocalEulerAngles, transform.LocalScale,
				transform.Position, transform.EulerAngles, transform.LossyScale,
				transform.LocalToWorldMatrix);
		}
	}

	/// <summary>
	/// ONE COMPONENT OF A SERIALIZED OBJECT: what it is, and - for the components a
	/// scene has to be able to rebuild - what it holds.
	///
	/// EVERY KIND THE ENGINE'S OBJECT MODEL HAS A RECORD HERE, because a scene that
	/// saved only transforms would lose the light that lights it, the body that moves
	/// it and the shape other bodies collide with. The record type is the component's
	/// kind (a string, so a document may name a kind this build does not know), and
	/// the members below are that kind's payload.
	///
	/// WHY THE GEOMETRY IS INLINE. A mesh filter is recorded with the mesh's OWN
	/// vertices, normals, texture coordinates and triangles rather than with a path
	/// to a mesh asset, because a project's asset files are metadata documents today
	/// (a mesh container may hold no geometry at all) and a scene that
	/// referenced one could not be restored into anything drawable. Carrying the
	/// geometry is what makes a saved scene SELF-CONTAINED; an asset reference
	/// replaces it once the importer stores geometry, and this record keeps its shape
	/// when it does.
	///
	/// A record that carries no geometry is still a component: a filter that names no
	/// mesh is a filter, and a scene says so rather than dropping it.
	///
	/// THE SCRIPT KIND IS RECOGNISED BUT NOT CAPTURED. The native scene stores the
	/// managed type name of a script component, but the managed ABI exposes no
	/// component walk and no script-type getter, and a managed script instance has no
	/// serialized-field model yet; so this build can READ a Script record (a newer
	/// tool's document) and says so instead of inventing fields. A user field model
	/// extends this record without changing the file shape.
	/// </summary>
	public sealed class SceneComponentRecord
	{
		/// <summary>A mesh filter, and the geometry it draws.</summary>
		public const string MeshFilterType = "MeshFilter";

		/// <summary>The renderer that puts an object in the frame's draw list.</summary>
		public const string MeshRendererType = "MeshRenderer";

		/// <summary>A camera, and the lens it looks through.</summary>
		public const string CameraType = "Camera";

		/// <summary>A directional light: the sun of the scene.</summary>
		public const string DirectionalLightType = "DirectionalLight";

		/// <summary>A rigidbody: what makes the simulation move the object.</summary>
		public const string RigidbodyType = "Rigidbody";

		/// <summary>A box-shaped collider, and its half extents.</summary>
		public const string BoxColliderType = "BoxCollider";

		/// <summary>A ball-shaped collider, and its radius.</summary>
		public const string SphereColliderType = "SphereCollider";

		/// <summary>A triangle-soup collider; its geometry is not readable from managed code.</summary>
		public const string MeshColliderType = "MeshCollider";

		/// <summary>A managed script component; a document may name one, this build cannot rebuild it.</summary>
		public const string ScriptType = "Script";

		public string ComponentType { get; set; } = string.Empty;

		/// <summary>
		/// Whether the component is enabled, for the kinds that HAVE an enable state
		/// (<see cref="Component.Enabled"/>: a mesh filter, a renderer, a light). A
		/// disabled renderer or light is part of the scene's intent, so the file says
		/// it rather than leaving it to the constructed default. A camera, a rigidbody
		/// and a collider are not components with an enable state and ignore it.
		/// </summary>
		public bool Enabled { get; set; } = true;

		// -------- MeshFilter --------

		/// <summary>Name the rebuilt mesh is given (a mesh has no other identity here).</summary>
		public string MeshName { get; set; } = string.Empty;

		public Vector3[] MeshVertices { get; set; } = System.Array.Empty<Vector3>();
		public Vector3[] MeshNormals { get; set; } = System.Array.Empty<Vector3>();
		public Vector2[] MeshUv { get; set; } = System.Array.Empty<Vector2>();
		public uint[] MeshTriangles { get; set; } = System.Array.Empty<uint>();

		// -------- MeshRenderer --------

		/// <summary>Whether the frame gathers the renderer (the engine sets it on creation).</summary>
		public bool RendererIsRenderable { get; set; } = true;

		/// <summary>
		/// The material the renderer draws with: the shader it names and the values
		/// it overrides. Null while the object has no material.
		/// </summary>
		public SceneMaterialRecord? Material { get; set; }

		// -------- Camera --------

		public float CameraFieldOfView { get; set; } = 60.0f;
		public float CameraNearClipPlane { get; set; } = 0.1f;
		public float CameraFarClipPlane { get; set; } = 1000.0f;

		// -------- DirectionalLight --------
		// The direction is the stored one; while UseTransformRotation is true the
		// owner's rotation AIMS the light and this value is what the light falls back
		// to, so a round trip has to keep both.

		public Vector3 LightDirection { get; set; } = new Vector3(0.0f, -1.0f, 0.0f);
		public bool LightUseTransformRotation { get; set; } = true;
		public Vector3 LightColor { get; set; } = Vector3.One;
		public float LightIntensity { get; set; } = 1.0f;
		public bool LightIsMain { get; set; }

		// -------- Rigidbody --------
		// The body's CONFIGURATION, which is what a scene is made of. The velocity
		// the body happens to have when the file is written is simulation state, not
		// scene data, so it is deliberately not stored: a scene loads at rest, and a
		// script that wants motion sets it after the load.

		public float BodyMass { get; set; } = 1.0f;
		public bool BodyIsKinematic { get; set; }
		public bool BodyUseGravity { get; set; } = true;
		public float BodyGravityScale { get; set; } = 1.0f;
		public bool BodyFreezeRotation { get; set; }
		public float BodyLinearDrag { get; set; }
		public float BodyAngularDrag { get; set; } = 0.05f;

		// -------- Colliders --------
		// One record per collider; an object may carry several. The shape is the
		// record type, so a document names BoxCollider, SphereCollider or
		// MeshCollider, and the placement and surface are shared by all three.

		public Vector3 ColliderCenter { get; set; } = Vector3.Zero;
		public float ColliderRestitution { get; set; }
		public float ColliderFriction { get; set; } = 0.5f;

		/// <summary>Half the box's size along each local axis (a <see cref="BoxColliderType"/> record).</summary>
		public Vector3 BoxHalfExtents { get; set; } = new Vector3(0.5f, 0.5f, 0.5f);

		/// <summary>The ball's radius, in the object's own units (a <see cref="SphereColliderType"/> record).</summary>
		public float SphereRadius { get; set; } = 0.5f;

		/// <summary>
		/// The mesh collider's vertex and triangle counts, INFORMATIONAL ONLY: managed
		/// code can read the counts but not the positions or indices, so a restored
		/// mesh collider is created empty and the document still says what the shape
		/// was.
		/// </summary>
		public int MeshColliderVertexCount { get; set; }
		public int MeshColliderTriangleCount { get; set; }

		// -------- Script --------

		/// <summary>The managed type name of a script component, as a document wrote it.</summary>
		public string ScriptTypeName { get; set; } = string.Empty;
	}

	/// <summary>One value a material overrides on its shader.</summary>
	public sealed class SceneMaterialPropertyRecord
	{
		/// <summary>The shader property's name, which is what a material addresses it by.</summary>
		public string Name { get; set; } = string.Empty;

		/// <summary>True for a Vector/Color property, false for a Float.</summary>
		public bool IsVector { get; set; }

		/// <summary>The value of a float property.</summary>
		public float FloatValue { get; set; }

		/// <summary>The value of a vector or color property.</summary>
		public Vector4 VectorValue { get; set; }
	}

	/// <summary>
	/// THE MATERIAL a renderer draws with: the shader it names and the values it
	/// overrides on it.
	///
	/// The shader is carried as its NAME, which is the reference a run resolves a
	/// shader by (<see cref="Shader.Load"/>): a shader is a compiled asset of the run
	/// directory, not a scene object, so a scene can only name it. The values are
	/// carried inline because a material's overrides are scene data - two objects can
	/// share one shader and be drawn differently.
	///
	/// Texture properties are not carried: the managed material ABI has no texture
	/// binding, so there is no value to read or write yet. That is a limit of the
	/// model, not of the document - the record grows when the binding does.
	/// </summary>
	public sealed class SceneMaterialRecord
	{
		/// <summary>Name of the shader the material draws with.</summary>
		public string ShaderName { get; set; } = string.Empty;

		/// <summary>The material's property overrides, in the shader's property order.</summary>
		public List<SceneMaterialPropertyRecord> Properties { get; } = new List<SceneMaterialPropertyRecord>();

		/// <summary>The shader keywords the material turns on (they select a variant).</summary>
		public List<string> Keywords { get; } = new List<string>();
	}

	/// <summary>One object of a serialized scene.</summary>
	public sealed class SceneObjectRecord
	{
		public string Name { get; set; } = string.Empty;
		public bool ActiveSelf { get; set; } = true;
		public int Layer { get; set; }

		/// <summary>The components the object carries, in the order they are restored.</summary>
		public List<SceneComponentRecord> Components { get; } = new List<SceneComponentRecord>();

		/// <summary>
		/// Index of the object's PARENT in <see cref="SceneRecord.Objects"/>, or -1 for
		/// a scene root. It is the only parent link a FILE can carry: a handle means
		/// nothing in another run, and the file's own record order is what a reader
		/// has to place a parent by.
		/// </summary>
		public int ParentRecordIndex { get; set; } = -1;

		/// <summary>
		/// Handle of the LIVE object this record was captured from, or 0 for a
		/// record that came out of a file. It is runtime-only - a handle means
		/// nothing in another run - so it is captured and used by an editor but
		/// never written to a scene file.
		/// </summary>
		public uint GameObjectHandle { get; set; }

		/// <summary>
		/// Handle of the object's parent, or 0 for a scene root. It is the LIVE link a
		/// capture carries, and it means nothing outside the run that made it - which
		/// is why a file records <see cref="ParentRecordIndex"/> instead.
		/// </summary>
		public uint ParentGameObjectHandle { get; set; }

		/// <summary>The coordinates the object is stored with, in both spaces.</summary>
		public TransformRecord Transform { get; set; }
	}

	/// <summary>
	/// A whole scene, as it was when it was recorded.
	///
	/// THE VERSION IS THE SCENE DOCUMENT'S OWN, separate from the .assets
	/// container's version (<see cref="AssetDocument.CurrentVersion"/>): the
	/// container is a generic envelope and the scene inside it is the document that
	/// grows component kinds. Version 2 is the first version that describes every
	/// component kind the engine has (lights, bodies, colliders, materials) and one
	/// parent link; a version 1 document still loads, because it had no data the
	/// newer reader lost.
	/// </summary>
	public sealed class SceneRecord
	{
		/// <summary>The scene document version this build writes and reads.</summary>
		public const int CurrentVersion = 2;

		/// <summary>The version of the old, run-local-handle JSON scene format, readable one way.</summary>
		public const int LegacyJsonVersion = 1;

		public int Version { get; set; } = CurrentVersion;

		public List<SceneObjectRecord> Objects { get; } = new List<SceneObjectRecord>();

		/// <summary>
		/// True when the record came out of the old JSON format through
		/// <see cref="SceneSerializer.TryImportLegacyJsonScene"/>. The JSON document
		/// carried a RUN-LOCAL parent handle and no components, so such a record has
		/// flat hierarchy and no components; the flag is what lets a caller know the
		/// difference between "the scene had none" and "the format could not say".
		/// </summary>
		public bool ImportedFromLegacyJson { get; set; }
	}

	/// <summary>
	/// THE ONE SCENE DOCUMENT: capture, write, read, restore.
	///
	/// THE .assets DOCUMENT IS THE AUTHORITATIVE FORMAT. Every public entry point
	/// below (SaveScene, TryLoadScene, SerializeScene, TryParseScene) speaks the
	/// document <see cref="SceneAssetCodec"/> encodes; the old JSON writer that
	/// carried a run-local parent handle and no components is GONE, and the JSON
	/// reader survives only as <see cref="TryImportLegacyJsonScene"/>, a one-way
	/// importer for a file written before this format existed.
	///
	/// A scene document stores the LOCAL coordinates - that is what a transform is
	/// defined by - and records the WORLD coordinates next to them, so a file
	/// says both where an object sits relative to its parent and where that put
	/// it in the scene, which is what a tool or a diff needs to read.
	///
	/// Only the local values are restored: a world position is derived, so
	/// writing it back would fight the parent chain that produces it.
	///
	/// THE HIERARCHY HAS ONE LINK, AND IT IS A RECORD INDEX. A scene object's
	/// parent is the POSITION of the parent in the document's object list
	/// (<see cref="SceneObjectRecord.ParentRecordIndex"/>); a live handle is captured
	/// beside it for the editor's own views and is never written, because a handle
	/// means nothing in another run.
	/// </summary>
	public static class SceneSerializer
	{
		/// <summary>Records the live scene, every component kind included.</summary>
		public static SceneRecord CaptureScene() => CaptureScene(true);

		/// <summary>Live hierarchy metadata for tools. Omits geometry and material payloads and must never be used for saving.</summary>
		public static SceneRecord CaptureHierarchy() => CaptureScene(false);

		private static SceneRecord CaptureScene(bool bIncludeAssets)
		{
			SceneRecord record = new SceneRecord();

			// WHAT THE SCENE IS MADE OF, collected once for the whole walk: the
			// renderables the frame gathers, the cameras a view looks through, the
			// lights that light it, the bodies that move objects and the colliders
			// that make them solid are all read from the ENGINE, never guessed from a
			// name. Script components are NOT here: the managed ABI has no component
			// walk, so there is no way to ask the scene for one (see the record model).
			Dictionary<uint, uint> renderableByOwner = CollectRenderablesByOwner();
			Dictionary<uint, Camera> cameraByOwner = CollectCamerasByOwner();
			Dictionary<uint, DirectionalLight> lightByOwner = CollectLightsByOwner();
			Dictionary<uint, Rigidbody> bodyByOwner = CollectRigidbodiesByOwner();
			Dictionary<uint, List<Collider>> collidersByOwner = CollectCollidersByOwner();

			// The record index of every object captured, which is what a parent link
			// becomes: a handle means nothing in another run.
			Dictionary<uint, int> recordIndexByHandle = new Dictionary<uint, int>();

			uint gameObjectCount = SceneImpl.VspScene_GetLiveGameObjectCount();
			for (uint gameObjectIndex = 0; gameObjectIndex < gameObjectCount; ++gameObjectIndex)
			{
				uint gameObjectHandle = SceneImpl.VspScene_GetGameObjectHandle(gameObjectIndex);
				if (gameObjectHandle == 0)
				{
					continue;
				}

				GameObject gameObject = new GameObject(gameObjectHandle);
				Transform? transform = gameObject.HasValidTransform
					? new Transform(SceneImpl.VspGameObject_GetTransform(gameObjectHandle))
					: null;

				SceneObjectRecord objectRecord = new SceneObjectRecord
				{
					Name = gameObject.Name,
					ActiveSelf = gameObject.ActiveSelf,
					Layer = gameObject.Layer,
					GameObjectHandle = gameObjectHandle,
					ParentGameObjectHandle = gameObject.Parent?.NativeHandle ?? 0,
				};

				if (transform != null)
				{
					objectRecord.Transform = TransformRecord.FromTransform(transform);
				}

				// A renderer is why the object is in the frame's draw list, and a filter
				// is what holds the geometry it draws; a camera is what a view looks
				// through; a light is what lights the frame; a body is what the
				// simulation moves and a collider is what it collides with. They are
				// the components a scene has to carry back.
				if (renderableByOwner.TryGetValue(gameObjectHandle, out uint renderableHandle))
				{
					CaptureMeshComponents(gameObject, renderableHandle, objectRecord, bIncludeAssets);
				}

				if (cameraByOwner.TryGetValue(gameObjectHandle, out Camera? camera))
				{
					objectRecord.Components.Add(CaptureCameraComponent(camera));
				}

				if (lightByOwner.TryGetValue(gameObjectHandle, out DirectionalLight? light))
				{
					objectRecord.Components.Add(CaptureLightComponent(light));
				}

				if (bodyByOwner.TryGetValue(gameObjectHandle, out Rigidbody? body))
				{
					objectRecord.Components.Add(CaptureRigidbodyComponent(body));
				}

				// An object may carry SEVERAL colliders, so they are appended in the
				// scene's own collider order and every one becomes its own record.
				if (collidersByOwner.TryGetValue(gameObjectHandle, out List<Collider>? colliders))
				{
					foreach (Collider collider in colliders)
					{
						objectRecord.Components.Add(CaptureColliderComponent(collider));
					}
				}

				record.Objects.Add(objectRecord);
				recordIndexByHandle[gameObjectHandle] = record.Objects.Count - 1;
			}

			// THE PARENT LINKS, as record indices. A capture knows the handle AND the
			// index; a file can only carry the index, so the capture writes the index it
			// would have to read back.
			foreach (SceneObjectRecord objectRecord in record.Objects)
			{
				if (objectRecord.ParentGameObjectHandle != 0 &&
					recordIndexByHandle.TryGetValue(objectRecord.ParentGameObjectHandle, out int parentRecordIndex))
				{
					objectRecord.ParentRecordIndex = parentRecordIndex;
				}
			}

			return record;
		}

		/// <summary>
		/// The renderable component of every object that has one, by the object's
		/// handle. The engine's own renderable list is the source: a component the
		/// frame gathers is a component a scene has to record.
		/// </summary>
		private static Dictionary<uint, uint> CollectRenderablesByOwner()
		{
			Dictionary<uint, uint> renderableByOwner = new Dictionary<uint, uint>();

			uint renderableCount = SceneImpl.VspComponent_GetRenderableCount();
			for (uint renderableIndex = 0; renderableIndex < renderableCount; ++renderableIndex)
			{
				uint componentHandle = SceneImpl.VspComponent_GetRenderableHandle(renderableIndex);
				if (componentHandle == 0)
				{
					continue;
				}

				uint ownerHandle = SceneImpl.VspComponent_GetOwnerGameObject(componentHandle);
				if (ownerHandle != 0)
				{
					renderableByOwner[ownerHandle] = componentHandle;
				}
			}

			return renderableByOwner;
		}

		/// <summary>The camera of every object that has one, by the object's handle.</summary>
		private static Dictionary<uint, Camera> CollectCamerasByOwner()
		{
			Dictionary<uint, Camera> cameraByOwner = new Dictionary<uint, Camera>();

			Camera[] cameras = Camera.All();
			for (int cameraIndex = 0; cameraIndex < cameras.Length; ++cameraIndex)
			{
				Camera camera = cameras[cameraIndex];
				GameObject? owner = camera.OwnerGameObject;
				if (owner != null && owner.NativeHandle != 0)
				{
					cameraByOwner[owner.NativeHandle] = camera;
				}
			}

			return cameraByOwner;
		}

		/// <summary>The directional light of every object that has one, by the object's handle.</summary>
		private static Dictionary<uint, DirectionalLight> CollectLightsByOwner()
		{
			Dictionary<uint, DirectionalLight> lightByOwner = new Dictionary<uint, DirectionalLight>();

			DirectionalLight[] lights = DirectionalLight.All();
			for (int lightIndex = 0; lightIndex < lights.Length; ++lightIndex)
			{
				DirectionalLight light = lights[lightIndex];
				GameObject owner = light.GameObject;
				if (owner.NativeHandle != 0)
				{
					lightByOwner[owner.NativeHandle] = light;
				}
			}

			return lightByOwner;
		}

		/// <summary>The rigidbody of every object that has one, by the object's handle.</summary>
		private static Dictionary<uint, Rigidbody> CollectRigidbodiesByOwner()
		{
			Dictionary<uint, Rigidbody> bodyByOwner = new Dictionary<uint, Rigidbody>();

			Rigidbody[] bodies = Rigidbody.All();
			for (int bodyIndex = 0; bodyIndex < bodies.Length; ++bodyIndex)
			{
				Rigidbody body = bodies[bodyIndex];
				GameObject? owner = body.OwnerGameObject;
				if (owner != null && owner.NativeHandle != 0)
				{
					bodyByOwner[owner.NativeHandle] = body;
				}
			}

			return bodyByOwner;
		}

		/// <summary>
		/// Every collider of every object, by the object's handle: an object may carry
		/// several, so the collection is a list per owner, in the scene's collider order.
		/// </summary>
		private static Dictionary<uint, List<Collider>> CollectCollidersByOwner()
		{
			Dictionary<uint, List<Collider>> collidersByOwner = new Dictionary<uint, List<Collider>>();

			Collider[] colliders = Collider.All();
			for (int colliderIndex = 0; colliderIndex < colliders.Length; ++colliderIndex)
			{
				Collider collider = colliders[colliderIndex];
				GameObject? owner = collider.OwnerGameObject;
				if (owner == null || owner.NativeHandle == 0)
				{
					continue;
				}

				if (!collidersByOwner.TryGetValue(owner.NativeHandle, out List<Collider>? ownerColliders))
				{
					ownerColliders = new List<Collider>(1);
					collidersByOwner.Add(owner.NativeHandle, ownerColliders);
				}
				ownerColliders.Add(collider);
			}

			return collidersByOwner;
		}

		/// <summary>
		/// Records an object's mesh sides: the filter it draws through (with the
		/// geometry that filter holds) and the renderer the frame gathers (with the
		/// material it draws).
		/// </summary>
		private static void CaptureMeshComponents(
			GameObject gameObject,
			uint renderableHandle,
			SceneObjectRecord objectRecord,
			bool bIncludeAssets)
		{
			// The renderable HANDLE comes from the engine's draw list; its material is
			// read through the renderer facade, which is where a pipeline reads it too.
			MeshRenderer renderer = new MeshRenderer(renderableHandle);
			SceneComponentRecord rendererRecord = new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.MeshRendererType,
				Enabled = renderer.Enabled,
				RendererIsRenderable = renderer.IsRenderable,
				Material = bIncludeAssets ? CaptureMaterial(renderer.Material) : null,
			};

			MeshFilter? meshFilter = MeshRenderer.FindMeshFilter(gameObject);
			if (meshFilter == null || !meshFilter.IsValid)
			{
				// A renderable with no filter draws nothing. It is recorded anyway, so a
				// scene says what the object HAD instead of quietly dropping it.
				objectRecord.Components.Add(rendererRecord);
				return;
			}

			SceneComponentRecord filterRecord = new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.MeshFilterType,
				Enabled = meshFilter.Enabled,
			};

			Mesh? mesh = meshFilter.Mesh;
			if (bIncludeAssets && mesh != null && mesh.IsValid)
			{
				filterRecord.MeshName = mesh.Name;
				filterRecord.MeshVertices = mesh.Vertices;
				filterRecord.MeshNormals = mesh.Normals;
				filterRecord.MeshUv = mesh.Uv;
				filterRecord.MeshTriangles = mesh.Triangles;
			}

			// The filter comes first: the renderer draws THROUGH it, and this is the
			// order the restore creates them in.
			objectRecord.Components.Add(filterRecord);
			objectRecord.Components.Add(rendererRecord);
		}

		/// <summary>
		/// Records the material a renderer draws with: the SHADER it names (a reference
		/// a run resolves by name) and the values it overrides (scene data, carried
		/// inline). Null when the renderer has no material - a renderable with no
		/// material is still a renderable.
		/// </summary>
		private static SceneMaterialRecord? CaptureMaterial(Material? material)
		{
			if (material == null || !material.IsValid)
			{
				return null;
			}

			Shader? shader = material.Shader;
			if (shader == null || !shader.IsValid)
			{
				return null;
			}

			SceneMaterialRecord materialRecord = new SceneMaterialRecord
			{
				ShaderName = shader.ShaderName,
			};

			for (int propertyIndex = 0; propertyIndex < shader.PropertyCount; ++propertyIndex)
			{
				ShaderPropertyInfo? property = shader.GetProperty(propertyIndex);
				if (property == null)
				{
					continue;
				}

				// A texture property is SKIPPED: the managed material has no texture
				// binding, so there is no value to read. A float and a vector/color are
				// the values a material can carry today.
				ShaderPropertyInfo propertyInfo = property.Value;
				if (propertyInfo.Type == ShaderPropertyType.Float)
				{
					materialRecord.Properties.Add(new SceneMaterialPropertyRecord
					{
						Name = propertyInfo.Name,
						IsVector = false,
						FloatValue = material.GetFloat(propertyInfo.Name),
					});
				}
				else if (propertyInfo.Type == ShaderPropertyType.Vector ||
					propertyInfo.Type == ShaderPropertyType.Color)
				{
					materialRecord.Properties.Add(new SceneMaterialPropertyRecord
					{
						Name = propertyInfo.Name,
						IsVector = true,
						VectorValue = material.GetVector(propertyInfo.Name),
					});
				}
			}

			// The keyword state is what selects the variant the material draws with, so
			// every enabled keyword is part of the material.
			for (int groupIndex = 0; groupIndex < shader.KeywordGroupCount; ++groupIndex)
			{
				ShaderKeywordGroupInfo? group = shader.GetKeywordGroup(groupIndex);
				if (group == null)
				{
					continue;
				}

				string[] keywordStates = group.Value.KeywordStates;
				for (int stateIndex = 0; stateIndex < keywordStates.Length; ++stateIndex)
				{
					if (material.IsKeywordEnabled(keywordStates[stateIndex]))
					{
						materialRecord.Keywords.Add(keywordStates[stateIndex]);
					}
				}
			}

			return materialRecord;
		}

		/// <summary>Records a camera: the lens it looks through is what a view needs back.</summary>
		private static SceneComponentRecord CaptureCameraComponent(Camera camera)
		{
			return new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.CameraType,
				CameraFieldOfView = camera.FieldOfView,
				CameraNearClipPlane = camera.NearClipPlane,
				CameraFarClipPlane = camera.FarClipPlane,
			};
		}

		/// <summary>
		/// Records a directional light: where it travels, whether the owner's rotation
		/// aims it, its colour and intensity, and whether it is the scene's main light.
		/// </summary>
		private static SceneComponentRecord CaptureLightComponent(DirectionalLight light)
		{
			Color lightColor = light.Color;
			return new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.DirectionalLightType,
				Enabled = light.Enabled,
				LightDirection = light.Direction,
				LightUseTransformRotation = light.UseTransformRotation,
				LightColor = new Vector3(lightColor.R, lightColor.G, lightColor.B),
				LightIntensity = light.Intensity,
				LightIsMain = light.IsMain,
			};
		}

		/// <summary>
		/// Records a rigidbody's CONFIGURATION - mass, kinematic/gravity flags, drag and
		/// the freeze flag. The velocity the body has at capture is simulation state and
		/// is deliberately not stored.
		/// </summary>
		private static SceneComponentRecord CaptureRigidbodyComponent(Rigidbody body)
		{
			return new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.RigidbodyType,
				BodyMass = body.Mass,
				BodyIsKinematic = body.IsKinematic,
				BodyUseGravity = body.UseGravity,
				BodyGravityScale = body.GravityScale,
				BodyFreezeRotation = body.FreezeRotation,
				BodyLinearDrag = body.LinearDrag,
				BodyAngularDrag = body.AngularDrag,
			};
		}

		/// <summary>
		/// Records one collider: the shape it is (the RECORD TYPE), where it sits on the
		/// object and the surface a contact is resolved with. The box's half extents and
		/// the ball's radius are the shape's own numbers; a mesh collider's geometry is
		/// not readable from managed code, so only its counts are said.
		/// </summary>
		private static SceneComponentRecord CaptureColliderComponent(Collider collider)
		{
			SceneComponentRecord colliderRecord = new SceneComponentRecord
			{
				ColliderCenter = collider.Center,
				ColliderRestitution = collider.Restitution,
				ColliderFriction = collider.Friction,
			};

			switch (collider.Shape)
			{
			case ColliderShape.Box:
				colliderRecord.ComponentType = SceneComponentRecord.BoxColliderType;
				colliderRecord.BoxHalfExtents = new BoxCollider(collider.NativeHandle).HalfExtents;
				break;

			case ColliderShape.Sphere:
				colliderRecord.ComponentType = SceneComponentRecord.SphereColliderType;
				colliderRecord.SphereRadius = new SphereCollider(collider.NativeHandle).Radius;
				break;

			case ColliderShape.Mesh:
			{
				colliderRecord.ComponentType = SceneComponentRecord.MeshColliderType;
				MeshCollider meshCollider = new MeshCollider(collider.NativeHandle);
				colliderRecord.MeshColliderVertexCount = meshCollider.VertexCount;
				colliderRecord.MeshColliderTriangleCount = meshCollider.TriangleCount;
				break;
			}

			default:
				// A shape this build does not know: it is still a collider, and a
				// document that says "Collider" is better than one that drops it.
				colliderRecord.ComponentType = SceneComponentRecord.BoxColliderType;
				break;
			}

			return colliderRecord;
		}

		/// <summary>
		/// Drops records by the live object they were captured from, and REMAPS every
		/// remaining parent link: a record's parent is the INDEX of another record, so
		/// removing one without remapping would silently re-parent the rest. A child whose
		/// parent was removed becomes a scene root, because the parent it named is not in
		/// the file and there is nothing else it could be.
		/// </summary>
		private static void RemoveExcludedObjects(SceneRecord record, IReadOnlyCollection<uint> excludedHandles)
		{
			Dictionary<int, int> newIndexByOldIndex = new Dictionary<int, int>();
			List<SceneObjectRecord> keptRecords = new List<SceneObjectRecord>();

			for (int objectIndex = 0; objectIndex < record.Objects.Count; ++objectIndex)
			{
				SceneObjectRecord objectRecord = record.Objects[objectIndex];

				// A linear scan rather than a LINQ Contains: the exclusions are an editor's
				// one or two tools, and the engine's serializer does not need a dependency
				// on the query library for that.
				bool isExcluded = false;
				foreach (uint excludedHandle in excludedHandles)
				{
					if (excludedHandle == objectRecord.GameObjectHandle)
					{
						isExcluded = true;
						break;
					}
				}

				if (isExcluded)
				{
					continue;
				}

				newIndexByOldIndex[objectIndex] = keptRecords.Count;
				keptRecords.Add(objectRecord);
			}

			foreach (SceneObjectRecord objectRecord in keptRecords)
			{
				objectRecord.ParentRecordIndex = objectRecord.ParentRecordIndex >= 0 &&
					newIndexByOldIndex.TryGetValue(objectRecord.ParentRecordIndex, out int newParentIndex)
						? newParentIndex
						: -1;
			}

			record.Objects.Clear();
			record.Objects.AddRange(keptRecords);
		}

		// -----------------------------------------------------------------
		// The scene document: written and read through THE codec
		// -----------------------------------------------------------------

		/// <summary>
		/// Renders the live scene as the scene document text - the .assets YAML a
		/// scene file holds. This is the canonical text; there is no second format.
		/// </summary>
		public static string SerializeScene() => WriteSceneDocument(CaptureScene());

		/// <summary>Renders one recorded scene as the scene document text.</summary>
		public static string WriteSceneDocument(SceneRecord record)
		{
			ISceneAssetCodec codec = SceneAssetCodecs.Current!;
			if (codec.TryWrite(record, out string documentText, out string errorText))
			{
				return documentText;
			}

			// A record the codec refuses is a CALLER bug rather than a run condition; the
			// reason is logged and the caller is handed the empty document it will fail
			// to parse, rather than an exception crossing a save path.
			Debug.LogError("SceneSerializer: the scene could not be rendered as a document: " + errorText + ".");
			return string.Empty;
		}

		/// <summary>
		/// Saves the live scene to a file as the scene document. The destination
		/// directory is created when it does not exist yet, because a project that
		/// ships no scene saves its first one into a folder nothing has created.
		/// </summary>
		public static bool SaveScene(string filePath, out string errorText) =>
			SaveScene(filePath, null, out errorText);

		/// <summary>
		/// Saves the live scene to a file, LEAVING OUT the objects a caller names. An
		/// editor saves the scene it is EDITING: the camera it navigates with is the
		/// editor's tool rather than part of the project, and writing it into the file
		/// would put a fresh one in the scene every time the file is opened.
		/// </summary>
		public static bool SaveScene(
			string filePath,
			IReadOnlyCollection<uint>? excludedGameObjectHandles,
			out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "the scene file path is empty";
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}

			SceneRecord record = CaptureScene();
			if (excludedGameObjectHandles != null && excludedGameObjectHandles.Count > 0)
			{
				RemoveExcludedObjects(record, excludedGameObjectHandles);
			}

			ISceneAssetCodec codec = SceneAssetCodecs.Current!;
			if (!codec.TryWrite(record, out string documentText, out errorText))
			{
				Debug.LogError("SceneSerializer: the scene could not be written: " + errorText + ".");
				return false;
			}

			try
			{
				string? directory = System.IO.Path.GetDirectoryName(filePath);
				if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory))
				{
					System.IO.Directory.CreateDirectory(directory);
				}

				System.IO.File.WriteAllText(filePath, documentText);
				Debug.Log("SceneSerializer: the scene (" + record.Objects.Count + " object(s)) was written to '"
					+ filePath + "'.");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the scene file '" + filePath + "': " + exception.Message;
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}
		}

		/// <summary>
		/// Reads the scene document text. The document is the .assets YAML the codec
		/// reads; a JSON document is REFUSED here with a message naming the one-way
		/// importer, because the old JSON format is no longer the scene format and a
		/// reader that accepted it would be the second reader this format removed.
		/// </summary>
		public static bool TryParseScene(string documentText, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(documentText))
			{
				errorText = "the scene document is empty";
				return false;
			}

			if (LooksLikeLegacyJson(documentText))
			{
				errorText = "the scene document is JSON, which is the OLD scene format rather than the scene format; "
					+ "import it once with SceneSerializer.TryImportLegacyJsonScene and save it again";
				return false;
			}

			ISceneAssetCodec codec = SceneAssetCodecs.Current!;
			return codec.TryRead(documentText, out record, out errorText);
		}

		/// <summary>
		/// Reads a scene file: the scene document, or - one way, with a warning - the
		/// old JSON format, which the importer converts.
		/// </summary>
		public static bool TryLoadScene(string filePath, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			string documentText;
			try
			{
				documentText = System.IO.File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the scene file '" + filePath + "': " + exception.Message;
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}

			bool didLoad = LooksLikeLegacyJson(documentText)
				? TryImportLegacyJsonScene(documentText, out record, out errorText)
				: TryParseScene(documentText, out record, out errorText);
			if (!didLoad)
			{
				Debug.LogError("SceneSerializer: '" + filePath + "' is not a readable scene: " + errorText + ".");
			}
			return didLoad;
		}

		// -----------------------------------------------------------------
		// The one-way importer for the OLD JSON scene format
		// -----------------------------------------------------------------

		/// <summary>
		/// IMPORTS the old JSON scene format (version 1) ONE WAY.
		///
		/// The old file stored each object's parent as a LIVE HANDLE and stored no
		/// components at all, so an import cannot recover the hierarchy or the
		/// component data: a handle means nothing outside the run that wrote it, and
		/// that run is over. What CAN be recovered is every object's name, activation,
		/// layer and both transform spaces, and that is what this returns, flat - with
		/// <see cref="SceneRecord.ImportedFromLegacyJson"/> set and a warning naming what
		/// was lost, so a caller can tell an imported scene from one that never had a
		/// hierarchy.
		///
		/// A document from a DIFFERENT JSON version is refused with both versions in the
		/// message: importing a newer document as this one would silently drop whatever
		/// the newer one added.
		/// </summary>
		public static bool TryImportLegacyJsonScene(string json, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(json))
			{
				errorText = "the JSON scene document is empty";
				return false;
			}

			try
			{
				// Fully qualified on purpose: this is the BCL's JSON reader, used HERE
				// ONLY as the importer of a retired format. The scene format itself is
				// the engine's YAML document; nothing else in a scene path parses JSON.
				using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
				JsonElement root = document.RootElement;

				if (root.ValueKind != JsonValueKind.Object)
				{
					errorText = "the JSON scene document is not a JSON object";
					return false;
				}

				int legacyVersion = SceneRecord.LegacyJsonVersion;
				if (root.TryGetProperty("version", out JsonElement versionElement) &&
					versionElement.ValueKind == JsonValueKind.Number)
				{
					legacyVersion = versionElement.GetInt32();
				}
				if (legacyVersion != SceneRecord.LegacyJsonVersion)
				{
					errorText = "the JSON scene document has version " + legacyVersion
						+ ", but the importer reads only the version " + SceneRecord.LegacyJsonVersion
						+ " JSON scene; a JSON document from another version cannot be imported";
					return false;
				}

				if (!root.TryGetProperty("objects", out JsonElement objectsElement) ||
					objectsElement.ValueKind != JsonValueKind.Array)
				{
					errorText = "the JSON scene document lists no objects";
					return false;
				}

				int lostParentCount = 0;
				foreach (JsonElement objectElement in objectsElement.EnumerateArray())
				{
					if (objectElement.ValueKind != JsonValueKind.Object)
					{
						continue;
					}

					SceneObjectRecord objectRecord = new SceneObjectRecord
					{
						Name = ReadString(objectElement, "name"),
						ActiveSelf = ReadBoolean(objectElement, "activeSelf", true),
						Layer = ReadInt(objectElement, "layer", 0),
						Transform = new TransformRecord(
							ReadVector(objectElement, "localPosition"),
							ReadVector(objectElement, "localRotation"),
							ReadVector(objectElement, "localScale", Vector3.One),
							ReadVector(objectElement, "worldPosition"),
							ReadVector(objectElement, "worldRotation"),
							ReadVector(objectElement, "worldScale", Vector3.One),
							Matrix4x4.Identity),
					};

					if (ReadInt(objectElement, "parentGameObjectHandle", 0) != 0)
					{
						++lostParentCount;
					}
					record.Objects.Add(objectRecord);
				}

				// The imported record IS a current record from here on: the flag says where
				// it came from, and a save writes it in the current format.
				record.Version = SceneRecord.CurrentVersion;
				record.ImportedFromLegacyJson = true;

				if (lostParentCount > 0)
				{
					Debug.LogWarning("SceneSerializer: imported " + record.Objects.Count
						+ " object(s) from an old JSON scene; " + lostParentCount
						+ " parent link(s) could not be recovered (the old format stored a run-local handle) and those "
						+ "objects are scene roots. The old format also stored no components. Save the scene again to "
						+ "write the current format.");
				}
				else
				{
					Debug.LogWarning("SceneSerializer: imported " + record.Objects.Count
						+ " object(s) from an old JSON scene; the old format stored no components, so the imported "
						+ "scene is objects and transforms only. Save the scene again to write the current format.");
				}
				return true;
			}
			catch (JsonException exception)
			{
				errorText = "the JSON scene document is not valid JSON: " + exception.Message;
				return false;
			}
		}

		/// <summary>
		/// Whether a document is the retired JSON scene format rather than the scene
		/// document. The old writer produced a JSON object and the scene document is
		/// YAML, so the first meaningful character decides it: no YAML document starts
		/// with '{'.
		/// </summary>
		private static bool LooksLikeLegacyJson(string text)
		{
			for (int characterIndex = 0; characterIndex < text.Length; ++characterIndex)
			{
				char character = text[characterIndex];
				if (character == '\uFEFF' || char.IsWhiteSpace(character))
				{
					continue;
				}
				return character == '{';
			}
			return false;
		}

		// -----------------------------------------------------------------
		// The former .assets-only entry points (compatibility aliases)
		// -----------------------------------------------------------------

		/// <summary>Writes the live scene as a scene document; alias of <see cref="SaveScene(string, out string)"/>.</summary>
		public static bool SaveSceneAssets(string filePath, out string errorText) =>
			SaveScene(filePath, out errorText);

		/// <summary>
		/// Writes the live scene as a scene document, leaving out the named objects;
		/// alias of <see cref="SaveScene(string, IReadOnlyCollection{uint}?, out string)"/>.
		/// </summary>
		public static bool SaveSceneAssets(
			string filePath,
			IReadOnlyCollection<uint>? excludedGameObjectHandles,
			out string errorText) =>
			SaveScene(filePath, excludedGameObjectHandles, out errorText);

		/// <summary>Reads a scene document; alias of <see cref="TryLoadScene"/>.</summary>
		public static bool TryLoadSceneAssets(string filePath, out SceneRecord record, out string errorText) =>
			TryLoadScene(filePath, out record, out errorText);

		/// <summary>Destroys every game object of the live scene.</summary>
		public static void DestroyAllGameObjects()
		{
			// The handles are collected first: destroying while walking the scene
			// would move the objects under the walk.
			List<uint> gameObjectHandles = new List<uint>();
			uint gameObjectCount = SceneImpl.VspScene_GetLiveGameObjectCount();
			for (uint gameObjectIndex = 0; gameObjectIndex < gameObjectCount; ++gameObjectIndex)
			{
				uint gameObjectHandle = SceneImpl.VspScene_GetGameObjectHandle(gameObjectIndex);
				if (gameObjectHandle != 0)
				{
					gameObjectHandles.Add(gameObjectHandle);
				}
			}

			foreach (uint gameObjectHandle in gameObjectHandles)
			{
				SceneImpl.VspGameObject_Destroy(gameObjectHandle);
			}
		}

		/// <summary>
		/// Restores a recorded scene: every object is created again with the LOCAL
		/// coordinates the file stored, which is what makes the world coordinates
		/// come out the same; every parent link is applied by RECORD INDEX, because a
		/// file carries no handle; and every component is recreated with the data the
		/// record holds, so a loaded scene is drawable, lit, solid and movable again.
		/// </summary>
		public static bool RestoreScene(SceneRecord record, out string errorText) =>
			RestoreScene(record, false, out errorText);

		/// <summary>
		/// Restores a recorded scene, optionally emptying the live scene first.
		/// Objects are created in the order the file lists them, so a parent is
		/// there before the objects parented to it.
		/// </summary>
		public static bool RestoreScene(SceneRecord record, bool clearExistingScene, out string errorText)
		{
			errorText = string.Empty;
			if (record == null)
			{
				errorText = "there is no scene to restore";
				return false;
			}

			if (clearExistingScene)
			{
				DestroyAllGameObjects();
			}

			List<GameObject> createdObjects = new List<GameObject>();
			foreach (SceneObjectRecord objectRecord in record.Objects)
			{
				GameObject? gameObject = GameObject.Create(
					string.IsNullOrEmpty(objectRecord.Name) ? "GameObject" : objectRecord.Name);
				if (gameObject == null)
				{
					errorText = "the scene refused an object for '" + objectRecord.Name + "'";
					return false;
				}

				gameObject.ActiveSelf = objectRecord.ActiveSelf;
				gameObject.Layer = objectRecord.Layer;

				Transform transform = gameObject.Transform;
				transform.LocalPosition = objectRecord.Transform.LocalPosition;
				transform.LocalEulerAngles = objectRecord.Transform.LocalEulerAngles;
				transform.LocalScale = objectRecord.Transform.LocalScale;

				createdObjects.Add(gameObject);
			}

			// THE PARENT CHAIN, applied once every object exists: a scene lists a
			// parent before its children, but a link only makes sense when both ends
			// are there, and a file carries the parent as a RECORD INDEX because a
			// handle means nothing in another run.
			for (int objectIndex = 0; objectIndex < record.Objects.Count; ++objectIndex)
			{
				int parentRecordIndex = record.Objects[objectIndex].ParentRecordIndex;
				if (parentRecordIndex < 0 || parentRecordIndex >= createdObjects.Count || parentRecordIndex == objectIndex)
				{
					continue;
				}

				Transform childTransform = createdObjects[objectIndex].Transform;
				Transform parentTransform = createdObjects[parentRecordIndex].Transform;
				if (!childTransform.SetParent(parentTransform, false))
				{
					Debug.LogError("SceneSerializer.RestoreScene: '" + record.Objects[objectIndex].Name
						+ "' could not be parented to '" + record.Objects[parentRecordIndex].Name
						+ "'; it stays a scene root.");
				}
			}

			// THE COMPONENTS, in the order the record lists them, so an object is
			// drawable the moment the scene it came from is restored.
			for (int objectIndex = 0; objectIndex < record.Objects.Count; ++objectIndex)
			{
				if (!RestoreComponents(createdObjects[objectIndex], record.Objects[objectIndex].Components))
				{
					// The reason is in the log; the objects that were created stay, so a
					// partly-restored scene is still a scene to look at.
					return false;
				}
			}

			return true;
		}

		/// <summary>
		/// Creates one object's components, in the order the record lists them. False -
		/// with the reason logged - when the engine refused one, so a caller can tell a
		/// restored scene from a scene that lost what it was made of.
		///
		/// A KIND THIS BUILD DOES NOT KNOW IS SAID AND SKIPPED: a document from a newer
		/// tool loses that part rather than failing to load, which keeps a scene readable
		/// by every build. A material whose shader cannot be loaded is the same case at
		/// one remove - the renderer is restored without a material - so it is reported
		/// as a warning, not as a failed restore.
		/// </summary>
		private static bool RestoreComponents(GameObject gameObject, List<SceneComponentRecord> componentRecords)
		{
			foreach (SceneComponentRecord componentRecord in componentRecords)
			{
				switch (componentRecord.ComponentType)
				{
				case SceneComponentRecord.MeshFilterType:
				{
					MeshFilter? meshFilter = MeshFilter.Create(gameObject);
					if (meshFilter == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the mesh filter of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					meshFilter.Enabled = componentRecord.Enabled;
					if (!RestoreMesh(meshFilter, componentRecord))
					{
						return false;
					}
					break;
				}

				case SceneComponentRecord.MeshRendererType:
				{
					MeshRenderer? renderer = MeshRenderer.Create(gameObject);
					if (renderer == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the mesh renderer of '" + gameObject.Name
							+ "' could not be created, so the object is not drawn.");
						return false;
					}

					renderer.Enabled = componentRecord.Enabled;
					renderer.IsRenderable = componentRecord.RendererIsRenderable;
					RestoreMaterial(renderer, componentRecord.Material);
					break;
				}

				case SceneComponentRecord.CameraType:
				{
					Camera? camera = Camera.Create(gameObject);
					if (camera == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the camera of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					camera.FieldOfView = componentRecord.CameraFieldOfView;
					camera.NearClipPlane = componentRecord.CameraNearClipPlane;
					camera.FarClipPlane = componentRecord.CameraFarClipPlane;
					break;
				}

				case SceneComponentRecord.DirectionalLightType:
				{
					DirectionalLight? light = DirectionalLight.Create(gameObject);
					if (light == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the directional light of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					light.Enabled = componentRecord.Enabled;
					light.UseTransformRotation = componentRecord.LightUseTransformRotation;

					// The native direction setter refuses a vector of no length (and says
					// so), so a document that stores one keeps the light's own direction
					// instead of causing an error that is the document's fault, not the
					// run's.
					Vector3 lightDirection = componentRecord.LightDirection;
					if (lightDirection.LengthSquared() > 0.0f)
					{
						light.Direction = lightDirection;
					}

					light.Color = new Color(
						componentRecord.LightColor.X,
						componentRecord.LightColor.Y,
						componentRecord.LightColor.Z);
					light.Intensity = componentRecord.LightIntensity;
					light.IsMain = componentRecord.LightIsMain;
					break;
				}

				case SceneComponentRecord.RigidbodyType:
				{
					Rigidbody? body = Rigidbody.Create(gameObject);
					if (body == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the rigidbody of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					body.Mass = componentRecord.BodyMass;
					body.IsKinematic = componentRecord.BodyIsKinematic;
					body.UseGravity = componentRecord.BodyUseGravity;
					body.GravityScale = componentRecord.BodyGravityScale;
					body.FreezeRotation = componentRecord.BodyFreezeRotation;
					body.LinearDrag = componentRecord.BodyLinearDrag;
					body.AngularDrag = componentRecord.BodyAngularDrag;
					break;
				}

				case SceneComponentRecord.BoxColliderType:
				{
					BoxCollider? collider = BoxCollider.Create(gameObject);
					if (collider == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the box collider of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					collider.HalfExtents = componentRecord.BoxHalfExtents;
					RestoreColliderSurface(collider, componentRecord);
					break;
				}

				case SceneComponentRecord.SphereColliderType:
				{
					SphereCollider? collider = SphereCollider.Create(gameObject);
					if (collider == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the sphere collider of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					collider.Radius = componentRecord.SphereRadius;
					RestoreColliderSurface(collider, componentRecord);
					break;
				}

				case SceneComponentRecord.MeshColliderType:
				{
					MeshCollider? collider = MeshCollider.Create(gameObject);
					if (collider == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the mesh collider of '" + gameObject.Name
							+ "' could not be created.");
						return false;
					}

					RestoreColliderSurface(collider, componentRecord);
					if (componentRecord.MeshColliderVertexCount > 0 || componentRecord.MeshColliderTriangleCount > 0)
					{
						// The document says the shape was a mesh of these counts, but managed
						// code can read neither positions nor indices, so there is nothing to
						// upload. The collider exists and the loss is REPORTED.
						Debug.LogWarning("SceneSerializer.RestoreScene: the mesh collider of '" + gameObject.Name
							+ "' is restored EMPTY: its geometry (" + componentRecord.MeshColliderVertexCount
							+ " vertex/vertices, " + componentRecord.MeshColliderTriangleCount
							+ " triangle(s)) is not readable through the managed scene API, so only the shape "
							+ "and surface are restored.");
					}
					break;
				}

				case SceneComponentRecord.ScriptType:
				{
					// The native scene can hold a script component and its managed type
					// name, but managed code has no API to attach a script component; the
					// document is READ and the limitation is SAID instead of silently
					// pretending the script came back.
					Debug.LogWarning("SceneSerializer.RestoreScene: '" + gameObject.Name
						+ "' carries a script component ('" + componentRecord.ScriptTypeName
						+ "') that this build cannot attach from a scene; it is skipped.");
					break;
				}

				default:
					// A document may name a component kind this build does not have (a
					// newer tool wrote it). Saying so is the difference between a scene
					// that lost something and a scene that never had it.
					Debug.LogWarning("SceneSerializer.RestoreScene: '" + gameObject.Name
						+ "' carries a component this build does not know ('" + componentRecord.ComponentType
						+ "'); it is skipped.");
					break;
				}
			}

			return true;
		}

		/// <summary>
		/// Rebuilds the material a renderer draws with: loads the shader the record
		/// NAMES, creates a material from it and puts the record's overrides back on it.
		/// A shader this run cannot load is a WARNING and the renderer keeps no
		/// material, because the rest of the scene loaded and a missing shader is a
		/// staged-asset problem rather than a scene problem.
		/// </summary>
		private static void RestoreMaterial(MeshRenderer renderer, SceneMaterialRecord? materialRecord)
		{
			if (materialRecord == null || string.IsNullOrEmpty(materialRecord.ShaderName))
			{
				return;
			}

			Shader? shader = Shader.Load(materialRecord.ShaderName);
			if (shader == null)
			{
				Debug.LogWarning("SceneSerializer.RestoreScene: the shader '" + materialRecord.ShaderName
					+ "' a material names could not be loaded, so the renderer is restored without a material.");
				return;
			}

			Material? material = Material.Create(shader);
			if (material == null)
			{
				Debug.LogWarning("SceneSerializer.RestoreScene: a material for shader '"
					+ materialRecord.ShaderName + "' could not be created, so the renderer is restored without one.");
				return;
			}

			foreach (SceneMaterialPropertyRecord propertyRecord in materialRecord.Properties)
			{
				if (propertyRecord.IsVector)
				{
					material.SetVector(propertyRecord.Name, propertyRecord.VectorValue);
				}
				else
				{
					material.SetFloat(propertyRecord.Name, propertyRecord.FloatValue);
				}
			}

			foreach (string keyword in materialRecord.Keywords)
			{
				material.SetKeywordEnabled(keyword, true);
			}

			renderer.Material = material;
		}

		/// <summary>
		/// Restores what every collider shape shares: where it sits on the object and
		/// the surface a contact is resolved with. A collider has no enable state of its
		/// own - it is a physics object rather than a scene component - so its record's
		/// enabled flag is not applied.
		/// </summary>
		private static void RestoreColliderSurface(Collider collider, SceneComponentRecord componentRecord)
		{
			collider.Center = componentRecord.ColliderCenter;
			collider.Restitution = componentRecord.ColliderRestitution;
			collider.Friction = componentRecord.ColliderFriction;
		}


		/// <summary>
		/// Rebuilds the mesh a filter draws, from the geometry the record carries. A
		/// record with no geometry restores a filter that draws nothing, which is
		/// exactly what it was captured from.
		/// </summary>
		private static bool RestoreMesh(MeshFilter meshFilter, SceneComponentRecord componentRecord)
		{
			if (componentRecord.MeshVertices.Length == 0 || componentRecord.MeshTriangles.Length == 0)
			{
				return true;
			}

			Mesh? mesh = Mesh.Create(string.IsNullOrEmpty(componentRecord.MeshName)
				? "SceneMesh"
				: componentRecord.MeshName);
			if (mesh == null)
			{
				Debug.LogError("SceneSerializer.RestoreScene: the mesh '" + componentRecord.MeshName
					+ "' could not be created, so the filter draws nothing.");
				return false;
			}

			for (int vertexIndex = 0; vertexIndex < componentRecord.MeshVertices.Length; ++vertexIndex)
			{
				Vector3 normal = vertexIndex < componentRecord.MeshNormals.Length
					? componentRecord.MeshNormals[vertexIndex]
					: Vector3.UnitY;
				Vector2 textureCoordinate = vertexIndex < componentRecord.MeshUv.Length
					? componentRecord.MeshUv[vertexIndex]
					: Vector2.Zero;

				if (mesh.AddVertex(componentRecord.MeshVertices[vertexIndex], normal, textureCoordinate) < 0)
				{
					Debug.LogError("SceneSerializer.RestoreScene: vertex " + vertexIndex + " of mesh '"
						+ componentRecord.MeshName + "' was refused, so the mesh is left as it is.");
					return false;
				}
			}

			for (int triangleIndex = 0; triangleIndex + 2 < componentRecord.MeshTriangles.Length; triangleIndex += 3)
			{
				// The mesh's own API indexes vertices by int; the record keeps them as the
				// uint an index buffer holds, so the conversion is here, once.
				if (!mesh.AddTriangle(
					(int)componentRecord.MeshTriangles[triangleIndex],
					(int)componentRecord.MeshTriangles[triangleIndex + 1],
					(int)componentRecord.MeshTriangles[triangleIndex + 2]))
				{
					Debug.LogError("SceneSerializer.RestoreScene: triangle " + (triangleIndex / 3) + " of mesh '"
						+ componentRecord.MeshName + "' was refused, so the mesh is left as it is.");
					return false;
				}
			}

			meshFilter.Mesh = mesh;
			return true;
		}

		// -----------------------------------------------------------------
		// JSON helpers, used ONLY by the legacy-scene importer
		// -----------------------------------------------------------------


		private static string ReadString(JsonElement element, string name) =>
			element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
				? value.GetString() ?? string.Empty
				: string.Empty;

		private static bool ReadBoolean(JsonElement element, string name, bool fallback) =>
			element.TryGetProperty(name, out JsonElement value) &&
			(value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False)
				? value.GetBoolean()
				: fallback;

		private static int ReadInt(JsonElement element, string name, int fallback) =>
			element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
				? value.GetInt32()
				: fallback;

		private static Vector3 ReadVector(JsonElement element, string name) =>
			ReadVector(element, name, Vector3.Zero);

		private static Vector3 ReadVector(JsonElement element, string name, Vector3 fallback)
		{
			if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Object)
			{
				return fallback;
			}
			return new Vector3(
				ReadFloat(value, "x"),
				ReadFloat(value, "y"),
				ReadFloat(value, "z"));
		}

		private static float ReadFloat(JsonElement element, string name) =>
			element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
				? value.GetSingle()
				: 0.0f;
	}
}
