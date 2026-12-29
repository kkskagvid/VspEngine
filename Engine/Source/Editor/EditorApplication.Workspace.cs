using System;
using System.IO;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor;

public static partial class EditorApplication
{
	private static readonly UiTheme s_pEditorTheme = EditorColors.CreateTheme();
	private static EditorWorkspace s_pWorkspace = new EditorWorkspace();
	private static WorkspaceLayout s_pLayout;
	private static EditorDockWindow? s_pBottomDock;
	private static ConsoleWindow? s_pConsole;
	private static int s_iDraggingSplitter;
	private static string s_sWorkspacePath = string.Empty;
	private static string s_sNotification = string.Empty;
	private static long s_iNotificationExpires;
	private static bool s_bMaximizeViewport;
	private static UiRect s_pGameImageBounds;
	private static bool s_bSceneView = true;
	private static readonly EditorSceneCamera s_pSceneCamera = new EditorSceneCamera();

	private static void InitializeWorkspace()
	{
		s_sWorkspacePath = Path.Combine(Path.GetDirectoryName(Project.Current.FilePath) ?? AppContext.BaseDirectory, "User", "Workspace.json");
		s_pWorkspace = EditorWorkspace.Load(s_sWorkspacePath);
		s_pConsole = new ConsoleWindow();
		s_pBottomDock = new EditorDockWindow("Project", default);
		s_pBottomDock.AddTab("Project", EditorIcon.Project);
		s_pBottomDock.AddTab("Console", EditorIcon.None);
		if (profilerPanel != null) s_pBottomDock.AddTab("Profiler", EditorIcon.None);
		s_pBottomDock.ContentDraw = (pUi, pFont, pBounds) =>
		{
			if (s_pBottomDock.ActiveTabIndex == 0) projectWindow!.DrawContent(pUi, pFont, pBounds);
			else if (s_pBottomDock.ActiveTabIndex == 1) s_pConsole!.DrawContent(pUi, pFont, pBounds);
			else profilerPanel?.Draw(pUi, pBounds, pFont);
		};
		foreach (EditorDockWindow pWindow in new EditorDockWindow[] { hierarchyWindow!, inspectorWindow!, s_pBottomDock })
		{
			pWindow.CanMove = false;
			pWindow.CanResize = false;
		}
		hierarchyWindow!.DockTo(EditorDockSide.Left);
		inspectorWindow!.DockTo(EditorDockSide.Right);
		s_pBottomDock.DockTo(EditorDockSide.Bottom);
		contextOpen = false;
		s_bMaximizeViewport = false;
		s_iDraggingSplitter = 0;
		UiSystem.SceneInputFilter = FilterGameInput;
		s_bSceneView = true;
		s_pSceneCamera.Reset();
	}

	private static void ShutdownWorkspace()
	{
		UiSystem.SceneInputFilter = null;
		RenderPipelineManager.SetPreviewView(null);
		s_pWorkspace.Save(s_sWorkspacePath);
		s_pConsole?.Dispose();
		s_pConsole = null;
		s_pBottomDock = null;
		RenderPipelineManager.ConfigureSceneOutput(0, 0);
	}

	private static void ResetWorkspace()
	{
		s_pWorkspace = new EditorWorkspace();
		hierarchyWindow!.IsVisible = true;
		inspectorWindow!.IsVisible = true;
		s_pBottomDock!.IsVisible = true;
		s_pBottomDock.ActiveTabIndex = 0;
		contextOpen = false;
		s_bMaximizeViewport = false;
		s_pSceneCamera.Reset();
		s_bSceneView = true;
		s_pWorkspace.Save(s_sWorkspacePath);
		Notify("Workspace restored");
	}

	private static void Notify(string sMessage)
	{
		s_sNotification = sMessage;
		s_iNotificationExpires = Environment.TickCount64 + 5000;
	}

	private static void DrawWorkspace(IMGUIUtility pUi, UiInputState pInput, int iWidth, int iHeight)
	{
		HandleShortcuts();
		bool saveRequested = Input.GetKeyDown(KeyCode.F2) || (Input.GetModifier(InputModifier.Control) && Input.GetKeyDown(KeyCode.S));
		if (saveRequested) pUi.SubmitFocusedField();
		// Finish any pending edit on its original object before reusing field IDs.
		uint previousSelection = selectedGameObjectHandle;
		if (pInput.WasRightMouseButtonPressed) pUi.SetFocus(IMGUIUtility.InvalidId);
		if (!contextOpen && !pUi.HasFocus && !pUi.IsPopupOpen && pUi.OpenMenuIndex < 0 && selectedGameObjectHandle != 0 && Input.GetKeyDown(KeyCode.Delete))
			DeleteSelection();
		editorFont?.SyncAtlas();
		currentScene = SceneSerializer.CaptureHierarchy();
		UpdateShaderBuildForScene();
		ShaderBuild.Tick();
		if (selectedGameObjectHandle != 0 && GameObject.FromHandle(selectedGameObjectHandle) is not { IsValid: true }) selectedGameObjectHandle = 0;
		pUi.Rectangle(new UiRect(0, 0, iWidth, iHeight), EditorColors.WindowBackground);
		// An open menu owns input until it closes. Panels remain visible underneath it.
		pUi.IsInputBlocked = pUi.OpenMenuIndex >= 0;
		s_pLayout = s_pWorkspace.Calculate(iWidth, iHeight,
			!s_bMaximizeViewport && hierarchyWindow!.IsVisible,
			!s_bMaximizeViewport && inspectorWindow!.IsVisible,
			!s_bMaximizeViewport && s_pBottomDock!.IsVisible);
		bool hierarchyVisible = !s_bMaximizeViewport && hierarchyWindow!.IsVisible && s_pLayout.Hierarchy.Width > 0;
		if (!hierarchyVisible || pUi.IsPopupOpen || pUi.OpenMenuIndex >= 0 || Input.GetKeyDown(KeyCode.Escape))
			contextOpen = false;
		else if (pInput.WasRightMouseButtonPressed)
		{
			contextOpen = s_pLayout.Hierarchy.Contains(pInput.MousePosition);
			if (contextOpen)
			{
				contextOrigin = pInput.MousePosition;
				s_pSceneCamera.CancelDrag();
			}
		}
		pUi.IsInputBlocked |= contextOpen;
		HandleSplitters(pUi, pInput, iWidth);
		DrawViewport(pUi, s_pLayout.Viewport, iWidth / (float)iHeight);
		if (!s_bMaximizeViewport)
		{
			hierarchyWindow!.Bounds = s_pLayout.Hierarchy;
			hierarchyWindow.Scene = currentScene;
			hierarchyWindow.SelectedGameObjectHandle = selectedGameObjectHandle;
			hierarchyWindow.Draw(pUi, editorFont, WindowIdBase, 6);
			if (contextOpen && pInput.WasRightMouseButtonPressed)
				hierarchyWindow.SelectedGameObjectHandle = hierarchyWindow.HitTest(contextOrigin);
			selectedGameObjectHandle = hierarchyWindow.SelectedGameObjectHandle;
			inspectorWindow!.Bounds = s_pLayout.Inspector;
			bool changingSelection = previousSelection != selectedGameObjectHandle && (pUi.HasFocus || pInput.WasRightMouseButtonPressed);
			inspectorWindow.SelectedObject = GameObject.FromHandle(changingSelection ? previousSelection : selectedGameObjectHandle);
			inspectorWindow.Scene = currentScene;
			inspectorWindow.Draw(pUi, editorFont, WindowIdBase + WindowIdStride, 6);
			s_pBottomDock!.Bounds = s_pLayout.Bottom;
			s_pBottomDock.Draw(pUi, editorFont, WindowIdBase + 2 * WindowIdStride, 6);
		}
		if (saveRequested) SaveScene();
		DrawToolbar(pUi, iWidth);
		NativeBridge.SetAttachedScriptsRunning(PlayMode.IsPlaying || PlayMode.IsStepPending);
		DrawStatusBar(pUi, iWidth, iHeight, GameObject.FromHandle(selectedGameObjectHandle));
		pUi.IsInputBlocked = contextOpen;
		pUi.MenuBarHeight = EditorColors.MenuBarHeight;
		pUi.MenuRowHeight = 26;
		DrawMenuBar(pUi, iWidth);
		if (iWidth > 850)
			pUi.Label(editorFont, "VSP ENGINE   /   " + Project.Current.ProjectName,
				new Vector2(iWidth - 280, 6), EditorColors.TextDim);
		pUi.IsInputBlocked = false;
		if (contextOpen) DrawHierarchyContext(pUi, pInput);
		++drawnFrameCount;
		ReportWhatTheViewsDrew();
	}

	private static bool contextOpen;
	private static Vector2 contextOrigin;
	private static readonly (string Name, Action Run)[] hierarchyActions =
	[
		("Create Empty", CreateEmptyObject), ("Create Cube", CreateCube), ("Create Camera", CreateCameraObject),
		("Create Directional Light", CreateLightObject), ("Delete", DeleteSelection)
	];

	private static void DrawHierarchyContext(IMGUIUtility ui, UiInputState input)
	{
		var panel = s_pLayout.Hierarchy;
		float width = Math.Min(202, panel.Width);
		float row = Math.Min(28, (panel.Height - 8) / hierarchyActions.Length);
		if (row <= 0) { contextOpen = false; return; }
		float height = row * hierarchyActions.Length + 8;
		var rect = new UiRect(Math.Clamp(contextOrigin.X, panel.Left, Math.Max(panel.Left, panel.Right - width)),
			Math.Clamp(contextOrigin.Y, panel.Top, Math.Max(panel.Top, panel.Bottom - height)), width, height);
		if (input.WasMouseButtonPressed && !rect.Contains(input.MousePosition))
		{
			contextOpen = false;
			return;
		}
		ui.Rectangle(rect, EditorColors.TitleBackground);
		ui.Border(rect, EditorColors.Border, 1);
		for (int i = 0; i < hierarchyActions.Length; ++i)
		{
			var action = hierarchyActions[i];
			var button = new UiRect(rect.Left + 4, rect.Top + 4 + i * row, width - 8, row - 1);
			if (!ui.ButtonControl(18500 + i, button, action.Name, editorFont,
				i < hierarchyActions.Length - 1 || selectedGameObjectHandle != 0)) continue;
			contextOpen = false;
			action.Run();
			break;
		}
	}

	private static void HandleSplitters(IMGUIUtility pUi, UiInputState pInput, int iWidth)
	{
		if (pUi.IsInputBlocked || iWidth < 860) return;
		Span<UiRect> vSplitters = stackalloc UiRect[] { s_pLayout.LeftSplitter, s_pLayout.RightSplitter, s_pLayout.BottomSplitter };
		for (int iSplitter = 0; iSplitter < vSplitters.Length; ++iSplitter)
		{
			bool bHovered = vSplitters[iSplitter].Contains(pInput.MousePosition);
			if (bHovered || s_iDraggingSplitter == iSplitter + 1) pUi.Rectangle(vSplitters[iSplitter], s_pEditorTheme.AccentColor);
			if (bHovered && pInput.WasMouseButtonPressed) s_iDraggingSplitter = iSplitter + 1;
		}
		if (s_iDraggingSplitter == 0) return;
		if (!pInput.IsMouseButtonDown)
		{
			s_iDraggingSplitter = 0;
			s_pWorkspace.Save(s_sWorkspacePath);
			return;
		}
		if (s_iDraggingSplitter == 1) s_pWorkspace.LeftWidth = Math.Clamp(pInput.MousePosition.X, 180, iWidth * 0.28f);
		if (s_iDraggingSplitter == 2) s_pWorkspace.RightWidth = Math.Clamp(iWidth - pInput.MousePosition.X, 270, iWidth * 0.36f);
		if (s_iDraggingSplitter == 3) s_pWorkspace.BottomHeight = Math.Max(100, s_pLayout.Bottom.Bottom - pInput.MousePosition.Y);
	}

	private static void DrawViewport(IMGUIUtility pUi, UiRect pBounds, float fWindowAspect)
	{
		if (pBounds.Width <= 0 || pBounds.Height <= 0) return;
		pUi.DrawList?.PushClip(pBounds);
		pUi.Rectangle(pBounds, EditorColors.InputBackground);
		UiRect pHeader = new UiRect(pBounds.Left, pBounds.Top, pBounds.Width, EditorWindow.TitleBarHeight);
		pUi.Rectangle(pHeader, EditorColors.TitleBackground);
		float tabWidth = pHeader.Width < 360 ? 54 : 76;
		if (pUi.ButtonControl(17001, new UiRect(pHeader.Left, pHeader.Top, tabWidth, 30), "Scene", editorFont)) s_bSceneView = true;
		if (pUi.ButtonControl(17002, new UiRect(pHeader.Left + tabWidth, pHeader.Top, tabWidth, 30), "Game", editorFont)) s_bSceneView = false;
		pUi.Rectangle(new UiRect(pHeader.Left + (s_bSceneView ? 0 : tabWidth), pHeader.Bottom - 2, tabWidth, 2), s_pEditorTheme.AccentColor);
		UiRect pImage = new UiRect(pBounds.Left + 1, pHeader.Bottom + 1, Math.Max(0, pBounds.Width - 2), Math.Max(0, pBounds.Height - pHeader.Height - 25));
		float aspect = pImage.Width / Math.Max(1, pImage.Height);
		bool wide = pHeader.Width >= 460;
		bool frame = wide && s_bSceneView && pUi.ButtonControl(17003, new UiRect(pHeader.Left + 162, pHeader.Top + 3, 86, 24), "Frame  F", editorFont);
		if (s_bSceneView && pHeader.Width >= 224)
			DrawProjectionButtons(pUi, pHeader.Left + (wide ? 254 : 2 * tabWidth + 4), pHeader.Top + 3, pHeader.Width >= 580);
		if (pHeader.Width > 360 && !s_bSceneView) pUi.Label(editorFont, "Main Camera", pHeader.Min + new Vector2(166, 7), EditorColors.TextDim);
		if (pHeader.Width >= 304 && pUi.ButtonControl(17000, new UiRect(pHeader.Right - 80, pHeader.Top + 3, 76, 24), s_bMaximizeViewport ? "Restore" : "Maximize", editorFont)) s_bMaximizeViewport = !s_bMaximizeViewport;
		if (s_bSceneView)
		{
			if (!pUi.IsInputBlocked && !pUi.IsPopupOpen)
			{
				if (frame || (!pUi.HasFocus && Input.GetKeyDown(KeyCode.F))) s_pSceneCamera.Frame(GameObject.FromHandle(selectedGameObjectHandle), aspect);
				if (s_pSceneCamera.Update(pImage, pUi.FrameInput))
					selectedGameObjectHandle = s_pSceneCamera.Pick(currentScene, pImage, pUi.FrameInput.MousePosition);
			}
			else s_pSceneCamera.CancelDrag();
			RenderPipelineManager.SetPreviewDirection(s_pSceneCamera.Eye, s_pSceneCamera.Forward,
				s_pSceneCamera.OrthographicSize);
		}
		else
		{
			s_pSceneCamera.CancelDrag();
			RenderPipelineManager.SetPreviewView(null);
			float fAspect = Camera.GetMainCamera()?.Aspect ?? 0;
			pImage = FitCameraImage(pImage, fAspect > 0 ? fAspect : fWindowAspect);
		}
		s_pGameImageBounds = pImage;
		RenderPipelineManager.ConfigureSceneOutput((int)pImage.Width, (int)pImage.Height);
		if (RenderPipelineManager.SceneOutputBindlessSlot >= 0)
			pUi.Image(pImage, RenderPipelineManager.SceneOutputBindlessSlot, Color.White);
		else pUi.LabelCentered(editorFont, "Preparing the game viewport", pImage, EditorColors.TextDim);
		pUi.Rectangle(new UiRect(pBounds.Left, pBounds.Bottom - 24, pBounds.Width, 24), EditorColors.TitleBackground);
		string hint = s_bSceneView ? "Scene" : PlayMode.Describe();
		if (s_bSceneView && pImage.Width > 600)
			hint = s_pSceneCamera.IsOrthographic
				? "Alt+LMB  Orbit    RMB / MMB  Pan    Wheel  Zoom    F  Focus"
				: "Alt+LMB  Orbit    RMB  Fly    MMB  Pan    Wheel  Zoom    F  Focus";
		pUi.Label(editorFont, $"{(int)pImage.Width} x {(int)pImage.Height}   |   {hint}",
			new Vector2(pBounds.Left + 10, pBounds.Bottom - 19), EditorColors.TextDim);
		pUi.Border(pBounds, EditorColors.Border, 1);
		pUi.DrawList?.PopClip();
	}

	private static void DrawProjectionButtons(IMGUIUtility ui, float left, float top, bool fullLabels)
	{
		float width = fullLabels ? 120 : 56;
		UiRect perspective = new UiRect(left, top, width, 24);
		UiRect orthographic = new UiRect(perspective.Right, top, width, 24);
		if (ui.ButtonControl(17004, perspective)) s_pSceneCamera.SetOrthographic(false);
		if (ui.ButtonControl(17005, orthographic)) s_pSceneCamera.SetOrthographic(true);

		// Read the camera after handling both clicks so the highlight updates on release.
		bool ortho = s_pSceneCamera.IsOrthographic;
		UiRect active = ortho ? orthographic : perspective;
		ui.Rectangle(active, EditorColors.Selection);
		ui.Rectangle(new UiRect(active.Left, active.Bottom - 2, active.Width, 2), s_pEditorTheme.AccentColor);
		ui.LabelCentered(editorFont, fullLabels ? "Perspective" : "Persp", perspective, ortho ? EditorColors.TextDim : EditorColors.TextBright);
		ui.LabelCentered(editorFont, fullLabels ? "Orthographic" : "Ortho", orthographic, ortho ? EditorColors.TextBright : EditorColors.TextDim);
	}

	internal static UiRect FitCameraImage(UiRect pBounds, float fAspect)
	{
		if (!float.IsFinite(fAspect) || fAspect <= 0 || pBounds.Width <= 0 || pBounds.Height <= 0) return pBounds;
		float fWidth = Math.Min(pBounds.Width, pBounds.Height * fAspect);
		float fHeight = fWidth / fAspect;
		return new UiRect(pBounds.Left + (pBounds.Width - fWidth) * 0.5f,
			pBounds.Top + (pBounds.Height - fHeight) * 0.5f, fWidth, fHeight);
	}

	private static UiInputState FilterGameInput(UiInputState pInput)
	{
		if (!IsVisible) return pInput;
		return MapGameInput(pInput, s_pGameImageBounds, !s_bSceneView && !contextOpen && PlayMode.IsPlaying);
	}

	internal static UiInputState MapGameInput(UiInputState pInput, UiRect pImage, bool bEnabled)
	{
		if (!bEnabled || !pImage.Contains(pInput.MousePosition))
			return new UiInputState(new Vector2(-1, -1), false, false, pInput.WasMouseButtonReleased, string.Empty, false, false);
		return new UiInputState(pInput.MousePosition - pImage.Min, pInput.IsMouseButtonDown,
			pInput.WasMouseButtonPressed, pInput.WasMouseButtonReleased, pInput.TypedText,
			pInput.WasBackspacePressed, pInput.WasEnterPressed, pInput.ScrollDelta);
	}

	private static void DrawToolbar(IMGUIUtility pUi, int iWidth)
	{
		UiRect pBar = new UiRect(0, EditorColors.MenuBarHeight, iWidth, EditorColors.ToolbarHeight);
		pUi.Rectangle(pBar, EditorColors.TitleBackground);
		float fTop = pBar.Top + 7;
		if (pUi.ButtonControl(7604, new UiRect(8, fTop, 64, 28), "Save", editorFont)) SaveScene();
		float fLeft = Math.Max(80, (iWidth - 258) * 0.5f);
		for (int iButton = 0; iButton < 4; ++iButton)
		{
			bool bEnabled = iButton == 0 || (iButton == 1 ? PlayMode.IsPlaying : iButton == 2 ? PlayMode.IsPlaying || PlayMode.IsPaused : PlayMode.IsPaused);
			UiRect pButton = new UiRect(fLeft + iButton * 65, fTop, 61, 28);
			if (pButton.Right > iWidth) break;
			string sLabel = iButton switch { 0 => PlayMode.IsPlaying ? "Playing" : PlayMode.IsPaused ? "Resume" : "Play", 1 => "Pause", 2 => "Stop", _ => "Step" };
			if (pUi.ButtonControl(7600 + iButton, pButton, sLabel, editorFont, bEnabled))
			{
				switch (iButton) { case 0: TogglePlay(); break; case 1: PausePlay(); break; case 2: StopPlay(); break; case 3: StepPlay(); break; }
			}
			if (iButton == 0 && PlayMode.IsPlaying) pUi.Border(pButton, EditorColors.ForIcon(EditorIcon.Play), 1);
		}
		if (iWidth > 1000) pUi.Label(editorFont, ShaderBuild.IsCompiling ? "Compiling shaders..." : "WORKSPACE   /   Default", new Vector2(iWidth - 205, fTop + 6), EditorColors.TextFaint);
		pUi.Rectangle(new UiRect(0, pBar.Bottom - 1, iWidth, 1), EditorColors.Border);
		lastToolbarButtonCount = 5;
	}

	private static void DrawStatusBar(IMGUIUtility pUi, int iWidth, int iHeight, GameObject? pSelection)
	{
		UiRect pBar = new UiRect(0, iHeight - EditorColors.StatusBarHeight, iWidth, EditorColors.StatusBarHeight);
		pUi.Rectangle(pBar, EditorColors.TitleBackground);
		string sText = Environment.TickCount64 < s_iNotificationExpires ? s_sNotification :
			currentScene.Objects.Count + " objects   |   " + (pSelection?.Name ?? "Select an object to inspect");
		pUi.Label(editorFont, sText, pBar.Min + new Vector2(10, 5), EditorColors.TextDim);
		if (iWidth > 850) pUi.Label(editorFont, "Ctrl+S  Save     F5  Play / Pause     F6  Stop", new Vector2(iWidth - 365, pBar.Top + 5), EditorColors.TextFaint);
	}
}
