using System;
using System.IO;
using VspEngine;
using VspEngine.Assets;
using VspTests;

// Loaded only by the isolated UAssets regression manifest.
public sealed class AssetRun : IGameModule
{
	public void OnGameLoad()
	{
		try { Test(); }
		catch
		{
			Application.RequestExit();
			throw;
		}
	}

	private static void Test()
	{
		if (File.Exists("Fixtures/RenderingOnly"))
		{
			RenderingAssetTests.Run();
			return;
		}
		if (File.Exists("Fixtures/EditorSceneOnly"))
		{
			EditorSceneRun.Check(sceneOnly: true);
			Application.RequestExit();
			return;
		}
		VspEngine.Rendering.PipelineFiles.OpenProject(Application.ExecutableDirectory, "RenderAssets", "GameAssembly.dll");
		VspEngine.Rendering.RenderPipelineManager.PreparePipeline();
		var owner = GameObject.Create("External settings probe")!;
		if (Physics.Gravity.Y != -6 || Rigidbody.Create(owner)?.Mass != 3
			|| BoxCollider.Create(owner)?.HalfExtents.X != 0.75f
			|| SphereCollider.Create(owner) is not { Radius: 1.25f, Friction: 0.25f }
			|| VspEngine.UI.UiTheme.CreateFromConfiguration().ControlHeight != 41
			|| VspEngine.Rendering.RenderSettings.ResolvedSkybox?.GetFloat("_SunIntensity") != 2
			|| EngineConfiguration.GetFloat("DemoProject.yaml", "player.moveSpeed") != 4)
			throw new Exception("External settings did not reach runtime.");
		owner.Destroy();
		Debug.Log("External settings passed.");
		static UAsset Load(string name) => UAssets.Load(Path.Combine("Fixtures", name + ".uassets"));
		var reference = Load("opaque.bin");
		if (reference.ReadReference().AssetType != "bin" || !reference.Data.IsEmpty)
			throw new Exception("Unsupported binary was not imported as a Reference.");
		using var texture = Load("pixel.png").CreateTexture();
		var mesh = Load("triangle.obj").ReadMesh();
		using var buffers = mesh.CreateGpuBuffers();
		if (!texture.IsValid || !buffers.Vertices.IsValid || !buffers.Indices.IsValid || buffers.IndexCount != 3)
			throw new Exception("GPU allocation failed.");
		if (Load("movie.mp4").ReadVideo().Frame(3).Length != 192 || Load("sound.wav").ReadAudio().Pcm.Length != 1600)
			throw new Exception("Unexpected decoded frame size.");
		if (!Resource.TryLoadText(Path.GetFullPath("Fixtures/message.txt.uassets"), out string text) || text != Load("message.txt").ReadText()
			|| text.Trim() != "Changed \u4e16\u754c")
			throw new Exception("Native and managed text disagree.");
		Load("level.sceneasset").InstantiateScene();
		if (SceneSerializer.CaptureScene().Objects[0].Name != "Offline") throw new Exception("Scene import failed.");
		if (SceneSerializationSelfTest.Run(out string report) != 0) throw new Exception(report);
		if (AssetMetaDataSelfTest.Run(out report) != 0) throw new Exception(report);
		if (EditorSelfTest.Run(out report) != 0) throw new Exception(report);
		if (!Array.Exists(NativeBridge.DiscoverProjectScripts("GameAssembly.dll"), name => name == "Assembly.PlayerController"))
			throw new Exception("Missing project script.");
		SceneSerializer.DestroyAllGameObjects();
		EditorSceneRun.Check();
		UAssetsTests.CheckScene(mesh, "saved.uassets", nameof(AttachedProbe));
		var camera = GameObject.Create("Camera")!;
		camera.Transform.LocalPosition = new System.Numerics.Vector3(0, 0, 4);
		Camera.Main = Camera.Create(camera);
		Debug.Log("UAssets runtime passed");
	}

	public void OnGameUnload() { }
}

public sealed class AttachedProbe : ScriptBehaviour
{
	public override void OnStart()
	{
		if (GameObject.Name == "Imported") Debug.Log("UAssets script passed.");
		Application.RequestExit();
	}
}
