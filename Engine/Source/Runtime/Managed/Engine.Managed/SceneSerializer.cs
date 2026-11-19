using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

namespace VspEngine
{
	/// <summary>
	/// THE BACKEND a scene file is written and read through WHEN it is not JSON.
	///
	/// The engine captures and restores a scene itself (<see cref="SceneSerializer"/>),
	/// and this interface is the seam the ENCODING crosses: a codec is published
	/// through <see cref="SceneAssetCodecs"/> and the engine's
	/// <c>SaveSceneAssets</c>/<c>TryLoadSceneAssets</c> use it without knowing what
	/// the document it writes is written in.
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
	/// The .assets codec this run registered, or null when none was. The editor
	/// registers the engine's YAML codec when it starts, so a run that never opens
	/// the editor never reaches it.
	/// </summary>
	public static class SceneAssetCodecs
	{
		public static ISceneAssetCodec? Current { get; set; }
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
	/// </summary>
	public sealed class SceneComponentRecord
	{
		/// <summary>A mesh filter, and the geometry it draws.</summary>
		public const string MeshFilterType = "MeshFilter";

		/// <summary>The renderer that puts an object in the frame's draw list.</summary>
		public const string MeshRendererType = "MeshRenderer";

		/// <summary>A camera, and the lens it looks through.</summary>
		public const string CameraType = "Camera";

		public string ComponentType { get; set; } = string.Empty;

		/// <summary>Name the rebuilt mesh is given (a mesh has no other identity here).</summary>
		public string MeshName { get; set; } = string.Empty;

		public Vector3[] MeshVertices { get; set; } = System.Array.Empty<Vector3>();
		public Vector3[] MeshNormals { get; set; } = System.Array.Empty<Vector3>();
		public Vector2[] MeshUv { get; set; } = System.Array.Empty<Vector2>();
		public uint[] MeshTriangles { get; set; } = System.Array.Empty<uint>();

		public float CameraFieldOfView { get; set; } = 60.0f;
		public float CameraNearClipPlane { get; set; } = 0.1f;
		public float CameraFarClipPlane { get; set; } = 1000.0f;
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

	/// <summary>A whole scene, as it was when it was recorded.</summary>
	public sealed class SceneRecord
	{
		public const int CurrentVersion = 1;

		public int Version { get; set; } = CurrentVersion;
		public List<SceneObjectRecord> Objects { get; } = new List<SceneObjectRecord>();
	}

	/// <summary>
	/// Writes the scene to JSON and reads it back.
	///
	/// A scene file stores the LOCAL coordinates - that is what a transform is
	/// defined by - and records the WORLD coordinates next to them, so a file
	/// says both where an object sits relative to its parent and where that put
	/// it in the scene, which is what a tool or a diff needs to read.
	///
	/// Only the local values are restored: a world position is derived, so
	/// writing it back would fight the parent chain that produces it.
	/// </summary>
	public static class SceneSerializer
	{
		/// <summary>Records the live scene.</summary>
		public static SceneRecord CaptureScene()
		{
			SceneRecord record = new SceneRecord();

			// WHAT THE SCENE IS MADE OF, collected once for the whole walk: the
			// renderables the frame gathers and the cameras a view looks through are
			// both read from the ENGINE, never guessed from a name.
			Dictionary<uint, uint> renderableByOwner = CollectRenderablesByOwner();
			Dictionary<uint, Camera> cameraByOwner = CollectCamerasByOwner();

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
				// through. They are the components a scene has to carry back.
				if (renderableByOwner.ContainsKey(gameObjectHandle))
				{
					CaptureMeshComponents(gameObject, objectRecord);
				}

				if (cameraByOwner.TryGetValue(gameObjectHandle, out Camera? camera))
				{
					objectRecord.Components.Add(CaptureCameraComponent(camera));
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

		/// <summary>
		/// Records an object's mesh sides: the filter it draws through (with the
		/// geometry that filter holds) and the renderer the frame gathers.
		/// </summary>
		private static void CaptureMeshComponents(GameObject gameObject, SceneObjectRecord objectRecord)
		{
			SceneComponentRecord rendererRecord = new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.MeshRendererType,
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
			};

			Mesh? mesh = meshFilter.Mesh;
			if (mesh != null && mesh.IsValid)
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

		/// <summary>Renders the scene as indented JSON.</summary>
		public static string SerializeScene()
		{
			return ToJson(CaptureScene());
		}

		/// <summary>Saves the scene to a file. Returns false (with the reason) on failure.</summary>
		public static bool SaveScene(string filePath, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "the scene file path is empty";
				return false;
			}

			try
			{
				System.IO.File.WriteAllText(filePath, SerializeScene());
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the scene file '" + filePath + "': " + exception.Message;
				return false;
			}
		}

		/// <summary>Renders one recorded scene as JSON.</summary>
		public static string ToJson(SceneRecord record)
		{
			JsonWriterOptions writerOptions = new JsonWriterOptions { Indented = true };
			using System.IO.MemoryStream stream = new System.IO.MemoryStream();
			using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, writerOptions))
			{
				writer.WriteStartObject();
				writer.WriteNumber("version", record.Version);
				writer.WriteNumber("objectCount", record.Objects.Count);
				writer.WriteStartArray("objects");

				foreach (SceneObjectRecord objectRecord in record.Objects)
				{
					writer.WriteStartObject();
					writer.WriteString("name", objectRecord.Name);
					writer.WriteBoolean("activeSelf", objectRecord.ActiveSelf);
					writer.WriteNumber("layer", objectRecord.Layer);
					writer.WriteNumber("parentGameObjectHandle", objectRecord.ParentGameObjectHandle);

					TransformRecord transform = objectRecord.Transform;
					WriteVector(writer, "localPosition", transform.LocalPosition);
					WriteVector(writer, "localRotation", transform.LocalEulerAngles);
					WriteVector(writer, "localScale", transform.LocalScale);
					WriteVector(writer, "worldPosition", transform.WorldPosition);
					WriteVector(writer, "worldRotation", transform.WorldEulerAngles);
					WriteVector(writer, "worldScale", transform.WorldScale);

					writer.WriteStartArray("localToWorld");
					WriteMatrixRows(writer, transform.LocalToWorld);
					writer.WriteEndArray();

					writer.WriteEndObject();
				}

				writer.WriteEndArray();
				writer.WriteEndObject();
			}

			return System.Text.Encoding.UTF8.GetString(stream.ToArray());
		}

		/// <summary>Reads a scene document.</summary>
		public static bool TryParseScene(string json, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(json))
			{
				errorText = "the scene document is empty";
				return false;
			}

			try
			{
				// Fully qualified on purpose: this is the BCL's JSON reader for a
				// scene document handed in as text. It is a DATA path, not
				// configuration - configuration documents are YAML (see
				// docs/Yaml-Configuration.md) - and the .assets codec below is what the
				// editor saves scenes through.
				using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
				JsonElement root = document.RootElement;

				if (root.ValueKind != JsonValueKind.Object)
				{
					errorText = "the scene document is not a JSON object";
					return false;
				}

				if (root.TryGetProperty("version", out JsonElement versionElement) &&
					versionElement.ValueKind == JsonValueKind.Number)
				{
					record.Version = versionElement.GetInt32();
				}
				if (record.Version != SceneRecord.CurrentVersion)
				{
					errorText = "the scene document has version " + record.Version +
						", but this engine reads version " + SceneRecord.CurrentVersion;
					return false;
				}

				if (!root.TryGetProperty("objects", out JsonElement objectsElement) ||
					objectsElement.ValueKind != JsonValueKind.Array)
				{
					errorText = "the scene document lists no objects";
					return false;
				}

				foreach (JsonElement objectElement in objectsElement.EnumerateArray())
				{
					SceneObjectRecord objectRecord = new SceneObjectRecord();
					objectRecord.Name = ReadString(objectElement, "name");
					objectRecord.ActiveSelf = ReadBoolean(objectElement, "activeSelf", true);
					objectRecord.Layer = ReadInt(objectElement, "layer", 0);
					objectRecord.ParentGameObjectHandle = (uint)ReadInt(objectElement, "parentGameObjectHandle", 0);

					Vector3 localPosition = ReadVector(objectElement, "localPosition");
					Vector3 localRotation = ReadVector(objectElement, "localRotation");
					Vector3 localScale = ReadVector(objectElement, "localScale", Vector3.One);

					objectRecord.Transform = new TransformRecord(
						localPosition, localRotation, localScale,
						ReadVector(objectElement, "worldPosition"),
						ReadVector(objectElement, "worldRotation"),
						ReadVector(objectElement, "worldScale", Vector3.One),
						Matrix4x4.Identity);

					record.Objects.Add(objectRecord);
				}

				return true;
			}
			catch (JsonException exception)
			{
				errorText = "the scene document is not valid JSON: " + exception.Message;
				return false;
			}
		}

		/// <summary>Reads a scene file.</summary>
		public static bool TryLoadScene(string filePath, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			try
			{
				return TryParseScene(System.IO.File.ReadAllText(filePath), out record, out errorText);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the scene file '" + filePath + "': " + exception.Message;
				return false;
			}
		}

		// -----------------------------------------------------------------
		// The .assets backend
		// -----------------------------------------------------------------

		/// <summary>
		/// Captures the live scene and writes it as an .assets document through the
		/// registered codec. Returns false (with the reason logged) when no codec is
		/// registered or the file cannot be written.
		/// </summary>
		public static bool SaveSceneAssets(string filePath, out string errorText) =>
			SaveSceneAssets(filePath, null, out errorText);

		/// <summary>
		/// Saves the live scene as an .assets document, LEAVING OUT the objects a caller
		/// names. An editor saves the scene it is EDITING: the camera it navigates with is
		/// the editor's tool rather than part of the project, and writing it into the file
		/// would put a fresh one in the scene every time the file is opened again.
		/// </summary>
		public static bool SaveSceneAssets(
			string filePath,
			IReadOnlyCollection<uint>? excludedGameObjectHandles,
			out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "the scene asset path is empty";
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}

			ISceneAssetCodec? codec = SceneAssetCodecs.Current;
			if (codec == null)
			{
				errorText = "no .assets codec is registered, so the scene cannot be written as one; "
					+ "the editor module registers it when it starts";
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}

			SceneRecord record = CaptureScene();
			if (excludedGameObjectHandles != null && excludedGameObjectHandles.Count > 0)
			{
				RemoveExcludedObjects(record, excludedGameObjectHandles);
			}

			if (!codec.TryWrite(record, out string documentText, out errorText))
			{
				Debug.LogError("SceneSerializer: the scene could not be written as .assets: " + errorText + ".");
				return false;
			}

			try
			{
				// THE DESTINATION MAY NOT EXIST YET. A project that ships no scene saves its
				// first one into a folder nothing has created, and a save that failed because
				// of that would lose a person's work for a reason that is not theirs. The
				// directory is created here exactly as the .meta and .assets writers beside
				// this one create theirs.
				string? directory = System.IO.Path.GetDirectoryName(filePath);
				if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory))
				{
					System.IO.Directory.CreateDirectory(directory);
				}

				System.IO.File.WriteAllText(filePath, documentText);
				Debug.Log("SceneSerializer: the scene (" + record.Objects.Count + " object(s)) was written to '"
					+ filePath + "' as an .assets document.");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the scene asset '" + filePath + "': " + exception.Message;
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}
		}

		/// <summary>Reads an .assets scene through the registered codec.</summary>
		public static bool TryLoadSceneAssets(string filePath, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			ISceneAssetCodec? codec = SceneAssetCodecs.Current;
			if (codec == null)
			{
				errorText = "no .assets codec is registered, so an .assets scene cannot be read";
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}

			string documentText;
			try
			{
				documentText = System.IO.File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the scene asset '" + filePath + "': " + exception.Message;
				Debug.LogError("SceneSerializer: " + errorText + ".");
				return false;
			}

			if (!codec.TryRead(documentText, out record, out errorText))
			{
				Debug.LogError("SceneSerializer: '" + filePath + "' is not a readable scene asset: " + errorText + ".");
				return false;
			}
			return true;
		}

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
		/// come out the same.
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
		/// Creates one object's components. False - with the reason logged - when the
		/// engine refused one, so a caller can tell a restored scene from a scene that
		/// lost what it was made of.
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

					if (!RestoreMesh(meshFilter, componentRecord))
					{
						return false;
					}
					break;
				}

				case SceneComponentRecord.MeshRendererType:
					if (MeshRenderer.Create(gameObject) == null)
					{
						Debug.LogError("SceneSerializer.RestoreScene: the mesh renderer of '" + gameObject.Name
							+ "' could not be created, so the object is not drawn.");
						return false;
					}
					break;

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
		// JSON helpers
		// -----------------------------------------------------------------

		private static void WriteVector(Utf8JsonWriter writer, string name, Vector3 value)
		{
			writer.WriteStartObject(name);
			writer.WriteNumber("x", value.X);
			writer.WriteNumber("y", value.Y);
			writer.WriteNumber("z", value.Z);
			writer.WriteEndObject();
		}

		private static void WriteMatrixRows(Utf8JsonWriter writer, Matrix4x4 matrix)
		{
			// One array per row, which is how a reader expects to see a matrix.
			WriteRow(writer, matrix.M11, matrix.M12, matrix.M13, matrix.M14);
			WriteRow(writer, matrix.M21, matrix.M22, matrix.M23, matrix.M24);
			WriteRow(writer, matrix.M31, matrix.M32, matrix.M33, matrix.M34);
			WriteRow(writer, matrix.M41, matrix.M42, matrix.M43, matrix.M44);
		}

		private static void WriteRow(Utf8JsonWriter writer, float value0, float value1, float value2, float value3)
		{
			writer.WriteStartArray();
			writer.WriteNumberValue(value0);
			writer.WriteNumberValue(value1);
			writer.WriteNumberValue(value2);
			writer.WriteNumberValue(value3);
			writer.WriteEndArray();
		}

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