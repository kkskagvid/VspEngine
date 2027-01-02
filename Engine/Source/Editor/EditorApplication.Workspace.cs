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
		s_pBottomDock.AddTab("Console", EditorIcon.Console);
		if (profilerPanel != null) s_pBottomDock.AddTab("Profiler", EditorIcon.Profiler);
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
		if (assetWatcher?.Tick() == true) projectWindow!.RequestRefresh();
		if (!IsAssetRefreshPending) projectWindow!.RefreshIfNeeded();
		bool modal = sceneDialog != null;
		if (!modal) HandleShortcuts();
		bool saveRequested = !modal && (Input.GetKeyDown(KeyCode.F2) || (Input.GetModifier(InputModifier.Control) && Input.GetKeyDown(KeyCode.S)));
		if (saveRequested) pUi.SubmitFocusedField();
		// Finish any pending edit on its original object before reusing field IDs.
		uint previousSelection = selectedGameObjectHandle;
		if (!modal && pInput.WasRightMouseButtonPressed) pUi.SetFocus(IMGUIUtility.InvalidId);
		if (!modal && !contextOpen && !pUi.HasFocus && !pUi.IsPopupOpen && pUi.OpenMenuIndex < 0 && selectedGameObjectHandle != 0 && Input.GetKeyDown(KeyCode.Delete))
			DeleteSelection();
		editorFont?.SyncAtlas();
		currentScene = SceneSerializer.CaptureHierarchy();
		UpdateShaderBuildForScene();
		ShaderBuild.Tick();
		if (selectedGameObjectHandle != 0 && GameObject.FromHandle(selectedGameObjectHandle) is not { IsValid: true }) selectedGameObjectHandle = 0;
		pUi.Rectangle(new UiRect(0, 0, iWidth, iHeight), EditorColors.WindowBackground);
		// An open menu owns input until it closes. Panels remain visible underneath it.
		pUi.IsInputBlocked = modal || pUi.OpenMenuIndex >= 0;
		s_pLayout = s_pWorkspace.Calculate(iWidth, iHeight,
			!s_bMaximizeViewport && hierarchyWindow!.IsVisible,
			!s_bMaximizeViewport && inspectorWindow!.IsVisible,
			!s_bMaximizeViewport && s_pBottomDock!.IsVisible);
		bool hierarchyVisible = !s_bMaximizeViewport && hierarchyWindow!.IsVisible && s_pLayout.Hierarchy.Width > 0;
		if (modal || !hierarchyVisible || pUi.IsPopupOpen || pUi.OpenMenuIndex >= 0 || Input.GetKeyDown(KeyCode.Escape))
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
			if (selectedGameObjectHandle != 0) inspectorWindow!.Inspect(null);
			inspectorWindow!.Bounds = s_pLayout.Inspector;
			bool changingSelection = previousSelection != selectedGameObjectHandle && (pUi.HasFocus || pInput.WasRightMouseButtonPressed);
			inspectorWindow.SelectedObject = GameObject.FromHandle(changingSelection ? previousSelection : selectedGameObjectHandle);
			inspectorWindow.Scene = currentScene;
			inspectorWindow.Draw(pUi, editorFont, WindowIdBase + WindowIdStride, 6);
			s_pBottomDock!.Bounds = s_pLayout.Bottom;
			s_pBottomDock.SetTabBadge(1, s_pConsole?.GetTabBadgeColor());
			s_pBottomDock.Draw(pUi, editorFont, WindowIdBase + 2 * WindowIdStride, 6);
		}
		if (saveRequested) SaveScene();
		DrawToolbar(pUi, iWidth);
		NativeBridge.SetAttachedScriptsRunning(PlayMode.IsPlaying || PlayMode.IsStepPending);
		DrawStatusBar(pUi, iWidth, iHeight, GameObject.FromHandle(selectedGameObjectHandle));
		pUi.IsInputBlocked = modal || contextOpen;
		pUi.MenuBarHeight = EditorColors.MenuBarHeight;
		pUi.MenuRowHeight = 26;
		DrawMenuBar(pUi, iWidth);
		if (iWidth > 850 && editorFont != null && editorFont.IsValid)
		{
			string sProjectLabel = IMGUIUtility.Ellipsize(editorFont,
				Project.Current.ProjectName + "  /  " + Path.GetFileName(ActiveScenePath), iWidth * 0.45f);
			float fProjectWidth = IMGUIUtility.MeasureTextWidth(editorFont, sProjectLabel);
			float fChipWidth = 34.0f;
			float fRight = iWidth - 12.0f;
			float fLabelX = fRight - fProjectWidth;
			float fChipX = fLabelX - fChipWidth - 8.0f;
			float fChipY = (EditorColors.MenuBarHeight - 18.0f) * 0.5f;
			UiRect pChip = new UiRect(fChipX, fChipY, fChipWidth, 18.0f);
			pUi.Rectangle(pChip, EditorColors.SelectionTint);
			pUi.Border(pChip, EditorColors.Accent, 1.0f);
			pUi.LabelCentered(editorFont, "VSP", pChip, EditorColors.TextBright);
			float fTextY = MathF.Max(0.0f, (EditorColors.MenuBarHeight - editorFont.LineHeight) * 0.5f);
			pUi.Label(editorFont, sProjectLabel, new Vector2(fLabelX, fTextY), EditorColors.Text);
		}
		pUi.IsInputBlocked = false;
		if (contextOpen) DrawHierarchyContext(pUi, pInput);
		if (sceneDialog != null) DrawSceneDialog(pUi, iWidth, iHeight);
		++drawnFrameCount;
		ReportWhatTheViewsDrew();
	}

	private static bool contextOpen;
	private static Vector2 contextOrigin;
	private static readonly (string Name, EditorIcon Icon, Action Run)[] hierarchyActions =
	[
		("Create Empty", EditorIcon.EmptyObject, CreateEmptyObject),
		("Create Cube", EditorIcon.Mesh, CreateCube),
		("Create Camera", EditorIcon.Camera, CreateCameraObject),
		("Create Directional Light", EditorIcon.Light, CreateLightObject),
		("Delete", EditorIcon.Trash, DeleteSelection)
	];

	private static void DrawHierarchyContext(IMGUIUtility ui, UiInputState input)
	{
		var panel = s_pLayout.Hierarchy;
		float width = Math.Min(212, panel.Width);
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
		ui.Rectangle(new UiRect(rect.Left + 3, rect.Top + 3, rect.Width, rect.Height), s_pEditorTheme.ShadowColor);
		ui.Rectangle(rect, EditorColors.PopupBackground);
		ui.Border(rect, EditorColors.ControlBorder, 1);
		for (int i = 0; i < hierarchyActions.Length; ++i)
		{
			var action = hierarchyActions[i];
			bool isDelete = i == hierarchyActions.Length - 1;
			bool enabled = !isDelete || selectedGameObjectHandle != 0;
			var button = new UiRect(rect.Left + 4, rect.Top + 4 + i * row, width - 8, row - 1);
			if (isDelete)
			{
				ui.Rectangle(new UiRect(rect.Left + 6, button.Top - 1, width - 12, 1), EditorColors.SubtleDivider);
			}
			bool clicked = ui.InteractiveRegion(18500 + i, button, enabled, out bool hovered, out bool pressed);
			if (hovered || pressed)
			{
				ui.Rectangle(button, isDelete ? EditorColors.AccentStopSurface : EditorColors.Selection);
			}
			Color iconColor = !enabled ? EditorColors.TextFaint : (isDelete ? EditorColors.AccentStop : EditorColors.ForIcon(action.Icon));
			EditorIcons.Draw(ui, action.Icon, new UiRect(button.Left + 6, button.Top + (button.Height - 12) * 0.5f, 12, 12), iconColor);
			if (editorFont != null && editorFont.IsValid)
			{
				float textTop = button.Top + MathF.Max(0, (button.Height - editorFont.LineHeight) * 0.5f);
				Color textColor = !enabled ? EditorColors.TextFaint : (hovered ? EditorColors.TextBright : (isDelete ? EditorColors.AccentStop : EditorColors.Text));
				ui.Label(editorFont, action.Name, new Vector2(button.Left + 24, textTop), textColor);
			}
			if (!clicked) continue;
			contextOpen = false;
			action.Run();
			break;
		}
	}

	private static void HandleSplitters(IMGUIUtility pUi, UiInputState pInput, int iWidth)
	{
		if (iWidth < 860) return;
		Span<UiRect> vSplitters = stackalloc UiRect[] { s_pLayout.LeftSplitter, s_pLayout.RightSplitter, s_pLayout.BottomSplitter };
		for (int iSplitter = 0; iSplitter < vSplitters.Length; ++iSplitter)
		{
			bool bHovered = !pUi.IsInputBlocked && vSplitters[iSplitter].Contains(pInput.MousePosition);
			bool bActive = bHovered || s_iDraggingSplitter == iSplitter + 1;
			EditorWidgets.DrawSplitter(pUi, vSplitters[iSplitter], iSplitter != 2, bActive);
			if (!pUi.IsInputBlocked && bHovered && pInput.WasMouseButtonPressed) s_iDraggingSplitter = iSplitter + 1;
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
		pUi.Rectangle(pHeader, EditorColors.ChromeBackground);
		pUi.Rectangle(new UiRect(pHeader.Left, pHeader.Bottom - 1, pHeader.Width, 1), EditorColors.Border);
		float tabWidth = pHeader.Width < 360 ? 54 : 76;

		DrawViewportTab(pUi, 17001, new UiRect(pHeader.Left, pHeader.Top, tabWidth, 30), "Scene", EditorIcon.Scene, s_bSceneView, () => s_bSceneView = true);
		DrawViewportTab(pUi, 17002, new UiRect(pHeader.Left + tabWidth, pHeader.Top, tabWidth, 30), "Game", EditorIcon.Game, !s_bSceneView, () => s_bSceneView = false);

		if (pHeader.Width >= 460)
		{
			pUi.Rectangle(new UiRect(pHeader.Left + (tabWidth * 2) + 4, pHeader.Top + 6, 1, pHeader.Height - 12), EditorColors.SubtleDivider);
		}

		UiRect pImage = new UiRect(pBounds.Left + 1, pHeader.Bottom + 1, Math.Max(0, pBounds.Width - 2), Math.Max(0, pBounds.Height - pHeader.Height - 25));
		float aspect = pImage.Width / Math.Max(1, pImage.Height);
		bool wide = pHeader.Width >= 460;
		bool frame = wide && s_bSceneView && EditorWidgets.IconButton(pUi, 17003, new UiRect(pHeader.Left + 162, pHeader.Top + 3, 88, 24),
			EditorIcon.Frame, "Frame F", editorFont);
		if (s_bSceneView && pHeader.Width >= 224)
			DrawProjectionButtons(pUi, pHeader.Left + (wide ? 254 : 2 * tabWidth + 4), pHeader.Top + 3, pHeader.Width >= 580);
		if (pHeader.Width > 360 && !s_bSceneView)
		{
			if (editorFont != null && editorFont.IsValid)
			{
				float fTextTop = pHeader.Top + MathF.Max(0, (pHeader.Height - editorFont.LineHeight) * 0.5f);
				EditorIcons.Draw(pUi, EditorIcon.Camera, new UiRect(pHeader.Left + 166, pHeader.Top + 9, 12, 12));
				pUi.Label(editorFont, "Main Camera", new Vector2(pHeader.Left + 183, fTextTop), EditorColors.TextDim);
			}
		}
		if (pHeader.Width >= 304 && EditorWidgets.IconButton(pUi, 17000, new UiRect(pHeader.Right - 98, pHeader.Top + 3, 94, 24),
			s_bMaximizeViewport ? EditorIcon.Restore : EditorIcon.Maximize, s_bMaximizeViewport ? "Restore" : "Maximize", editorFont, true, s_bMaximizeViewport))
		{
			s_bMaximizeViewport = !s_bMaximizeViewport;
		}
		if (s_bSceneView)
		{
			if (!pUi.IsInputBlocked && !pUi.IsPopupOpen)
			{
				if (frame || (!pUi.HasFocus && Input.GetKeyDown(KeyCode.F))) s_pSceneCamera.Frame(GameObject.FromHandle(selectedGameObjectHandle), aspect);
				if (s_pSceneCamera.Update(pImage, pUi.FrameInput, currentScene))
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

		UiRect pFooter = new UiRect(pBounds.Left, pBounds.Bottom - 24, pBounds.Width, 24);
		pUi.Rectangle(pFooter, EditorColors.ChromeBackground);
		pUi.Rectangle(new UiRect(pFooter.Left, pFooter.Top, pFooter.Width, 1), EditorColors.Border);
		Color pModeDot = PlayMode.IsPlaying ? EditorColors.AccentPlay : (PlayMode.IsPaused ? EditorColors.AccentPause : EditorColors.Accent);
		pUi.Rectangle(new UiRect(pFooter.Left + 9, pFooter.Center.Y - 3, 6, 6), pModeDot);
		string sModeTag = PlayMode.IsPlaying ? "PLAY" : (PlayMode.IsPaused ? "PAUSED" : (s_bSceneView ? "SCENE" : "GAME"));
		string hint = s_bSceneView ? "Edit Mode" : PlayMode.Describe();
		if (s_bSceneView && pImage.Width > 620)
			hint = "RMB / Alt+LMB  Orbit   |   MMB  Pan   |   Wheel  Zoom   |   F  Focus";
		if (editorFont != null && editorFont.IsValid)
		{
			float fFooterTextY = pFooter.Top + MathF.Max(0, (pFooter.Height - editorFont.LineHeight) * 0.5f);
			pUi.Label(editorFont, $"{sModeTag}   {(int)pImage.Width} x {(int)pImage.Height}   |   {hint}",
				new Vector2(pFooter.Left + 21, fFooterTextY), EditorColors.TextDim);
		}
		pUi.Border(pBounds, EditorColors.Border, 1);
		pUi.DrawList?.PopClip();
	}

	private static void DrawViewportTab(IMGUIUtility pUi, int iId, UiRect pTab, string sTitle, EditorIcon eIcon, bool bActive, Action fnClick)
	{
		if (pUi.InteractiveRegion(iId, pTab, true, out bool bHovered, out bool _))
		{
			fnClick();
		}
		if (bActive)
		{
			pUi.Rectangle(pTab, EditorColors.InputBackground);
			pUi.Rectangle(new UiRect(pTab.Left, pTab.Top, pTab.Width, 2), EditorColors.Accent);
			pUi.Rectangle(new UiRect(pTab.Right - 1, pTab.Top + 2, 1, pTab.Height - 2), EditorColors.Border);
		}
		else if (bHovered)
		{
			pUi.Rectangle(new UiRect(pTab.Left, pTab.Top, pTab.Width, pTab.Height - 1), EditorColors.TitleBackground);
		}

		float fIconSize = pTab.Width < 64 ? 0.0f : 12.0f;
		if (fIconSize > 0.0f)
		{
			EditorIcons.Draw(pUi, eIcon, new UiRect(pTab.Left + 9, pTab.Top + (pTab.Height - fIconSize) * 0.5f, fIconSize, fIconSize),
				bActive ? EditorColors.ForIcon(eIcon) : EditorColors.TextDim);
		}
		if (editorFont != null && editorFont.IsValid)
		{
			float fTextLeft = fIconSize > 0.0f ? pTab.Left + 25 : pTab.Left + 6;
			float fTextTop = pTab.Top + MathF.Max(0, (pTab.Height - editorFont.LineHeight) * 0.5f);
			pUi.Label(editorFont, sTitle, new Vector2(fTextLeft, fTextTop), bActive ? EditorColors.TextBright : (bHovered ? EditorColors.Text : EditorColors.TextDim));
		}
	}

	private static void DrawProjectionButtons(IMGUIUtility ui, float left, float top, bool fullLabels)
	{
		float width = fullLabels ? 120 : 56;
		UiRect perspective = new UiRect(left, top, width, 24);
		UiRect orthographic = new UiRect(perspective.Right, top, width, 24);
		UiRect tray = new UiRect(left, top, width * 2, 24);
		bool bPerspClick = ui.InteractiveRegion(17004, perspective, true, out bool bPerspHover, out bool _);
		bool bOrthoClick = ui.InteractiveRegion(17005, orthographic, true, out bool bOrthoHover, out bool _);
		if (bPerspClick) s_pSceneCamera.SetOrthographic(false);
		if (bOrthoClick) s_pSceneCamera.SetOrthographic(true);

		// Read the camera after handling both clicks so the highlight updates on release.
		bool ortho = s_pSceneCamera.IsOrthographic;
		ui.Rectangle(tray, EditorColors.ButtonBackground);
		if (!ortho && bOrthoHover) ui.Rectangle(orthographic, EditorColors.Hover);
		if (ortho && bPerspHover) ui.Rectangle(perspective, EditorColors.Hover);
		UiRect active = ortho ? orthographic : perspective;
		ui.Rectangle(active, EditorColors.Selection);
		ui.Border(tray, EditorColors.ControlBorder, 1);
		ui.Rectangle(new UiRect(perspective.Right - 0.5f, top + 3, 1, 18), EditorColors.ControlBorder);
		ui.Rectangle(new UiRect(active.Left, active.Bottom - 2, active.Width, 2), s_pEditorTheme.AccentColor);
		DrawProjectionOption(ui, perspective, EditorIcon.Perspective, fullLabels ? "Perspective" : "Persp", !ortho, fullLabels);
		DrawProjectionOption(ui, orthographic, EditorIcon.Orthographic, fullLabels ? "Orthographic" : "Ortho", ortho, fullLabels);
	}

	private static void DrawProjectionOption(IMGUIUtility pUi, UiRect pBounds, EditorIcon eIcon, string sLabel, bool bActive, bool bShowIcon)
	{
		Color pText = bActive ? EditorColors.TextBright : EditorColors.TextDim;
		if (!bShowIcon || pUi.IsFrameOpen == false || editorFont == null || !editorFont.IsValid)
		{
			pUi.LabelCentered(editorFont, sLabel, pBounds, pText);
			return;
		}
		float fIconSize = 10.0f;
		float fTextWidth = IMGUIUtility.MeasureTextWidth(editorFont, sLabel);
		float fTotal = fIconSize + 4.0f + fTextWidth;
		float fStart = pBounds.Left + MathF.Max(4.0f, (pBounds.Width - fTotal) * 0.5f);
		EditorIcons.Draw(pUi, eIcon, new UiRect(fStart, pBounds.Top + (pBounds.Height - fIconSize) * 0.5f, fIconSize, fIconSize),
			bActive ? EditorColors.Accent : EditorColors.TextDim);
		float fTextTop = pBounds.Top + MathF.Max(0.0f, (pBounds.Height - editorFont.LineHeight) * 0.5f);
		pUi.Label(editorFont, sLabel, new Vector2(fStart + fIconSize + 4.0f, fTextTop), pText);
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
		if (EditorWidgets.IconButton(pUi, 7604, new UiRect(8, fTop, 68, 28), EditorIcon.Save, "Save", editorFont))
		{
			SaveScene();
		}
		pUi.Rectangle(new UiRect(83, fTop + 4, 1, 20), EditorColors.SubtleDivider);

		float fLeft = Math.Max(92, (iWidth - 258) * 0.5f);
		UiRect pTray = new UiRect(fLeft - 5, fTop - 3, Math.Min(266, Math.Max(0, iWidth - fLeft)), 34);
		if (pTray.Width > 20)
		{
			pUi.Rectangle(pTray, EditorColors.InputBackground);
			pUi.Border(pTray, EditorColors.Border, 1);
		}
		for (int iButton = 0; iButton < 4; ++iButton)
		{
			bool bEnabled = iButton == 0 || (iButton == 1 ? PlayMode.IsPlaying : iButton == 2 ? PlayMode.IsPlaying || PlayMode.IsPaused : PlayMode.IsPaused);
			UiRect pButton = new UiRect(fLeft + iButton * 65, fTop, 63, 28);
			if (pButton.Right > iWidth) break;
			EditorIcon eIcon = iButton switch { 0 => EditorIcon.Play, 1 => EditorIcon.Pause, 2 => EditorIcon.Stop, _ => EditorIcon.Step };
			string sLabel = iButton switch { 0 => PlayMode.IsPaused ? "Resume" : "Play", 1 => "Pause", 2 => "Stop", _ => "Step" };
			bool bActive = (iButton == 0 && PlayMode.IsPlaying) || (iButton == 1 && PlayMode.IsPaused);
			Color? pActiveFill = iButton == 0 && PlayMode.IsPlaying ? EditorColors.AccentPlaySurface
				: (iButton == 1 && PlayMode.IsPaused ? EditorColors.AccentPauseSurface : null);
			Color? pActiveBorder = iButton == 0 && PlayMode.IsPlaying ? EditorColors.AccentPlay
				: (iButton == 1 && PlayMode.IsPaused ? EditorColors.AccentPause : null);
			if (EditorWidgets.IconButton(pUi, 7600 + iButton, pButton, eIcon, sLabel, editorFont, bEnabled, bActive, pActiveFill, pActiveBorder))
			{
				switch (iButton) { case 0: TogglePlay(); break; case 1: PausePlay(); break; case 2: StopPlay(); break; case 3: StepPlay(); break; }
			}
		}
		if (iWidth > 960 && editorFont != null && editorFont.IsValid)
		{
			bool bCompiling = ShaderBuild.IsCompiling;
			string sPipeline = RenderPipelineManager.ActiveName;
			string sRightLabel = bCompiling ? "Compiling shaders..." : $"Pipeline: {sPipeline}";
			float fBadgeWidth = Math.Min(210.0f, IMGUIUtility.MeasureTextWidth(editorFont, sRightLabel) + 28.0f);
			UiRect pStatusPill = new UiRect(iWidth - fBadgeWidth - 10.0f, fTop + 3, fBadgeWidth, 22.0f);
			pUi.Rectangle(pStatusPill, bCompiling ? EditorColors.AccentPauseSurface : EditorColors.ChromeBackground);
			pUi.Border(pStatusPill, bCompiling ? EditorColors.AccentPause : EditorColors.Border, 1.0f);
			pUi.Rectangle(new UiRect(pStatusPill.Left + 8.0f, pStatusPill.Center.Y - 3.0f, 6.0f, 6.0f),
				bCompiling ? EditorColors.AccentPause : EditorColors.AccentPlay);
			float fTextTop = pStatusPill.Top + MathF.Max(0.0f, (pStatusPill.Height - editorFont.LineHeight) * 0.5f);
			pUi.Label(editorFont, sRightLabel, new Vector2(pStatusPill.Left + 19.0f, fTextTop),
				bCompiling ? EditorColors.AccentPause : EditorColors.TextDim);
		}
		pUi.Rectangle(new UiRect(0, pBar.Bottom - 1, iWidth, 1), EditorColors.Border);
		lastToolbarButtonCount = 5;
	}

	private static void DrawStatusBar(IMGUIUtility pUi, int iWidth, int iHeight, GameObject? pSelection)
	{
		UiRect pBar = new UiRect(0, iHeight - EditorColors.StatusBarHeight, iWidth, EditorColors.StatusBarHeight);
		pUi.Rectangle(pBar, EditorColors.ChromeBackground);
		pUi.Rectangle(new UiRect(0, pBar.Top, iWidth, 1), EditorColors.Border);
		bool bHasNotice = Environment.TickCount64 < s_iNotificationExpires;
		string sText = bHasNotice ? s_sNotification :
			currentScene.Objects.Count + " objects   |   " + (pSelection?.Name ?? "Select an object to inspect");
		Color pDot = bHasNotice ? EditorColors.AccentPlay : (pSelection != null ? EditorColors.Accent : EditorColors.TextFaint);
		pUi.Rectangle(new UiRect(pBar.Left + 9, pBar.Center.Y - 3, 6, 6), pDot);
		if (editorFont != null && editorFont.IsValid)
		{
			float fTextY = pBar.Top + MathF.Max(0.0f, (pBar.Height - editorFont.LineHeight) * 0.5f);
			pUi.Label(editorFont, sText, new Vector2(pBar.Left + 20, fTextY), bHasNotice ? EditorColors.TextBright : EditorColors.TextDim);
			if (iWidth > 850)
			{
				const string sHints = "Ctrl+S  Save   |   F5  Play / Pause   |   F6  Stop";
				float fHintsWidth = IMGUIUtility.MeasureTextWidth(editorFont, sHints);
				pUi.Label(editorFont, sHints, new Vector2(iWidth - fHintsWidth - 12.0f, fTextY), EditorColors.TextFaint);
			}
		}
	}
}
