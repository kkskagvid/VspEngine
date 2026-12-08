using System;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>Which edge a dockable window is docked to.</summary>
	public enum EditorDockSide
	{
		/// <summary>Not docked: the window floats over the workspace.</summary>
		Floating,

		/// <summary>The left column.</summary>
		Left,

		/// <summary>The right column.</summary>
		Right,

		/// <summary>The bottom strip.</summary>
		Bottom,

		/// <summary>The centre area.</summary>
		Center,
	}

	/// <summary>
	/// THE MARK A WINDOW CARRIES, so a title says WHAT a window shows and not only
	/// what it is called. It is an enum rather than an image because the editor
	/// draws its own marks from rectangles: a glyph a font may not carry would
	/// leave a window looking like an empty box.
	/// </summary>
	public enum EditorIcon
	{
		None,
		Hierarchy,
		Inspector,
		Project,
		Play,
		Pause,
		Stop,
		Save,
		Create,
	}

	/// <summary>
	/// THE EDITOR'S ONE PALETTE, and its measurements with it: a window, a row and
	/// a mark never name a colour of their own, so the whole editor changes its
	/// look in one place. It lives in this file because this file is the editor's
	/// chrome - the window frame, the title bar, the close box and the grip - and
	/// the views draw their rows with the engine's own immediate-mode controls.
	/// </summary>
	internal static class EditorColors
	{
		// THE PALETTE AND THE CHROME METRICS ARE CONFIGURATION (Resource/editor.yaml):
		// the editor has one look, and a deployment or a project re-skins and re-sizes
		// it by editing that document instead of rebuilding the editor. A colour is
		// linear RGBA in [0,1]; a metric is pixels.
		public static readonly Color WindowBackground = ReadColor("colors.windowBackground");
		public static readonly Color PanelBackground = ReadColor("colors.panelBackground");
		public static readonly Color TitleBackground = ReadColor("colors.titleBackground");
		public static readonly Color HeaderBackground = ReadColor("colors.headerBackground");
		public static readonly Color InputBackground = ReadColor("colors.inputBackground");
		public static readonly Color Border = ReadColor("colors.border");
		public static readonly Color Text = ReadColor("colors.text");
		public static readonly Color TextDim = ReadColor("colors.textDim");
		public static readonly Color TextBright = ReadColor("colors.textBright");
		public static readonly Color TextFaint = ReadColor("colors.textFaint");
		public static readonly Color Selection = ReadColor("colors.selection");
		public static readonly Color Hover = ReadColor("colors.hover");

		/// <summary>Height of the menu bar across the top of the editor.</summary>
		public static readonly float MenuBarHeight = ReadFloat("metrics.menuBarHeight");

		/// <summary>Height of the toolbar under the menu bar.</summary>
		public static readonly float ToolbarHeight = ReadFloat("metrics.toolbarHeight");

		/// <summary>Height of the status bar across the bottom.</summary>
		public static readonly float StatusBarHeight = ReadFloat("metrics.statusBarHeight");

		/// <summary>Height of one row of a list.</summary>
		public static readonly float RowHeight = ReadFloat("metrics.rowHeight");

		/// <summary>Gap between two windows, and between the chrome and them.</summary>
		public static readonly float PanelGap = ReadFloat("metrics.panelGap");

		/// <summary>Width a field's name takes before its value starts.</summary>
		public static readonly float FieldNameWidth = ReadFloat("metrics.fieldNameWidth");

		// One mark colour per icon, in EditorIcon order. Read once because a mark is
		// drawn per window per frame; the document is the source, this is the cache.
		private static readonly Color[] iconColors =
		{
			ReadColor("iconColors.fallback"),      // None
			ReadColor("iconColors.hierarchy"),     // Hierarchy
			ReadColor("iconColors.inspector"),     // Inspector
			ReadColor("iconColors.project"),       // Project
			ReadColor("iconColors.play"),          // Play
			ReadColor("iconColors.pause"),         // Pause
			ReadColor("iconColors.stop"),          // Stop
			ReadColor("iconColors.save"),          // Save
			ReadColor("iconColors.create"),        // Create
		};

		/// <summary>An 8-bit RGB literal as the linear colour the renderer takes.</summary>
		public static Color FromRgb(int rgb) => new Color(
			((rgb >> 16) & 0xFF) / 255.0f,
			((rgb >> 8) & 0xFF) / 255.0f,
			(rgb & 0xFF) / 255.0f,
			1.0f);

		/// <summary>The mark colour of one icon: what a window shows, at a glance.</summary>
		public static Color ForIcon(EditorIcon icon)
		{
			int iconIndex = (int)icon;
			return (iconIndex >= 0 && iconIndex < iconColors.Length) ? iconColors[iconIndex] : iconColors[0];
		}

		private static Color ReadColor(string key) => EngineConfiguration.GetColor(EngineConfiguration.EditorFileName, key);
		private static float ReadFloat(string key) => EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, key);
	}

	/// <summary>
	/// THE BASE CLASS OF EVERY WINDOW THE EDITOR SHOWS: a rectangle that SURVIVES THE
	/// FRAME, a title bar that drags it - the window's NAME at its top-left and its
	/// CLOSE BOX at its top-right - a corner grip that resizes it, and a CONTENT
	/// rectangle that follows whatever size it has been given.
	///
	/// WHY THIS IS NOT PART OF IMGUIUtility. The immediate layer keeps NOTHING - that
	/// is what makes it immediate - and a window is precisely the one thing in an
	/// editor that has to remember where it was put. The split is therefore:
	///
	///   * the immediate layer supplies the primitives a window is drawn with and the
	///     pointer edges a gesture is read from (<see cref="IMGUIUtility.FrameInput"/>, and
	///     <see cref="IMGUIUtility.ButtonControl"/> for the close box);
	///   * this class owns the rectangle, the drag, the z-order and the visibility,
	///     which are the pieces that have to outlive the frame.
	///
	/// HOW A WINDOW IS WRITTEN. A subclass overrides ONE method,
	/// <see cref="OnGUI"/>, which the base calls once per frame after the chrome is
	/// drawn and after <see cref="Ui"/>, <see cref="Font"/> and
	/// <see cref="ContentBounds"/> are set - so the code inside OnGUI IS the window's
	/// drawing and nothing else has to call it. <see cref="EditorDockWindow"/> is the
	/// dockable window built on this class, and the editor's views
	/// (<see cref="HierarchyWindow"/>, <see cref="InspectorWindow"/>,
	/// <see cref="ProjectWindow"/>) are subclasses of it that draw in OnGUI.
	///
	/// ONE RECTANGLE PER FRAME. A move is applied BEFORE anything is drawn, so the
	/// frame that is drawn and the content rectangle handed back to the caller are
	/// derived from the SAME rectangle in the SAME frame - which is what keeps a
	/// window's contents inside its own border while it moves.
	///
	/// Nothing throws: a window with no room, or a drag with no pointer, changes
	/// nothing and is reported where it matters.
	/// </summary>
	public abstract class EditorWindow
	{
		/// <summary>The height of the bar a window is dragged by, in pixels (Resource/editor.yaml).</summary>
		public static readonly float TitleBarHeight =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.titleBarHeight");

		/// <summary>The side of the corner grip, in pixels (Resource/editor.yaml).</summary>
		public static readonly float ResizeGripSize =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.resizeGripSize");

		private UiRect bounds;
		private UiRect dragStartBounds;
		private Vector2 dragStartPointerPosition;
		private bool isDragging;
		private bool isResizing;

		/// <summary>Opens a window at a rectangle, with a title a person reads.</summary>
		protected EditorWindow(string title, UiRect initialBounds)
		{
			Title = title ?? string.Empty;
			bounds = initialBounds;
		}

		/// <summary>The title the bar draws.</summary>
		public string Title { get; set; }

		/// <summary>The mark the title carries, so a window says WHAT it shows and not only what it is called.</summary>
		public EditorIcon Icon { get; set; } = EditorIcon.None;

		// A window may hold SEVERAL views, which is what a tab bar is for: the centre
		// column of an editor shows one view at a time, and the tab bar is what says
		// which and what switches it.
		private readonly System.Collections.Generic.List<string> tabTitles = new System.Collections.Generic.List<string>();
		private readonly System.Collections.Generic.List<EditorIcon> tabIcons = new System.Collections.Generic.List<EditorIcon>();

		/// <summary>Adds a tab. A window with two or more tabs draws a tab bar instead of its title.</summary>
		public void AddTab(string title, EditorIcon icon)
		{
			tabTitles.Add(title ?? string.Empty);
			tabIcons.Add(icon);
		}

		/// <summary>How many tabs the window offers.</summary>
		public int TabCount => tabTitles.Count;

		/// <summary>Which tab of the window is in front.</summary>
		public int ActiveTabIndex { get; set; }

		/// <summary>True on the frame a click CHANGED the active tab.</summary>
		public bool DidChangeTab { get; private set; }

		/// <summary>Whether the window is drawn at all; the rectangle is kept either way.</summary>
		public bool IsVisible { get; set; } = true;

		/// <summary>Whether a press on the title bar may move it.</summary>
		public bool CanMove { get; set; } = true;

		/// <summary>Whether a press on the corner grip may resize it.</summary>
		public bool CanResize { get; set; } = true;

		/// <summary>Whether the bar draws the close box.</summary>
		public bool ShowCloseBox { get; set; } = true;

		/// <summary>Smallest the window may be dragged to.</summary>
		public float MinimumWidth { get; set; } = 140.0f;
		public float MinimumHeight { get; set; } = 80.0f;

		/// <summary>True while the title bar is being dragged.</summary>
		public bool IsMoving => isDragging;

		/// <summary>True while the corner grip is being dragged.</summary>
		public bool IsResizing => isResizing;

		/// <summary>
		/// WHERE THE WINDOW SITS IN THE WORKSPACE'S STACK: a window with a larger number
		/// is drawn LATER and is therefore in front. The workspace raises the window that
		/// took the frame's press (<see cref="WasPressedThisFrame"/>), which is what "the
		/// window that was clicked comes to the front" means.
		/// </summary>
		public int ZOrder { get; set; }

		/// <summary>
		/// True on the frame the frame's press landed INSIDE this window, chrome or
		/// content. It is what the workspace reads to raise the window a person just
		/// clicked, so the window they are working in is the one nothing else covers.
		/// </summary>
		public bool WasPressedThisFrame { get; private set; }

		// -------- What a subclass draws with --------
		// They are set by Draw before OnGUI runs, so a subclass never has to be handed
		// the frame's resources: inside OnGUI they are simply there.

		/// <summary>The frame's immediate-mode layer; valid inside <see cref="OnGUI"/>.</summary>
		protected IMGUIUtility Ui { get; private set; } = null!;

		/// <summary>The editor's font, or null when none was loaded; valid inside <see cref="OnGUI"/>.</summary>
		protected Font? Font { get; private set; }

		/// <summary>The rectangle the window's content goes in; valid inside <see cref="OnGUI"/>.</summary>
		protected UiRect ContentBounds { get; private set; }

		/// <summary>
		/// WHAT THIS WINDOW SHOWS. It is called by <see cref="Draw"/> once per frame, after
		/// the window's chrome has been drawn and after <see cref="Ui"/>, <see cref="Font"/>
		/// and <see cref="ContentBounds"/> have been set - so the code in it IS the
		/// window's drawing, and nothing else has to call it.
		/// </summary>
		protected abstract void OnGUI();

		/// <summary>
		/// True when the close box was CLICKED on the last draw. The window hides itself
		/// when that happens, so a caller does not have to act on it - it is here so the
		/// box can be checked without a person watching a rectangle disappear.
		/// </summary>
		public bool WasCloseClicked { get; private set; }

		/// <summary>Where the window sits, in UI pixel space.</summary>
		public UiRect Bounds
		{
			get => bounds;
			set => bounds = value;
		}

		/// <summary>
		/// The rectangle the window CONTENT goes in, in ABSOLUTE pixel space: inside
		/// the border and below the title bar. It is what a caller lays its own content
		/// out in, and it is derived from the rectangle every time rather than stored,
		/// so a window that was just dragged cannot hand back the last frame's rect.
		/// </summary>
		public UiRect GetContentBounds(float padding)
		{
			float top = bounds.Top + TitleBarHeight + padding;
			return new UiRect(
				bounds.Left + padding,
				top,
				MathF.Max(0.0f, bounds.Width - (padding * 2.0f)),
				MathF.Max(0.0f, bounds.Bottom - padding - top));
		}

		/// <summary>
		/// Draws the window and lets a person move, resize or close it. Returns the
		/// rectangle its content goes in, or an empty rectangle while the window is
		/// hidden - which is what a caller tests before drawing into it.
		///
		/// IDS. Every interactive piece is submitted with an id the CALLER gives, so two
		/// windows in one frame never share one: the immediate layer remembers hot, active
		/// and focused by id, and two windows with the same id would be one window to it.
		/// </summary>
		public UiRect Draw(IMGUIUtility ui, Font? font, int windowId, float padding)
		{
			if (ui == null || !ui.IsFrameOpen || !IsVisible || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				WasPressedThisFrame = false;
				return default;
			}

			// MOVE FIRST, DRAW AFTER: ONE RECTANGLE FOR THE WHOLE FRAME. The drag is
			// applied BEFORE a single pixel is drawn, so the frame that is drawn and the
			// content rectangle handed back at the end are derived from the SAME
			// rectangle.
			UpdateDragAndResize(ui);

			// THE CLICK THAT RAISES THE WINDOW is the frame's press landing anywhere in it,
			// chrome or content: a window is brought to the front by working in it.
			WasPressedThisFrame = ui.FrameInput.WasMouseButtonPressed && bounds.Contains(ui.FrameInput.MousePosition);

			// The title bar and the corner grip are two ordinary controls, so the press,
			// the release and the drag threshold are the layer's own rules and not a second
			// implementation of them here. Their rectangles are read AFTER the move, which
			// is what draws them where the window now is.
			UiRect titleBar = TitleBarBounds();
			UiRect closeBox = CloseBoxBounds();
			UiRect resizeGrip = ResizeGripBounds();

			bool closeClicked = ShowCloseBox && ui.ButtonControl(windowId + 2, closeBox);
			WasCloseClicked = closeClicked;
			if (closeClicked)
			{
				IsVisible = false;
				isDragging = false;
				isResizing = false;
				return default;
			}

			// THE WINDOW'S OWN CHROME, drawn here rather than through
			// <see cref="IMGUIUtility.PanelControl"/>: a panel control draws an ENGINE
			// panel with the frame's theme, and a window's frame is the editor's own look
			// (see <see cref="EditorColors"/>).
			ui.Rectangle(bounds, EditorColors.PanelBackground);
			DrawTitleBar(ui, font, titleBar, windowId);
			ui.Border(bounds, EditorColors.Border, ui.Theme.LineThickness);

			if (ShowCloseBox)
			{
				DrawCloseMark(ui, closeBox);
			}
			DrawResizeGrip(ui, resizeGrip);

			// THE CONTENT, drawn by the window itself: this is where a subclass says what
			// it shows, with the chrome already done and the frame's resources in hand. The
			// rectangle it is given is derived from the window's CURRENT bounds, which is
			// what makes every window adapt to the size it has been given.
			Ui = ui;
			Font = font;
			ContentBounds = GetContentBounds(padding);
			OnGUI();

			return ContentBounds;
		}

		/// <summary>The title bar: one tab's title and mark, or the tab bar when the window holds several views.</summary>
		private void DrawTitleBar(IMGUIUtility ui, Font? font, UiRect titleBar, int windowId)
		{
			if (tabTitles.Count > 1)
			{
				// A WINDOW WITH SEVERAL VIEWS draws them as TABS: the engine's own tab bar
				// is the control, so the hit rules are the immediate layer's.
				int clickedTabIndex = ui.TabBarControl(windowId + 4, titleBar, tabTitles, ActiveTabIndex, font);
				DidChangeTab = clickedTabIndex >= 0 && clickedTabIndex != ActiveTabIndex;
				if (clickedTabIndex >= 0)
				{
					ActiveTabIndex = clickedTabIndex;
				}
				return;
			}

			DidChangeTab = false;
			ui.Rectangle(titleBar, EditorColors.TitleBackground);

			// The mark first, at the left, then the name: a window that is a mark and
			// nothing else still says which view it is.
			float markSize = 9.0f;
			float markLeft = titleBar.Left + 7.0f;
			float markTop = titleBar.Top + ((titleBar.Height - markSize) * 0.5f);
			ui.Rectangle(new UiRect(markLeft, markTop, markSize, markSize), EditorColors.ForIcon(Icon));

			Vector2 titlePosition = new Vector2(markLeft + markSize + 6.0f, titleBar.Top + 3.0f);
			ui.Label(font, Title, titlePosition, EditorColors.Text);
		}

		/// <summary>
		/// Called when a title-bar MOVE ends: a window that was dragged to where it wants
		/// to be can act on it, which is how a dockable window undocks
		/// (<see cref="EditorDockWindow"/>). A plain window does nothing.
		/// </summary>
		protected virtual void OnMoveFinished()
		{
		}

		/// <summary>The rectangle the title bar occupies, in absolute pixel space.</summary>
		private UiRect TitleBarBounds() =>
			new UiRect(bounds.Left, bounds.Top, bounds.Width, TitleBarHeight);

		/// <summary>The rectangle the close box occupies, at the right of the title bar.</summary>
		private UiRect CloseBoxBounds() =>
			new UiRect(bounds.Right - TitleBarHeight, bounds.Top, TitleBarHeight, TitleBarHeight);

		/// <summary>The rectangle the corner grip occupies, at the bottom-right corner.</summary>
		private UiRect ResizeGripBounds() =>
			new UiRect(bounds.Right - ResizeGripSize, bounds.Bottom - ResizeGripSize, ResizeGripSize, ResizeGripSize);

		/// <summary>
		/// The close box's mark: a cross drawn from two staircases of pixels, because a
		/// glyph a font may not carry would leave the box looking like an empty square.
		/// </summary>
		private static void DrawCloseMark(IMGUIUtility ui, UiRect closeBox)
		{
			if (!ui.IsFrameOpen || closeBox.Width <= 8.0f)
			{
				return;
			}

			float left = closeBox.Left + ((closeBox.Width - 7.0f) * 0.5f);
			float top = closeBox.Top + ((closeBox.Height - 7.0f) * 0.5f);
			for (int step = 0; step < 4; ++step)
			{
				ui.Rectangle(new UiRect(left + step, top + step, 2.0f, 2.0f), EditorColors.TextDim);
				ui.Rectangle(new UiRect(left + 5.0f - step, top + step, 2.0f, 2.0f), EditorColors.TextDim);
			}
		}

		/// <summary>
		/// The corner grip's mark: three steps that grow towards the corner, which is what
		/// says WHERE the grip is without a label.
		/// </summary>
		private void DrawResizeGrip(IMGUIUtility ui, UiRect resizeGrip)
		{
			if (!CanResize)
			{
				return;
			}

			for (int step = 0; step < 3; ++step)
			{
				float length = 4.0f + (step * 4.0f);
				ui.Rectangle(
					new UiRect(resizeGrip.Right - length - 2.0f, resizeGrip.Bottom - 3.0f - (step * 4.0f), length, 2.0f),
					EditorColors.TextFaint);
			}
		}

		/// <summary>
		/// The one place the drag state changes. A press that lands on the title bar
		/// starts a MOVE, a press that lands on the corner grip starts a RESIZE, and
		/// both keep the pointer pixel they were grabbed at so the window does not jump
		/// under the hand. The drag ends when the pointer button comes up - and it ends
		/// even if the pointer left the window, which is what a drag is.
		///
		/// A drag that was never STARTED does nothing: the two flags below are the
		/// whole state, and neither is set without a press that landed on this window.
		///
		/// THE PRESS IS TESTED AGAINST THE RECTANGLE THE WINDOW WAS LAST DRAWN WITH,
		/// which is the one it holds when this runs first in <see cref="Draw"/>: because
		/// the move happens before anything is drawn, what the pointer saw and what is
		/// hit here cannot disagree.
		/// </summary>
		private void UpdateDragAndResize(IMGUIUtility ui)
		{
			UiRect titleBar = TitleBarBounds();
			UiRect resizeGrip = ResizeGripBounds();
			UiInputState input = ui.FrameInput;

			if (input.WasMouseButtonPressed)
			{
				// THE CLOSE BOX IS NOT A DRAG HANDLE. It sits INSIDE the title bar, so a
				// press on it would otherwise move the window as well as close it, and a
				// hand that shook by a pixel on the way to clicking the box would drag the
				// window instead of closing it.
				bool isOnCloseBox = ShowCloseBox && CloseBoxBounds().Contains(input.MousePosition);

				if (CanResize && resizeGrip.Contains(input.MousePosition))
				{
					isResizing = true;
					dragStartPointerPosition = input.MousePosition;
					dragStartBounds = bounds;
				}
				else if (CanMove && !isOnCloseBox && titleBar.Contains(input.MousePosition))
				{
					isDragging = true;
					dragStartPointerPosition = input.MousePosition;
					dragStartBounds = bounds;
				}
			}

			if (!input.IsMouseButtonDown)
			{
				if (isDragging)
				{
					// The MOVE just ended: a window that acts on where it was left (a
					// dockable window, which undocks when it is pulled away) hears about it
					// here, while it still knows both rectangles.
					isDragging = false;
					isResizing = false;
					OnMoveFinished();
					return;
				}

				isResizing = false;
				return;
			}

			Vector2 dragDelta = input.MousePosition - dragStartPointerPosition;
			if (isDragging)
			{
				bounds = new UiRect(
					dragStartBounds.Left + dragDelta.X,
					dragStartBounds.Top + dragDelta.Y,
					dragStartBounds.Width,
					dragStartBounds.Height);
			}
			else if (isResizing)
			{
				bounds = new UiRect(
					dragStartBounds.Left,
					dragStartBounds.Top,
					MathF.Max(MinimumWidth, dragStartBounds.Width + dragDelta.X),
					MathF.Max(MinimumHeight, dragStartBounds.Height + dragDelta.Y));
			}
		}

		/// <summary>
		/// KEEPS A WINDOW ON SCREEN when the render target shrinks under it: a window
		/// dragged to the right of a wider window would otherwise be invisible with no
		/// way to drag it back.
		/// </summary>
		public void ClampToViewport(int viewportWidth, int viewportHeight, float margin)
		{
			float maximumLeft = MathF.Max(margin, viewportWidth - bounds.Width - margin);
			float maximumTop = MathF.Max(margin, viewportHeight - TitleBarHeight - margin);
			bounds = new UiRect(
				Math.Clamp(bounds.Left, margin, maximumLeft),
				Math.Clamp(bounds.Top, margin, maximumTop),
				bounds.Width,
				bounds.Height);
		}
	}
}