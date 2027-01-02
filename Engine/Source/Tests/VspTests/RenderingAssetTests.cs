using System;
using System.IO;
using System.Linq;
using System.Numerics;
using VspEditor;
using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspTests;

public static class RenderingAssetTests
{
	public static void Run()
	{
		if (!File.Exists("Fixtures/RenderingOnly")) throw new Exception("Isolated assets required.");
		string root = Path.GetFullPath("RenderAssets");
		var project = Project.Defaults.Clone();
		project.AssetDirectory = root;
		Project.Publish(project);
		SceneSerializer.AssetDirectory = root;
		project.GameAssemblyFileName = "GameAssembly.dll";
		PipelineFiles.OpenProject(Application.ExecutableDirectory, root, project.GameAssemblyFileName);
		RenderPipelineManager.PreparePipeline();
		if (RenderPipelineManager.ActivePipeline is not DefaultRenderPipeline ||
			RenderPipelineManager.ActiveName != "Default") throw new Exception("Missing default script.");
		if (PipelineFiles.Scripts.Contains("Assembly.PlayerController")) throw new Exception("Non-pipeline script listed.");
		foreach (string invalid in new[] { "pipeline: Default", "passes: []", "script: null", "script: Assembly.PlayerController" })
		{
			try
			{
				PipelineFiles.Validate(RenderPipelineAsset.Parse(invalid));
				throw new Exception($"Invalid pipeline was accepted. {invalid}");
			}
			catch (InvalidDataException) { }
		}
		PipelineFiles.Select("PBR");
		RenderPipelineManager.PreparePipeline();
		if (RenderPipelineManager.ActivePipeline?.GetType().FullName != "Assembly.Rendering.PBRRenderPipeline" ||
			RenderSettings.ShadowDistance != 32 || RenderPipelineManager.ActivePipeline.PostProcess?.IsActive != true)
			throw new Exception("PBR pipeline did not activate.");
		if (RenderSettings.ResolvedSkybox?.Shader?.FileName != "Skybox") throw new Exception("Missing default sky.");

		var ui = new IMGUIUtility();
		var list = new UiDrawList();
		var browser = new ProjectWindow("Project", default);
		var inspector = new InspectorWindow("Inspector", default);
		EditorDockWindow window = browser;
		void Frame(UiInputState input)
		{
			list.Clear();
			ui.BeginFrame(input, list, Matrix4x4.Identity, 0);
			window.DrawContent(ui, null, new UiRect(0, 0, 560, 600));
			ui.EndFrame();
		}
		void Click(int x, int y)
		{
			var point = new Vector2(x, y);
			Frame(new UiInputState(point, true, true, false, "", false, false));
			Frame(new UiInputState(point, false, false, true, "", false, false));
		}
		AssetEntry Create(int option)
		{
			window = browser;
			Click(50, 10);
			Click(50, 34 + option * 20);
			Click(180, 10);
			Frame(default);
			var entry = browser.SelectedAsset ?? throw new Exception("Asset creation failed. " + browser.LastError);
			window = inspector;
			inspector.RefreshResources(browser.Assets);
			inspector.Inspect(entry);
			return entry;
		}

		var mesh = Create(1);
		if (mesh.AssetType != "Material" || MaterialAsset.Load(mesh.FilePath).ShaderName != "Surface3D")
			throw new Exception("Incorrect new material.");
		Click(180, 74);
		Click(180, 96); // LitCube
		var shared = SceneSerializer.LoadMaterialAsset(mesh.RelativePath);
		if (shared.Shader?.FileName != "LitCube") throw new Exception("Shader selection did not persist.");
		Click(180, 126);
		Frame(new UiInputState(Vector2.Zero, false, false, false, "0.7", false, true));
		if (shared.GetFloat("_Ambient") != 0.7f || UAssets.Load(mesh.MetadataPath).AssetId != Guid.Parse(mesh.AssetGuid))
			throw new Exception("Editing a shared material lost its value or identity.");
		var owner = GameObject.Create("Surface")!;
		var renderer = MeshRenderer.Create(owner)!;
		inspector.Inspect(null);
		inspector.SelectedObject = owner;
		inspector.Scene = SceneSerializer.CaptureHierarchy();
		Click(180, 240); // Mesh Renderer > Material
		Click(180, 282);
		if (renderer.Material?.NativeHandle != shared.NativeHandle) throw new Exception("Mesh material assignment failed.");
		var codec = new SceneAssetCodec();
		if (!codec.TryWrite(SceneSerializer.CaptureScene(), out string text, out var error) ||
			!codec.TryRead(text, out var scene, out error) || !SceneSerializer.RestoreScene(scene, true, out error) ||
			!SceneSerializer.CaptureScene().Objects.Single().Components.Any(c => c.MaterialAssetPath == mesh.RelativePath))
			throw new Exception("Material reference did not survive scene restore. " + error);

		var sky = Create(1);
		Click(180, 74);
		Click(180, 176); // Skybox
		Click(240, 100); // Zenith Color
		Frame(new UiInputState(Vector2.Zero, false, false, false, "#FF00FFFF", false, true));
		var skyAsset = MaterialAsset.Load(sky.FilePath);
		if (skyAsset.ShaderName != "Skybox" || sky.FilePath == mesh.FilePath) throw new Exception("Sky creation failed.");
		if (skyAsset.Vectors["_ZenithColor"] != new Vector4(1, 0, 1, 1)) throw new Exception("Sky color did not persist.");
		foreach (string key in new[] { "_HorizonColor", "_GroundColor" })
			skyAsset.Vectors[key] = new Vector4(1, 0, 1, 1);
		skyAsset.Floats["_SunIntensity"] = 0;
		ProjectAssets.SaveMaterial(sky.FilePath, skyAsset);

		var config = Create(2);
		Click(180, 74);
		Click(180, 96); // Cartoon
		Click(180, 100);
		Click(180, 162); // None, built-in, new material
		Click(180, 178);
		Frame(new UiInputState(Vector2.Zero, false, false, false, "42", false, true));
		Click(180, 204);
		Frame(new UiInputState(Vector2.Zero, false, false, false, "0", false, true));
		Click(180, 256); // Set Active
		RenderPipelineManager.PreparePipeline();
		var asset = RenderPipelineAsset.Parse(File.ReadAllText(config.FilePath));
		if (asset.Script != "Assembly.Rendering.CartoonRenderPipeline" ||
			RenderPipelineManager.ActivePipeline?.GetType().FullName != asset.Script || asset.Skybox != sky.RelativePath || asset.BloomIntensity != 0 ||
			RenderPipelineManager.ActiveName != "Pipeline" || RenderSettings.ShadowDistance != 42 || RenderPipelineManager.ActivePipeline!.PostProcess!.IsActive ||
			RenderSettings.ResolvedSkybox?.GetFloat("_SunIntensity") != 0)
			throw new Exception("Unexpected active pipeline. " + asset);
		skyAsset.Floats["_SunIntensity"] = 2;
		ProjectAssets.SaveMaterial(sky.FilePath, skyAsset);
		System.Threading.Thread.Sleep(300); // Cross the runtime's file polling interval.
		RenderPipelineManager.PreparePipeline();
		if (RenderSettings.ResolvedSkybox?.GetFloat("_SunIntensity") != 2)
			throw new Exception("Changing only the material should reload the sky.");
		skyAsset.Floats["_SunIntensity"] = 0;
		ProjectAssets.SaveMaterial(sky.FilePath, skyAsset);
		var original = RenderSettings.ResolvedSkybox;
		var previous = RenderPipelineManager.ActivePipeline;
		File.WriteAllText(config.FilePath, (asset with { Script = "Assembly.MissingPipeline" }).ToYaml());
		RenderPipelineManager.RequestReload();
		RenderPipelineManager.PreparePipeline();
		if (!ReferenceEquals(previous, RenderPipelineManager.ActivePipeline))
			throw new Exception("Missing script replaced the working pipeline.");
		File.WriteAllText(config.FilePath, (asset with { Skybox = mesh.RelativePath }).ToYaml());
		RenderPipelineManager.RequestReload();
		RenderPipelineManager.PreparePipeline();
		if (!ReferenceEquals(original, RenderSettings.ResolvedSkybox) || !original!.IsValid)
			throw new Exception("Invalid sky replaced the last working material.");
		File.WriteAllText(config.FilePath, (asset with { Skybox = null, ClearColor = Color.Green }).ToYaml());
		RenderPipelineManager.RequestReload();
		RenderPipelineManager.PreparePipeline();
		if (RenderSettings.ResolvedSkybox != null || !RenderSettings.BackgroundColor.Equals(Color.Green) || original.IsValid)
			throw new Exception("Disabling the sky did not release it or reveal the clear color.");
		File.WriteAllText(config.FilePath, asset.ToYaml());
		RenderPipelineManager.RequestReload();
		var camera = Camera.Create(GameObject.Create("Camera")!)!;
		Camera.Main = camera;
		camera.ProjectionMode = CameraProjectionMode.Perspective;
		camera.FieldOfView = 50;
		// Keep the first capture magenta, then use the sun as a world-space landmark.
		// RunUAssets.ps1 holds each pose for five frames before swapchain readback.
		var sunDirection = new Vector3(0.4f, 0.25f, -1);
		RenderPipelineManager.BeforeFrame += CaptureSky;
		void CaptureSky(ScriptableRenderContext context)
		{
			long frame = Time.FrameCount - 1;
			if (frame < 5 || frame % 5 != 0) return;
			if (frame == 5)
			{
				var material = RenderSettings.ResolvedSkybox!;
				material.SetVector("_SunDirection", new Vector4(sunDirection, 0));
				material.SetVector("_SunColor", Vector4.One);
				material.SetFloat("_SunIntensity", 1);
			}

			int pose = (int)(frame / 5 - 1);
			int step = pose % 3;
			var eye = step == 0 ? Vector3.Zero : new Vector3(8192, -512, 3072);
			if (pose < 6)
			{
				var forward = step == 2 ? -Vector3.UnitZ : sunDirection;
				RenderPipelineManager.SetPreviewDirection(eye, forward, pose < 3 ? 0 : 1);
			}
			else
			{
				RenderPipelineManager.SetPreviewView(null);
				var transform = camera.OwnerGameObject!.Transform;
				transform.Position = eye;
				transform.LocalEulerAngles = step == 2 ? Vector3.Zero : new Vector3(14, -21, 0);
				if (step == 2) RenderPipelineManager.BeforeFrame -= CaptureSky;
			}
		}
		Debug.Log("Rendering assets passed");
	}
}
