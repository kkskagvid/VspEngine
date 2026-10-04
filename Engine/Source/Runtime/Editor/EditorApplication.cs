using System;

using VspEditor.Project;
using VspEditor.Viewports;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S ENTRY POINT, named by whoever wants it open.
	///
	/// The editor is a separate managed module (VspEditor.dll) next to the engine,
	/// so its lifetime is explicit: the run that loads it calls
	/// <see cref="Start"/>, the engine keeps owning WHEN the frame is drawn because
	/// this class only publishes an overlay of the engine's UI frame
	/// (<see cref="UiSystem.ImmediateOverlay"/>), and <see cref="Shutdown"/> takes
	/// the overlay back and forgets the editor's state.
	///
	/// WHAT STARTING DOES, in order: it registers the .assets scene codec (so the
	/// engine can write a scene through YAML), it asks every editor codec to answer
	/// for itself with its own self-test, it opens the project the run staged, it
	/// reads that project's default scene, and it publishes the editor's views.
	/// A step that fails is LOGGED and does not stop the others: an editor that
	/// cannot read its project still opens.
	///
	/// Nothing here decides that this run IS the editor: its configuration
	/// (--editor) is what made VspEditor.dll the application, and
	/// <see cref="EditorGameModule"/> is what calls in once the engine loaded it.
	///
	/// Nothing throws.
	/// </summary>
	public static class EditorApplication
	{
		// The offscreen view renderer: the editor's own, because a viewport panel draws
		// what somebody rendered and that somebody is the editor when no game is there
		// to do it.
		private static readonly EditorViewportRenderer viewportRenderer = new EditorViewportRenderer();

		private static EditorWindow? window;
		private static Font? editorFont;
		private static bool hasReportedViews;
		private static int drawnFrameCount;

		// How many frames the editor waits for its views' pictures before it reports
		// without them. The host renders them from the frame's PREPASS - before the UI
		// frame that first lays the panels out - so the very first frame cannot have
		// one, and a report taken then would always say "no".
		private const int ViewReportGraceFrames = 10;

		/// <summary>True while the editor is started and its overlay is published.</summary>
		public static bool IsRunning => window != null;

		/// <summary>
		/// Starts the editor: registers its codecs, runs its self-tests, opens the
		/// project and its default scene, and publishes the overlay. Returns false
		/// (with the reason already in the engine log) only when it is already
		/// running.
		/// </summary>
		public static bool Start()
		{
			if (window != null)
			{
				Debug.LogWarning("Editor: the editor is already running; Start() is ignored.");
				return true;
			}

			// The engine's scene serializer writes .assets through whatever codec is
			// registered; this is where the editor registers its YAML one.
			EditorProject.EnsureSceneCodec();

			RunSelfTests();

			// Open the project the run staged, then read the scene it names. The live
			// scene is only replaced when it is EMPTY: an editor that opened on the
			// game's running scene must not destroy it.
			bool didLoadProject = EditorProject.LoadDefault();
			bool replaceExistingScene = Application.GameObjectCount == 0;
			if (!EditorProject.LoadDefaultScene(replaceExistingScene, out string sceneError))
			{
				Debug.LogWarning("Editor: the project's default scene could not be opened: " + sceneError);
			}

			window = new EditorWindow();
			// A COMPACT FACE: the editor's rows are twenty pixels and its chrome is the
			// design's, which is drawn for a twelve-pixel interface. A larger face would
			// leave a row with no padding and run a label into its neighbour.
			editorFont = Font.LoadDefault(11.0f);
			hasReportedViews = false;
			drawnFrameCount = 0;
			lastViewDrawCount = 0;
			lastRenderedViewCount = 0;

			// THE VIEWS ARE RENDERED BY THE ENGINE'S OWN FRAME-PREPASS HOOK, not by a
			// pipeline: the run installs a pipeline of its own or none at all, and a
			// viewport has to work either way. The hook runs with no pass open, so it is
			// the one place a view can render itself whatever frames the run.
			RenderPipelineManager.FramePrepassHook = RenderViewportPrepass;
			UiSystem.ImmediateOverlay = Draw;

			Debug.Log("Editor: the editor is running as an overlay of the engine's UI frame (project '"
				+ VspProject.Current.ProjectName + "' " + (didLoadProject ? "loaded" : "using defaults")
				+ ")." + (editorFont != null && editorFont.IsValid ? "" : " No font was loaded, so its views draw without text."));
			return true;
		}

		/// <summary>Stops the editor: takes the overlay and the dock canvas back.</summary>
		public static void Shutdown()
		{
			if (window == null)
			{
				return;
			}

			// Only give the overlay back when it is still ours: a game that replaced
			// it after starting the editor owns it now.
			if (UiSystem.ImmediateOverlay == (UiSystem.ImmediateOverlayCallback)Draw)
			{
				UiSystem.ImmediateOverlay = null;
			}

			// The dock canvas is the editor's; stop offering it to the engine.
			UiSystem.EditorCanvas = null;

			// The frame-prepass hook is given back the same way, and only when it is
			// still ours; the renderer's targets and mesh buffers go with it, while the
			// graphics device is still alive.
			if (RenderPipelineManager.FramePrepassHook == (Action<ScriptableRenderContext, Camera?>)RenderViewportPrepass)
			{
				RenderPipelineManager.FramePrepassHook = null;
			}

			viewportRenderer.Dispose();

			window = null;
			editorFont = null;
			hasReportedViews = false;
			Debug.Log("Editor: stopped.");
		}

		/// <summary>
		/// Gives the Scene view the camera it navigates with, or takes it away
		/// again (null).
		///
		/// WHO CALLS THIS, AND WHY IT MATTERS. The Scene view's navigation writes
		/// the camera it was given, so a view that was given none must not navigate
		/// at all - otherwise a drag in the view moves whatever camera it fell back
		/// to, which is the scene's own. The editor's host creates an editor camera and
		/// calls this; a run that gave the views no camera of their own leaves it alone,
		/// and the view says it has no editor camera.
		/// </summary>
		public static bool SetSceneViewCamera(Camera? camera)
		{
			if (window == null)
			{
				Debug.LogWarning("Editor: no editor is running, so there is no scene view to give a camera to.");
				return false;
			}

			window.SetSceneViewCamera(camera);
			return true;
		}

		/// <summary>True once the Scene view has a camera of its own to navigate.</summary>
		public static bool HasSceneViewCamera => window != null && window.HasSceneViewCamera;

		/// <summary>The camera the Scene view looks through, or null while it has none.</summary>
		public static Camera? SceneViewCamera => window?.SceneViewCamera;

		/// <summary>
		/// The pixel rectangles the two views drew their picture areas into, as the
		/// LAST UI frame laid them out. False while either view has not been laid out
		/// yet, which is the first frame or two of a run.
		///
		/// It is read by the host that RENDERS the views (the editor's render
		/// pipeline), which runs before the UI frame - hence "the last one drawn": a
		/// view whose size changed this frame gets the new size on the next one, and a
		/// one-frame lag on a window resize is not worth a second layout pass.
		/// </summary>
		public static bool TryGetViewBounds(out UiRect sceneViewBounds, out UiRect gameViewBounds)
		{
			sceneViewBounds = window?.SceneViewBounds ?? default;
			gameViewBounds = window?.GameViewBounds ?? default;
			return window != null &&
				sceneViewBounds.Width > 0.0f && sceneViewBounds.Height > 0.0f &&
				gameViewBounds.Width > 0.0f && gameViewBounds.Height > 0.0f;
		}

		/// <summary>Gives the views the offscreen targets their host rendered (null takes them away).</summary>
		public static void SetViewTargets(RenderTarget? sceneViewTarget, RenderTarget? gameViewTarget)
		{
			window?.SetViewTargets(sceneViewTarget, gameViewTarget);
		}

		/// <summary>The scene the views were shown: the objects the frame gathered.</summary>
		public static int SceneDrawItemCount => Application.GameObjectCount;

		/// <summary>
		/// Tells the editor which object IT owns, so a save can leave it out of the
		/// project's scene. It is the camera the host created for the Scene view: the
		/// editor's own tool, not part of what the project is editing. A host that gave
		/// the views its own scene's camera reports nothing here (0), and then nothing is
		/// left out - the scene is saved whole.
		/// </summary>
		public static void SetEditorOwnedObject(GameObject? editorOwnedObject)
		{
			editorOwnedObjectHandle = editorOwnedObject != null ? editorOwnedObject.NativeHandle : 0u;
		}

		/// <summary>Handle of the object the editor owns, or 0 when it owns none.</summary>
		public static uint EditorOwnedObjectHandle => editorOwnedObjectHandle;

		private static uint editorOwnedObjectHandle;

		/// <summary>
		/// SAVES THE SCENE the editor is editing, as the project's default scene. It is the
		/// dock's Save Scene button and the F2 key, in one place, and it says what
		/// happened: a save that failed silently is a person's work lost without a word.
		/// </summary>
		public static bool SaveScene()
		{
			if (!EditorProject.SaveSceneToDefaultScene(out string errorText))
			{
				Debug.LogError("Editor: the scene could not be saved: " + errorText);
				return false;
			}

			Debug.Log("Editor: saved the scene to the project's default scene.");
			return true;
		}

		/// <summary>True while both views have a picture to show.</summary>
		public static bool HasViewTargets =>
			window != null && window.HasSceneViewTarget && window.HasGameViewTarget;

		/// <summary>
		/// Told by the host that RENDERS the views how much it submitted this frame.
		/// The views cannot know it themselves - they draw a target somebody else
		/// filled - so the report would otherwise say a view has a picture without
		/// saying whether anything was drawn into it.
		/// </summary>
		public static void NoteViewRendering(int drawCount, int viewCount)
		{
			lastViewDrawCount = drawCount;
			lastRenderedViewCount = viewCount;
		}

		private static int lastViewDrawCount;
		private static int lastRenderedViewCount;

		/// <summary>
		/// Draws the editor into the frame the immediate-mode layer has open. The
		/// engine calls this once per frame, after the interface the game drew.
		/// </summary>
		public static void Draw(ImmediateUi ui, UiInputState input, int width, int height)
		{
			if (window == null)
			{
				return;
			}

			HandleShortcuts();

			// THE EDITOR'S FONT ATLAS IS SYNCED HERE, once per frame, before anything is drawn
			// with it. A font rasterizes glyphs on demand and hands out the atlas that holds
			// them as a texture; until that upload happened its bindless slot is -1 and every
			// run of text in this editor is DROPPED - no glyph quad, no error, no text.
			//
			// The upload is not automatic: <see cref="Canvas.SyncFontAtlases" /> is what does
			// it for a canvas, and the editor's font is NOT a canvas font - the editor draws
			// through the frame's immediate-mode overlay, which has no canvas of its own. That
			// is why this call has to be here, and why it has to run BEFORE
			// <see cref="EditorWindow.Draw" /> rather than after it: a glyph rasterized by this
			// frame's layout is uploaded by THIS frame's call, so the first frame already
			// shows its text.
			editorFont?.SyncAtlas();

			window.Draw(ui, editorFont, width, height);
			++drawnFrameCount;

			// The views' pictures are the HOST's to make (see EditorRenderPipeline), and
			// making them takes a frame: the panels are laid out by the UI frame that
			// runs AFTER the pass that renders into them. The report therefore waits
			// until the pictures exist - or until a bounded number of frames has passed,
			// so a run whose host never renders still says so instead of reporting
			// nothing at all.
			// The report waits until the host HAS rendered a view (or until the grace is
			// over, so a run whose host never renders says so): a view with a picture is
			// the host's work, and it happens before the UI frame that lays the panels out.
			bool hasRenderedViews = lastRenderedViewCount > 0;
			if (!hasReportedViews && (hasRenderedViews || drawnFrameCount >= ViewReportGraceFrames))
			{
				hasReportedViews = true;
				Debug.Log("Editor: hierarchy " + window.HierarchyObjectCount
					+ " object(s) (deepest parent chain " + window.HierarchyDeepestDepth + " level(s)), inspector "
					+ window.InspectorFieldCount
					+ " field(s), project " + window.ProjectItemCount
					+ " item(s) (" + window.ProjectAssetCount + " asset(s)), scene and game views "
					+ (window.HasSceneViewLayout && window.HasGameViewLayout ? "laid out" : "not laid out")
					+ ", scene view picture: " + (window.HasSceneViewTarget ? "yes" : "no")
					+ ", game view picture: " + (window.HasGameViewTarget ? "yes" : "no")
					+ " (" + lastRenderedViewCount + " view(s) rendered, " + lastViewDrawCount + " draw(s))"
					+ ", " + window.WindowCount + " draggable window(s)"
					+ ", a menu bar of " + window.MenuCount + " menu(s) and " + window.MenuRowCount + " row(s)"
					+ " and a toolbar of " + window.ToolbarButtonCount + " button(s)"
					+ ", by the immediate-mode UI layer.");
			}
		}

		/// <summary>
		/// Runs every editor self-test and logs each report in the engine's own
		/// PASS/FAIL style. A self-test that fails is reported as an error; none of
		/// them stops the others, and none of them throws.
		/// </summary>
		public static void RunSelfTests()
		{
			// EVERY SUITE THAT REGISTERED ITSELF, and none named here: the suites live
			// in their own assembly (VspTests.dll, see Engine/Source/Runtime/Tests),
			// which references the editor rather than the other way round. The editor
			// therefore cannot name a suite - it asks the registry to load the test
			// assembly, and runs whatever registered. A run that staged none reports
			// nothing and is not an error.
			VspEngine.SelfTestRegistry.LoadSuitesFromTestAssembly();
			System.Collections.Generic.IReadOnlyList<VspEngine.SelfTestSuite> suites =
				VspEngine.SelfTestRegistry.GetSuites();

			for (int suiteIndex = 0; suiteIndex < suites.Count; ++suiteIndex)
			{
				VspEngine.SelfTestSuite suite = suites[suiteIndex];

				// The suite's report arrives through a callback, which is what lets a
				// caller run MORE than one suite and still see every report: an
				// out-parameter could only carry the last one.
				System.Text.StringBuilder reportBuilder = new System.Text.StringBuilder();
				int failedCheckCount = suite.Run(reportText => reportBuilder.Append(reportText));
				LogSelfTest(suite.Name, failedCheckCount, reportBuilder.ToString());
			}
		}

		/// <summary>
		/// THE SIMULATION SWITCH, from the keyboard as well as from the dock: F5 is the
		/// play/pause toggle every editor has, F6 ends the session. Both go through
		/// <see cref="PlayMode"/>, whose state machine reports an action that does not
		/// apply - so a key can never leave the simulation in a state a button could not
		/// have reached.
		///
		/// The PLAY CLOCK is accumulated here, once per drawn frame: a session's frames
		/// and seconds are measured against the engine's own clock, so they are the same
		/// numbers whether the views were laid out this frame or not.
		/// </summary>
		private static void HandleShortcuts()
		{
			if (Input.GetKeyDown(KeyCode.F5))
			{
				PlayMode.Toggle();

				// A line of the EDITOR'S own, naming the key: the engine's PlayMode
				// reports its own transitions, and the editor's self-test exercises the
				// same transitions, so "a session started" is not by itself proof that a
				// key reached the editor. This is.
				Debug.Log("Editor: the play control was triggered from the keyboard (F5); the simulation is now "
					+ PlayMode.Describe() + ".");
			}

			// F2 SAVES THE SCENE the editor is editing: the same call the dock's button
			// makes, so a scene written from a key and one written from a click are the
			// same file.
			if (Input.GetKeyDown(KeyCode.F2))
			{
				SaveScene();
			}

			if (Input.GetKeyDown(KeyCode.F6))
			{
				// The session's own numbers are read BEFORE the stop resets them: a stop
				// that reported zeros would forget the session it just ended.
				long sessionFrameCount = PlayMode.PlayedFrameCount;
				float sessionSeconds = PlayMode.PlayedSeconds;
				PlayMode.Stop();

				Debug.Log("Editor: the play control was triggered from the keyboard (F6); the session it ended ran "
					+ sessionFrameCount + " frame(s) in "
					+ sessionSeconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
					+ " second(s).");
			}

			// CTRL+1 AND CTRL+2 CHOOSE WHICH OF THE CENTRE COLUMN'S TWO VIEWS IS IN
			// FRONT, which is the tab bar's own switch reached from the keyboard: the
			// digits alone belong to the scene view's transform channels, so the modifier
			// is what keeps the two apart.
			if (Input.GetModifier(InputModifier.Control))
			{
				if (Input.GetKeyDown(KeyCode.Key1))
				{
					window?.ShowSceneView();
				}
				else if (Input.GetKeyDown(KeyCode.Key2))
				{
					window?.ShowGameView();
				}
			}

			PlayMode.AccumulatePlayClock();
		}

		/// <summary>
		/// THE EDITOR'S OFF-SCREEN PASSES: the engine calls this once per frame with no
		/// render pass open. Each view is rendered from ITS OWN camera into ITS OWN
		/// target, and the panels are then handed the targets to show.
		///
		/// The GAME view looks through the run's own camera: the frame's when the run has
		/// a pipeline, and the scene's first camera when it does not. The
		/// SCENE view looks through the camera a host gave it, and a view that has none
		/// is simply not rendered - it says so in its own report rather than moving a
		/// camera it does not own.
		/// </summary>
		private static void RenderViewportPrepass(ScriptableRenderContext context, Camera? frameCamera)
		{
			if (window == null || context == null)
			{
				return;
			}

			viewportRenderer.BeginFrame();

			// A view's SIZE is the panel's business - the panel lays itself out - so the
			// rectangles the last UI frame drew are what the targets are built from.
			if (!TryGetViewBounds(out UiRect sceneViewBounds, out UiRect gameViewBounds))
			{
				return;
			}

			Camera? gameViewCamera = frameCamera ?? VspEngine.Camera.GetMainCamera();

			bool hasSceneViewPicture =
				viewportRenderer.EnsureTarget("Scene", (int)MathF.Round(sceneViewBounds.Width), (int)MathF.Round(sceneViewBounds.Height), true) &&
				viewportRenderer.RenderView(context.CommandBuffer, "Scene", window.SceneViewCamera, viewportRenderer.SceneViewTarget, context.DrawItems);

			bool hasGameViewPicture =
				viewportRenderer.EnsureTarget("Game", (int)MathF.Round(gameViewBounds.Width), (int)MathF.Round(gameViewBounds.Height), false) &&
				viewportRenderer.RenderView(context.CommandBuffer, "Game", gameViewCamera, viewportRenderer.GameViewTarget, context.DrawItems);

			// Whatever happened, the panels get the targets that exist: a view whose target
			// could not be made keeps its placeholder and says why.
			SetViewTargets(viewportRenderer.SceneViewTarget, viewportRenderer.GameViewTarget);
			NoteViewRendering(viewportRenderer.DrawnDrawCount, viewportRenderer.RenderedViewCount);

			// The camera is FRAME state: the frame the engine is about to open has to look
			// through the camera the run gave it, not through the last view's.
			if ((hasSceneViewPicture || hasGameViewPicture) && frameCamera != null)
			{
				context.CommandBuffer.SetCamera(frameCamera);
			}
		}

		private static void LogSelfTest(string name, int failedCheckCount, string reportText)
		{
			if (failedCheckCount == 0 && reportText.Length > 0)
			{
				Debug.Log(reportText);
				return;
			}

			Debug.LogError("Editor: " + name + " self-test reported " + failedCheckCount
				+ " failed check(s). " + reportText);
		}
	}
}
