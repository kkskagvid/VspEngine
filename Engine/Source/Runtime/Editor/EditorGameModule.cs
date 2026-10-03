using VspEngine;
using VspEngine.Rendering;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR AS AN APPLICATION, rather than as an overlay on someone else's run.
	///
	/// The engine hosts ONE game assembly and, right after loading it, calls
	/// <see cref="IGameModule.OnGameLoad"/> on the single type that implements
	/// <see cref="IGameModule"/>. Naming VspEditor.dll as that assembly is what
	/// makes the editor a PROGRAM: the run starts with no game at all, this starts
	/// the editor, and what the window shows is the editor - the engine still opens
	/// the frame, paints it and draws the interface every frame, so a run with no
	/// pipeline is a cleared window with the editor's views on it.
	///
	/// THE TWO WAYS TO OPEN THE EDITOR DO NOT FIGHT. A game calls
	/// <see cref="EditorApplication.Start"/> itself (that is the in-game editor:
	/// the game keeps running and the editor draws over it), and a standalone host
	/// names this assembly as the game (that is the editor program).
	/// <see cref="EditorApplication.Start"/> answers that it is already running, so
	/// a run that somehow does both opens the editor once.
	///
	/// Nothing throws: a module that cannot start is reported in the engine log and
	/// the host keeps running, which is the contract <see cref="IGameModule"/>
	/// states.
	/// </summary>
	public sealed class EditorGameModule : IGameModule
	{
		// The camera the Scene view navigates with. The host owns it and releases it
		// when the editor stops, so it is not left in the project's scene.
		private static GameObject? editorCameraObject;
		private static Camera? editorCamera;

		// The pipeline this host installs so the editor's views have a picture. It is
		// remembered so taking it away releases exactly what was installed.
		private static EditorRenderPipeline? editorPipeline;

		/// <summary>
		/// Starts the editor. Called once by the engine, after this assembly loaded
		/// and before the first frame.
		/// </summary>
		public void OnGameLoad()
		{
			if (EditorApplication.IsRunning)
			{
				// A game already opened the editor on its own scene; that one wins, and
				// saying so is the difference between a quiet log and a mystery.
				Debug.Log("Editor: the editor was already running when the editor assembly loaded; "
					+ "the earlier one keeps the window.");
				return;
			}

			if (!Application.IsEditorEnabled)
			{
				// The editor is the application here, so it opens either way; the run's
				// own editor flag is what the ENGINE's bookkeeping reads, so a host that
				// left it off is told rather than silently overridden.
				Debug.Log("Editor: this run did not enable the editor (--editor, or \"editor\": true in "
					+ "the run's configuration). A standalone editor host asks for both: the editor "
					+ "assembly as the game assembly, and the editor flag set.");
			}

			if (!EditorApplication.Start())
			{
				Debug.LogError("Editor: the editor could not start, so this run has no application.");
				return;
			}

			// THE SCENE VIEW GETS A CAMERA OF ITS OWN. This host owns the run, so it
			// may add one; the camera is created AFTER the project's scene was opened
			// (Start does that), so a scene that ships its own camera keeps the
			// Game view - the Game view follows the scene's camera, and this one is
			// only what the Scene view navigates. A host editing someone else's
			// running game must NOT do this, which is why it lives here.
			// THE SCENE THE VIEWS SHOW. A project whose scene is EMPTY has nothing for
			// an editor to look at, and an editor window that shows nothing is not a
			// working editor. The host therefore gives an empty scene a camera and a
			// mesh - and only an empty one: a scene with content is the project's, and
			// changing it would be the editor editing without being asked.
			SeedEmptyScene();

			CreateEditorCamera();

			// THE EDITOR DRAWS THE SCENE ITSELF. A run whose application is the editor
			// has no game pipeline, so nothing would render the scene and the Scene and
			// Game views would only ever hold placeholders. Installing this host's
			// pipeline is what gives them a picture; it is installed HERE, and not by a
			// game that merely opened the editor over its own run, because a game's
			// pipeline is the one that should draw a game's scene.
			InstallRenderPipeline();

			Debug.Log("Editor: running as the APPLICATION (the game assembly is VspEditor.dll): there is "
				+ "no game above it, so the editor's own views are the whole window.");
		}

		/// <summary>
		/// Creates the camera the Scene view navigates with. Failure is reported and
		/// the view is simply left without one, in which case it stops navigating
		/// rather than moving the scene's own camera.
		/// </summary>
		/// <summary>
		/// Installs this host's render pipeline, once: it gives the run the SCENE's own
		/// camera as its frame camera, so the window shows the scene's sky behind the
		/// editor. The editor's VIEWPICTURES do not come from it - they are drawn by the
		/// editor's own off-screen passes, which run whatever the run's pipeline is.
		/// </summary>
		private static void InstallRenderPipeline()
		{
			if (editorPipeline != null)
			{
				return;
			}

			editorPipeline = new EditorRenderPipeline();
			RenderPipelineManager.ActivePipeline = editorPipeline;

			Debug.Log("Editor: the editor frames the run with the scene's own camera (this run installed no "
				+ "pipeline), and its views render themselves into their own offscreen targets.");
		}

		/// <summary>
		/// Gives an EMPTY scene the two things an editor is useful with: a camera to
		/// look through (which is also the Game view's camera) and a mesh to look at.
		/// It does nothing to a scene that already has an object, and it says what it
		/// did - a scene that changed without being told so is worse than an empty one.
		/// </summary>
		private static void SeedEmptyScene()
		{
			if (Application.GameObjectCount > 0)
			{
				return;
			}

			GameObject? cameraObject = GameObject.Create("Main Camera");
			if (cameraObject != null)
			{
				if (Camera.Create(cameraObject) == null)
				{
					Debug.LogError("Editor: the default scene's camera could not be created, so the Game view "
						+ "has nothing to look through.");
				}
				else
				{
					cameraObject.Transform.LocalPosition = new System.Numerics.Vector3(0.0f, 1.5f, -5.0f);
					cameraObject.Transform.LocalEulerAngles = new System.Numerics.Vector3(16.0f, 0.0f, 0.0f);
				}
			}

			// A PARENT AND ITS CHILD, so the hierarchy view has a parent chain to show:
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
					Debug.LogError("Editor: the default scene's mesh renderer could not be created, so the "
						+ "cube is not drawn.");
				}
			}

			Debug.Log("Editor: the project's scene was empty, so the editor host created a default scene "
				+ "(a camera, a stage and the cube parented to it) for the views to show; it is not saved "
				+ "until Save Scene is used.");
		}

		private static void CreateEditorCamera()
		{
			editorCameraObject = GameObject.Create("Editor Camera");
			if (editorCameraObject == null)
			{
				Debug.LogError("Editor: the editor camera object could not be created, so the Scene view "
					+ "has no camera of its own to navigate and will not move the scene's.");
				return;
			}

			editorCamera = Camera.Create(editorCameraObject);
			if (editorCamera == null)
			{
				Debug.LogError("Editor: the editor camera could not be created, so the Scene view has no "
					+ "camera of its own to navigate and will not move the scene's.");
				editorCameraObject.Destroy();
				editorCameraObject = null;
				return;
			}

			EditorApplication.SetSceneViewCamera(editorCamera);

			// THE EDITOR'S CAMERA IS THE EDITOR'S: a save leaves it out of the project's
			// scene, because a scene that carried it would gain another camera every time
			// the file was opened again.
			EditorApplication.SetEditorOwnedObject(editorCameraObject);

			Debug.Log("Editor: the Scene view has its own camera ('" + editorCamera.Name
				+ "') and a save leaves it out of the project's scene; the Game view keeps "
				+ "following the scene's camera.");
		}

		/// <summary>
		/// Stops the editor. Called once before the engine shuts the graphics backend
		/// down, while the interface is still alive.
		/// </summary>
		public void OnGameUnload()
		{
			// The pipeline goes first: releasing it gives back the targets the views
			// were showing, while the graphics device is still alive.
			if (editorPipeline != null)
			{
				if (ReferenceEquals(RenderPipelineManager.ActivePipeline, editorPipeline))
				{
					// The manager disposes the pipeline it replaces, which is this one.
					RenderPipelineManager.ActivePipeline = null;
				}
				editorPipeline = null;
			}

			EditorApplication.SetSceneViewCamera(null);
			EditorApplication.SetEditorOwnedObject(null);
			editorCamera = null;

			// Destroying the object releases its camera with it, so the project's
			// scene is left as it was found.
			editorCameraObject?.Destroy();
			editorCameraObject = null;

			EditorApplication.Shutdown();
		}
	}
}
