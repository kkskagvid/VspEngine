using System.Numerics;

using VspEngine;
using VspEngine.Rendering;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR AS AN APPLICATION, rather than as an overlay on someone else's run.
	///
	/// The engine hosts ONE game assembly and, right after loading it, calls
	/// <see cref="IGameModule.OnGameLoad"/> on the single type that implements
	/// <see cref="IGameModule"/>. Naming VspEditor.dll as that assembly is what makes
	/// the editor a PROGRAM: the run starts with no game at all, this starts the
	/// editor, and what the window shows is the editor - the engine still opens the
	/// frame, paints it and draws the interface every frame, so a run with no pipeline
	/// is a cleared window with the editor's windows on it.
	///
	/// IT IS HOW THE EDITOR OPENS AT ALL: a run that hosts the editor names this
	/// assembly as its game, and nothing else calls <see cref="EditorApplication.Start"/>.
	/// Start answers that the editor is already running when something has opened it,
	/// so it opens once however many callers ask.
	///
	/// Nothing throws: a module that cannot start is reported in the engine log and the
	/// host keeps running, which is the contract <see cref="IGameModule"/> states.
	/// </summary>
	public sealed class EditorGameModule : IGameModule
	{
		// The pipeline this host installs when the run has none. It is remembered so
		// taking it away releases exactly what was installed.
		private static RenderPipeline? installedFallbackPipeline;

		/// <summary>
		/// Starts the editor. Called once by the engine, after this assembly loaded and
		/// before the first frame.
		/// </summary>
		public void OnGameLoad()
		{
			if (EditorApplication.IsRunning)
			{
				// Something opened the editor before this module ran; that one wins, and
				// saying so is the difference between a quiet log and a mystery.
				Debug.Log("Editor: the editor was already running when the editor assembly loaded; "
					+ "the earlier one keeps the window.");
				return;
			}

			if (!EditorApplication.Start())
			{
				Debug.LogError("Editor: the editor could not start, so this run has no application.");
				return;
			}

			// THE SCENE THE WINDOWS SHOW. A project whose scene is EMPTY has nothing for
			// an editor to look at, and an editor window that shows nothing is not a
			// working editor. The host therefore gives an empty scene a camera, a light
			// and a mesh - and only an empty one: a scene with content is the project's,
			// and changing it would be the editor editing without being asked.
			SeedEmptyScene();

			// THE EDITOR'S OWN FRAME. A run whose application is the editor has no game
			// pipeline, so nothing would render the scene behind the editor's windows.
			// Installing the engine's built-in pipeline is what gives the window a scene
			// to show; it is installed HERE, and not by a game that merely opened the
			// editor over its own run, because a game's pipeline is the one that should
			// draw a game's scene.
			InstallRenderPipeline();

			Debug.Log("Editor: running as the APPLICATION (the game assembly is VspEditor.dll): there is "
				+ "no game above it, so the editor's own windows are the whole interface.");
		}

		/// <summary>
		/// Gives the run a pipeline ONLY IF THE PROJECT HAS NONE: the editor does not
		/// have a rendering pipeline of its own, so it renders with the project's - and
		/// what it installs here is the ENGINE's BUILT-IN one, which is the fallback every
		/// run shares (<see cref="VspEngine.Rendering.BuiltinRenderPipeline"/>).
		///
		/// Reading <see cref="RenderPipelineManager.ActivePipeline"/> is what asks the
		/// question: its getter builds the pipeline a project registered as its default,
		/// so a project that HAS one is used and none is installed over it.
		/// </summary>
		private static void InstallRenderPipeline()
		{
			if (installedFallbackPipeline != null)
			{
				return;
			}

			if (RenderPipelineManager.ActivePipeline != null)
			{
				Debug.Log("Editor: the run renders with the PROJECT's own pipeline ('"
					+ RenderPipelineManager.ActivePipeline.GetType().Name + "'); the editor draws no frame of its own.");
				return;
			}

			installedFallbackPipeline = new BuiltinRenderPipeline();
			RenderPipelineManager.ActivePipeline = installedFallbackPipeline;

			Debug.Log("Editor: the project installed no rendering pipeline, so the run is framed by the ENGINE'S "
				+ "BUILT-IN pipeline (it draws the scene's meshes from the scene's main camera).");
		}

		/// <summary>
		/// Gives an EMPTY scene the three things an editor is useful with: a camera to
		/// look through, a light that lights it and a mesh to look at. It does nothing to
		/// a scene that already has an object, and it says what it did - a scene that
		/// changed without being told so is worse than an empty one.
		/// </summary>
		private static void SeedEmptyScene()
		{
			if (VspEngine.Application.GameObjectCount > 0)
			{
				return;
			}

			GameObject? cameraObject = GameObject.Create("Main Camera");
			if (cameraObject != null)
			{
				Camera? mainCamera = Camera.Create(cameraObject);
				if (mainCamera == null)
				{
					Debug.LogError("Editor: the default scene's camera could not be created, so nothing is "
						+ "rendered through it.");
				}
				else
				{
					cameraObject.Transform.LocalPosition = new Vector3(0.0f, 1.5f, -5.0f);
					cameraObject.Transform.LocalEulerAngles = new Vector3(16.0f, 0.0f, 0.0f);

					// AND THE SCENE'S OWN CAMERA IS THE MAIN ONE: a scene is rendered
					// through the camera somebody SELECTED, so the editor's default scene
					// selects the camera it just made.
					Camera.Main = mainCamera;
				}
			}

			// A SUN, for the same reason: a scene is LIT by a DirectionalLight component
			// and by nothing else, so the editor's default scene carries one - straight
			// down, which is the light every view of it is read under.
			GameObject? sunObject = GameObject.Create("Directional Light");
			if (sunObject != null)
			{
				DirectionalLight? sun = DirectionalLight.Create(sunObject);
				if (sun == null)
				{
					Debug.LogError("Editor: the default scene's directional light could not be created, so the "
						+ "scene is drawn unlit until one is added.");
				}
				else
				{
					sun.UseTransformRotation = false;
					sun.Direction = new Vector3(0.0f, -1.0f, 0.0f);
					sunObject.Transform.LocalEulerAngles = new Vector3(90.0f, 0.0f, 0.0f);
				}
			}

			// A PARENT AND ITS CHILD, so the hierarchy window has a parent chain to show:
			// the editor's own default scene is the one place it can demonstrate one
			// without touching a project's scene.
			GameObject? stageObject = GameObject.Create("Editor Stage");

			GameObject? cubeObject = GameObject.Create("Cube");
			if (cubeObject != null)
			{
				if (stageObject != null && !cubeObject.Transform.SetParent(stageObject.Transform, false))
				{
					Debug.LogError("Editor: the default scene's cube could not be parented to 'Editor Stage'; it "
						+ "stays a scene root.");
				}

				MeshFilter? meshFilter = MeshFilter.Create(cubeObject);
				if (meshFilter != null)
				{
					meshFilter.Mesh = Mesh.CreateCube(1.0f);
				}

				if (MeshRenderer.Create(cubeObject) == null)
				{
					Debug.LogError("Editor: the default scene's mesh renderer could not be created, so the cube "
						+ "is not drawn.");
				}
			}

			Debug.Log("Editor: the project's scene was empty, so the editor host created a default scene "
				+ "(a camera, a sun, a stage and the cube parented to it) for the windows to show; it is not "
				+ "saved until Save Scene is used.");
		}

		/// <summary>
		/// Stops the editor. Called once before the engine shuts the graphics backend
		/// down, while the interface is still alive.
		/// </summary>
		public void OnGameUnload()
		{
			// The pipeline goes first: releasing it gives back the targets it made while
			// the graphics device is still alive.
			if (installedFallbackPipeline != null)
			{
				if (ReferenceEquals(RenderPipelineManager.ActivePipeline, installedFallbackPipeline))
				{
					// The manager disposes the pipeline it replaces, which is this one.
					RenderPipelineManager.ActivePipeline = null;
				}
				installedFallbackPipeline = null;
			}

			EditorApplication.Shutdown();
		}
	}
}
