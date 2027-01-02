using System;
using System.IO;
using System.Linq;
using System.Numerics;
using VspEditor;
using VspEngine;
using VspEngine.Assets;
using System.Threading;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

// Run only in the isolated runtime fixture, with the default workspace dimensions.
internal static class EditorSceneRun
{
	public static void Check(bool sceneOnly = false)
	{
		var editor = new EditorGameModule();
		var ui = new IMGUIUtility();
		var list = new UiDrawList();
		var projection = Matrix4x4.Identity; // Keep UI geometry in pixels for header checks.
		void Frame(UiInputState input)
		{
			list.Clear();
			ui.BeginFrame(input, list, projection, 0);
			EditorApplication.Draw(ui, input, 1440, 900);
			ui.EndFrame();
		}
		void Click(int x, int y)
		{
			var point = new Vector2(x, y);
			Frame(new UiInputState(point, true, true, false, "", false, false));
			Frame(new UiInputState(point, false, false, true, "", false, false));
		}
		void SelectProjection(bool ortho)
		{
			Click(ortho ? 679 : 559, 85);
			// The selected button has a two-pixel accent rule on the release frame.
			bool Underlined(int x)
			{
				for (int i = 0; i + 2 < list.Vertices.Count; i += 4)
					if (list.Vertices[i].Position == new Vector2(x, 95) && list.Vertices[i + 2].Position == new Vector2(x + 120, 97))
						return true;
				return false;
			}
			if (Underlined(499) == ortho || Underlined(619) != ortho)
				throw new Exception("Projection buttons did not highlight the requested view.");
		}
		void Type(string text, bool enter = false) =>
			Frame(new UiInputState(Vector2.Zero, false, false, false, text, false, enter));
		void RightClick(int x, int y) =>
			Frame(new UiInputState(new Vector2(x, y), false, false, false, "", false, false, default, true));
		void DeleteRow(int y)
		{
			RightClick(28, y);
			Click(100, y + 128);
			if (EditorApplication.SelectedGameObjectHandle != 0) throw new Exception("Delete left a selection.");
		}

		string workspace = Path.GetFullPath("../../..");
		if (!Path.GetFileName(workspace).StartsWith("UAssetsRun-", StringComparison.Ordinal))
			throw new Exception("Editor tests require an isolated workspace.");
		string assets = Path.Combine(workspace, "Assembly", "Assets");
		string Asset(string path) => Path.GetFullPath(path, assets);

		if (sceneOnly)
		{
			Directory.CreateDirectory(assets);
			editor.OnGameLoad();
			try
			{
				if (ProjectAssets.AssetDirectoryPath != assets) throw new Exception("Expected an isolated project.");
				Frame(default);
				Click(24, 14);
				Click(65, 94); // File > New Scene
				Type("Level", true);
				string level = Asset("Level.uassets");
				if (EditorApplication.ActiveScenePath != level || Application.GameObjectCount != 0 ||
					!Directory.GetFiles(assets).SequenceEqual([level]))
					throw new Exception("New Scene did not create a single Level.uassets package.");

				// Reopen from disk through Project in a new editor session.
				editor.OnGameUnload();
				editor.OnGameLoad();
				Frame(default);
				if (Application.GameObjectCount == 0 || EditorApplication.ProjectAssetsSnapshot.Single().FilePath != level)
					throw new Exception("Expected the startup scene and a single scene in Project.");
				Click(350, 762);
				Click(350, 762);
				Click(890, 518); // Confirm Open
				if (EditorApplication.ActiveScenePath != level || Application.GameObjectCount != 0)
					throw new Exception("Editor did not load the created scene.");
				Debug.Log("Editor scene creation and loading passed.");
			}
			finally { editor.OnGameUnload(); }
			return;
		}

		// Resolve both build configurations before Assets even exists. A packaged
		// copy in the same workspace must keep using its own sibling directory.
		string config = Path.GetFullPath("Project/Config.yaml");
		foreach (string run in new[] { "Engine/Binaries/Debug", "Engine/Binaries/Release", "Package" })
		{
			string root = Path.GetFullPath(run, workspace);
			string copy = Path.Combine(root, "Project", "Config.yaml");
			Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
			if (!string.Equals(config, copy, StringComparison.OrdinalIgnoreCase)) File.Copy(config, copy);
			string expected = run == "Package" ? Path.Combine(root, "Assets") : assets;
			if (!ProjectFile.TryLoad(copy, out var project, out _) || project.Clone().GetAssetDirectoryPath() != expected)
				throw new Exception($"Incorrect asset directory for {run}.");
			project.AssetDirectory = Path.Combine(workspace, "Override");
			if (project.GetAssetDirectoryPath() != project.AssetDirectory)
				throw new Exception("An absolute asset directory was overridden.");
		}

		Directory.CreateDirectory(Asset("Nested/Inner"));
		File.WriteAllText(Asset("Nested/Inner/deep.txt"), "Nested file");
		File.WriteAllText(Asset("Nested/item.txt"), "Project file");
		// Leave both source files unimported. Startup must create their References.
		editor.OnGameLoad();
		try
		{
			if (ProjectAssets.AssetDirectoryPath != assets || SceneSerializer.AssetDirectory != assets ||
				EditorApplication.ProjectAssetCount != 2 || !File.Exists(Asset("Nested/Inner/deep.txt.uassets")) ||
				File.Exists("Assets/staged.txt.uassets"))
				throw new Exception("Startup did not scan the source project's Assets exclusively.");
			string path = Project.Current.GetDefaultScenePath();
			if (File.Exists(path) || !Path.GetFullPath(path).StartsWith(assets + Path.DirectorySeparatorChar))
				throw new Exception("Expected a fresh fixture scene.");
			Frame(default);
			int expanded = EditorApplication.ProjectItemCount;
			Click(30, 787);
			if (EditorApplication.ProjectItemCount != expanded - 3) throw new Exception("Folder did not collapse.");
			Click(30, 787);
			if (EditorApplication.ProjectItemCount != expanded) throw new Exception("Folder did not expand.");
			Click(80, 787); // Nested contains Inner and item.txt
			if (EditorApplication.ProjectItemCount != expanded + 1) throw new Exception("Folder contents missing child or file.");
			Click(48, 811); // collapse Inner
			if (EditorApplication.ProjectItemCount != expanded) throw new Exception("Nested collapse failed.");
			Click(30, 787);
			Click(30, 787);
			if (EditorApplication.ProjectItemCount != expanded) throw new Exception("Nested collapse state was lost.");
			Click(350, 762); // Open Inner from the contents pane
			if (EditorApplication.ProjectItemCount != expanded - 1) throw new Exception("Opening a child did not show its contents.");
			Click(48, 811);
			if (EditorApplication.ProjectItemCount != expanded) throw new Exception("Child did not expand.");
			Debug.Log("Project folder and file tree passed.");
			SelectProjection(false);
			SelectProjection(true);
			SelectProjection(true);
			if (Camera.Main!.ProjectionMode != CameraProjectionMode.Perspective) throw new Exception("Preview changed the game camera.");
			Click(80, 168); // Directional Light
			Click(1280, 371); // Intensity
			Type("2.75");
			Click(1224, 140); // Disable the owner
			Click(80, 144); // Main Camera
			Click(1260, 345); // Projection
			Click(1260, 395); // Orthographic
			Click(1260, 372); // Size
			Type("6.");
			Type("75");
			Click(34, 49); // Save without Enter
			if (Camera.Main.ProjectionMode != CameraProjectionMode.Orthographic || Camera.Main.OrthographicSize != 6.75f)
				throw new Exception($"Camera Inspector edit failed: {Camera.Main.ProjectionMode}, {Camera.Main.OrthographicSize}.");
			Camera.Main.ProjectionMode = CameraProjectionMode.Perspective;
			Camera.Main.OrthographicSize = 1;
			EditorApplication.ReloadScene();
			if (Camera.Main!.ProjectionMode != CameraProjectionMode.Orthographic || Camera.Main.OrthographicSize != 6.75f)
				throw new Exception("Camera Inspector edits did not survive reload.");
			var sun = SceneSerializer.CaptureScene().Objects.Single(item => item.Name == "Directional Light");
			if (sun.ActiveSelf || !sun.Components.Any(c => c.ComponentType == SceneComponentRecord.DirectionalLightType && c.LightIntensity == 2.75f))
				throw new Exception("Disabling an object lost its edited light.");
			SelectProjection(false);
			if (Camera.Main.ProjectionMode != CameraProjectionMode.Orthographic) throw new Exception("Preview changed restored camera.");
			Click(80, 144);
			Click(1224, 446); // Clear Main Camera
			Click(34, 49);
			EditorApplication.ReloadScene();
			if (Camera.Main != null) throw new Exception("Reload selected a camera explicitly cleared in the Inspector.");
			Click(80, 144);
			Click(1224, 446); // Restore Main Camera
			int count = (int)Application.GameObjectCount;
			var camera = Camera.Main!.OwnerGameObject!;
			Vector3 start = camera.Transform.Position;
			Click(618, 49); // Play
			if (!EditorApplication.PlayMode.IsPlaying || Time.TimeScale != 1) throw new Exception("Toolbar Play failed.");
			camera.Transform.Position = Vector3.One;
			GameObject.Create("Runtime only");
			Click(684, 49); // Pause
			if (!EditorApplication.PlayMode.IsPaused || Time.TimeScale != 0) throw new Exception("Toolbar Pause failed.");
			Click(748, 49); // Stop
			if (!EditorApplication.PlayMode.IsStopped || Application.GameObjectCount != count
				|| Vector3.Distance(Camera.Main!.OwnerGameObject!.Transform.Position, start) > 0.001f)
				throw new Exception("Stop did not restore the edit scene.");
			Debug.Log("Toolbar play, pause and scene restoration passed.");
			Click(30, 240);
			Click(100, 284);
			RightClick(500, 240);
			Click(100, 284);
			RightClick(40, 710);
			Click(100, 284);
			RightClick(28, 240);
			Click(450, 350);
			Click(100, 284);
			if (Application.GameObjectCount != count) throw new Exception("Unexpected context menu action.");
			RightClick(28, 240);
			Click(100, 284); // Create Cube
			var cube = GameObject.FromHandle(EditorApplication.SelectedGameObjectHandle);
			if (cube?.Renderer?.Mesh == null || cube.Transform.Position == Vector3.Zero)
				throw new Exception("New cube was missing, hidden inside the first cube, or unselected.");
			Click(1280, 116); // Name
			Type(" Edited");
			Click(1380, 232); // Position Z
			Type("-2");
			Type(".5");
			Click(1240, 232); // Position X
			Type("3.25", true);
			Click(1260, 170); // Layer
			Type("9");
			Click(80, 144); // Commit layer on the original selection
			if (cube.Layer != 9 || Camera.Main!.OwnerGameObject!.Layer == 9 || cube.Transform.LocalPosition.X != 3.25f
				|| cube.Transform.LocalPosition.Z != -2.5f || cube.Name != "Cube (2) Edited")
				throw new Exception($"Inspector changed the wrong values: {cube.Name}, {cube.Layer}, {cube.Transform.LocalPosition}.");
			Click(80, 240); // Re-select the edited cube
			Click(450, 85); // Frame selection
			VspTests.EditorWorkspaceTests.CheckFocus(cube);
			SelectProjection(true);
			Click(670, 355); // Pick the framed mesh in orthographic view
			if (EditorApplication.SelectedGameObjectHandle != cube.NativeHandle) throw new Exception("Framing or orthographic picking failed.");
			Click(1280, 406); // Shader
			Click(1280, 450); // LitCube
			if (cube.Renderer.Material?.Shader?.FileName != "LitCube")
				throw new Exception("The shader picker did not bind LitCube.");
			Click(1250, 470); // Attach Script
			Click(1250, 492); // Assembly.PlayerController
			Click(1118, 470); // Disable the attachment
			Click(1250, 496); // Attach a second instance
			Click(1250, 518);
			Click(1380, 496); // Remove only the second attachment
			DeleteRow(144); // Main Camera
			if (Camera.All().Length != 0) throw new Exception("Deleted camera remained live.");
			DeleteRow(168); // Editor Stage, now the second row
			Click(34, 49); // Save
			SceneSerializer.DestroyAllGameObjects();
			Click(24, 14); // File
			Click(65, 70); // Reload Scene
			var objects = SceneSerializer.CaptureScene().Objects;
			var edited = objects.Single(item => item.Name == "Cube (2) Edited");
			var original = objects.Single(item => item.Name == "Cube");
			var script = edited.Components.Single(c => c.ComponentType == SceneComponentRecord.ScriptType);
			if (edited.Layer != 9 || edited.Transform.LocalPosition.X != 3.25f || edited.Transform.LocalPosition.Z != -2.5f
				|| objects.Count != 3 || original.ParentGameObjectHandle != 0 || original.Components.Any(c => c.Material != null)
				|| !edited.Components.Any(c => c.Material?.ShaderName == "LitCube")
				|| script.Enabled || script.ScriptTypeName != "Assembly.PlayerController")
				throw new Exception("Scene editing did not round-trip through the editor.");

			SceneSerializer.DestroyAllGameObjects();
			if (!EditorApplication.SaveScene()) throw new Exception("Could not save an empty scene.");
			editor.OnGameUnload();
			editor.OnGameLoad();
			if (Application.GameObjectCount != 0) throw new Exception("Editor repopulated a saved empty scene.");
			void WaitForScan(Func<bool> ready)
			{
				long deadline = Environment.TickCount64 + 4000;
				do
				{
					Thread.Sleep(40);
					Frame(default);
					if (ready()) return;
				} while (Environment.TickCount64 < deadline);
				throw new Exception("Assets change did not reach the editor.");
			}

			Frame(default);
			int initial = EditorApplication.ProjectAssetCount;
			string raw = Asset("Nested/Inner/raw.custom");
			File.WriteAllBytes(raw, [255, 0, 128]);
			File.WriteAllText(raw + ".tmp", "ignored");
			File.WriteAllText(raw + ".meta", "ignored");
			WaitForScan(() => EditorApplication.ProjectAssetCount == initial + 1);
			var reference = UAssets.Load(raw + ".uassets").ReadReference();
			File.WriteAllBytes(raw, [0, 1, 2, 3]);
			WaitForScan(() => EditorApplication.ProjectAssetsSnapshot.Any(entry => entry.FilePath == raw && entry.NeedsImport));
			if (UAssets.Load(raw + ".uassets").AssetId != reference.AssetId)
				throw new Exception("Editing a source changed its identity.");
			File.WriteAllBytes(raw + ".uassets", [12, 34]);
			WaitForScan(() => EditorApplication.ProjectAssetsSnapshot.Any(entry => entry.MetadataProblem.Length > 0));
			if (new FileInfo(raw + ".uassets").Length != 2) throw new Exception("Scan replaced a corrupt package.");
			File.Delete(raw + ".uassets");
			WaitForScan(() => File.Exists(raw + ".uassets"));
			reference = UAssets.Load(raw + ".uassets").ReadReference();
			if (reference.AssetType != "custom" || File.Exists(raw + ".tmp.uassets")) throw new Exception("Incorrect Reference scan.");
			string moved = raw + ".moved";
			File.Move(raw, moved);
			WaitForScan(() => File.Exists(moved + ".uassets"));
			if (UAssets.Load(moved + ".uassets").AssetId != reference.AssetId)
				throw new Exception("Source rename lost identity.");
			File.Delete(moved);
			WaitForScan(() => EditorApplication.ProjectAssetCount == initial);

			string model = Asset("Nested/triangle.obj");
			File.Copy("Fixtures/triangle.obj", model);
			WaitForScan(() => File.Exists(model + ".uassets"));
			var modelId = UAssets.Load(model + ".uassets").ReadReference().AssetId;
			Click(350, 682); // Project > Refresh
			WaitForScan(() => EditorApplication.ProjectAssetsSnapshot.Any(entry =>
				entry.FilePath == model && entry.PackageType == ResourceType.Mesh));
			if (UAssets.Load(model + ".uassets").AssetId != modelId)
				throw new Exception("Import lost reference identity.");
			byte[] originalScene = File.ReadAllBytes(path);
			Click(24, 14);
			Click(65, 94); // File > New Scene
			Type("Level", true);
			string level = Asset("Level.uassets");
			if (EditorApplication.ActiveScenePath != level || !File.Exists(level) || Application.GameObjectCount != 0)
				throw new Exception("New Scene did not select a new file.");
			var levelId = UAssets.Load(level).AssetId;
			var newOwner = GameObject.Create("Saved in Level")!;
			MeshFilter.Create(newOwner)!.Mesh = SceneSerializer.LoadMeshAsset("Nested/triangle.obj.uassets");
			Click(34, 49);
			if (UAssets.Load(level).AssetId != levelId || !File.ReadAllBytes(path).SequenceEqual(originalScene))
				throw new Exception("Saving a new scene changed the default or replaced its ID.");
			File.Move(model, Asset("Nested/moved.obj"));
			WaitForScan(() => File.Exists(Asset("Nested/moved.obj.uassets")));
			SceneSerializer.DestroyAllGameObjects();
			EditorApplication.ReloadScene();
			var restored = SceneSerializer.CaptureScene().Objects.Single();
			if (restored.Name != "Saved in Level" || !restored.Components.Exists(c =>
				c.MeshAssetGuid == modelId && c.MeshAsset == "Nested/moved.obj.uassets"))
				throw new Exception("Scene mesh reference failed after rename.");
			Click(24, 14);
			Click(65, 148); // File > Save Scene As
			Type("Second", true);
			if (EditorApplication.ActiveScenePath != Asset("Second.uassets"))
				throw new Exception("Save Scene As did not change the active scene.");
			Click(24, 14);
			Click(65, 94);
			Type("Level", true);
			if (Application.GameObjectCount != 1 || UAssets.Load(level).AssetId != levelId)
				throw new Exception("Creating a duplicate scene was destructive.");
			Click(760, 518); // Cancel
			SceneSerializer.DestroyAllGameObjects();
			WaitForScan(() => EditorApplication.ProjectAssetCount == initial + 3);
			Click(350, 811); // Level after Nested and Scenes
			Click(350, 811);
			Click(890, 518); // Open
			if (EditorApplication.ActiveScenePath != level || Application.GameObjectCount != 1)
				throw new Exception("Opening a scene from Project failed.");
			File.Move(level, Asset("Renamed.uassets"));
			WaitForScan(() => EditorApplication.ActiveScenePath == Asset("Renamed.uassets"));
			if (!EditorApplication.SaveScene() || File.Exists(level)) throw new Exception("Saving recreated a moved scene.");
			string renamed = EditorApplication.ActiveScenePath;
			File.Delete(renamed);
			WaitForScan(() => EditorApplication.ProjectAssetCount == initial + 2);
			if (EditorApplication.SaveScene() || File.Exists(renamed)) throw new Exception("Saving recreated a deleted scene.");
			SceneSerializer.DestroyAllGameObjects();
			Debug.Log("Editor scene controls passed.");
		}
		finally { editor.OnGameUnload(); }
	}
}
