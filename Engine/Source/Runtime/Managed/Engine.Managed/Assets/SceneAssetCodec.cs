using System;
using System.Numerics;

using VspEngine.Serialization;

namespace VspEngine.Assets
{
	/// <summary>
	/// THE SCENE DOCUMENT CODEC: the ONE encoding of a scene, and the default codec
	/// <see cref="SceneAssetCodecs.Current"/> answers with.
	///
	/// The editor stores this document inside a standalone Scene .uassets package.
	/// Legacy .sceneasset and .assets source documents remain readable.
	///
	/// THE DOCUMENT IS INDEX-BASED AND HAS ONE PARENT LINK. A GameObject record's
	/// parent is the <c>parentIndex</c> member - its parent's POSITION in the
	/// document's object list - and nothing else. There is no second, handle-based
	/// parent member: a handle means nothing in another run, so a document that
	/// carried one would be claiming a hierarchy it cannot restore.
	///
	/// WHAT A RECORD HOLDS:
	///
	///   * a game object's name, activation, layer and both transform spaces;
	///   * its components, one typed record each: MeshFilter (with the mesh's
	///     geometry inline, which is what makes a scene self-contained),
	///     MeshRenderer (project material path or inline shader and overrides), Camera, DirectionalLight, Rigidbody,
	///     BoxCollider/SphereCollider/MeshCollider, and a Script record with its managed type.
	///
	/// THE DOCUMENT IS VERSIONED. <c>assets.version</c> is the container's version
	/// (<see cref="AssetDocument.CurrentVersion"/>) and <c>sections.scene.version</c>
	/// is the SCENE's version (<see cref="SceneRecord.CurrentVersion"/>); a document
	/// from a newer scene version is refused rather than silently written back as an
	/// older one. A version 1 scene (the format before lights/bodies/colliders and
	/// before the single parent link) still loads: it had no data this reader lost.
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

		/// <summary>New scenes are standalone packages.</summary>
		public const string FileExtension = AssetMetaDataFile.FileExtension;

		// Member names of the document, in one place: the writer and the reader must
		// agree, and a name typed twice is a name that can drift.
		private const string SceneSectionName = "scene";
		private const string VersionMember = "version";
		private const string ObjectCountMember = "objectCount";
		private const string ParentIndexMember = "parentIndex";
		private const string ComponentsMember = "components";
		private const string ComponentTypeMember = "type";
		private const string EnabledMember = "enabled";
		private const string MaterialMember = "material";
		private const string ShaderMember = "shader";
		private const string PropertiesMember = "properties";
		private const string KeywordsMember = "keywords";
		private const string PropertyNameMember = "name";
		private const string PropertyFloatMember = "float";
		private const string PropertyVectorMember = "vector";

		/// <summary>Whether a file can hold a scene. A package must also have type Scene.</summary>
		public static bool IsSceneExtension(string? extension) =>
			!string.IsNullOrEmpty(extension) &&
			(string.Equals(extension, FileExtension, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".sceneasset", StringComparison.OrdinalIgnoreCase) ||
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

			AssetSection sceneSection = new AssetSection { Name = SceneSectionName };
			sceneSection.Data.Set(ObjectCountMember, YamlValue.NewInteger(record.Objects.Count));
			// THE SCENE'S OWN VERSION, beside the container's: the envelope version says
			// how the document is stored, this one says what the scene inside it means.
			sceneSection.Data.Set(VersionMember, YamlValue.NewInteger(
				record.Version > 0 ? record.Version : SceneRecord.CurrentVersion));
			document.Sections.Add(sceneSection);

			for (int objectIndex = 0; objectIndex < record.Objects.Count; ++objectIndex)
			{
				SceneObjectRecord objectRecord = record.Objects[objectIndex];
				TransformRecord transform = objectRecord.Transform;

				YamlValue data = YamlValue.NewMapping();
				data.Set("activeSelf", YamlValue.NewBoolean(objectRecord.ActiveSelf));
				data.Set("layer", YamlValue.NewInteger(objectRecord.Layer));
				data.Set("localPosition", WriteVector(transform.LocalPosition));
				data.Set("localRotation", WriteVector(transform.LocalEulerAngles));
				data.Set("localScale", WriteVector(transform.LocalScale));
				data.Set("worldPosition", WriteVector(transform.WorldPosition));
				data.Set("worldRotation", WriteVector(transform.WorldEulerAngles));
				data.Set("worldScale", WriteVector(transform.WorldScale));
				data.Set("localToWorld", WriteMatrix(transform.LocalToWorld));

				// THE PARENT as a RECORD INDEX, which is the ONLY parent link a file can
				// carry: a handle means nothing in another run. This is the one member a
				// reader uses; there is deliberately no handle-based twin.
				data.Set(ParentIndexMember, YamlValue.NewInteger(objectRecord.ParentRecordIndex));

				// WHAT THE OBJECT IS MADE OF: the components the engine rebuilt a scene
				// from would otherwise be a scene of empty transforms.
				if (objectRecord.Components.Count > 0)
				{
					YamlValue components = YamlValue.NewSequence();
					foreach (SceneComponentRecord componentRecord in objectRecord.Components)
					{
						components.Add(WriteComponent(componentRecord));
					}
					data.Set(ComponentsMember, components);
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

			// THE SCENE'S OWN VERSION. A document written before the version member
			// existed is a version 1 scene; a document from the future is REFUSED, so
			// this build never rewrites data it does not understand as older data.
			int sceneVersion = SceneRecord.CurrentVersion;
			AssetSection? sceneSection = FindSceneSection(document);
			if (sceneSection == null || !ReadInteger(sceneSection.Data, VersionMember, out sceneVersion))
			{
				sceneVersion = 1;
			}
			if (sceneVersion < 1 || sceneVersion > SceneRecord.CurrentVersion)
			{
				errorText = "the scene document has version " + sceneVersion
					+ ", but this build reads versions 1 to " + SceneRecord.CurrentVersion;
				return false;
			}
			record.Version = sceneVersion;

			bool firstCamera = true;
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
					ParentRecordIndex = ReadInteger(data, ParentIndexMember, -1),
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
				YamlValue? componentsValue = data.GetMember(ComponentsMember);
				if (componentsValue != null && componentsValue.IsSequence)
				{
					for (int componentIndex = 0; componentIndex < componentsValue.ItemCount; ++componentIndex)
					{
						YamlValue? item = componentsValue.GetItem(componentIndex);
						SceneComponentRecord? componentRecord = ReadComponent(item);
						if (componentRecord?.ComponentType == SceneComponentRecord.CameraType && firstCamera)
						{
							// Legacy scenes without a main-camera flag used the first camera.
							if (item?.GetMember("isMain") == null) componentRecord.CameraIsMain = true;
							firstCamera = false;
						}
						if (componentRecord != null)
						{
							objectRecord.Components.Add(componentRecord);
						}
					}
				}

				record.Objects.Add(objectRecord);
			}

			// THE PARENT LINKS, checked once the whole object list is known: an index
			// that names no record, or the record itself, is not a hierarchy, so it is
			// dropped to "scene root" (and said) rather than handed to the restore.
			for (int objectIndex = 0; objectIndex < record.Objects.Count; ++objectIndex)
			{
				SceneObjectRecord objectRecord = record.Objects[objectIndex];
				if (objectRecord.ParentRecordIndex == -1)
				{
					continue;
				}
				if (objectRecord.ParentRecordIndex < 0 ||
					objectRecord.ParentRecordIndex >= record.Objects.Count ||
					objectRecord.ParentRecordIndex == objectIndex)
				{
					Debug.LogWarning("SceneAssetCodec: '" + objectRecord.Name + "' names parent record "
						+ objectRecord.ParentRecordIndex + ", which is not another object of the scene; it is read as a "
						+ "scene root.");
					objectRecord.ParentRecordIndex = -1;
				}
			}

			return true;
		}

		/// <summary>The scene section of a document, or null when it has none.</summary>
		private static AssetSection? FindSceneSection(AssetDocument document)
		{
			for (int sectionIndex = 0; sectionIndex < document.Sections.Count; ++sectionIndex)
			{
				if (string.Equals(document.Sections[sectionIndex].Name, SceneSectionName, StringComparison.Ordinal))
				{
					return document.Sections[sectionIndex];
				}
			}
			return null;
		}

		// -----------------------------------------------------------------
		// Components
		// -----------------------------------------------------------------

		/// <summary>Renders one component as the mapping a scene document stores it in.</summary>
		private static YamlValue WriteComponent(SceneComponentRecord componentRecord)
		{
			YamlValue component = YamlValue.NewMapping();
			component.Set(ComponentTypeMember, YamlValue.NewString(componentRecord.ComponentType));

			switch (componentRecord.ComponentType)
			{
			case SceneComponentRecord.MeshFilterType:
				WriteEnabled(component, componentRecord);
				if (componentRecord.MeshAsset.Length > 0)
				{
					component.Set("meshAsset", YamlValue.NewString(componentRecord.MeshAsset));
					if (componentRecord.MeshAssetGuid != Guid.Empty)
						component.Set("meshAssetGuid", YamlValue.NewString(componentRecord.MeshAssetGuid.ToString("D")));
					break;
				}
				component.Set("meshName", YamlValue.NewString(componentRecord.MeshName));
				component.Set("vertices", WriteVectorSequence(componentRecord.MeshVertices));
				component.Set("normals", WriteVectorSequence(componentRecord.MeshNormals));
				component.Set("uv", WriteVector2Sequence(componentRecord.MeshUv));
				component.Set("triangles", WriteIntegerSequence(componentRecord.MeshTriangles));
				break;

			case SceneComponentRecord.MeshRendererType:
				WriteEnabled(component, componentRecord);
				component.Set("renderable", YamlValue.NewBoolean(componentRecord.RendererIsRenderable));
				if (componentRecord.MaterialAssetPath.Length > 0)
					component.Set("materialAsset", YamlValue.NewString(componentRecord.MaterialAssetPath));
				else if (componentRecord.Material != null)
				{
					component.Set(MaterialMember, WriteMaterial(componentRecord.Material));
				}
				break;

			case SceneComponentRecord.CameraType:
				component.Set("isMain", YamlValue.NewBoolean(componentRecord.CameraIsMain));
				component.Set("projection", YamlValue.NewString(componentRecord.CameraProjectionMode.ToString()));
				component.Set("fieldOfView", YamlValue.NewNumber(componentRecord.CameraFieldOfView));
				component.Set("orthographicSize", YamlValue.NewNumber(componentRecord.CameraOrthographicSize));
				component.Set("nearClipPlane", YamlValue.NewNumber(componentRecord.CameraNearClipPlane));
				component.Set("farClipPlane", YamlValue.NewNumber(componentRecord.CameraFarClipPlane));
				break;

			case SceneComponentRecord.DirectionalLightType:
				WriteEnabled(component, componentRecord);
				component.Set("direction", WriteVector(componentRecord.LightDirection));
				component.Set("useTransformRotation", YamlValue.NewBoolean(componentRecord.LightUseTransformRotation));
				component.Set("color", WriteVector(componentRecord.LightColor));
				component.Set("intensity", YamlValue.NewNumber(componentRecord.LightIntensity));
				component.Set("isMain", YamlValue.NewBoolean(componentRecord.LightIsMain));
				break;

			case SceneComponentRecord.RigidbodyType:
				component.Set("mass", YamlValue.NewNumber(componentRecord.BodyMass));
				component.Set("isKinematic", YamlValue.NewBoolean(componentRecord.BodyIsKinematic));
				component.Set("useGravity", YamlValue.NewBoolean(componentRecord.BodyUseGravity));
				component.Set("gravityScale", YamlValue.NewNumber(componentRecord.BodyGravityScale));
				component.Set("freezeRotation", YamlValue.NewBoolean(componentRecord.BodyFreezeRotation));
				component.Set("linearDrag", YamlValue.NewNumber(componentRecord.BodyLinearDrag));
				component.Set("angularDrag", YamlValue.NewNumber(componentRecord.BodyAngularDrag));
				break;

			case SceneComponentRecord.BoxColliderType:
				WriteColliderCommon(component, componentRecord);
				component.Set("halfExtents", WriteVector(componentRecord.BoxHalfExtents));
				break;

			case SceneComponentRecord.SphereColliderType:
				WriteColliderCommon(component, componentRecord);
				component.Set("radius", YamlValue.NewNumber(componentRecord.SphereRadius));
				break;

			case SceneComponentRecord.MeshColliderType:
				WriteColliderCommon(component, componentRecord);
				// INFORMATIONAL: managed code cannot read the positions or indices of a
				// mesh collider, so these counts are what the document can say about the
				// shape it had. The restore creates the shape and reports the loss.
				component.Set("vertices", WriteVectorSequence(componentRecord.MeshVertices));
				component.Set("triangles", WriteIntegerSequence(componentRecord.MeshTriangles));
				component.Set("meshVertexCount", YamlValue.NewInteger(componentRecord.MeshColliderVertexCount));
				component.Set("meshTriangleCount", YamlValue.NewInteger(componentRecord.MeshColliderTriangleCount));
				break;

			case SceneComponentRecord.ScriptType:
				WriteEnabled(component, componentRecord);
				component.Set("scriptType", YamlValue.NewString(componentRecord.ScriptTypeName));
				break;

			default:
				// A record whose kind this build does not know is written as its type
				// alone: the document still says the object HAD it, and a newer reader
				// can read back what its own writer put there.
				break;
			}

			return component;
		}

		/// <summary>Writes the enable state of the component kinds that have one.</summary>
		private static void WriteEnabled(YamlValue component, SceneComponentRecord componentRecord)
		{
			component.Set(EnabledMember, YamlValue.NewBoolean(componentRecord.Enabled));
		}

		/// <summary>Writes what every collider shape shares: placement and surface.</summary>
		private static void WriteColliderCommon(YamlValue component, SceneComponentRecord componentRecord)
		{
			component.Set("center", WriteVector(componentRecord.ColliderCenter));
			component.Set("restitution", YamlValue.NewNumber(componentRecord.ColliderRestitution));
			component.Set("friction", YamlValue.NewNumber(componentRecord.ColliderFriction));
		}

		/// <summary>Writes a material: the shader it NAMES and the values it overrides.</summary>
		private static YamlValue WriteMaterial(SceneMaterialRecord materialRecord)
		{
			YamlValue material = YamlValue.NewMapping();
			material.Set(ShaderMember, YamlValue.NewString(materialRecord.ShaderName));

			if (materialRecord.Properties.Count > 0)
			{
				YamlValue properties = YamlValue.NewSequence();
				foreach (SceneMaterialPropertyRecord propertyRecord in materialRecord.Properties)
				{
					YamlValue property = YamlValue.NewMapping();
					property.Set(PropertyNameMember, YamlValue.NewString(propertyRecord.Name));
					if (propertyRecord.IsVector)
					{
						property.Set(PropertyVectorMember, WriteVector4(propertyRecord.VectorValue));
					}
					else
					{
						property.Set(PropertyFloatMember, YamlValue.NewNumber(propertyRecord.FloatValue));
					}
					properties.Add(property);
				}
				material.Set(PropertiesMember, properties);
			}

			if (materialRecord.Keywords.Count > 0)
			{
				YamlValue keywords = YamlValue.NewSequence();
				foreach (string keyword in materialRecord.Keywords)
				{
					keywords.Add(YamlValue.NewString(keyword));
				}
				material.Set(KeywordsMember, keywords);
			}

			return material;
		}

		/// <summary>Reads one component back, or null for a mapping that names no component.</summary>
		private static SceneComponentRecord? ReadComponent(YamlValue? componentValue)
		{
			if (componentValue == null || !componentValue.IsMapping)
			{
				return null;
			}

			string componentType = componentValue.GetMember(ComponentTypeMember)?.GetString() ?? string.Empty;
			if (string.IsNullOrEmpty(componentType))
			{
				return null;
			}

			SceneComponentRecord componentRecord = new SceneComponentRecord { ComponentType = componentType };
			switch (componentType)
			{
			case SceneComponentRecord.MeshFilterType:
				componentRecord.Enabled = ReadBoolean(componentValue, EnabledMember, true);
				componentRecord.MeshAsset = componentValue.GetMember("meshAsset")?.GetString() ?? string.Empty;
				if (Guid.TryParse(componentValue.GetMember("meshAssetGuid")?.GetString(), out Guid id))
					componentRecord.MeshAssetGuid = id;
				componentRecord.MeshName = componentValue.GetMember("meshName")?.GetString() ?? string.Empty;
				componentRecord.MeshVertices = ReadVectorSequence(componentValue.GetMember("vertices"));
				componentRecord.MeshNormals = ReadVectorSequence(componentValue.GetMember("normals"));
				componentRecord.MeshUv = ReadVector2Sequence(componentValue.GetMember("uv"));
				componentRecord.MeshTriangles = ReadIntegerSequence(componentValue.GetMember("triangles"));
				break;

			case SceneComponentRecord.MeshRendererType:
				componentRecord.Enabled = ReadBoolean(componentValue, EnabledMember, true);
				componentRecord.RendererIsRenderable = ReadBoolean(componentValue, "renderable", true);
				componentRecord.MaterialAssetPath = componentValue.GetMember("materialAsset")?.GetString() ?? string.Empty;
				componentRecord.Material = ReadMaterial(componentValue.GetMember(MaterialMember));
				break;

			case SceneComponentRecord.CameraType:
				componentRecord.CameraIsMain = ReadBoolean(componentValue, "isMain", false);
				componentRecord.CameraProjectionMode = componentValue.GetMember("projection")?.GetString() switch
				{
					"Orthographic" => CameraProjectionMode.Orthographic,
					"Physical" => CameraProjectionMode.Physical,
					_ => CameraProjectionMode.Perspective,
				};
				componentRecord.CameraFieldOfView = ReadNumber(componentValue, "fieldOfView", 60.0f);
				componentRecord.CameraOrthographicSize = ReadNumber(componentValue, "orthographicSize", 1.0f);
				componentRecord.CameraNearClipPlane = ReadNumber(componentValue, "nearClipPlane", 0.1f);
				componentRecord.CameraFarClipPlane = ReadNumber(componentValue, "farClipPlane", 1000.0f);
				break;

			case SceneComponentRecord.DirectionalLightType:
				componentRecord.Enabled = ReadBoolean(componentValue, EnabledMember, true);
				componentRecord.LightDirection = ReadVector(componentValue, "direction", new Vector3(0.0f, -1.0f, 0.0f));
				componentRecord.LightUseTransformRotation = ReadBoolean(componentValue, "useTransformRotation", true);
				componentRecord.LightColor = ReadVector(componentValue, "color", Vector3.One);
				componentRecord.LightIntensity = ReadNumber(componentValue, "intensity", 1.0f);
				componentRecord.LightIsMain = ReadBoolean(componentValue, "isMain", false);
				break;

			case SceneComponentRecord.RigidbodyType:
				componentRecord.BodyMass = ReadNumber(componentValue, "mass", PhysicsSettings.NewBody.Mass);
				componentRecord.BodyIsKinematic = ReadBoolean(componentValue, "isKinematic", false);
				componentRecord.BodyUseGravity = ReadBoolean(componentValue, "useGravity", PhysicsSettings.NewBody.UseGravity != 0);
				componentRecord.BodyGravityScale = ReadNumber(componentValue, "gravityScale", PhysicsSettings.NewBody.GravityScale);
				componentRecord.BodyFreezeRotation = ReadBoolean(componentValue, "freezeRotation", false);
				componentRecord.BodyLinearDrag = ReadNumber(componentValue, "linearDrag", PhysicsSettings.NewBody.LinearDrag);
				componentRecord.BodyAngularDrag = ReadNumber(componentValue, "angularDrag", PhysicsSettings.NewBody.AngularDrag);
				break;

			case SceneComponentRecord.BoxColliderType:
				ReadColliderCommon(componentValue, componentRecord);
				componentRecord.BoxHalfExtents = ReadVector(componentValue, "halfExtents", new Vector3(PhysicsSettings.NewCollider.HalfX,
					PhysicsSettings.NewCollider.HalfY, PhysicsSettings.NewCollider.HalfZ));
				break;

			case SceneComponentRecord.SphereColliderType:
				ReadColliderCommon(componentValue, componentRecord);
				componentRecord.SphereRadius = ReadNumber(componentValue, "radius", PhysicsSettings.NewCollider.Radius);
				break;

			case SceneComponentRecord.MeshColliderType:
				ReadColliderCommon(componentValue, componentRecord);
				componentRecord.MeshVertices = ReadVectorSequence(componentValue.GetMember("vertices"));
				componentRecord.MeshTriangles = ReadIntegerSequence(componentValue.GetMember("triangles"));
				componentRecord.MeshColliderVertexCount = ReadInteger(componentValue, "meshVertexCount", 0);
				componentRecord.MeshColliderTriangleCount = ReadInteger(componentValue, "meshTriangleCount", 0);
				break;

			case SceneComponentRecord.ScriptType:
				componentRecord.Enabled = ReadBoolean(componentValue, EnabledMember, true);
				componentRecord.ScriptTypeName = componentValue.GetMember("scriptType")?.GetString() ?? string.Empty;
				break;

			default:
				// Unknown to this build: the record is kept as "a component of this type",
				// which is what the restore reports rather than silently dropping it.
				break;
			}

			return componentRecord;
		}

		/// <summary>Reads what every collider shape shares: placement and surface.</summary>
		private static void ReadColliderCommon(YamlValue componentValue, SceneComponentRecord componentRecord)
		{
			componentRecord.ColliderCenter = ReadVector(componentValue, "center", Vector3.Zero);
			componentRecord.ColliderRestitution = ReadNumber(componentValue, "restitution", PhysicsSettings.NewCollider.Restitution);
			componentRecord.ColliderFriction = ReadNumber(componentValue, "friction", PhysicsSettings.NewCollider.Friction);
		}

		/// <summary>Reads a material mapping, or null when the renderer has none.</summary>
		private static SceneMaterialRecord? ReadMaterial(YamlValue? materialValue)
		{
			if (materialValue == null || !materialValue.IsMapping)
			{
				return null;
			}

			SceneMaterialRecord materialRecord = new SceneMaterialRecord
			{
				ShaderName = materialValue.GetMember(ShaderMember)?.GetString() ?? string.Empty,
			};

			YamlValue? propertiesValue = materialValue.GetMember(PropertiesMember);
			if (propertiesValue != null && propertiesValue.IsSequence)
			{
				for (int propertyIndex = 0; propertyIndex < propertiesValue.ItemCount; ++propertyIndex)
				{
					YamlValue? propertyValue = propertiesValue.GetItem(propertyIndex);
					if (propertyValue == null || !propertyValue.IsMapping)
					{
						continue;
					}

					SceneMaterialPropertyRecord propertyRecord = new SceneMaterialPropertyRecord
					{
						Name = propertyValue.GetMember(PropertyNameMember)?.GetString() ?? string.Empty,
					};
					YamlValue? vectorValue = propertyValue.GetMember(PropertyVectorMember);
					if (vectorValue != null && vectorValue.IsMapping)
					{
						propertyRecord.IsVector = true;
						propertyRecord.VectorValue = ReadVector4(propertyValue, PropertyVectorMember, Vector4.Zero);
					}
					else
					{
						propertyRecord.IsVector = false;
						propertyRecord.FloatValue = ReadNumber(propertyValue, PropertyFloatMember, 0.0f);
					}

					if (!string.IsNullOrEmpty(propertyRecord.Name))
					{
						materialRecord.Properties.Add(propertyRecord);
					}
				}
			}

			YamlValue? keywordsValue = materialValue.GetMember(KeywordsMember);
			if (keywordsValue != null && keywordsValue.IsSequence)
			{
				for (int keywordIndex = 0; keywordIndex < keywordsValue.ItemCount; ++keywordIndex)
				{
					string keyword = keywordsValue.GetItem(keywordIndex)?.GetString() ?? string.Empty;
					if (!string.IsNullOrEmpty(keyword))
					{
						materialRecord.Keywords.Add(keyword);
					}
				}
			}

			return materialRecord;
		}

		// -----------------------------------------------------------------
		// Sequences
		// -----------------------------------------------------------------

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

		private static YamlValue WriteVector4(Vector4 value)
		{
			return YamlValue.NewMapping()
				.Set("x", YamlValue.NewNumber(value.X))
				.Set("y", YamlValue.NewNumber(value.Y))
				.Set("z", YamlValue.NewNumber(value.Z))
				.Set("w", YamlValue.NewNumber(value.W));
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

		private static Vector4 ReadVector4(YamlValue data, string name, Vector4 fallback)
		{
			YamlValue? vector = data.GetMember(name);
			if (vector == null || !vector.IsMapping)
			{
				return fallback;
			}

			return new Vector4(
				ReadNumber(vector, "x", fallback.X),
				ReadNumber(vector, "y", fallback.Y),
				ReadNumber(vector, "z", fallback.Z),
				ReadNumber(vector, "w", fallback.W));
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

		private static bool ReadInteger(YamlValue mapping, string name, out int value)
		{
			YamlValue? member = mapping.GetMember(name);
			if (member != null && member.TryGetInteger(out value))
			{
				return true;
			}
			value = 0;
			return false;
		}
	}
}
