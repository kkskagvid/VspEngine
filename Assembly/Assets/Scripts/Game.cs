using Assembly.Rendering;

using VspEngine;
using VspEngine.Rendering;

namespace Assembly
{
	/// <summary>
	/// Entry point of the game assembly. The engine calls <see cref="OnGameLoad"/>
	/// once, right after it loaded this assembly, and that is where the game
	/// takes over rendering: it installs its own pipeline.
	///
	/// The project's PARAMETERS are read here, before anything is created: which
	/// shader the scene is drawn with, how the light is set, where the ground is,
	/// how the camera opens and what the script drives all come from
	/// Config/DemoProject.json (see <see cref="DemoProjectConfig"/>). Reading them
	/// first is what keeps a value out of the code: the pipeline and the scripts
	/// only look up what the file says.
	///
	/// The pipeline is what loads the game's shaders (<see cref="Shader.Load"/>),
	/// which is why nothing is drawn - and no shader file is read - before this
	/// runs. The engine ships no pipeline and loads no shader by itself.
	/// </summary>
	public sealed class Game : IGameModule
	{
		private LitCubeRenderPipeline? pipeline;

		public void OnGameLoad()
		{
			DemoProjectConfig.Load(DemoProjectConfig.DefaultFilePath);

			pipeline = new LitCubeRenderPipeline();
			RenderPipelineManager.ActivePipeline = pipeline;

			Debug.Log("Game: installed " + nameof(LitCubeRenderPipeline)
				+ " (shader '" + DemoProjectConfig.Current.SceneShaderName + "' is loaded on its first frame).");
		}

		public void OnGameUnload()
		{
			// Releasing the pipeline releases the graphics resources it created
			// (the shader modules live in the pipelines, so they go with it).
			RenderPipelineManager.ActivePipeline = null;
			pipeline = null;
		}
	}
}
