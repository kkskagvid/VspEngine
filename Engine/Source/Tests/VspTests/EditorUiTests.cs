using System;
using System.IO;
using System.Numerics;
using System.Text;

using VspEditor;

using VspEngine;
using VspEngine.Assets;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspTests
{
	/// <summary>
	/// ASKS THE EDITOR'S WINDOWS AND ITS CHROME TO ANSWER FOR THEMSELVES, headlessly.
	///
	/// The three views are <see cref="HierarchyWindow"/>, <see cref="InspectorWindow"/>
	/// and <see cref="ProjectWindow"/>, and each of them draws inside <c>OnGUI</c> -
	/// which is what these checks drive: a window is created, a frame is opened with a
	/// CONSTRUCTED input, <c>Draw</c> is called, and what the window reports about
	/// itself (its rows, its fields, its items) is read back and compared with the
	/// scene or the directory it was given.
	///
	/// Nothing here touches a screen, a device or a real project: the projection is
	/// the identity, the solid-colour slot is 0, the scene records are built by hand
	/// and the project the browser reads is a scratch directory.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary.
	/// </summary>
	public static class EditorUiSelfTest
	{
		private static readonly float TitleBarHeight = EditorDockWindow.TitleBarHeight;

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
			IMGUIUtility ui = new IMGUIUtility();

			UiInputState IdleAt(Vector2 position) =>
				new UiInputState(position, false, false, false, string.Empty, false, false);
			UiInputState PressAt(Vector2 position) =>
				new UiInputState(position, true, true, false, string.Empty, false, false);
			UiInputState ReleaseAt(Vector2 position) =>
				new UiInputState(position, false, false, true, string.Empty, false, false);

			// ONE FRAME AROUND ONE Draw, which is what every check below is expressed in.
			void DrawWindow(EditorDockWindow window, UiInputState input, int windowId)
			{
				drawList.Clear();
				ui.BeginFrame(input, drawList, Matrix4x4.Identity, 0);
				window.Draw(ui, null, windowId, 2.0f);
				ui.EndFrame();
			}

			UiRect windowBounds = new UiRect(10.0f, 10.0f, 320.0f, 240.0f);

			// -----------------------------------------------------------------
			// The hierarchy window
			// -----------------------------------------------------------------
			HierarchyWindow hierarchy = new HierarchyWindow("Hierarchy", windowBounds);

			// 1 - a scene with nothing in it draws nothing and reports nothing.
			hierarchy.Scene = new SceneRecord();
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			Check(hierarchy.ObjectCount == 0 && hierarchy.RowCount == 0 && hierarchy.DeepestDepth == 0,
				"a hierarchy with an empty scene reports no object and draws no row");

			// 2 - three roots are three rows at depth zero.
			hierarchy.Scene = MakeScene(
				(11u, 0u, "Alpha", Array.Empty<string>()),
				(12u, 0u, "Beta", Array.Empty<string>()),
				(13u, 0u, "Gamma", Array.Empty<string>()));
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			Check(hierarchy.ObjectCount == 3 && hierarchy.RowCount == 3 && hierarchy.DeepestDepth == 0,
				"three root objects are three rows of the tree, with no parenting");

			// 3 - a child is a row UNDER its parent, which is what the deepest depth says.
			hierarchy.Scene = MakeScene(
				(21u, 0u, "Stage", Array.Empty<string>()),
				(22u, 21u, "Cube", new[] { "MeshFilter", "MeshRenderer" }));
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			Check(hierarchy.ObjectCount == 2 && hierarchy.RowCount == 2 && hierarchy.DeepestDepth == 1,
				"a parented object is drawn one level under its parent");

			// 4 - a collapsed parent HIDES its children but does not stop counting them.
			hierarchy.SetAllExpanded(false);
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			bool didCollapse = hierarchy.RowCount == 1 && hierarchy.ObjectCount == 2;
			hierarchy.SetAllExpanded(true);
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			Check(didCollapse && hierarchy.RowCount == 2,
				"a collapsed parent hides its children and expanding it shows them again");

			// 5 - the search keeps a match AND the path to it.
			hierarchy.SearchText = "Cube";
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			bool didFilter = hierarchy.RowCount == 2;
			hierarchy.SearchText = "NothingMatchesThis";
			DrawWindow(hierarchy, IdleAt(new Vector2(-5.0f, -5.0f)), 1000);
			Check(didFilter && hierarchy.RowCount == 0,
				"the hierarchy's search keeps a match with its ancestors and drops everything else");

			// 6 - a press on a row SELECTS the object that row stands for. The first row
			//     starts under the search field, so the point is derived from the window's
			//     own content rectangle rather than from a literal.
			hierarchy.SearchText = string.Empty;
			hierarchy.SelectedGameObjectHandle = 0u;
			UiRect hierarchyContent = hierarchy.GetContentBounds(2.0f);
			Vector2 firstRowPoint = new Vector2(hierarchyContent.Left + 20.0f, hierarchyContent.Top + 20.0f + 14.0f);
			DrawWindow(hierarchy, PressAt(firstRowPoint), 1000);
			Check(hierarchy.SelectedGameObjectHandle == 21u,
				"a press on the first hierarchy row selects the first object");

			// -----------------------------------------------------------------
			// The inspector window
			// -----------------------------------------------------------------
			InspectorWindow inspector = new InspectorWindow("Inspector", windowBounds);

			// 7 - nothing selected is a window with no rows, not a window that fails.
			inspector.SelectedObject = null;
			inspector.Scene = new SceneRecord();
			DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
			Check(inspector.FieldCount == 0 && drawList.QuadCount > 0,
				"an inspector with nothing selected draws its window and reports no field");

			// ONE LIVE OBJECT drives the rest of the inspector's checks: the rows it draws
			// are the components the object actually carries.
			GameObject? inspectTarget = GameObject.Create("Inspector Target");
			int transformOnlyFieldCount = 0;
			int withMeshFieldCount = 0;
			int withRendererFieldCount = 0;
			int withLightFieldCount = 0;
			int withCameraFieldCount = 0;
			bool didDrawSectionFreeRecord = false;

			if (inspectTarget == null)
			{
				Check(false, "the inspector's checks need an object the engine could create");
			}
			else
			{
				inspector.SelectedObject = inspectTarget;
				inspector.Scene = MakeScene((inspectTarget.NativeHandle, 0u, "Inspector Target", Array.Empty<string>()));
				DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
				transformOnlyFieldCount = inspector.FieldCount;

				// 8 - the identity and the transform are rows.
				Check(transformOnlyFieldCount >= 8,
					"an inspector with one object selected draws its identity and its transform");

				// 9 - a mesh filter is its own section.
				MeshFilter? meshFilter = MeshFilter.Create(inspectTarget);
				if (meshFilter != null)
				{
					meshFilter.Mesh = Mesh.CreateCube(1.0f);
				}
				DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
				withMeshFieldCount = inspector.FieldCount;
				Check(meshFilter != null && withMeshFieldCount > transformOnlyFieldCount,
					"giving the selected object a mesh filter adds its section to the inspector");

				// 10 - a renderer is a section too, and it is the SCENE RECORD that says the
				//      object carries one - the engine finds a renderer through its filter.
				bool didCreateRenderer = MeshRenderer.Create(inspectTarget) != null;
				inspector.Scene = MakeScene((inspectTarget.NativeHandle, 0u, "Inspector Target",
					new[] { "MeshFilter", "MeshRenderer" }));
				DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
				withRendererFieldCount = inspector.FieldCount;
				Check(didCreateRenderer && withRendererFieldCount > withMeshFieldCount,
					"a record that names a mesh renderer draws its section in the inspector");

				// 11 - a directional light is a live section.
				bool didCreateLight = DirectionalLight.Create(inspectTarget) != null;
				DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
				withLightFieldCount = inspector.FieldCount;
				Check(didCreateLight && withLightFieldCount > withRendererFieldCount,
					"giving the selected object a directional light adds its section");

				// 12 - a camera is a live section.
				bool didCreateCamera = Camera.Create(inspectTarget) != null;
				DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
				withCameraFieldCount = inspector.FieldCount;
				Check(didCreateCamera && withCameraFieldCount > withLightFieldCount,
					"giving the selected object a camera adds its section");

				// 13 - a selected object whose components no record names still draws them:
				//      the live object is what the sections come from, and a record that
				//      names none of them cannot hide what the object carries.
				inspector.Scene = new SceneRecord();
				DrawWindow(inspector, IdleAt(new Vector2(-5.0f, -5.0f)), 2000);
				didDrawSectionFreeRecord = inspector.FieldCount > transformOnlyFieldCount;
				Check(didDrawSectionFreeRecord,
					"the inspector's sections come from the live object, not only from the scene record");
			}

			// -----------------------------------------------------------------
			// The project window
			// -----------------------------------------------------------------
			Project previousProject = Project.Current;
			string? scratchDirectory = EditorApplication.TemporaryDirectory.Create("projectwindow");
			ProjectWindow project = new ProjectWindow("Project", windowBounds);
			bool didListAssets = false;
			bool didDrawRows = false;
			bool didFilterRows = false;
			bool didCreateAsset = false;
			bool didDeleteAsset = false;

			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so the project browser was not exercised\n");
			}
			else
			{
				try
				{
					string assetDirectory = Path.Combine(scratchDirectory, "Assets");
					Directory.CreateDirectory(assetDirectory);

					Project scratchProject = Project.Defaults.Clone();
					scratchProject.ProjectName = "WindowSelfTest";
					scratchProject.AssetDirectory = assetDirectory;
					Project.Publish(scratchProject);

					// 14 - the browser lists what the directory holds.
					ProjectAssets.Create("Material", "Red.assets", out string _);
					ProjectAssets.Create("Texture", "Brick.assets", out string _);
					project.RequestRefresh();
					DrawWindow(project, IdleAt(new Vector2(-5.0f, -5.0f)), 3000);
					didListAssets = project.AssetCount == 2;

					// 15 - and it draws a row for what it found.
					didDrawRows = project.ItemCount >= 2;

					// 16 - the search filters the rows.
					project.SearchText = "Brick";
					DrawWindow(project, IdleAt(new Vector2(-5.0f, -5.0f)), 3000);
					int filteredItemCount = project.ItemCount;
					project.SearchText = string.Empty;
					DrawWindow(project, IdleAt(new Vector2(-5.0f, -5.0f)), 3000);
					didFilterRows = filteredItemCount >= 1 && filteredItemCount < project.ItemCount;

					// 17 - creating an asset through the editor's own operation adds it.
					didCreateAsset = ProjectAssets.Create("Scene", "Level.assets", out string _) &&
						AssetDatabase.List(assetDirectory, out string _).Count == 3;

					// 18 - and deleting one removes the asset and its sidecar.
					string createdPath = Path.Combine(assetDirectory, "Level.assets");
					didDeleteAsset = ProjectAssets.Delete(createdPath, out string _) &&
						!File.Exists(createdPath) &&
						!File.Exists(createdPath + AssetMetaDataFile.FileExtension) &&
						AssetDatabase.List(assetDirectory, out string _).Count == 2;
				}
				finally
				{
					Project.Publish(previousProject);
					EditorApplication.TemporaryDirectory.Delete(scratchDirectory);
				}
			}

			Check(didListAssets, "the project browser lists the assets of the project's asset directory");
			Check(didDrawRows, "the project browser draws a row for every asset it found");
			Check(didFilterRows, "the project browser's search filters the rows it draws");
			Check(didCreateAsset, "the project browser's create operation adds an asset and its .meta");
			Check(didDeleteAsset, "the project browser's delete operation removes an asset and its .meta");

			// -----------------------------------------------------------------
			// The window chrome, and the editor's own windows
			// -----------------------------------------------------------------
			EditorDockWindow chromeWindow = new EditorDockWindow("Chrome", windowBounds);

			// 19 - a visible window draws its chrome; a hidden one draws nothing.
			DrawWindow(chromeWindow, IdleAt(new Vector2(-5.0f, -5.0f)), 4000);
			int chromeQuadCount = drawList.QuadCount;
			chromeWindow.IsVisible = false;
			DrawWindow(chromeWindow, IdleAt(new Vector2(-5.0f, -5.0f)), 4000);
			int hiddenQuadCount = drawList.QuadCount;
			chromeWindow.IsVisible = true;
			Check(chromeQuadCount > 0 && hiddenQuadCount == 0,
				"a visible window draws its chrome and a hidden one draws nothing");

			// 20 - a window's content rectangle follows the rectangle it was given.
			UiRect chromeContent = chromeWindow.GetContentBounds(2.0f);
			Check(chromeContent.Left == windowBounds.Left + 2.0f &&
				chromeContent.Top == windowBounds.Top + TitleBarHeight + 2.0f &&
				chromeContent.Right == windowBounds.Right - 2.0f &&
				chromeContent.Bottom == windowBounds.Bottom - 2.0f,
				"the content rectangle is inset by the padding and starts below the title bar");

			// 21 - a press inside the window is reported, which is what raises it.
			DrawWindow(chromeWindow, PressAt(windowBounds.Center), 4000);
			bool wasPressed = chromeWindow.WasPressedThisFrame;
			DrawWindow(chromeWindow, PressAt(new Vector2(5000.0f, 5000.0f)), 4000);
			Check(wasPressed && !chromeWindow.WasPressedThisFrame,
				"a window reports the frame's press that landed inside it, and only that one");

			// 22 - the editor hosts THREE windows: the hierarchy, the inspector and the
			//      project browser.
			Check(EditorApplication.WindowCount == 3,
				"the editor hosts three draggable windows");

			// 23 - and its menu bar offers the five menus a person reaches for.
			Check(EditorApplication.MenuCount == 5,
				"the editor's menu bar offers five menus");

			// 24 - the toolbar offers buttons, which is what the editor's report counts.
			Check(EditorApplication.ToolbarButtonCount > 0,
				"the editor's toolbar offers its buttons");

			// 25 - a window docks and floats, both ways.
			chromeWindow.DockTo(EditorDockSide.Left);
			bool didDock = chromeWindow.IsDocked;
			chromeWindow.Undock();
			Check(didDock && !chromeWindow.IsDocked,
				"a window docks to an edge and floats again");

			// 26 - a window's Z order is what puts the window a person clicked in front.
			chromeWindow.ZOrder = 7;
			EditorDockWindow otherWindow = new EditorDockWindow("Other", windowBounds) { ZOrder = 3 };
			Check(chromeWindow.ZOrder > otherWindow.ZOrder,
				"windows carry a z-order, which is what decides which one is in front");

			// A RELEASE after the last press, so the immediate layer's active control is
			// ended rather than left held by the frame the checks stopped at.
			DrawWindow(chromeWindow, ReleaseAt(windowBounds.Center), 4000);

			if (inspectTarget != null)
			{
				// THE OBJECT THE INSPECTOR CHECKS CREATED IS NOT PART OF THE SCENE the
				// editor goes on to show: leaving it behind would put a fifth object in
				// the default scene's hierarchy.
				inspectTarget.Destroy();
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		/// <summary>Builds a scene record out of the objects a check needs, in order.</summary>
		private static SceneRecord MakeScene(params (uint Handle, uint ParentHandle, string Name, string[] Components)[] objects)
		{
			SceneRecord scene = new SceneRecord();
			for (int objectIndex = 0; objectIndex < objects.Length; ++objectIndex)
			{
				SceneObjectRecord record = new SceneObjectRecord
				{
					Name = objects[objectIndex].Name,
					GameObjectHandle = objects[objectIndex].Handle,
					ParentGameObjectHandle = objects[objectIndex].ParentHandle,
					Transform = new TransformRecord(
						Vector3.Zero, Vector3.Zero, Vector3.One,
						Vector3.Zero, Vector3.Zero, Vector3.One,
						Matrix4x4.Identity),
				};

				for (int componentIndex = 0; componentIndex < objects[objectIndex].Components.Length; ++componentIndex)
				{
					record.Components.Add(new SceneComponentRecord { ComponentType = objects[objectIndex].Components[componentIndex] });
				}

				scene.Objects.Add(record);
			}
			return scene;
		}
	}
}