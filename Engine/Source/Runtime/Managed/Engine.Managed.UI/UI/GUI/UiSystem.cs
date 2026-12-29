using System;
using System.Collections.Generic;
using System.IO;
using VspEngine.Rendering;
using VspEngine.Serialization;
using VspEngine.UI.IMGUI;

namespace VspEngine.UI
{
	/// <summary>
	/// The ENGINE's interface: it owns the frame's UI, whatever the interface is
	/// made of, and it draws it inside the frame the engine opened - never
	/// beside it and never through a pass of the game's.
	///
	/// Where it sits in a frame (<see cref="RenderPipelineManager.Render"/>):
	///
	///     engine: gather the draw list, set the camera, open the render pass,
	///             paint the sky
	///     game:   the active pipeline records its own passes
	///     ENGINE: UiSystem.RenderFrame(...)   <- the interface, on top
	///     engine: close the render pass, submit
	///
	/// The interface is therefore drawn by the same render pass, against the same
	/// depth buffer, with the same command buffer as the scene - the UI is a
	/// consumer of the wrapped graphics API, exactly like a game's pipeline, and
	/// it goes through <see cref="UiRenderer"/> (one shader, one pipeline, one
	/// dynamic vertex and index buffer per frame) rather than around it.
	///
	/// TWO LAYOUT SOURCES, one job each:
	///
	///   * <see cref="LoadLayout"/> reads a YAML DOCUMENT
	///     (<see cref="UiLayoutLoader"/>) and builds the declarative half: which
	///     elements exist, where they sit, how they look, which localisation key a
	///     static label shows. It is read once and drawn every frame;
	///   * <see cref="ImmediateCanvas"/> is the code half (the IMGUI side): the
	///     canvas a game builds and keeps in code - the live readout, the element
	///     that only exists in some state, the pointer marker.
	///
	/// Both are drawn in one frame, the layout first and the code canvas on top of
	/// it, so a game binds behaviour onto a layout instead of re-describing it.
	///
	/// Every failure is reported and turns into "this frame draws no interface";
	/// nothing here takes the frame down.
	/// </summary>
	public static class UiSystem
	{
		/// <summary>
		/// Extension a layout file name gets when it names none. It is a business
		/// string of the UI wrapper, so it lives in Resource/ui.yaml
		/// ("layout.fileExtension"); the directory a layout resolves against is the
		/// engine's own path configuration.
		/// </summary>
		public static string LayoutFileExtension =>
			EngineConfiguration.GetString(EngineConfiguration.UiFileName, "layout.fileExtension");

		// The canvases of one frame, in drawing order. Kept as a field so a frame
		// allocates nothing.
		private static readonly List<Canvas> frameCanvases = new List<Canvas>(2);

		private static UiRenderer? uiRenderer;
		private static UiRenderer? s_pEditorRenderer;
		private static UiInputState s_pCapturedInput;
		private static bool s_bHasCapturedInput;
		/// <summary>Maps or suppresses game-canvas input while the editor owns the window.</summary>
		public static Func<UiInputState, UiInputState>? SceneInputFilter { get; set; }
		private static Canvas? layoutCanvas;
		private static Canvas? immediateCanvas;

		/// <summary>
		/// The canvas the YAML layout described, or null while no layout was
		/// loaded. It belongs to the engine and is drawn before the immediate one.
		/// </summary>
		public static Canvas? LayoutCanvas => layoutCanvas;

		/// <summary>
		/// The canvas a game builds in code, drawn on top of the layout canvas, or
		/// null when the game draws no interface of its own.
		///
		/// The game owns the canvas (it is what the game puts its live widgets in);
		/// the engine only draws it.
		/// </summary>
		public static Canvas? ImmediateCanvas
		{
			get => immediateCanvas;
			set => immediateCanvas = value;
		}

		/// <summary>
		/// A canvas the EDITOR owns, drawn by the engine after the game's own
		/// canvases and before the immediate overlay. It is where an editor's
		/// retained-mode chrome (its docked Panel) lives, so the panel goes through
		/// the same layout, input and font path as every other element instead of
		/// being drawn beside it.
		///
		/// The engine only draws it; the editor owns it and clears it when it stops.
		/// </summary>
		public static Canvas? EditorCanvas { get; set; }

		/// <summary>
		/// A frame's IMMEDIATE-MODE overlay: called once per frame, after the element
		/// tree has been built into the frame's draw list and before it is recorded,
		/// with the same list, input, theme and projection the tree was built with.
		/// </summary>
		public delegate void ImmediateOverlayCallback(IMGUIUtility ui, UiInputState input, int width, int height);

		/// <summary>
		/// What the frame draws immediately, on top of its canvases - the editor is the
		/// one caller (Runtime/Editor). It is set once and the engine calls it every
		/// frame with the frame's own resources, which is what makes the two interface
		/// paradigms usable in ONE frame instead of one or the other.
		/// </summary>
		public static ImmediateOverlayCallback? ImmediateOverlay { get; set; }

		/// <summary>True once the engine's UI renderer (shader, pipeline, buffers) is ready.</summary>
		public static bool IsReady => uiRenderer?.IsReady == true || s_pEditorRenderer?.IsReady == true;

		/// <summary>Bindless slot of the 1x1 white texture solid quads sample (-1 while not ready).</summary>
		public static int SolidTextureBindlessSlot => uiRenderer?.SolidTextureBindlessSlot ?? s_pEditorRenderer?.SolidTextureBindlessSlot ?? -1;

		// -----------------------------------------------------------------
		// Layout sources
		// -----------------------------------------------------------------

		/// <summary>
		/// Loads a YAML layout and makes it the engine's layout canvas, replacing
		/// the previous one. <paramref name="layoutFileName"/> is either an
		/// absolute path or a name resolved against the executable's
		/// <c>Ui</c> directory ("DemoHud" and "DemoHud.yaml" are the same file).
		///
		/// THE DOCUMENT IS THE REPOSITORY'S YAML SUBSET: it is read and parsed here
		/// with the engine's managed reader, so a malformed layout is reported with
		/// its LINE NUMBER rather than half-drawn.
		///
		/// Returns false - with the reason already in the engine log - when the
		/// file is missing or is not a layout; the frame keeps drawing whatever it
		/// drew before.
		/// </summary>
		public static bool LoadLayout(string layoutFileName)
		{
			if (string.IsNullOrEmpty(layoutFileName))
			{
				Debug.LogError("UiSystem: no layout file name was given.");
				return false;
			}

			string layoutFilePath = ResolveLayoutFilePath(layoutFileName);

			string documentText;
			try
			{
				documentText = File.ReadAllText(layoutFilePath);
			}
			catch (Exception exception)
			{
				Debug.LogError("UiSystem: the layout document '" + layoutFilePath
					+ "' could not be read: " + exception.Message);
				return false;
			}

			if (!YamlReader.TryParse(documentText, out YamlValue layoutDocument, out string yamlError))
			{
				Debug.LogError("UiSystem: the layout document '" + layoutFilePath
					+ "' could not be read: " + yamlError);
				return false;
			}

			Canvas? loadedCanvas = UiLayoutLoader.BuildCanvas(layoutDocument);
			if (loadedCanvas == null)
			{
				return false;
			}

			ReleaseLayoutCanvas();
			layoutCanvas = loadedCanvas;

			Debug.LogInfo("UiSystem: the layout '" + layoutFilePath + "' is loaded ("
				+ CountElements(loadedCanvas) + " element(s)) and is drawn by the engine.");
			return true;
		}

		/// <summary>Drops the layout canvas; the next frame draws no layout.</summary>
		public static void UnloadLayout()
		{
			ReleaseLayoutCanvas();
		}

		/// <summary>
		/// The first element with the given name, in the layout canvas first and in
		/// the immediate one after it - which is how code binds behaviour onto a
		/// layout it did not build (a button's click, a label's text).
		/// </summary>
		public static UiElement? FindElement(string elementName)
		{
			if (string.IsNullOrEmpty(elementName))
			{
				return null;
			}

			UiElement? foundElement = layoutCanvas?.FindDescendant(elementName);
			return foundElement ?? immediateCanvas?.FindDescendant(elementName);
		}

		/// <summary>The named element as the type its caller expects, or null.</summary>
		public static TElement? FindElement<TElement>(string elementName) where TElement : UiElement =>
			FindElement(elementName) as TElement;

		// -----------------------------------------------------------------
		// The frame
		// -----------------------------------------------------------------

		/// <summary>
		/// Draws the frame's interface: every canvas is updated with this frame's
		/// input and its quads are recorded into the command buffer of the frame
		/// the engine opened. Called by <see cref="RenderPipelineManager"/> after
		/// the active pipeline's passes and before the render pass is closed.
		/// </summary>
		public static bool RenderFrame(CommandBuffer commandBuffer, int width, int height)
		{
			bool bEmbedded = RenderPipelineManager.SceneOutputBindlessSlot >= 0;
			return RenderInterface(commandBuffer, width, height, false, bEmbedded);
		}

		public static bool RenderSceneFrame(CommandBuffer pCommands, int iWidth, int iHeight)
		{
			s_pCapturedInput = UiInputState.Capture();
			s_bHasCapturedInput = true;
			if (VspEngine.Rendering.RenderPipelineManager.HasPreviewView) return true;
			return RenderInterface(pCommands, iWidth, iHeight, true, false);
		}

		private static bool RenderInterface(CommandBuffer commandBuffer, int width, int height, bool bSceneOnly, bool bEditorOnly)
		{
			if (commandBuffer == null || width <= 0 || height <= 0)
			{
				return false;
			}

			frameCanvases.Clear();
			if (!bEditorOnly && layoutCanvas != null)
			{
				frameCanvases.Add(layoutCanvas);
			}
			if (!bEditorOnly && immediateCanvas != null && !ReferenceEquals(immediateCanvas, layoutCanvas))
			{
				frameCanvases.Add(immediateCanvas);
			}
			if (!bSceneOnly && EditorCanvas != null && !ReferenceEquals(EditorCanvas, layoutCanvas) && !ReferenceEquals(EditorCanvas, immediateCanvas))
			{
				frameCanvases.Add(EditorCanvas);
			}

			ImmediateOverlayCallback? fnOverlay = bSceneOnly ? null : ImmediateOverlay;
			UiInputState input = s_bHasCapturedInput ? s_pCapturedInput : UiInputState.Capture();
			if (!bSceneOnly) s_bHasCapturedInput = false;
			else if (SceneInputFilter != null) input = SceneInputFilter(input);
			if (frameCanvases.Count == 0 && fnOverlay == null)
			{
				// No interface is a complete answer, not a failure. An overlay alone
				// still draws: the editor needs no canvas of its own.
				return true;
			}

			UiRenderer pRenderer = bEditorOnly ? s_pEditorRenderer ??= new UiRenderer() : uiRenderer ??= new UiRenderer();
			if (!pRenderer.EnsureReady())
			{
				// Initialization already reported the failure.
				return false;
			}

			// Input reacts before a single command is recorded: hover state, presses
			// and clicks are resolved here, and the draw list is built from the
			// result.
			for (int canvasIndex = 0; canvasIndex < frameCanvases.Count; ++canvasIndex)
			{
				frameCanvases[canvasIndex].Update(input, width, height);
			}

			return pRenderer.Render(commandBuffer, frameCanvases, width, height, input, fnOverlay);
		}

		/// <summary>
		/// Releases the device resources of the interface (shader, pipeline,
		/// buffers, textures). The engine calls it while the graphics backend is
		/// still alive; a canvas a game owns is only forgotten, never destroyed.
		/// </summary>
		public static void Release()
		{
			uiRenderer?.Dispose();
			uiRenderer = null;
			s_pEditorRenderer?.Dispose();
			s_pEditorRenderer = null;
			s_bHasCapturedInput = false;
			SceneInputFilter = null;

			ReleaseLayoutCanvas();
			immediateCanvas = null;
			EditorCanvas = null;
			frameCanvases.Clear();
		}

		/// <summary>Number of elements the interface currently draws (diagnostics).</summary>
		public static int ElementCount => CountElements(layoutCanvas) + CountElements(immediateCanvas) + CountElements(EditorCanvas);

		// -----------------------------------------------------------------
		// Implementation
		// -----------------------------------------------------------------

		private static void ReleaseLayoutCanvas()
		{
			// A canvas owns no device resource: its children only have to be let go
			// of, and the native font atlases they hold belong to the canvas' font
			// cache, which goes with it.
			layoutCanvas?.ClearChildren();
			layoutCanvas = null;
		}

		private static string ResolveLayoutFilePath(string layoutFileName)
		{
			if (Path.IsPathRooted(layoutFileName) || layoutFileName.IndexOf('/') >= 0 || layoutFileName.IndexOf('\\') >= 0)
			{
				return layoutFileName;
			}

			string fileName = layoutFileName.EndsWith(LayoutFileExtension, StringComparison.OrdinalIgnoreCase)
				? layoutFileName
				: layoutFileName + LayoutFileExtension;

			// The directory is configuration, not code: it is the one the engine's
			// path configuration names (VspPaths.yaml), which is also where the
			// build stages the game's layouts.
			return Path.Combine(Application.UiLayoutDirectory, fileName);
		}

		private static int CountElements(UiElement? rootElement)
		{
			if (rootElement == null)
			{
				return 0;
			}

			int elementCount = 1;
			IReadOnlyList<UiElement> children = rootElement.Children;
			for (int childIndex = 0; childIndex < children.Count; ++childIndex)
			{
				elementCount += CountElements(children[childIndex]);
			}
			return elementCount;
		}
	}
}
