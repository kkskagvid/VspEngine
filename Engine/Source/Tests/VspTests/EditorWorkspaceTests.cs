using System;
using System.Numerics;
using System.Text;
using VspEditor;
using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspTests;

public static class EditorWorkspaceTests
{
	public static int Run(out string sReport)
	{
		StringBuilder pReport = new StringBuilder();
		int iFailed = 0;
		int iChecks = 0;
		void Check(bool bPassed, string sDescription)
		{
			++iChecks;
			if (!bPassed) ++iFailed;
			pReport.Append(bPassed ? "[PASS] " : "[FAIL] ").AppendLine(sDescription);
		}
		EditorWorkspace pWorkspace = new EditorWorkspace();
		EditorSceneCamera pCamera = new EditorSceneCamera();
		UiRect pImage = new UiRect(20, 40, 800, 500);
		Vector3 vDirection = pCamera.RayDirection(pImage, pImage.Center);
		Check(Vector3.Distance(vDirection, Vector3.Normalize(-pCamera.Eye)) < 0.0001f, "Scene camera center ray points at the orbit target");
		Check(float.IsFinite(EditorSceneCamera.IntersectBounds(pCamera.Eye, vDirection, -Vector3.One, Vector3.One)), "Scene picking reaches centered geometry");
		Check(float.IsPositiveInfinity(EditorSceneCamera.IntersectBounds(pCamera.Eye, -vDirection, -Vector3.One, Vector3.One)), "Scene picking ignores objects behind the camera");
		Check(float.IsPositiveInfinity(EditorSceneCamera.IntersectBounds(new Vector3(2, 0, 0), Vector3.UnitZ, -Vector3.One, Vector3.One)), "Parallel rays outside the box miss");
		foreach ((int iWidth, int iHeight) in new[] { (1440, 900), (860, 600), (720, 720), (400, 300), (1920, 200), (0, 0) })
		{
			for (int iMask = 0; iMask < 8; ++iMask)
			{
				WorkspaceLayout pLayout = pWorkspace.Calculate(iWidth, iHeight, (iMask & 1) != 0, (iMask & 2) != 0, (iMask & 4) != 0);
				bool bValid = true;
				foreach (UiRect pRect in new[] { pLayout.Hierarchy, pLayout.Inspector, pLayout.Bottom, pLayout.Viewport })
					bValid &= pRect.Width >= 0 && pRect.Height >= 0 && float.IsFinite(pRect.X) && float.IsFinite(pRect.Y)
						&& (pRect.Width == 0 || pRect.Height == 0 || (pRect.Left >= 0 && pRect.Top >= 0 && pRect.Right <= iWidth + 0.1f && pRect.Bottom <= iHeight + 0.1f));
				Check(bValid, $"Workspace bounds at {iWidth}x{iHeight} with panel mask {iMask}");
			}
		}
		WorkspaceLayout pWide = pWorkspace.Calculate(1440, 900, true, true, true);
		Check(pWide.Hierarchy.Right < pWide.Viewport.Left && pWide.Viewport.Right < pWide.Inspector.Left && pWide.Viewport.Bottom < pWide.Bottom.Top,
			"Wide workspace panels leave a separate viewport and splitter gaps");
		UiRect pFitted = EditorApplication.FitCameraImage(new UiRect(20, 30, 600, 600), 16f / 9f);
		Check(Math.Abs(pFitted.Width / pFitted.Height - 16f / 9f) < 0.001f && pFitted.Center == new Vector2(320, 330), "Camera image fits and stays centered");
		UiInputState pMapped = EditorApplication.MapGameInput(new UiInputState(new Vector2(120, 140), true, true, false, "x", false, false), new UiRect(100, 100, 400, 300), true);
		Check(pMapped.MousePosition == new Vector2(20, 40) && pMapped.WasMouseButtonPressed && pMapped.TypedText == "x", "Game UI pointer coordinates are local to the viewport");
		pMapped = EditorApplication.MapGameInput(new UiInputState(new Vector2(50, 50), true, true, false, "x", false, false), new UiRect(100, 100, 400, 300), true);
		Check(!pMapped.IsMouseButtonDown && !pMapped.WasMouseButtonPressed && pMapped.TypedText == "", "Editor panel gestures do not reach game UI");

		UiDrawList pList = new UiDrawList();
		pList.PushClip(new UiRect(10, 20, 50, 40));
		pList.PushClip(new UiRect(20, 10, 20, 100));
		pList.AddRectangle(new UiRect(0, 0, 100, 100), Vector4.One, 3, Matrix4x4.Identity);
		Check(pList.QuadCount == 1 && pList.Vertices[0].Position == new Vector2(20, 20) && pList.Vertices[2].Position == new Vector2(40, 60), "Nested clipping intersects geometry");
		Check(Vector2.Distance(pList.Vertices[0].Uv, new Vector2(0.2f, 0.2f)) < 0.001f && Vector2.Distance(pList.Vertices[2].Uv, new Vector2(0.4f, 0.6f)) < 0.001f, "Clipping preserves texture coordinates");
		pList.AddRectangle(new UiRect(200, 200, 10, 10), Vector4.One, 3, Matrix4x4.Identity);
		Check(pList.QuadCount == 1 && !pList.ContainsVisiblePoint(new Vector2(15, 25)), "Clipped geometry and pointer hits are excluded");
		pList.PopClip(); pList.PopClip();
		UiDrawList pOverlay = new UiDrawList();
		pOverlay.AddRectangle(new UiRect(0, 0, 10, 10), Vector4.One, 7, Matrix4x4.Identity);
		pList.Append(pOverlay);
		Check(pList.Indices[6] == 4 && pList.Commands[1].FirstIndex == 6 && pList.Commands[1].TextureBindlessSlot == 7, "Overlay append offsets indices and draw commands");
		pList.Clear();
		Check(pList.QuadCount == 0 && pList.ContainsVisiblePoint(Vector2.Zero), "Frame reset clears geometry and clip state");

		IMGUIUtility pUi = new IMGUIUtility();
		Matrix4x4 pProjection = Matrix4x4.Identity;
		pProjection.M22 = 2f / 400;
		void Begin(float fX, float fY, bool bDown = false, bool bPress = false, bool bRelease = false, string sTyped = "")
		{
			pList.Clear();
			pUi.BeginFrame(new UiInputState(new Vector2(fX, fY), bDown, bPress, bRelease, sTyped, false, false), pList, pProjection, 0);
		}
		string sFirst = "";
		string sSecond = "";
		Begin(10, 10, true, true);
		pUi.InputFieldControl(1, new UiRect(0, 0, 100, 24), ref sFirst);
		pUi.InputFieldControl(2, new UiRect(120, 0, 100, 24), ref sSecond);
		pUi.EndFrame();
		Begin(10, 10, sTyped: "A");
		pUi.InputFieldControl(1, new UiRect(0, 0, 100, 24), ref sFirst);
		pUi.InputFieldControl(2, new UiRect(120, 0, 100, 24), ref sSecond);
		pUi.EndFrame();
		Check(sFirst == "A" && sSecond == "" && pUi.FocusedId == 1, "Later text fields preserve the first field's keyboard focus");

		UiRect pHeader = new UiRect(0, 40, 100, 24);
		string[] vOptions = { "One", "Two", "Three" };
		int iSelection = 0;
		int iOther = 0;
		void DrawDropdowns()
		{
			pUi.DropdownControl(100, pHeader, vOptions, ref iSelection);
			pUi.DropdownControl(200, new UiRect(140, 40, 100, 24), vOptions, ref iOther);
		}
		Begin(10, 50, true, true); DrawDropdowns(); pUi.EndFrame();
		Begin(10, 50, bRelease: true); DrawDropdowns();
		int iBefore = pList.QuadCount;
		pUi.Rectangle(new UiRect(0, 65, 100, 60), new Color(1, 0, 0, 1));
		pUi.EndFrame();
		Check(pUi.IsPopupOpen && pList.QuadCount > iBefore + 1 && pList.Vertices[^1].Color.X != 1, "Dropdown rows remain open with another dropdown and draw above later controls");
		Begin(10, 94, true, true); DrawDropdowns();
		bool bBehindPressed = pUi.ButtonControl(101, new UiRect(0, 64, 100, 60));
		pUi.EndFrame();
		Begin(10, 94, bRelease: true); DrawDropdowns();
		bool bBehindClicked = pUi.ButtonControl(101, new UiRect(0, 64, 100, 60));
		pUi.EndFrame();
		Check(iSelection == 1 && !pUi.IsPopupOpen && !bBehindPressed && !bBehindClicked, "Popup selection owns pointer input over covered controls");
		Begin(10, 50, true, true); DrawDropdowns(); pUi.EndFrame();
		Begin(10, 50, bRelease: true); DrawDropdowns(); pUi.EndFrame();
		Begin(10, 94, true, true); DrawDropdowns(); pUi.EndFrame();
		Begin(10, 94, bRelease: true); DrawDropdowns(); pUi.EndFrame();
		Check(!pUi.IsPopupOpen && iSelection == 1, "Choosing the current dropdown item closes its popup");

		HierarchyWindow pHierarchy = new HierarchyWindow("Hierarchy", new UiRect(0, 0, 300, 500));
		SceneRecord pScene = new SceneRecord();
		for (uint uIndex = 1; uIndex <= 2000; ++uIndex)
			pScene.Objects.Add(new SceneObjectRecord { GameObjectHandle = uIndex, ParentGameObjectHandle = uIndex == 1 ? 0 : uIndex - 1, Name = "Object " + uIndex });
		pHierarchy.Scene = pScene;
		Begin(-5, -5); pHierarchy.Draw(pUi, null, 300, 2); pUi.EndFrame();
		Check(pHierarchy.RowCount == 2000 && pHierarchy.DeepestDepth == 1999 && pList.QuadCount < 400, "Deep hierarchies use bounded visible geometry without recursive traversal");
		pHierarchy.SetAllExpanded(false);
		pHierarchy.SearchText = "Object 2000";
		Begin(-5, -5); pHierarchy.Draw(pUi, null, 300, 2); pUi.EndFrame();
		Check(pHierarchy.RowCount == 2000, "Search exposes a matching object's collapsed ancestor path");
		pScene.Objects[0].ParentGameObjectHandle = 2000;
		pHierarchy.SearchText = "";
		pHierarchy.SetAllExpanded(true);
		Begin(-5, -5); pHierarchy.Draw(pUi, null, 300, 2); pUi.EndFrame();
		Check(pHierarchy.RowCount == 2000, "Malformed parent cycles remain inspectable and terminate");

		pReport.AppendLine($"SUMMARY {iChecks - iFailed}/{iChecks} passed");
		sReport = pReport.ToString();
		return iFailed;
	}
}
