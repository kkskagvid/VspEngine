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
	public static void CheckFocus(GameObject selection)
	{
		var camera = new EditorSceneCamera();
		camera.Configure();
		camera.Rotate(new Vector2(170, -350));
		var scene = SceneSerializer.CaptureHierarchy();
		scene.Objects.RemoveAll(item => item.GameObjectHandle != selection.NativeHandle);
		var image = new UiRect(20, 40, 800, 500);
		void PressRight(Vector2 pixel)
		{
			var input = new UiInputState(pixel, false, false, false, "", false, false, wasRightMouseButtonPressed: true);
			if (camera.Update(image, input, scene)) throw new Exception("Right-button orbit requested object selection.");
		}

		foreach (bool ortho in new[] { false, true })
		{
			var up = camera.Up;
			var forward = camera.Forward;
			camera.SetOrthographic(ortho);
			camera.Pan(new Vector2(40, 20), 500);
			camera.Dolly(new Vector2(100, 0));
			camera.Frame(selection);
			if (camera.Up != up || camera.Forward != forward || camera.Right.Y != 0 || camera.IsOrthographic != ortho ||
				Vector3.Distance(camera.Target, selection.Transform.Position) > 0.0001f)
				throw new Exception("Framing a centered mesh changed the camera axes, projection or focus point.");

			// The fixture is a translated unit cube. Its first box face is the exact surface.
			Vector3 center = selection.Transform.Position;
			foreach (float x in new[] { 22f, -38f })
			{
				Vector2 pixel = image.Center + new Vector2(x, 7);
				var ray = camera.ViewRay(image, pixel);
				float radius = EditorSceneCamera.IntersectBounds(ray.Origin - center, ray.Direction, new(-0.5f), new(0.5f));
				Vector3 expected = ray.Origin + ray.Direction * radius;
				float lens = camera.OrthographicSize;
				PressRight(pixel);
				if (!float.IsFinite(radius) || Vector3.Distance(camera.Eye, ray.Origin) > 0.0001f ||
					Vector3.Distance(camera.Target, expected) > 0.0001f || camera.OrthographicSize != lens)
					throw new Exception("Orbit missed the clicked cube surface or changed the lens.");
				camera.Rotate(new Vector2(12, 8));
				camera.Rotate(new Vector2(-7, -12));
				camera.CancelDrag();
				if (camera.Eye == ray.Origin || Vector3.Distance(camera.Target, expected) > 0.0001f ||
					Vector3.Distance(camera.Eye + camera.Forward * radius, expected) > 0.0001f ||
					camera.Right.Y != 0 || camera.Up.Y <= 0)
					throw new Exception("Orbit lost its surface target, radius or level horizon.");
			}

			Vector2 blank = image.Min + Vector2.One;
			var blankRay = camera.ViewRay(image, blank);
			float previousRadius = Vector3.Distance(camera.Eye, camera.Target);
			Vector3 blankTarget = blankRay.Origin + blankRay.Direction * previousRadius;
			PressRight(blank);
			if (Vector3.Distance(camera.Target, blankTarget) > 0.0001f ||
				Vector3.Distance(camera.Eye, blankRay.Origin) > 0.0001f)
				throw new Exception("Empty-space orbit missed the cursor ray at the previous surface distance.");
			camera.Rotate(new Vector2(30, 10));
			if (Vector3.Distance(camera.Eye + camera.Forward * previousRadius, blankTarget) > 0.0001f ||
				camera.Eye == blankRay.Origin || camera.Right.Y != 0 || camera.Up.Y <= 0)
				throw new Exception("Empty-space orbit lost its cursor target or tilted the camera.");
			camera.CancelDrag();
		}
	}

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
		Vector3 vDirection = pCamera.ViewRay(pImage, pImage.Center).Direction;
		Check(Vector3.Distance(vDirection, Vector3.Normalize(-pCamera.Eye)) < 0.0001f, "Scene camera center ray points at the orbit target");
		Check(float.IsFinite(EditorSceneCamera.IntersectBounds(pCamera.Eye, vDirection, -Vector3.One, Vector3.One)), "Scene picking reaches centered geometry");
		Check(float.IsPositiveInfinity(EditorSceneCamera.IntersectBounds(pCamera.Eye, -vDirection, -Vector3.One, Vector3.One)), "Scene picking ignores objects behind the camera");
		Check(float.IsPositiveInfinity(EditorSceneCamera.IntersectBounds(new Vector3(2, 0, 0), Vector3.UnitZ, -Vector3.One, Vector3.One)), "Parallel rays outside the box miss");
		Vector3[] vertices = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new(1, 0, 1), new(0, 1, 1)];
		float Surface(float coordinate) => EditorSceneCamera.IntersectTriangles(new(coordinate, coordinate, 3),
			-Vector3.UnitZ * 0.5f, vertices, [0, 1, 2, 5, 4, 3], 0.01f, float.PositiveInfinity);
		Check(Surface(0.25f) == 4, "Orbit finds the nearest triangle with reversed winding and a scaled local ray");
		Check(Surface(0.5f) == 4, "Orbit accepts a hit on a triangle edge");
		Check(float.IsPositiveInfinity(Surface(0.75f)), "Orbit ignores empty space inside mesh bounds");
		pCamera.Configure();
		Vector3 eye = pCamera.Eye;
		pCamera.Rotate(new Vector2(50, 30));
		Check(pCamera.Target == Vector3.Zero && pCamera.Eye != eye && Math.Abs(pCamera.Eye.Length() - eye.Length()) < 0.001f,
			"Orbit keeps the target and radius");
		eye = pCamera.Eye;
		var rightPress = new UiInputState(pImage.Center, false, false, false, "", false, false, wasRightMouseButtonPressed: true);
		pCamera.Update(pImage, rightPress, new SceneRecord());
		pCamera.Rotate(new Vector2(80, -30));
		Check(pCamera.Eye != eye && pCamera.Target == Vector3.Zero, "Right drag at the center of an empty view keeps the target");
		foreach (bool orthographic in new[] { false, true })
		{
			var camera = new EditorSceneCamera();
			camera.Configure();
			camera.SetOrthographic(orthographic);
			var empty = new SceneRecord();
			float radius = Vector3.Distance(camera.Eye, camera.Target);
			bool stable = true;
			for (int i = 0; i < 64; ++i)
			{
				Vector2 click = pImage.Center + new Vector2(i % 2 == 0 ? 320 : -320, 80);
				var ray = camera.ViewRay(pImage, click);
				Vector3 expected = ray.Origin + ray.Direction * radius;
				camera.Update(pImage, new UiInputState(click, false, false, false, "", false, false, wasRightMouseButtonPressed: true), empty);
				camera.Rotate(new Vector2(20, -10));
				stable &= Vector3.Distance(camera.Target, expected) < 0.0001f &&
					Vector3.Distance(camera.Eye + camera.Forward * radius, expected) < 0.0001f &&
					camera.Right.Y == 0 && camera.Up.Y > 0;
			}
			Check(stable, $"Repeated empty-space orbits follow the cursor and preserve radius and horizon (orthographic={orthographic})");
		}
		eye = pCamera.Eye;
		Vector3 target = pCamera.Target;
		pCamera.Pan(new Vector2(20, 10), pImage.Height);
		Check(target != pCamera.Target && Vector3.Distance(pCamera.Target - target, pCamera.Eye - eye) < 0.001f, "Pan translates the eye and target together");
		target = pCamera.Target;
		float distance = Vector3.Distance(target, pCamera.Eye);
		pCamera.Dolly(new Vector2(40, 0));
		Check(pCamera.Target == target && Vector3.Distance(target, pCamera.Eye) < distance, "Dolly moves closer to the pivot");
		eye = pCamera.Eye;
		float halfHeight = pCamera.HalfHeight;
		Vector2 pixel = pImage.Center + new Vector2(120, -60);
		var perspective = pCamera.ViewRay(pImage, pixel);
		Vector3 axis = Vector3.Normalize(target - eye);
		Vector3 pivotPlaneHit = eye + perspective.Direction * (Vector3.Distance(eye, target) / Vector3.Dot(axis, perspective.Direction));
		pCamera.SetOrthographic(true);
		var ortho = pCamera.ViewRay(pImage, pixel);
		Check(pCamera.IsOrthographic && pCamera.Target == target && pCamera.Eye == eye && pCamera.OrthographicSize == halfHeight,
			"Switching to orthographic retains pose and scale at the pivot");
		Check(Vector3.Distance(ortho.Direction, axis) < 0.00001f && Vector3.Distance(ortho.Origin + target - eye, pivotPlaneHit) < 0.0001f,
			"Off-center orthographic rays are parallel and match the perspective pivot plane");
		pCamera.Pan(pixel - pImage.Center, pImage.Height);
		Check(Vector3.Distance(pCamera.ViewRay(pImage, pixel).Origin, eye) < 0.0001f, "Orthographic pan tracks the cursor in world units");
		eye = pCamera.Eye;
		target = pCamera.Target;
		pCamera.Update(pImage, new UiInputState(pixel, false, false, false, "", false, false, Vector2.UnitY), new SceneRecord());
		Check(pCamera.OrthographicSize < halfHeight && pCamera.Eye == eye && pCamera.Target == target, "Orthographic wheel zoom changes only the lens");
		halfHeight = pCamera.HalfHeight;
		pCamera.Frame(null);
		Check(pCamera.IsOrthographic && pCamera.Target == target, "Focus without a selection preserves the view");
		pCamera.SetOrthographic(false);
		Check(!pCamera.IsOrthographic && pCamera.OrthographicSize == 0 && pCamera.Eye == eye && pCamera.Target == target &&
			Vector3.Distance(pCamera.ViewRay(pImage, pImage.Center).Direction, axis) < 0.0001f, "Perspective retains the exact pose after orthographic zoom");
		pCamera.SetOrthographic(true);
		pCamera.SetOrthographic(true);
		Check(pCamera.HalfHeight == halfHeight && pCamera.Eye == eye && pCamera.Target == target, "Reselecting orthographic preserves lens and pose");

		bool level = true, poseStable = true;
		for (int i = 0; i < 4096; ++i)
		{
			// Turn through multiple revolutions and hit both pitch stops in each mode.
			pCamera.Rotate(new Vector2(37, i % 48 < 24 ? 32 : -32));
			var (forward, right, up) = (pCamera.Forward, pCamera.Right, pCamera.Up);
			pCamera.Pan(new Vector2(3, -2), pImage.Height);
			pCamera.Dolly(new Vector2(i % 4 < 2 ? 2 : -2, 0));
			eye = pCamera.Eye;
			target = pCamera.Target;
			pCamera.SetOrthographic(!pCamera.IsOrthographic);
			poseStable &= pCamera.Eye == eye && pCamera.Target == target && pCamera.Forward == forward &&
				pCamera.Right == right && pCamera.Up == up;
			Vector3 worldUpInView = Vector3.Normalize(Vector3.UnitY - forward * forward.Y);
			level &= right.Y == 0 && up.Y > 0 && Vector3.Distance(up, worldUpInView) < 0.00001f &&
				MathF.Abs(right.LengthSquared() - 1) < 0.00001f &&
				Vector3.Distance(pCamera.ViewRay(pImage, pImage.Center).Direction, forward) < 0.00001f;
		}
		Check(level, "Repeated movement keeps the horizon level at both pitch limits");
		Check(poseStable, "4096 projection changes preserve the exact camera pose and axes");
		pCamera.Reset();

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
		foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
		{
			pList.AddGlyphs([0.25f, 1.25f, 8.25f, 13.25f, 0, 0, 1, 1], new Vector2(9, 7) * scale,
				Vector4.One, 3, Matrix4x4.Identity);
			var start = pList.Vertices[0].Position;
			Check(start.X == MathF.Round(start.X) && start.Y == MathF.Round(start.Y) &&
				pList.Vertices[2].Position - start == new Vector2(8, 12), $"Glyph aligns to physical pixels at {scale:P0} layout scale");
			pList.Clear();
		}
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

		float firstNumber = 1, secondNumber = 2;
		void Numbers()
		{
			pUi.FloatFieldControl(11, new UiRect(0, 0, 100, 24), ref firstNumber);
			pUi.FloatFieldControl(12, new UiRect(120, 0, 100, 24), ref secondNumber);
			pUi.EndFrame();
		}
		Begin(140, 10, true, true); Numbers();
		Begin(140, 10, sTyped: "-"); Numbers();
		Begin(140, 10, sTyped: "3.75"); Numbers();
		Begin(10, 10, true, true); Numbers();
		Check(firstNumber == 1 && secondNumber == -3.75f, "Switching to an earlier field commits the previous multi-frame edit");
		Begin(10, 10, sTyped: "4."); Numbers();
		Begin(10, 10, sTyped: "25"); pUi.SubmitFocusedField(); Numbers();
		Check(!pUi.HasFocus && firstNumber == 4.25f && secondNumber == -3.75f, "Save submits the focused value including the final typed characters");

		Begin(10, 10, true, true, sTyped: "-"); Numbers();
		Begin(10, 10, sTyped: "7"); Numbers();
		Begin(140, 10, true, true); Numbers();
		Check(firstNumber == -7 && secondNumber == -3.75f, "A character arriving with the focus click starts the replacement value");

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
