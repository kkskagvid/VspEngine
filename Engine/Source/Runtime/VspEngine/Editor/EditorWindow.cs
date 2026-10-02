using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEngine.Editor
{
	/// <summary>
	/// THE IN-GAME EDITOR: the Hierarchy, Inspector and Project views, drawn with
	/// the engine's IMMEDIATE-MODE interface.
	///
	/// WHY IMMEDIATE MODE. An editor's views are a FUNCTION of the current state -
	/// the scene right now, the selection right now - and almost nothing about them
	/// survives an event. A retained tree would have to be kept in step with a scene
	/// the game is changing under it; an immediate view cannot be out of step,
	/// because it is rebuilt from the scene every frame. That is the same reason
	/// the views are not elements of the game's own interface.
	///
	/// WHERE IT DRAWS. It is an OVERLAY of the engine's UI frame
	/// (<c>UiSystem.ImmediateOverlay</c>): its quads go into the same draw list as
	/// the game's interface, after it, so the editor is on top of the interface the
	/// game drew in the same frame. The editor does not open a render pass, does not
	/// bind a pipeline and does not own a texture.
	///
	/// WHO TURNS IT ON. The RUN does: <c>--editor</c> (or <c>"editor": true</c> in
	/// launch.json) is what makes <see cref="Application.IsEditorEnabled"/> true, and
	/// a game that reads it draws the editor. Nothing here decides that.
	///
	/// Nothing throws and nothing is allocated per frame beyond the object list the
	/// hierarchy view reuses.
	/// </summary>
	public sealed class EditorWindow
	{
		// The editor is a left column and the inspector beside it: the column is
		// where a scene is browsed, the inspector is where the selection is read.
		private const float Margin = 16.0f;
		private const float ColumnWidth = 320.0f;
		private const float PanelGap = 8.0f;

		// Below this the inspector would be narrower than its own field names, so it
		// is not drawn at all rather than drawn unreadably.
		private const float MinimumInspectorWidth = 140.0f;

		private readonly HierarchyPanel hierarchyPanel = new HierarchyPanel();
		private readonly InspectorPanel inspectorPanel = new InspectorPanel();
		private readonly ProjectPanel projectPanel = new ProjectPanel();

		private bool hasAutoSelected;

		/// <summary>False stops it drawing; the state it holds is kept.</summary>
		public bool IsVisible { get; set; } = true;

		/// <summary>
		/// Whether an editor that opens with NOTHING selected selects the scene's
		/// first object, so its inspector is not empty on the first frame. It happens
		/// ONCE: after that the user's selection - including "nothing" - is what the
		/// editor keeps, and clicking the selected row to clear it stays cleared.
		/// </summary>
		public bool AutoSelectFirstObject { get; set; } = true;

		/// <summary>The object the hierarchy view has selected (0 = none).</summary>
		public uint SelectedGameObjectHandle => hierarchyPanel.SelectedGameObjectHandle;

		/// <summary>Rows the hierarchy view drew last frame (for a host that reports).</summary>
		public int HierarchyObjectCount => hierarchyPanel.ObjectCount;

		/// <summary>Fields the inspector drew last frame.</summary>
		public int InspectorFieldCount => inspectorPanel.FieldCount;

		/// <summary>Items the project view drew last frame.</summary>
		public int ProjectItemCount => projectPanel.ItemCount;

		/// <summary>
		/// Draws the editor into the frame the immediate-mode layer has open. The
		/// font is an argument because immediate mode resolves no fonts of its own;
		/// with none the panels still draw their frames and rows, without text.
		/// </summary>
		public void Draw(ImmediateUi ui, Font? font, int width, int height)
		{
			if (ui == null || !ui.IsFrameOpen || !IsVisible || width <= 0 || height <= 0)
			{
				return;
			}

			float columnHeight = height - (Margin * 2.0f);
			float hierarchyHeight = (columnHeight - PanelGap) * 0.6f;
			float projectTop = Margin + hierarchyHeight + PanelGap;
			float projectHeight = columnHeight - hierarchyHeight - PanelGap;

			hierarchyPanel.Draw(ui, font, new UiRect(Margin, Margin, ColumnWidth, hierarchyHeight));

			if (!hasAutoSelected && AutoSelectFirstObject && hierarchyPanel.ObjectCount > 0)
			{
				// The list the hierarchy just read is where this comes from, so the
				// editor selects an object the scene really has - and the inspector
				// below draws its fields in this same frame.
				hasAutoSelected = true;
				hierarchyPanel.SelectedGameObjectHandle = hierarchyPanel.GetFirstGameObjectHandle();
			}

			projectPanel.Draw(ui, font, new UiRect(Margin, projectTop, ColumnWidth, projectHeight));

			float inspectorLeft = Margin + ColumnWidth + PanelGap;
			float inspectorWidth = width - inspectorLeft - Margin;
			if (inspectorWidth >= MinimumInspectorWidth)
			{
				// Read AFTER the hierarchy drew: the selection this frame is the one
				// the click in that call just made.
				inspectorPanel.Draw(ui, font, new UiRect(inspectorLeft, Margin, inspectorWidth, columnHeight), SelectedGameObjectHandle);
			}
		}
	}
}
