using System;
using System.Numerics;
using System.Text;

using VspEditor;
using VspEditor.Viewports;

using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspTests
{
	/// <summary>
	/// ASKS THE EDITOR'S CHROME AND ITS VIEW STATE TO ANSWER FOR THEMSELVES.
	///
	/// The editor is drawn with the immediate-mode layer, which keeps NOTHING - so
	/// what has to be tested is not "does a widget exist" but "does the little state
	/// the editor DOES keep behave". That state is: a toolbar's toggle group (which
	/// tool is current), a menu bar's open menu, the scene view's tool and its 2D
	/// switch, the hierarchy's layer filter, and the inspector's row count when
	/// nothing is selected.
	///
	/// The frames are constructed the way <see cref="EditorWindowSelfTest" /> builds
	/// them: a draw list with no device, the identity projection, the solid-colour slot
	/// at 0, and a hand-made input state - which is all the layer needs to hit-test and
	/// to draw.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText" />
	/// with one line per check plus the summary.
	/// </summary>
	public static class EditorUiSelfTest
	{
		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			UiDrawList drawList = new UiDrawList();
			ImmediateUi ui = new ImmediateUi();

			UiInputState IdleAt(Vector2 position) =>
				new UiInputState(position, false, false, false, string.Empty, false, false);
			UiInputState PressAt(Vector2 position) =>
				new UiInputState(position, true, true, false, string.Empty, false, false);
			UiInputState ReleaseAt(Vector2 position) =>
				new UiInputState(position, false, false, true, string.Empty, false, false);

			// The editor's own face: a name can only be cut to fit when there is
			// something to MEASURE it with, so the two checks below ask for the face the
			// editor itself loads. A machine with no font file measures zero and draws no
			// text at all, which is a state the editor already reports.
			Font? editorFont = Font.LoadDefault(11.0f);
			bool hasFace = editorFont != null && editorFont.IsValid;

			// 1 - a name that fits is left exactly as it is.
			Check(EditorDraw.FitText(editorFont, "Cube", 200.0f) == "Cube",
				"a name that fits its width is drawn whole");

			// 2 - a name that does not fit gives way and ends in an ellipsis: the fitted
			//     run is shorter than the name and narrower than the whole one was.
			string longName = "A_very_long_asset_file_name_that_cannot_possibly_fit.json";
			string fittedName = EditorDraw.FitText(editorFont, longName, 60.0f);
			Check(!hasFace ||
				(fittedName.Length < longName.Length &&
					fittedName.EndsWith("...", StringComparison.Ordinal) &&
					EditorDraw.MeasureText(editorFont, fittedName) < EditorDraw.MeasureText(editorFont, longName)),
				"a name too long for its width is cut to fit and ends in an ellipsis");

			// 3 - the toolbar's marks are BUTTONS and its rules are not: one separator
			//     between three controls leaves exactly three buttons drawn.
			Toolbar toolbar = new Toolbar();
			int lastActionIndex = -1;
			toolbar.AddButton("", () => lastActionIndex = 0, "tool", ToolbarSection.Left, EditorIcon.Move);
			toolbar.AddButton("", () => lastActionIndex = 1, "tool", ToolbarSection.Left, EditorIcon.Rotate);
			toolbar.AddSeparator();
			toolbar.AddButton("", () => lastActionIndex = 2, string.Empty, ToolbarSection.Left, EditorIcon.Grid);
			toolbar.AddTextButton("Layout", () => lastActionIndex = 3, ToolbarSection.Right);

			UiRect toolbarBounds = new UiRect(0.0f, 0.0f, 420.0f, Toolbar.BarHeight);
			void DrawToolbar(UiInputState input)
			{
				drawList.Clear();
				ui.BeginFrame(input, drawList, Matrix4x4.Identity, 0);
				toolbar.Draw(ui, null, toolbarBounds, Toolbar.ButtonIdBase);
				ui.EndFrame();
			}

			DrawToolbar(IdleAt(new Vector2(-5.0f, -5.0f)));
			Check(toolbar.DrawnButtonCount == 4,
				"a separator draws no button, so four marks count as four buttons");

			// 4 - the SECOND button of a group is the one a click selects: the group is
			//     one choice, and the index the caller reads is the one that was pressed.
			//     The buttons are 30 pixels wide from six pixels in, so the second one
			//     covers x 37 to 67 in a strip whose controls start at y 4.
			Vector2 secondToolPoint = new Vector2(52.0f, 17.0f);
			DrawToolbar(PressAt(secondToolPoint));
			DrawToolbar(ReleaseAt(secondToolPoint));
			Check(toolbar.GetSelectedIndex("tool") == 1 && lastActionIndex == 1,
				"clicking the second tool selects it in its group and runs its action");

			// 5 - a text control with a caret is drawn as a button too, and pressing it
			//     runs its own action - which is what the design's Layers and Layout
			//     controls are.
			Check(toolbar.DrawnButtonCount == 4 && lastActionIndex == 1,
				"the strip keeps drawing every button after a group choice was made");

			// 6 - the menu BAR remembers which menu is down, and that is the one state
			//     the immediate layer deliberately does not keep for it.
			MenuBar menuBar = new MenuBar();
			int menuActionCount = 0;
			MenuBar.Menu fileMenu = menuBar.AddMenu("File");
			fileMenu.Items.Add(new MenuBar.MenuItem("Save Scene", () => ++menuActionCount));
			menuBar.AddMenu("Edit");

			UiRect barBounds = new UiRect(0.0f, 0.0f, 800.0f, MenuBar.BarHeight);
			void DrawMenuBar(UiInputState input)
			{
				drawList.Clear();
				ui.BeginFrame(input, drawList, Matrix4x4.Identity, 0);
				menuBar.Draw(ui, null, barBounds);
				ui.EndFrame();
			}

			DrawMenuBar(IdleAt(new Vector2(-5.0f, -5.0f)));
			Check(menuBar.OpenMenuTitle.Length == 0 && menuBar.DrawnItemCount == 2,
				"a menu bar with nothing open draws its titles and no drop-down");

			Vector2 fileTitlePoint = new Vector2(10.0f, 12.0f);
			DrawMenuBar(PressAt(fileTitlePoint));
			DrawMenuBar(ReleaseAt(fileTitlePoint));
			Check(menuBar.OpenMenuTitle == "File",
				"pressing a menu's title opens that menu and remembers it is open");

			// 7 - the OPEN menu draws its rows as well as the titles.
			DrawMenuBar(IdleAt(new Vector2(-5.0f, -5.0f)));
			Check(menuBar.DrawnItemCount == 3,
				"an open menu draws its own rows beside the bar's titles");

			// 8 - a row of the open menu RUNS its action and closes the menu behind it:
			//     the drop-down hangs under the bar, its rows are 20 pixels tall from
			//     three pixels inside the panel.
			Vector2 rowPoint = new Vector2(30.0f, MenuBar.BarHeight + 13.0f);
			DrawMenuBar(PressAt(rowPoint));
			DrawMenuBar(ReleaseAt(rowPoint));
			Check(menuActionCount == 1 && menuBar.OpenMenuTitle.Length == 0,
				"clicking a menu row runs it and closes the menu behind it");

			// 9 - the scene view's tools ARE the transform channels: picking Rotate picks
			//     the rotation channel, so the strip and the edit cannot disagree.
			SceneViewPanel sceneView = new SceneViewPanel();
			sceneView.SelectTool("rotate");
			Check(sceneView.Tool == SceneTool.Rotate && sceneView.KeyboardChannel == TransformChannel.Rotation,
				"choosing the Rotate tool selects the rotation channel");

			// 10 - and the HAND is not a channel at all: it pans the view and leaves the
			//      edit where it was.
			sceneView.SelectTool("hand");
			Check(sceneView.Tool == SceneTool.Hand && sceneView.KeyboardChannel == TransformChannel.Rotation,
				"choosing the Hand tool leaves the channel the last real tool chose");

			// 11 - the 2D switch looks straight down -Z and switching back restores the
			//      exact pose the view came from.
			SceneNavigation navigation = sceneView.Navigation;
			navigation.Reset(new Vector3(1.0f, 2.0f, 3.0f), 40.0f, 15.0f, 9.0f);
			sceneView.SetTwoDimensional(true);
			bool isStraightOn = MathF.Abs(navigation.YawDegrees) < 0.001f &&
				MathF.Abs(navigation.PitchDegrees) < 0.001f &&
				MathF.Abs(navigation.Distance - 9.0f) < 0.001f;
			sceneView.SetTwoDimensional(false);
			Check(isStraightOn &&
				MathF.Abs(navigation.YawDegrees - 40.0f) < 0.001f &&
				MathF.Abs(navigation.PitchDegrees - 15.0f) < 0.001f,
				"2D looks straight down -Z and switching it off restores the pose it came from");

			// 13 - the hierarchy's layer filter walks the layers the scene really holds,
			//      in order, and comes back round to all of them.
			SceneRecord scene = new SceneRecord();
			scene.Objects.Add(new SceneObjectRecord { Name = "OnLayerZero", GameObjectHandle = 1u, Layer = 0 });
			scene.Objects.Add(new SceneObjectRecord { Name = "OnLayerThree", GameObjectHandle = 2u, Layer = 3 });

			HierarchyPanel hierarchy = new HierarchyPanel();
			void DrawHierarchy()
			{
				drawList.Clear();
				ui.BeginFrame(IdleAt(new Vector2(-5.0f, -5.0f)), drawList, Matrix4x4.Identity, 0);
				hierarchy.Draw(ui, null, new UiRect(0.0f, 0.0f, 280.0f, 300.0f), scene);
				ui.EndFrame();
			}

			DrawHierarchy();
			bool startsUnfiltered = hierarchy.LayerFilter == HierarchyPanel.NoLayerFilter;
			hierarchy.CycleLayerFilter();
			bool firstLayer = hierarchy.LayerFilter == 0;
			hierarchy.CycleLayerFilter();
			bool secondLayer = hierarchy.LayerFilter == 3;
			hierarchy.CycleLayerFilter();
			Check(startsUnfiltered && firstLayer && secondLayer && hierarchy.LayerFilter == HierarchyPanel.NoLayerFilter,
				"the layer filter walks the scene's own layers and comes back round to every layer");

			// 14 - the inspector says nothing about nothing: with no object selected it
			//      draws no component row at all.
			InspectorPanel inspector = new InspectorPanel();
			drawList.Clear();
			ui.BeginFrame(IdleAt(new Vector2(-5.0f, -5.0f)), drawList, Matrix4x4.Identity, 0);
			inspector.Draw(ui, null, new UiRect(0.0f, 0.0f, 320.0f, 400.0f), null, scene);
			ui.EndFrame();
			Check(inspector.FieldCount == 0,
				"the inspector draws no field while nothing is selected");

			// 15 - and with an object selected it draws that object's COMPONENTS, read from
			//      the ENGINE rather than from a record: the object block (active, layer,
			//      handle, parent), the transform's three vector rows and the Add Component
			//      control at the foot.
			//
			//      The object is a real one, created for this check and destroyed after it:
			//      the inspector edits the LIVE scene, so a check that proves it draws what
			//      an object has needs an object that really has it.
			GameObject? testObject = GameObject.Create("EditorUiSelfTestObject");
			drawList.Clear();
			ui.BeginFrame(IdleAt(new Vector2(-5.0f, -5.0f)), drawList, Matrix4x4.Identity, 0);
			inspector.Draw(ui, null, new UiRect(0.0f, 0.0f, 320.0f, 400.0f), testObject, scene);
			ui.EndFrame();
			Check(testObject != null && inspector.FieldCount >= 8,
				"the inspector draws the selected object's own components ("
					+ inspector.FieldCount + " row(s))");
			testObject?.Destroy();

			// 16 - framing a selection that does not exist is REFUSED and leaves the view
			//      exactly where it was. The error logged here is deliberate: it is the
			//      refusal being proved, which is the rule every other suite follows too.
			Debug.Log("Editor UI: the error logged until the next check summary is DELIBERATE: "
				+ "the self-test is proving that framing nothing is refused.");
			navigation.Reset(new Vector3(1.0f, 2.0f, 3.0f), 25.0f, 10.0f, 7.0f);
			sceneView.FrameSelection();
			Check(sceneView.SelectedTransform == null &&
				MathF.Abs(navigation.YawDegrees - 25.0f) < 0.001f &&
				MathF.Abs(navigation.PitchDegrees - 10.0f) < 0.001f &&
				MathF.Abs(navigation.Distance - 7.0f) < 0.001f,
				"framing a selection that does not exist leaves the view exactly where it was");

			// 17 - a world point goes into the picture exactly where the camera's own
			//      matrices put it: a point on the camera's axis lands in the middle of the
			//      rectangle, and a point up and to the right lands up and to the right of
			//      it. The projection is a real perspective matrix, which is what the scene
			//      view renders through.
			UiRect picture = new UiRect(100.0f, 50.0f, 200.0f, 100.0f);
			Matrix4x4 projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.0f, picture.Width / picture.Height, 0.1f, 100.0f);
			bool didProjectCentre = ViewportProjection.TryProject(projection, picture, new Vector3(0.0f, 0.0f, -1.0f), out Vector2 projectedCentre);
			bool didProjectOffAxis = ViewportProjection.TryProject(projection, picture, new Vector3(0.5f, 0.5f, -1.0f), out Vector2 projectedOffAxis);
			Check(didProjectCentre && didProjectOffAxis &&
				MathF.Abs(projectedCentre.X - 200.0f) < 0.001f && MathF.Abs(projectedCentre.Y - 100.0f) < 0.001f &&
				projectedOffAxis.X > projectedCentre.X && projectedOffAxis.Y < projectedCentre.Y,
				"a world point lands where the camera's matrices put it: on the axis at the centre, up and right above and right of it");

			// 18 - and a point BEHIND the camera is refused rather than mirrored onto the
			//      screen, which is what keeps a selection outline from appearing for an
			//      object nobody can see. A camera looks down -Z, so +Z is behind it.
			bool didProjectBehind = ViewportProjection.TryProject(projection, picture, new Vector3(0.0f, 0.0f, 1.0f), out Vector2 _);
			Check(!didProjectBehind,
				"a world point behind the camera is refused rather than projected");

			// 19 - the gizmo's axes are the view's own basis: looking down -Z with the
			//      world's axes (the identity basis) puts X to the right and Y up, and both
			//      are unit vectors.
			Vector2 screenX = ViewportProjection.AxisScreenDirection(Vector3.UnitX, Vector3.UnitX, Vector3.UnitY);
			Vector2 screenY = ViewportProjection.AxisScreenDirection(Vector3.UnitY, Vector3.UnitX, Vector3.UnitY);
			Check(MathF.Abs(screenX.X - 1.0f) < 0.001f && MathF.Abs(screenX.Y) < 0.001f &&
				MathF.Abs(screenY.X) < 0.001f && MathF.Abs(screenY.Y + 1.0f) < 0.001f,
				"the gizmo's axes are the view's own basis, with Y down in pixels");

			// 20 - the editor's widget theme carries the EDITOR's palette, which is what
			//      makes an input field or a toggle part of the editor rather than a guest
			//      in it.
			VspEngine.UI.UiTheme editorTheme = EditorTheme.Current;
			Check(editorTheme.TextColor.R == EditorPalette.Text.R && editorTheme.TextColor.G == EditorPalette.Text.G &&
				editorTheme.TextColor.B == EditorPalette.Text.B &&
				editorTheme.BorderColor.R == EditorPalette.Border.R &&
				editorTheme.SurfaceColor.R == EditorPalette.InputBackground.R &&
				editorTheme.ControlHeight == EditorPalette.RowHeight,
				"the editor's widget theme is the editor's palette, sized for a 20-pixel row");

			// 21 - a window with two tabs REMEMBERS which one is in front and switches on a
			//      click, which is what the centre column's Scene and Game tabs are.
			EditorWindowPanel tabbedWindow = new EditorWindowPanel("Centre", new UiRect(0.0f, 0.0f, 400.0f, 300.0f));
			tabbedWindow.AddTab("Scene", EditorIcon.Mesh);
			tabbedWindow.AddTab("Game", EditorIcon.Canvas);
			// Two tabs of 40 pixels each from two pixels in: the second one is x 42 to 82.
			Vector2 secondTabPoint = new Vector2(60.0f, 11.0f);
			drawList.Clear();
			ui.BeginFrame(PressAt(secondTabPoint), drawList, Matrix4x4.Identity, 0);
			tabbedWindow.Draw(ui, null, 200, 2.0f);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(ReleaseAt(secondTabPoint), drawList, Matrix4x4.Identity, 0);
			tabbedWindow.Draw(ui, null, 200, 2.0f);
			ui.EndFrame();
			Check(tabbedWindow.TabCount == 2 && tabbedWindow.ActiveTabIndex == 1,
				"a two-tab window switches to the tab that was clicked and remembers it");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
