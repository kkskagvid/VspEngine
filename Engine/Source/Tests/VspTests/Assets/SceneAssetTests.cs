using System;
using System.IO;
using System.Numerics;
using System.Text;

using VspEditor;

using VspEngine;
using VspEngine.Assets;

namespace VspTests
{
	/// <summary>
	/// ASKS THE .assets SCENE CODEC TO ANSWER FOR ITSELF.
	///
	/// It builds a synthetic scene record with a distinctive value in every member,
	/// writes it through the codec the ENGINE uses, reads it back through
	/// <c>SceneSerializer.TryLoadSceneAssets</c> - so the registered seam is what is
	/// being tested, not a private path - and compares every field. The last checks
	/// are the ones that must be REFUSED: a document from a newer version, and a
	/// document that is not YAML at all.
	/// </summary>
	public static class SceneAssetSelfTest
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

			// The engine's .assets path is the seam this test goes through; register
			// the codec here so the test does not depend on who else did.
			SceneAssetCodecs.Current = new SceneAssetCodec();

			string? scratchDirectory = EditorApplication.TemporaryDirectory.Create("assets");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so nothing could be round-tripped\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				Matrix4x4 rootMatrix = new Matrix4x4(
					1.0f, 2.0f, 3.0f, 4.0f,
					5.0f, 6.0f, 7.0f, 8.0f,
					9.0f, 10.0f, 11.0f, 12.0f,
					13.0f, 14.0f, 15.0f, 16.0f);

				SceneRecord record = new SceneRecord();
				record.Objects.Add(new SceneObjectRecord
				{
					Name = "Root",
					ActiveSelf = true,
					Layer = 3,
					ParentGameObjectHandle = 0,
					Transform = new TransformRecord(
						new Vector3(1.5f, 2.5f, 3.5f),
						new Vector3(10.0f, 20.0f, 30.0f),
						new Vector3(2.0f, 2.0f, 2.0f),
						new Vector3(4.5f, 5.5f, 6.5f),
						new Vector3(40.0f, 50.0f, 60.0f),
						new Vector3(0.5f, 0.5f, 0.5f),
						rootMatrix),
				});
				record.Objects.Add(new SceneObjectRecord
				{
					Name = "Child",
					ActiveSelf = false,
					Layer = 7,
					// A live handle is RUNTIME-ONLY (the capture knows one, a file carries
					// none), so the record below says the hierarchy with ParentRecordIndex
					// alone - which is what the file round trip below proves.
					ParentGameObjectHandle = 0u,
					Transform = new TransformRecord(
						new Vector3(-1.0f, -2.0f, -3.0f),
						Vector3.Zero,
						Vector3.One,
						new Vector3(-4.0f, -5.0f, -6.0f),
						Vector3.Zero,
						Vector3.One,
						Matrix4x4.Identity),
				});

				// THE COMPONENTS, which is what a scene of transforms is missing: the mesh
				// a filter draws (geometry included) and the lens a camera looks through.
				// The child's parent is set as a RECORD INDEX as well, because that is the
				// only parent link a file can carry between runs.
				record.Objects[0].Components.Add(new SceneComponentRecord
				{
					ComponentType = SceneComponentRecord.MeshFilterType,
					MeshName = "RoundTripMesh",
					MeshVertices = new[] { new Vector3(0.0f, 0.0f, 0.0f), new Vector3(1.0f, 0.0f, 0.0f), new Vector3(0.0f, 1.0f, 0.0f) },
					MeshNormals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
					MeshUv = new[] { Vector2.Zero, new Vector2(1.0f, 0.0f), new Vector2(0.0f, 1.0f) },
					MeshTriangles = new[] { 0u, 1u, 2u },
				});
				record.Objects[0].Components.Add(new SceneComponentRecord
				{
					ComponentType = SceneComponentRecord.MeshRendererType,
				});
				record.Objects[0].Components.Add(new SceneComponentRecord
				{
					ComponentType = SceneComponentRecord.CameraType,
					CameraFieldOfView = 47.5f,
					CameraNearClipPlane = 0.25f,
					CameraFarClipPlane = 4321.0f,
				});
				record.Objects[1].ParentRecordIndex = 0;

				SceneAssetCodec codec = new SceneAssetCodec();
				Check(codec.TryWrite(record, out string documentText, out string _) && documentText.Length > 0,
					"a scene record is written as an .assets document");

				string scenePath = Path.Combine(scratchDirectory, "RoundTrip.assets");
				File.WriteAllText(scenePath, documentText);

				bool didLoad = SceneSerializer.TryLoadSceneAssets(scenePath, out SceneRecord reloaded, out string _);
				Check(didLoad && reloaded.Objects.Count == 2,
					"the written .assets scene is read back through the engine's seam with its object count");

				SceneObjectRecord reloadedRoot = reloaded.Objects[0];
				Check(reloadedRoot.Name == "Root" && reloadedRoot.ActiveSelf && reloadedRoot.Layer == 3,
					"an object's name, activation and layer survive the round trip");
				Check(reloadedRoot.Transform.LocalPosition == record.Objects[0].Transform.LocalPosition &&
					reloadedRoot.Transform.LocalEulerAngles == record.Objects[0].Transform.LocalEulerAngles &&
					reloadedRoot.Transform.LocalScale == record.Objects[0].Transform.LocalScale,
					"an object's LOCAL coordinates survive the round trip");
				Check(reloadedRoot.Transform.WorldPosition == record.Objects[0].Transform.WorldPosition,
					"an object's WORLD coordinates survive the round trip");
				Check(reloadedRoot.Transform.LocalToWorld == rootMatrix,
					"an object's local-to-world matrix survives the round trip");
				// A FILE CARRIES NO HANDLE. The old document wrote the run-local parent
				// handle beside the index; the scene document has ONE parent link, the
				// record index, so the handle a capture had is not in the file at all.
				Check(reloaded.Objects[1].ParentGameObjectHandle == 0u && !reloaded.Objects[1].ActiveSelf,
					"an object's activation survives the round trip and no run-local handle is written");

				// THE ONE PARENT LINK a file carries is the record index: a handle means
				// nothing in another run, and this is the link a loaded scene uses.
				Check(reloaded.Objects[1].ParentRecordIndex == 0,
					"an object's parent RECORD INDEX survives the round trip");

				// THE COMPONENTS: a scene object has to come back with what it was made of.
				SceneComponentRecord? reloadedFilter = null;
				SceneComponentRecord? reloadedRenderer = null;
				SceneComponentRecord? reloadedCamera = null;
				foreach (SceneComponentRecord componentRecord in reloadedRoot.Components)
				{
					switch (componentRecord.ComponentType)
					{
					case SceneComponentRecord.MeshFilterType: reloadedFilter = componentRecord; break;
					case SceneComponentRecord.MeshRendererType: reloadedRenderer = componentRecord; break;
					case SceneComponentRecord.CameraType: reloadedCamera = componentRecord; break;
					}
				}

				Check(reloadedRoot.Components.Count == 3 && reloadedFilter != null && reloadedRenderer != null && reloadedCamera != null,
					"a scene object's components survive the round trip");

				Check(reloadedFilter != null && reloadedFilter.MeshName == "RoundTripMesh" &&
					reloadedFilter.MeshVertices.Length == 3 && reloadedFilter.MeshTriangles.Length == 3,
					"the mesh a filter draws survives the round trip with its shape");

				Check(reloadedFilter != null &&
					reloadedFilter.MeshVertices[2] == new Vector3(0.0f, 1.0f, 0.0f) &&
					reloadedFilter.MeshNormals[1] == Vector3.UnitZ &&
					reloadedFilter.MeshUv[2] == new Vector2(0.0f, 1.0f) &&
					reloadedFilter.MeshTriangles[1] == 1u,
					"the mesh's own vertices, normals, texture coordinates and triangles survive the round trip");

				Check(reloadedCamera != null &&
					reloadedCamera.CameraFieldOfView == 47.5f &&
					reloadedCamera.CameraNearClipPlane == 0.25f &&
					reloadedCamera.CameraFarClipPlane == 4321.0f,
					"the lens a camera looks through survives the round trip");

				// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE. The checks below feed
				// an .assets document from a newer version and a malformed one
				// input it must REFUSE, and the engine prints an error where it detects one
				// (the rule this whole codebase follows), so a run of these self-tests logs
				// errors that are deliberate and pass. The line below is what tells a
				// reader - and a log checker - which is which.
				Debug.Log("Editor: the errors logged until the next check summary are DELIBERATE: "
					+ "the self-test is proving that bad input is refused.");
				// A document from a NEWER version is refused rather than rewritten as
				// an older one.
				string futurePath = Path.Combine(scratchDirectory, "Future.assets");
				File.WriteAllText(futurePath, "assets:\n  version: 99\n  kind: Scene\nrecords: []\nsections: []\n");
				Check(!SceneSerializer.TryLoadSceneAssets(futurePath, out SceneRecord _, out string futureError) &&
					futureError.Length > 0,
					"an .assets document from a newer version is refused");

				// A document that is not YAML is refused, and the refusal names the line.
				bool malformedRefused = !AssetDocumentFile.TryParse("assets:\n  version: 1\n kind: Scene\n", out AssetDocument _, out string malformedError) &&
					malformedError.Contains("line 3", StringComparison.Ordinal);
				Check(malformedRefused, "a malformed .assets document is refused with its line number");

				// The engine's own capture/write path goes through the registered codec.
				string livePath = Path.Combine(scratchDirectory, "Live.assets");
				Check(SceneSerializer.SaveSceneAssets(livePath, out string _) && File.Exists(livePath),
					"the engine's SaveSceneAssets writes the live scene through the registered codec");
			}
			finally
			{
				EditorApplication.TemporaryDirectory.Delete(scratchDirectory);
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
