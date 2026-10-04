using System;
using System.Numerics;

using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// A WINDOW THE EDITOR OWNS: a rectangle that SURVIVES THE FRAME, a title bar that
	/// drags it, a corner grip that resizes it and a close box that hides it.
	///
	/// WHY THIS IS NOT PART OF ImmediateUi. The immediate layer keeps NOTHING - that
	/// is what makes it immediate - and a window is precisely the one thing in an
	/// editor that has to remember where it was put. The split is therefore:
	///
	///   * the immediate layer supplies the primitives a window is drawn with and the
	///     pointer edges a gesture is read from (<see cref="ImmediateUi.FrameInput"/>, and
	///     <see cref="ImmediateUi.ButtonControl"/> for the close box);
	///   * this class owns the rectangle, the drag and the visibility, which are the
	///     pieces that have to outlive the frame.
	///
	/// WHAT IT DRAWS is its own chrome - a panel background, a TAB BAR carrying the
	/// title and a hairline border - rather than <see cref="ImmediateUi.PanelControl"/>:
	/// a panel control draws with the ENGINE's theme, and the editor's look is the
	/// editor's (see <see cref="EditorPalette"/>).
	///
	/// ONE RECTANGLE PER FRAME. A move is applied BEFORE anything is drawn, so the
	/// frame that is drawn and the content rectangle handed back to the caller are
	/// derived from the SAME rectangle in the SAME frame - which is what keeps a
	/// window's contents inside its own border while it moves.
	///
	/// Nothing throws: a window with no room, or a drag with no pointer, changes
	/// nothing and is reported where it matters.
	/// </summary>
	public sealed class EditorWindowPanel
	{
		/// <summary>The height of the bar a window is dragged by, in pixels.</summary>
		public const float TitleBarHeight = 22.0f;

		/// <summary>The side of the corner grip, in pixels.</summary>
		public const float ResizeGripSize = 14.0f;

		private UiRect bounds;
		private UiRect dragStartBounds;
		private Vector2 dragStartPointerPosition;
		private bool isDragging;
		private bool isResizing;

		/// <summary>Opens a window at a rectangle, with a title a person reads.</summary>
		public EditorWindowPanel(string title, UiRect initialBounds)
		{
			Title = title ?? string.Empty;
			bounds = initialBounds;
		}

		/// <summary>The title the bar draws.</summary>
		public string Title { get; set; }

		/// <summary>The mark the tab carries, so a window says WHAT it shows and not only what it is called.</summary>
		public EditorIcon Icon { get; set; } = EditorIcon.None;

		// A window may hold SEVERAL views, which is what a tab bar is for: the centre
		// column of the editor shows one of Scene and Game at a time, and the tab bar is
		// what says which and what switches it.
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
		public UiRect Draw(ImmediateUi ui, Font? font, int windowId, float padding)
		{
			if (ui == null || !ui.IsFrameOpen || !IsVisible || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return default;
			}

			// MOVE FIRST, DRAW AFTER: ONE RECTANGLE FOR THE WHOLE FRAME. The drag is
			// applied BEFORE a single pixel is drawn, so the frame that is drawn and the
			// content rectangle handed back at the end are derived from the SAME
			// rectangle. Applying it after the chrome was drawn - which is what this used
			// to do - drew the frame where it had been on the LAST frame and the content
			// where it is on THIS one, so a window being moved came apart: everything
			// inside it led its own border by one pointer step and the border visibly
			// trailed the drag.
			UpdateDragAndResize(ui);

			// The title bar and the corner grip are two ordinary controls, so the press,
			// the release and the drag threshold are the layer own rules and not a second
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
			// <see cref="ImmediateUi.PanelControl"/>: a panel control draws with the ENGINE's
			// theme, and the editor's look is the editor's (see <see cref="EditorPalette"/>).
			// What the window is called is a TAB BAR, which is what the design has, and the
			// rectangle it hands back is the same one PanelControl would have.
			ui.Rectangle(bounds, EditorPalette.PanelBackground);
			if (tabTitles.Count > 1)
			{
				// A WINDOW WITH SEVERAL VIEWS draws them as TABS: a click selects one and
				// the caller decides what that means - this class only knows which is in
				// front, because the views are not its business.
				int clickedTabIndex = EditorDraw.TabBar(ui, font, titleBar, tabTitles, tabIcons, ActiveTabIndex, windowId + 4);
				DidChangeTab = clickedTabIndex >= 0 && clickedTabIndex != ActiveTabIndex;
				if (clickedTabIndex >= 0)
				{
					ActiveTabIndex = clickedTabIndex;
				}
			}
			else
			{
				DidChangeTab = false;
				EditorDraw.TabBar(ui, font, titleBar, Title, Icon);
			}
			ui.Border(bounds, EditorPalette.Border, ui.Theme.LineThickness);

			if (ShowCloseBox)
			{
				DrawCloseMark(ui, closeBox);
			}
			DrawResizeGrip(ui, resizeGrip);

			return GetContentBounds(padding);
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
		private static void DrawCloseMark(ImmediateUi ui, UiRect closeBox)
		{
			if (!ui.IsFrameOpen || closeBox.Width <= 8.0f)
			{
				return;
			}

			float left = closeBox.Left + ((closeBox.Width - 7.0f) * 0.5f);
			float top = closeBox.Top + ((closeBox.Height - 7.0f) * 0.5f);
			for (int step = 0; step < 4; ++step)
			{
				ui.Rectangle(new UiRect(left + step, top + step, 2.0f, 2.0f), EditorPalette.TextDim);
				ui.Rectangle(new UiRect(left + 5.0f - step, top + step, 2.0f, 2.0f), EditorPalette.TextDim);
			}
		}

		/// <summary>
		/// The corner grip's mark: three steps that grow towards the corner, which is what
		/// says WHERE the grip is without a label.
		/// </summary>
		private void DrawResizeGrip(ImmediateUi ui, UiRect resizeGrip)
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
					EditorPalette.TextFaint);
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
		private void UpdateDragAndResize(ImmediateUi ui)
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
				isDragging = false;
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