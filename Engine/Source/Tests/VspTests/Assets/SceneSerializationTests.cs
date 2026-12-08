using System;
using System.IO;
using System.Numerics;
using System.Text;

using VspEditor;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;

namespace VspTests
{
	/// <summary>
	/// ASKS THE ONE SCENE DOCUMENT TO ANSWER FOR ITSELF.
	///
	/// M-06's acceptance test: the scene is ONE document (the .assets YAML the
	/// engine's codec encodes), and a scene that is saved and reloaded keeps the
	/// hierarchy, the record indices, the components, a light, a rigidbody and a
	/// collider. The suite checks, in order:
	///
	///   1. THE DOCUMENT: a synthetic scene carrying EVERY component kind round-trips
	///      through the codec with every field compared, and the document carries ONE
	///      parent link (a record index), never a live handle;
	///   2. THE VERSIONS: a newer scene document is refused, and a version 1 document
	///      (the format before the version member) still loads;
	///   3. THE LEGACY IMPORTER: the old JSON scene is read ONCE, flat and without
	///      components, with the loss reported; the authoritative parser REFUSES it
	///      and names the importer;
	///   4. THE LIVE ROUND TRIP: a real scene - hierarchy, mesh, light, rigidbody,
	///      collider - is saved, reloaded and restored, and the recaptured scene
	///      equals the saved one;
	///   5. THE EDITOR PATH: the editor opens, saves and reopens that scene through the
	///      same API and the scene is stable;
	///   6. THE GAME PATH: with NO editor codec registered, a game still loads the
	///      editor-saved scene through the engine's built-in codec.
	/// </summary>
	public static class SceneSerializationSelfTest
	{
		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			void ReportDetail(string detail)
			{
				if (!string.IsNullOrEmpty(detail))
				{
					report.Append("         ").Append(detail).Append('\n');
				}
			}

			// -----------------------------------------------------------------
			// 1 - the document: every component kind, one parent link
			// -----------------------------------------------------------------

			SceneRecord record = BuildSyntheticScene();
			SceneAssetCodec codec = new SceneAssetCodec();
			bool didWrite = codec.TryWrite(record, out string documentText, out string writeError);
			Check(didWrite && documentText.Length > 0,
				"a scene carrying every component kind is written as one scene document");

			// ONE PARENT LINK: the record index, not a run-local handle. The two names
			// the old document had must not come back.
			Check(documentText.Contains("parentIndex", StringComparison.Ordinal) &&
				!documentText.Contains("parent:", StringComparison.Ordinal) &&
				!documentText.Contains("parentGameObjectHandle", StringComparison.Ordinal),
				"the scene document carries ONE parent link, as a record index");

			// THE SCENE'S OWN VERSION is beside the container's, so a reader can tell a
			// document whose scene semantics it understands.
			Check(documentText.Contains("kind: Scene", StringComparison.Ordinal) &&
				documentText.Contains("version: 2", StringComparison.Ordinal),
				"the scene document names its kind and its scene version");

			bool didRead = codec.TryRead(documentText, out SceneRecord reloaded, out string readError);
			Check(didRead && reloaded.Objects.Count == record.Objects.Count && reloaded.Version == SceneRecord.CurrentVersion,
				"the scene document is read back with its objects and version");

			string difference = DescribeDifference(record, reloaded);
			Check(difference.Length == 0,
				"every object, parent link, transform and component field survives the document round trip");
			ReportDetail(difference);

			// -----------------------------------------------------------------
			// 2 - the versions
			// -----------------------------------------------------------------

			// DOCUMENTED DELIBERATE ERRORS: the checks below feed documents that MUST be
			// refused, and the engine logs an error where it detects one.
			Debug.Log("Editor: the errors logged until the next self-test summary are DELIBERATE: "
				+ "the scene-serialization self-test is proving that unsupported documents are refused.");

			string futureDocument =
				"assets:\n" +
				"  version: 1\n" +
				"  kind: Scene\n" +
				"records: []\n" +
				"sections:\n" +
				"  - name: scene\n" +
				"    data:\n" +
				"      version: 99\n" +
				"      objectCount: 0\n";
			bool futureRefused = !codec.TryRead(futureDocument, out SceneRecord _, out string futureError) &&
				futureError.Contains("99", StringComparison.Ordinal);
			Check(futureRefused, "a scene document from a newer version is refused, with its version in the reason");

			// A VERSION 1 DOCUMENT is the format before lights/bodies/colliders and before
			// the scene version member: it had no data this reader lost, so it loads.
			string versionOneDocument =
				"assets:\n" +
				"  version: 1\n" +
				"  kind: Scene\n" +
				"records:\n" +
				"  - type: GameObject\n" +
				"    name: Old Root\n" +
				"    data:\n" +
				"      activeSelf: true\n" +
				"      layer: 2\n" +
				"      parent: 0\n" +
				"      parentIndex: -1\n" +
				"sections:\n" +
				"  - name: scene\n" +
				"    data:\n" +
				"      objectCount: 1\n";
			bool versionOneLoaded = codec.TryRead(versionOneDocument, out SceneRecord versionOneRecord, out string versionOneError) &&
				versionOneRecord.Version == 1 && versionOneRecord.Objects.Count == 1 && versionOneRecord.Objects[0].Layer == 2;
			Check(versionOneLoaded, "a version 1 scene document still loads");
			ReportDetail(versionOneLoaded ? string.Empty : versionOneError);

			// -----------------------------------------------------------------
			// 3 - the one-way importer for the old JSON scene
			// -----------------------------------------------------------------

			string legacyJson =
				"{ \"version\": 1, \"objectCount\": 2, \"objects\": [" +
				"{ \"name\": \"OldRoot\", \"activeSelf\": true, \"layer\": 3, \"parentGameObjectHandle\": 0, " +
				"\"localPosition\": { \"x\": 1.5, \"y\": 2.5, \"z\": 3.5 }, " +
				"\"localRotation\": { \"x\": 10.0, \"y\": 20.0, \"z\": 30.0 }, " +
				"\"localScale\": { \"x\": 2.0, \"y\": 2.0, \"z\": 2.0 }, " +
				"\"worldPosition\": { \"x\": 4.0, \"y\": 5.0, \"z\": 6.0 }, " +
				"\"worldRotation\": { \"x\": 0.0, \"y\": 0.0, \"z\": 0.0 }, " +
				"\"worldScale\": { \"x\": 1.0, \"y\": 1.0, \"z\": 1.0 } }, " +
				"{ \"name\": \"OldChild\", \"activeSelf\": false, \"layer\": 5, \"parentGameObjectHandle\": 4242, " +
				"\"localPosition\": { \"x\": -1.0, \"y\": -2.0, \"z\": -3.0 }, " +
				"\"localRotation\": { \"x\": 0.0, \"y\": 0.0, \"z\": 0.0 }, " +
				"\"localScale\": { \"x\": 1.0, \"y\": 1.0, \"z\": 1.0 }, " +
				"\"worldPosition\": { \"x\": 0.0, \"y\": 0.0, \"z\": 0.0 }, " +
				"\"worldRotation\": { \"x\": 0.0, \"y\": 0.0, \"z\": 0.0 }, " +
				"\"worldScale\": { \"x\": 1.0, \"y\": 1.0, \"z\": 1.0 } } ] }";

			bool didImport = SceneSerializer.TryImportLegacyJsonScene(legacyJson, out SceneRecord imported, out string importError);
			Check(didImport && imported.Objects.Count == 2 && imported.ImportedFromLegacyJson &&
				imported.Objects[0].Name == "OldRoot" &&
				imported.Objects[0].Transform.LocalPosition == new Vector3(1.5f, 2.5f, 3.5f) &&
				imported.Objects[1].ParentRecordIndex == -1,
				"the old JSON scene is imported ONCE, with its objects and transforms and a flat hierarchy");
			ReportDetail(didImport ? string.Empty : importError);

			bool versionRefused = !SceneSerializer.TryImportLegacyJsonScene(
					"{ \"version\": 9, \"objects\": [] }", out SceneRecord _, out string legacyVersionError) &&
				legacyVersionError.Contains("version 9", StringComparison.Ordinal);
			Check(versionRefused, "a JSON scene from another version is refused, with its version in the reason");

			bool jsonRefusedByParser = !SceneSerializer.TryParseScene(legacyJson, out SceneRecord _, out string parserError) &&
				parserError.Contains("TryImportLegacyJsonScene", StringComparison.Ordinal);
			Check(jsonRefusedByParser, "the authoritative scene parser REFUSES the old JSON and names the importer");

			// -----------------------------------------------------------------
			// 4 - the live round trip
			// -----------------------------------------------------------------

			string? scratchDirectory = EditorApplication.TemporaryDirectory.Create("scene-serialization");
			if (scratchDirectory == null)
			{
				Check(false, "a scratch directory could not be created, so the live scene could not be round-tripped");
				report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount)
					.Append(" check(s) passed\n");
				reportText = report.ToString();
				return failedCheckCount;
			}

			Project previousProject = Project.Current;
			SceneRecord previousScene = SceneSerializer.CaptureScene();
			try
			{
				// A REAL SCENE with everything M-06 has to keep: a hierarchy (a child under
				// a parent, so a parent RECORD INDEX exists), geometry, a material-less
				// renderer, a directional light, a rigidbody and a box collider.
				bool didBuild = BuildLiveScene();
				Check(didBuild, "a live scene with a hierarchy, a light, a rigidbody and a collider is created");
				if (didBuild)
				{
					SceneRecord expected = SceneSerializer.CaptureScene();
					string scenePath = Path.Combine(scratchDirectory, "RoundTrip.assets");

					Check(SceneSerializer.SaveScene(scenePath, out string saveError) && File.Exists(scenePath),
						"the live scene is saved as the scene document");
					string savedText = File.ReadAllText(scenePath);
					Check(!savedText.Contains("parentGameObjectHandle", StringComparison.Ordinal) &&
						!savedText.Contains("parent:", StringComparison.Ordinal),
						"the saved scene document carries no run-local parent handle");

					bool didLoad = SceneSerializer.TryLoadScene(scenePath, out SceneRecord loaded, out string loadError);
					string loadedDifference = didLoad ? DescribeDifference(expected, loaded) : "the scene could not be read";
					Check(didLoad && loadedDifference.Length == 0,
						"the saved scene is read back with its record indices, parent links and component data");
					ReportDetail(didLoad ? loadedDifference : loadError);

					bool didRestore = SceneSerializer.RestoreScene(loaded, true, out string restoreError);
					SceneRecord recaptured = SceneSerializer.CaptureScene();
					string restoreDifference = didRestore ? DescribeDifference(expected, recaptured) : restoreError;
					Check(didRestore && restoreDifference.Length == 0,
						"the restored scene recaptures identically - hierarchy, light, body and collider included");
					ReportDetail(restoreDifference);

					// -----------------------------------------------------------------
					// 5 - the editor open/save/reopen path
					// -----------------------------------------------------------------

					// THE EDITOR'S OWN ENTRY POINTS, with a scratch project naming the file
					// this suite just wrote: open is the engine's TryLoadScene, save is the
					// engine's SaveScene, so no second reader exists to disagree.
					Project scratchProject = Project.Defaults.Clone();
					scratchProject.ProjectName = "SceneSerializationSelfTest";
					scratchProject.AssetDirectory = scratchDirectory;
					scratchProject.DefaultSceneAssetPath = scenePath;
					Project.Publish(scratchProject);

					bool didOpen = EditorApplication.LoadDefaultScene(true, out string openError);
					Check(didOpen, "the editor opens a scene through the one scene document");
					ReportDetail(didOpen ? string.Empty : openError);

					bool didSave = EditorApplication.SaveScene();
					Check(didSave, "the editor saves the scene it opened through the one scene document");

					bool didReopen = EditorApplication.LoadDefaultScene(true, out string reopenError);
					string reopenDifference = didReopen
						? DescribeDifference(expected, SceneSerializer.CaptureScene())
						: reopenError;
					Check(didReopen && reopenDifference.Length == 0,
						"editor open-save-reopen is stable: the scene is unchanged by the round trip");
					ReportDetail(reopenDifference);

					// A NEW SCENE the editor creates is ALREADY the scene document: the
					// create operation goes through the same codec, so the empty scene loads
					// with the current version instead of being a kind-only container.
					string newScenePath = Path.Combine(scratchDirectory, "Created.assets");
					bool didCreateScene = ProjectAssets.Create("Scene", newScenePath, out string createError);
					bool didLoadCreated = didCreateScene &&
						SceneSerializer.TryLoadScene(newScenePath, out SceneRecord createdRecord, out string createdLoadError) &&
						createdRecord.Version == SceneRecord.CurrentVersion &&
						createdRecord.Objects.Count == 0;
					Check(didLoadCreated, "the editor creates a new scene as the versioned scene document, and it loads");
					ReportDetail(didCreateScene ? string.Empty : createError);

					// -----------------------------------------------------------------
					// 6 - a game loads an editor-saved scene
					// -----------------------------------------------------------------

					// A GAME HAS NO EDITOR TO REGISTER A CODEC. Setting the published codec to
					// null restores the engine's built-in one, which is what a game gets.
					SceneAssetCodecs.Current = null;
					bool didGameLoad = SceneSerializer.TryLoadScene(scenePath, out SceneRecord gameRecord, out string gameError);
					bool didGameRestore = didGameLoad && SceneSerializer.RestoreScene(gameRecord, true, out _);
					string gameDifference = didGameRestore ? DescribeDifference(expected, SceneSerializer.CaptureScene()) : gameError;
					Check(didGameRestore && gameDifference.Length == 0,
						"a game with no editor codec registered loads and restores the editor-saved scene");
					ReportDetail(gameDifference);
				}
			}
			finally
			{
				Project.Publish(previousProject);
				// The engine's own codec is the default; leaving the published slot empty is
				// exactly what a game run looks like.
				SceneAssetCodecs.Current = null;
				SceneSerializer.RestoreScene(previousScene, true, out _);
				EditorApplication.TemporaryDirectory.Delete(scratchDirectory);
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount)
				.Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		/// <summary>
		/// A synthetic scene with EVERY kind of component the document describes, so the
		/// codec can be compared field by field without needing a live engine object.
		/// </summary>
		private static SceneRecord BuildSyntheticScene()
		{
			SceneRecord record = new SceneRecord();

			Matrix4x4 rootMatrix = new Matrix4x4(
				1.0f, 2.0f, 3.0f, 4.0f,
				5.0f, 6.0f, 7.0f, 8.0f,
				9.0f, 10.0f, 11.0f, 12.0f,
				13.0f, 14.0f, 15.0f, 16.0f);

			SceneObjectRecord root = new SceneObjectRecord
			{
				Name = "Synthetic Root",
				ActiveSelf = true,
				Layer = 3,
				ParentRecordIndex = -1,
				Transform = new TransformRecord(
					new Vector3(1.5f, 2.5f, 3.5f),
					new Vector3(10.0f, 20.0f, 30.0f),
					new Vector3(2.0f, 2.0f, 2.0f),
					new Vector3(4.5f, 5.5f, 6.5f),
					new Vector3(40.0f, 50.0f, 60.0f),
					new Vector3(0.5f, 0.5f, 0.5f),
					rootMatrix),
			};

			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.MeshFilterType,
				Enabled = false,
				MeshName = "Synthetic Mesh",
				MeshVertices = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY },
				MeshNormals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
				MeshUv = new[] { Vector2.Zero, new Vector2(1.0f, 0.0f), new Vector2(0.0f, 1.0f) },
				MeshTriangles = new[] { 0u, 1u, 2u },
			});

			SceneMaterialRecord material = new SceneMaterialRecord { ShaderName = "LitCube" };
			material.Properties.Add(new SceneMaterialPropertyRecord
			{
				Name = "_BaseColor",
				IsVector = true,
				VectorValue = new Vector4(0.25f, 0.5f, 0.75f, 1.0f),
			});
			material.Properties.Add(new SceneMaterialPropertyRecord
			{
				Name = "_Metallic",
				IsVector = false,
				FloatValue = 0.125f,
			});
			material.Keywords.Add("_NORMALMAP");
			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.MeshRendererType,
				Enabled = true,
				RendererIsRenderable = false,
				Material = material,
			});

			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.CameraType,
				CameraFieldOfView = 47.5f,
				CameraNearClipPlane = 0.25f,
				CameraFarClipPlane = 4321.0f,
			});

			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.DirectionalLightType,
				Enabled = true,
				LightDirection = new Vector3(0.0f, -0.5f, -0.5f),
				LightUseTransformRotation = false,
				LightColor = new Vector3(1.0f, 0.75f, 0.5f),
				LightIntensity = 2.5f,
				LightIsMain = true,
			});

			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.RigidbodyType,
				BodyMass = 3.25f,
				BodyIsKinematic = true,
				BodyUseGravity = false,
				BodyGravityScale = 0.5f,
				BodyFreezeRotation = true,
				BodyLinearDrag = 0.125f,
				BodyAngularDrag = 0.25f,
			});

			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.BoxColliderType,
				ColliderCenter = new Vector3(0.0f, 1.0f, 0.0f),
				ColliderRestitution = 0.25f,
				ColliderFriction = 0.75f,
				BoxHalfExtents = new Vector3(0.5f, 1.5f, 0.25f),
			});

			root.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.SphereColliderType,
				ColliderCenter = new Vector3(0.0f, 2.0f, 0.0f),
				ColliderRestitution = 0.5f,
				ColliderFriction = 0.25f,
				SphereRadius = 1.25f,
			});

			SceneObjectRecord child = new SceneObjectRecord
			{
				Name = "Synthetic Child",
				ActiveSelf = false,
				Layer = 7,
				ParentRecordIndex = 0,
				Transform = new TransformRecord(
					new Vector3(-1.0f, -2.0f, -3.0f),
					new Vector3(5.0f, 6.0f, 7.0f),
					Vector3.One,
					new Vector3(-4.0f, -5.0f, -6.0f),
					new Vector3(15.0f, 16.0f, 17.0f),
					Vector3.One,
					Matrix4x4.Identity),
			};
			child.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.MeshColliderType,
				ColliderCenter = new Vector3(0.5f, 0.0f, 0.0f),
				ColliderRestitution = 0.125f,
				ColliderFriction = 0.875f,
				MeshColliderVertexCount = 8,
				MeshColliderTriangleCount = 12,
			});
			child.Components.Add(new SceneComponentRecord
			{
				ComponentType = SceneComponentRecord.ScriptType,
				ScriptTypeName = "Assembly.Assets.Scripts.CubeController",
			});

			record.Objects.Add(root);
			record.Objects.Add(child);
			return record;
		}

		/// <summary>
		/// Builds the live scene the round trip is about: a parent and a child, the
		/// child carrying a box collider and a rigidbody, the parent carrying a cube's
		/// mesh components and a directional light. False when the engine refused an
		/// object (the suite reports that as its failure).
		/// </summary>
		private static bool BuildLiveScene()
		{
			SceneSerializer.DestroyAllGameObjects();

			GameObject? root = GameObject.Create("RoundTrip Root");
			GameObject? child = GameObject.Create("RoundTrip Child");
			if (root == null || child == null)
			{
				return false;
			}

			root.Transform.LocalPosition = new Vector3(1.0f, 2.0f, 3.0f);
			root.Transform.LocalEulerAngles = new Vector3(0.0f, 45.0f, 0.0f);
			child.Transform.LocalPosition = new Vector3(0.5f, 1.5f, -0.5f);
			child.Transform.LocalEulerAngles = new Vector3(5.0f, 10.0f, 15.0f);
			child.Transform.LocalScale = new Vector3(2.0f, 2.0f, 2.0f);
			if (!child.Transform.SetParent(root.Transform, false))
			{
				return false;
			}

			MeshFilter? meshFilter = MeshFilter.Create(root);
			if (meshFilter == null)
			{
				return false;
			}
			meshFilter.Mesh = Mesh.CreateCube(1.0f);
			if (MeshRenderer.Create(root) == null)
			{
				return false;
			}

			DirectionalLight? light = DirectionalLight.Create(root);
			if (light == null)
			{
				return false;
			}
			light.Direction = new Vector3(0.0f, -0.5f, -0.75f);
			light.UseTransformRotation = false;
			light.Color = new Color(1.0f, 0.75f, 0.5f);
			light.Intensity = 2.5f;
			light.IsMain = true;

			Rigidbody? body = Rigidbody.Create(child);
			if (body == null)
			{
				return false;
			}
			body.Mass = 3.25f;
			body.IsKinematic = true;
			body.UseGravity = false;
			body.GravityScale = 0.5f;
			body.FreezeRotation = true;
			body.LinearDrag = 0.125f;
			body.AngularDrag = 0.25f;

			BoxCollider? collider = BoxCollider.Create(child);
			if (collider == null)
			{
				return false;
			}
			collider.Center = new Vector3(0.0f, 1.0f, 0.0f);
			collider.Restitution = 0.25f;
			collider.Friction = 0.75f;
			collider.HalfExtents = new Vector3(0.5f, 1.5f, 0.25f);

			return true;
		}

		/// <summary>
		/// Describes the first difference between two records, or returns an empty
		/// string when they are the same scene. The description names the object and the
		/// member, which is what makes a failing check actionable.
		/// </summary>
		private static string DescribeDifference(SceneRecord expected, SceneRecord actual)
		{
			if (expected.Objects.Count != actual.Objects.Count)
			{
				return "object count " + expected.Objects.Count + " != " + actual.Objects.Count;
			}

			for (int objectIndex = 0; objectIndex < expected.Objects.Count; ++objectIndex)
			{
				SceneObjectRecord expectedObject = expected.Objects[objectIndex];
				SceneObjectRecord actualObject = actual.Objects[objectIndex];
				string prefix = "object " + objectIndex + " ('" + expectedObject.Name + "'): ";

				if (expectedObject.Name != actualObject.Name ||
					expectedObject.ActiveSelf != actualObject.ActiveSelf ||
					expectedObject.Layer != actualObject.Layer)
				{
					return prefix + "name/activation/layer differ";
				}
				if (expectedObject.ParentRecordIndex != actualObject.ParentRecordIndex)
				{
					return prefix + "parent record index " + expectedObject.ParentRecordIndex
						+ " != " + actualObject.ParentRecordIndex;
				}
				if (!SameTransform(expectedObject.Transform, actualObject.Transform))
				{
					return prefix + "transform differs";
				}

				if (expectedObject.Components.Count != actualObject.Components.Count)
				{
					return prefix + "component count " + expectedObject.Components.Count
						+ " != " + actualObject.Components.Count;
				}

				for (int componentIndex = 0; componentIndex < expectedObject.Components.Count; ++componentIndex)
				{
					SceneComponentRecord expectedComponent = expectedObject.Components[componentIndex];
					SceneComponentRecord actualComponent = actualObject.Components[componentIndex];
					string componentPrefix = prefix + expectedComponent.ComponentType + ": ";
					if (expectedComponent.ComponentType != actualComponent.ComponentType)
					{
						return componentPrefix + "kind '" + actualComponent.ComponentType + "' differs";
					}
					if (!SameComponent(expectedComponent, actualComponent))
					{
						return componentPrefix + "data differs";
					}
				}
			}

			return string.Empty;
		}

		private static bool SameTransform(TransformRecord expected, TransformRecord actual) =>
			expected.LocalPosition == actual.LocalPosition &&
			expected.LocalEulerAngles == actual.LocalEulerAngles &&
			expected.LocalScale == actual.LocalScale &&
			expected.WorldPosition == actual.WorldPosition &&
			expected.WorldEulerAngles == actual.WorldEulerAngles &&
			expected.WorldScale == actual.WorldScale &&
			expected.LocalToWorld == actual.LocalToWorld;

		private static bool SameComponent(SceneComponentRecord expected, SceneComponentRecord actual)
		{
			if (expected.Enabled != actual.Enabled)
			{
				return false;
			}

			switch (expected.ComponentType)
			{
			case SceneComponentRecord.MeshFilterType:
				return expected.MeshName == actual.MeshName &&
					SameVectors(expected.MeshVertices, actual.MeshVertices) &&
					SameVectors(expected.MeshNormals, actual.MeshNormals) &&
					SameVectors2(expected.MeshUv, actual.MeshUv) &&
					SameIntegers(expected.MeshTriangles, actual.MeshTriangles);

			case SceneComponentRecord.MeshRendererType:
				return expected.RendererIsRenderable == actual.RendererIsRenderable &&
					SameMaterial(expected.Material, actual.Material);

			case SceneComponentRecord.CameraType:
				return expected.CameraFieldOfView == actual.CameraFieldOfView &&
					expected.CameraNearClipPlane == actual.CameraNearClipPlane &&
					expected.CameraFarClipPlane == actual.CameraFarClipPlane;

			case SceneComponentRecord.DirectionalLightType:
				// A direction is NORMALIZED by the light when it is set, and
				// normalizing an already-normalized vector can move the last bit; the
				// direction is compared as a direction, not as a bit pattern.
				return NearlyEqual(expected.LightDirection, actual.LightDirection) &&
					expected.LightUseTransformRotation == actual.LightUseTransformRotation &&
					expected.LightColor == actual.LightColor &&
					expected.LightIntensity == actual.LightIntensity &&
					expected.LightIsMain == actual.LightIsMain;

			case SceneComponentRecord.RigidbodyType:
				return expected.BodyMass == actual.BodyMass &&
					expected.BodyIsKinematic == actual.BodyIsKinematic &&
					expected.BodyUseGravity == actual.BodyUseGravity &&
					expected.BodyGravityScale == actual.BodyGravityScale &&
					expected.BodyFreezeRotation == actual.BodyFreezeRotation &&
					expected.BodyLinearDrag == actual.BodyLinearDrag &&
					expected.BodyAngularDrag == actual.BodyAngularDrag;

			case SceneComponentRecord.BoxColliderType:
				return expected.ColliderCenter == actual.ColliderCenter &&
					expected.ColliderRestitution == actual.ColliderRestitution &&
					expected.ColliderFriction == actual.ColliderFriction &&
					expected.BoxHalfExtents == actual.BoxHalfExtents;

			case SceneComponentRecord.SphereColliderType:
				return expected.ColliderCenter == actual.ColliderCenter &&
					expected.ColliderRestitution == actual.ColliderRestitution &&
					expected.ColliderFriction == actual.ColliderFriction &&
					expected.SphereRadius == actual.SphereRadius;

			case SceneComponentRecord.MeshColliderType:
				return expected.ColliderCenter == actual.ColliderCenter &&
					expected.ColliderRestitution == actual.ColliderRestitution &&
					expected.ColliderFriction == actual.ColliderFriction &&
					expected.MeshColliderVertexCount == actual.MeshColliderVertexCount &&
					expected.MeshColliderTriangleCount == actual.MeshColliderTriangleCount;

			case SceneComponentRecord.ScriptType:
				return expected.ScriptTypeName == actual.ScriptTypeName;

			default:
				return true;
			}
		}

		private static bool SameMaterial(SceneMaterialRecord? expected, SceneMaterialRecord? actual)
		{
			if (expected == null || actual == null)
			{
				return expected == null && actual == null;
			}

			if (expected.ShaderName != actual.ShaderName ||
				expected.Properties.Count != actual.Properties.Count ||
				expected.Keywords.Count != actual.Keywords.Count)
			{
				return false;
			}

			for (int propertyIndex = 0; propertyIndex < expected.Properties.Count; ++propertyIndex)
			{
				SceneMaterialPropertyRecord expectedProperty = expected.Properties[propertyIndex];
				SceneMaterialPropertyRecord actualProperty = actual.Properties[propertyIndex];
				if (expectedProperty.Name != actualProperty.Name ||
					expectedProperty.IsVector != actualProperty.IsVector)
				{
					return false;
				}
				if (expectedProperty.IsVector
					? expectedProperty.VectorValue != actualProperty.VectorValue
					: expectedProperty.FloatValue != actualProperty.FloatValue)
				{
					return false;
				}
			}

			for (int keywordIndex = 0; keywordIndex < expected.Keywords.Count; ++keywordIndex)
			{
				if (expected.Keywords[keywordIndex] != actual.Keywords[keywordIndex])
				{
					return false;
				}
			}

			return true;
		}

		/// <summary>Whether two directions are the same direction, to the precision a normal form has.</summary>
		private static bool NearlyEqual(Vector3 expected, Vector3 actual) =>
			(expected - actual).LengthSquared() <= 0.000001f;

		private static bool SameVectors(Vector3[] expected, Vector3[] actual)
		{
			if (expected.Length != actual.Length)
			{
				return false;
			}
			for (int valueIndex = 0; valueIndex < expected.Length; ++valueIndex)
			{
				if (expected[valueIndex] != actual[valueIndex])
				{
					return false;
				}
			}
			return true;
		}

		private static bool SameVectors2(Vector2[] expected, Vector2[] actual)
		{
			if (expected.Length != actual.Length)
			{
				return false;
			}
			for (int valueIndex = 0; valueIndex < expected.Length; ++valueIndex)
			{
				if (expected[valueIndex] != actual[valueIndex])
				{
					return false;
				}
			}
			return true;
		}

		private static bool SameIntegers(uint[] expected, uint[] actual)
		{
			if (expected.Length != actual.Length)
			{
				return false;
			}
			for (int valueIndex = 0; valueIndex < expected.Length; ++valueIndex)
			{
				if (expected[valueIndex] != actual[valueIndex])
				{
					return false;
				}
			}
			return true;
		}
	}
}
