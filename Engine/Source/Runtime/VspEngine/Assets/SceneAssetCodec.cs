using System;
using System.Numerics;

using VspEditor.Serialization;

using VspEngine;

namespace VspEditor.Assets
{
	/// <summary>
	/// THE SCENE-ASSET BACKEND FOR A SCENE.
	///
	/// A scene is saved as a scene asset, and a scene asset file is named
	/// <c>.sceneasset</c> when a project wants to say what it is; the same document
	/// written as <c>.assets</c> is the container every other resource uses. Both
	/// extensions name a scene, and <see cref="FileExtension"/> is the one a new
	/// scene is given.
	///
	/// The engine's <see cref="SceneSerializer"/> owns the scene WALK and the
	/// RESTORE; this class owns only the ENCODING. It turns a
	/// <see cref="SceneRecord"/> into an <see cref="AssetDocument"/> - one
	/// GameObject record per object, with the object's transform in both spaces -
	/// and turns one back, so the JSON path and the .assets path describe the same
	/// scene and share every line of the walking code.
	///
	/// It is registered through <see cref="SceneAssetCodecs.Current"/> when the
	/// editor starts, which is what makes <c>SceneSerializer.SaveSceneAssets</c>
	/// and <c>TryLoadSceneAssets</c> work without the engine knowing what YAML is.
	///
	/// Nothing throws: a document it cannot read comes back as false with the
	/// reason, which the caller logs.
	/// </summary>
	public sealed class SceneAssetCodec : ISceneAssetCodec
	{
		// The record type a scene object is written as, and the kind the document
		// declares so a reader can tell a scene from another resource.
		public const string GameObjectRecordType = "GameObject";
		public const string SceneDocumentKind = "Scene";

		/// <summary>
		/// The extension a NEW scene file is given. The container's own extension
		/// (<see cref="AssetDocumentFile.FileExtension"/>) is accepted too, so a
		/// scene written by an older tool is still a scene.
		/// </summary>
		public const string FileExtension = ".sceneasset";

		/// <summary>Whether an extension names a scene (either spelling).</summary>
		public static bool IsSceneExtension(string? extension) =>
			!string.IsNullOrEmpty(extension) &&
			(string.Equals(extension, FileExtension, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, AssetDocumentFile.FileExtension, StringComparison.OrdinalIgnoreCase));

		/// <summary>Renders a captured scene as an .assets document.</summary>
		public bool TryWrite(SceneRecord record, out string documentText, out string errorText)
		{
			documentText = string.Empty;
			errorText = string.Empty;

			if (record == null)
			{
				errorText = "there is no scene record to write";
				return false;
			}

			AssetDocument document = new AssetDocument
			{
				Version = AssetDocument.CurrentVersion,
				Kind = SceneDocumentKind,
			};

			AssetSection sceneSection = new AssetSection { Name = "scene" };
			sceneSection.Data.Set("objectCount", YamlValue.NewInteger(record.Objects.Count));
			document.Sections.Add(sceneSection);

			foreach (SceneObjectRecord objectRecord in record.Objects)
			{
				TransformRecord transform = objectRecord.Transform;

				YamlValue data = YamlValue.NewMapping();
				data.Set("activeSelf", YamlValue.NewBoolean(objectRecord.ActiveSelf));
				data.Set("layer", YamlValue.NewInteger(objectRecord.Layer));
				data.Set("parent", YamlValue.NewInteger((int)objectRecord.ParentGameObjectHandle));
				data.Set("localPosition", WriteVector(transform.LocalPosition));
				data.Set("localRotation", WriteVector(transform.LocalEulerAngles));
				data.Set("localScale", WriteVector(transform.LocalScale));
				data.Set("worldPosition", WriteVector(transform.WorldPosition));
				data.Set("worldRotation", WriteVector(transform.WorldEulerAngles));
				data.Set("worldScale", WriteVector(transform.WorldScale));
				data.Set("localToWorld", WriteMatrix(transform.LocalToWorld));

				// THE PARENT as a RECORD INDEX, which is the only parent link a file can
				// carry: a handle means nothing in another run. "parent" is still written
				// for a reader that predates this member, and is the live handle.
				data.Set("parentIndex", YamlValue.NewInteger(objectRecord.ParentRecordIndex));

				// WHAT THE OBJECT IS MADE OF: the components the engine rebuilt a scene
				// from would otherwise be a scene of empty transforms.
				if (objectRecord.Components.Count > 0)
				{
					YamlValue components = YamlValue.NewSequence();
					foreach (SceneComponentRecord componentRecord in objectRecord.Components)
					{
						components.Add(WriteComponent(componentRecord));
					}
					data.Set("components", components);
				}

				document.Records.Add(new AssetRecord
				{
					RecordType = GameObjectRecordType,
					Name = objectRecord.Name,
					Data = data,
				});
			}

			documentText = AssetDocumentFile.ToYaml(document);
			return true;
		}

		/// <summary>Reads a captured scene back out of an .assets document.</summary>
		public bool TryRead(string documentText, out SceneRecord record, out string errorText)
		{
			record = new SceneRecord();
			errorText = string.Empty;

			if (!AssetDocumentFile.TryParse(documentText, out AssetDocument document, out errorText))
			{
				return false;
			}

			if (!string.IsNullOrEmpty(document.Kind) && document.Kind != SceneDocumentKind)
			{
				errorText = "the .assets document is a '" + document.Kind + "' document, not a scene";
				return false;
			}

			record.Version = document.Version;
			foreach (AssetRecord assetRecord in document.Records)
			{
				if (assetRecord.RecordType != GameObjectRecordType)
				{
					// A scene document may hold other records; they are not objects
					// and the scene reader leaves them to whoever owns them.
					continue;
				}

				YamlValue data = assetRecord.Data;
				SceneObjectRecord objectRecord = new SceneObjectRecord
				{
					Name = assetRecord.Name,
					ActiveSelf = ReadBoolean(data, "activeSelf", true),
					Layer = ReadInteger(data, "layer", 0),
					ParentGameObjectHandle = (uint)ReadInteger(data, "parent", 0),
					ParentRecordIndex = ReadInteger(data, "parentIndex", -1),
					Transform = new TransformRecord(
						ReadVector(data, "localPosition", Vector3.Zero),
						ReadVector(data, "localRotation", Vector3.Zero),
						ReadVector(data, "localScale", Vector3.One),
						ReadVector(data, "worldPosition", Vector3.Zero),
						ReadVector(data, "worldRotation", Vector3.Zero),
						ReadVector(data, "worldScale", Vector3.One),
						ReadMatrix(data, "localToWorld")),
				};
				// A document may carry components this build does not know; the reader
				// keeps the ones it does and the rest are left to whoever owns them.
				YamlValue? componentsValue = data.GetMember("components");
				if (componentsValue != null && componentsValue.IsSequence)
				{
					for (int componentIndex = 0; componentIndex < componentsValue.ItemCount; ++componentIndex)
					{
						SceneComponentRecord? componentRecord = ReadComponent(componentsValue.GetItem(componentIndex));
						if (componentRecord != null)
						{
							objectRecord.Components.Add(componentRecord);
						}
					}
				}

				record.Objects.Add(objectRecord);
			}

			return true;
		}

		/// <summary>Renders one component as the mapping a scene document stores it in.</summary>
		private static YamlValue WriteComponent(SceneComponentRecord componentRecord)
		{
			YamlValue component = YamlValue.NewMapping();
			component.Set("type", YamlValue.NewString(componentRecord.ComponentType));

			switch (componentRecord.ComponentType)
			{
			case SceneComponentRecord.MeshFilterType:
				component.Set("meshName", YamlValue.NewString(componentRecord.MeshName));
				component.Set("vertices", WriteVectorSequence(componentRecord.MeshVertices));
				component.Set("normals", WriteVectorSequence(componentRecord.MeshNormals));
				component.Set("uv", WriteVector2Sequence(componentRecord.MeshUv));
				component.Set("triangles", WriteIntegerSequence(componentRecord.MeshTriangles));
				break;

			case SceneComponentRecord.CameraType:
				component.Set("fieldOfView", YamlValue.NewNumber(componentRecord.CameraFieldOfView));
				component.Set("nearClipPlane", YamlValue.NewNumber(componentRecord.CameraNearClipPlane));
				component.Set("farClipPlane", YamlValue.NewNumber(componentRecord.CameraFarClipPlane));
				break;

			default:
				// A renderer holds nothing of its own - it draws through the filter beside
				// it - so its presence IS the record.
				break;
			}

			return component;
		}

		/// <summary>Reads one component back, or null for a mapping that names no component.</summary>
		private static SceneComponentRecord? ReadComponent(YamlValue? componentValue)
		{
			if (componentValue == null || !componentValue.IsMapping)
			{
				return null;
			}

			string componentType = componentValue.GetMember("type")?.GetString() ?? string.Empty;
			if (string.IsNullOrEmpty(componentType))
			{
				return null;
			}

			SceneComponentRecord componentRecord = new SceneComponentRecord { ComponentType = componentType };
			switch (componentType)
			{
			case SceneComponentRecord.MeshFilterType:
				componentRecord.MeshName = componentValue.GetMember("meshName")?.GetString() ?? string.Empty;
				componentRecord.MeshVertices = ReadVectorSequence(componentValue.GetMember("vertices"));
				componentRecord.MeshNormals = ReadVectorSequence(componentValue.GetMember("normals"));
				componentRecord.MeshUv = ReadVector2Sequence(componentValue.GetMember("uv"));
				componentRecord.MeshTriangles = ReadIntegerSequence(componentValue.GetMember("triangles"));
				break;

			case SceneComponentRecord.CameraType:
				componentRecord.CameraFieldOfView = ReadNumber(componentValue, "fieldOfView", 60.0f);
				componentRecord.CameraNearClipPlane = ReadNumber(componentValue, "nearClipPlane", 0.1f);
				componentRecord.CameraFarClipPlane = ReadNumber(componentValue, "farClipPlane", 1000.0f);
				break;

			default:
				// Unknown to this build: the record is kept as "a component of this type",
				// which is what the restore reports rather than silently dropping it.
				break;
			}

			return componentRecord;
		}

		private static YamlValue WriteVectorSequence(Vector3[] values)
		{
			YamlValue sequence = YamlValue.NewSequence();
			foreach (Vector3 value in values)
			{
				sequence.Add(WriteVector(value));
			}
			return sequence;
		}

		private static YamlValue WriteVector2Sequence(Vector2[] values)
		{
			YamlValue sequence = YamlValue.NewSequence();
			foreach (Vector2 value in values)
			{
				sequence.Add(YamlValue.NewMapping()
					.Set("x", YamlValue.NewNumber(value.X))
					.Set("y", YamlValue.NewNumber(value.Y)));
			}
			return sequence;
		}

		private static YamlValue WriteIntegerSequence(uint[] values)
		{
			YamlValue sequence = YamlValue.NewSequence();
			foreach (uint value in values)
			{
				sequence.Add(YamlValue.NewInteger((int)value));
			}
			return sequence;
		}

		private static Vector3[] ReadVectorSequence(YamlValue? sequence)
		{
			if (sequence == null || !sequence.IsSequence)
			{
				return System.Array.Empty<Vector3>();
			}

			Vector3[] values = new Vector3[sequence.ItemCount];
			for (int valueIndex = 0; valueIndex < sequence.ItemCount; ++valueIndex)
			{
				YamlValue? item = sequence.GetItem(valueIndex);
				values[valueIndex] = item == null
					? Vector3.Zero
					: new Vector3(
						ReadNumber(item, "x", 0.0f),
						ReadNumber(item, "y", 0.0f),
						ReadNumber(item, "z", 0.0f));
			}
			return values;
		}

		private static Vector2[] ReadVector2Sequence(YamlValue? sequence)
		{
			if (sequence == null || !sequence.IsSequence)
			{
				return System.Array.Empty<Vector2>();
			}

			Vector2[] values = new Vector2[sequence.ItemCount];
			for (int valueIndex = 0; valueIndex < sequence.ItemCount; ++valueIndex)
			{
				YamlValue? item = sequence.GetItem(valueIndex);
				values[valueIndex] = item == null
					? Vector2.Zero
					: new Vector2(
						ReadNumber(item, "x", 0.0f),
						ReadNumber(item, "y", 0.0f));
			}
			return values;
		}

		private static uint[] ReadIntegerSequence(YamlValue? sequence)
		{
			if (sequence == null || !sequence.IsSequence)
			{
				return System.Array.Empty<uint>();
			}

			uint[] values = new uint[sequence.ItemCount];
			for (int valueIndex = 0; valueIndex < sequence.ItemCount; ++valueIndex)
			{
				YamlValue? item = sequence.GetItem(valueIndex);
				values[valueIndex] = item != null && item.TryGetInteger(out int value) ? (uint)value : 0u;
			}
			return values;
		}

		// -----------------------------------------------------------------
		// Fields
		// -----------------------------------------------------------------

		private static YamlValue WriteVector(Vector3 value)
		{
			return YamlValue.NewMapping()
				.Set("x", YamlValue.NewNumber(value.X))
				.Set("y", YamlValue.NewNumber(value.Y))
				.Set("z", YamlValue.NewNumber(value.Z));
		}

		private static Vector3 ReadVector(YamlValue data, string name, Vector3 fallback)
		{
			YamlValue? vector = data.GetMember(name);
			if (vector == null || !vector.IsMapping)
			{
				return fallback;
			}

			return new Vector3(
				ReadNumber(vector, "x", fallback.X),
				ReadNumber(vector, "y", fallback.Y),
				ReadNumber(vector, "z", fallback.Z));
		}

		/// <summary>
		/// A matrix as sixteen numbers in row order, which is how
		/// <see cref="Matrix4x4"/> lays its fields out - so the reader can put them
		/// back without transposing anything.
		/// </summary>
		private static YamlValue WriteMatrix(Matrix4x4 value)
		{
			YamlValue matrix = YamlValue.NewSequence();
			float[] components =
			{
				value.M11, value.M12, value.M13, value.M14,
				value.M21, value.M22, value.M23, value.M24,
				value.M31, value.M32, value.M33, value.M34,
				value.M41, value.M42, value.M43, value.M44,
			};
			foreach (float component in components)
			{
				matrix.Add(YamlValue.NewNumber(component));
			}
			return matrix;
		}

		private static Matrix4x4 ReadMatrix(YamlValue data, string name)
		{
			YamlValue? matrix = data.GetMember(name);
			if (matrix == null || !matrix.IsSequence || matrix.ItemCount < 16)
			{
				return Matrix4x4.Identity;
			}

			float[] components = new float[16];
			for (int componentIndex = 0; componentIndex < 16; ++componentIndex)
			{
				YamlValue? component = matrix.GetItem(componentIndex);
				if (component == null || !component.TryGetNumber(out float componentValue))
				{
					return Matrix4x4.Identity;
				}
				components[componentIndex] = componentValue;
			}

			return new Matrix4x4(
				components[0], components[1], components[2], components[3],
				components[4], components[5], components[6], components[7],
				components[8], components[9], components[10], components[11],
				components[12], components[13], components[14], components[15]);
		}

		private static float ReadNumber(YamlValue mapping, string name, float fallback)
		{
			YamlValue? value = mapping.GetMember(name);
			return value != null && value.TryGetNumber(out float number) ? number : fallback;
		}

		private static bool ReadBoolean(YamlValue mapping, string name, bool fallback)
		{
			YamlValue? value = mapping.GetMember(name);
			return value != null && value.TryGetBoolean(out bool boolean) ? boolean : fallback;
		}

		private static int ReadInteger(YamlValue mapping, string name, int fallback)
		{
			YamlValue? value = mapping.GetMember(name);
			return value != null && value.TryGetInteger(out int integer) ? integer : fallback;
		}
	}
}
