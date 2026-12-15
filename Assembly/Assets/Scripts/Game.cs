using Assembly.Rendering;
using VspEngine;
using VspEngine.Rendering;

namespace Assembly;

public sealed class Game : IGameModule
{
	private DemoScene? scene;

	public void OnGameLoad()
	{
		DemoProjectConfig.Load(DemoProjectConfig.DefaultFilePath);
		scene = new DemoScene();
		RenderPipelineManager.BeforeFrame += scene.Update;
	}

	public void OnGameUnload()
	{
		if (scene == null) return;
		RenderPipelineManager.BeforeFrame -= scene.Update;
		scene.Dispose();
	}
}
