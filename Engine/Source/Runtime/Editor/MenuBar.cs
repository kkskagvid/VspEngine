using System;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S MENU BAR: the list of things a person can ASK FOR, across the top
	/// of the frame.
	///
	/// IT OWNS A MENU, NOT THE ACTIONS. Each item names what it does and hands the work
	/// to a callback the editor supplies, so this class never reaches into the project,
	/// the scene or the play state - which is what keeps the bar usable by a host that
	/// has none of them.
	///
	/// THE OPEN MENU IS THE ONLY STATE, and it is a single index: a menu bar is the one
	/// piece of an editor that has to remember which drop-down is down while the pointer
	/// moves away from it.
	///
	/// THE RIGHT SIDE IS A READOUT, not a control: the design's three marks (the
	/// services, the cloud and the account) and, beside them, what a person is editing.
	/// A mark that opened nothing would be decoration pretending to be a control, so the
	/// marks are drawn as the decoration they are and the readout is what a person reads.
	///
	/// Nothing throws: an empty menu, a disabled item and a frame with no room all draw
	/// what they can and report nothing.
	/// </summary>
	public sealed class MenuBar
	{
		/// <summary>Height of the bar itself, in pixels.</summary>
		public const float BarHeight = EditorPalette.MenuBarHeight;

		/// <summary>The id the bar is submitted with; each menu takes the next one.</summary>
		public const int MenuIdBase = 7000;

		/// <summary>One entry of a menu: what it says and what it does.</summary>
		public sealed class MenuItem
		{
			public MenuItem(string label, Action action)
			{
				Label = label ?? string.Empty;
				Action = action;
			}

			/// <summary>What the row says.</summary>
			public string Label { get; }

			/// <summary>
			/// What it does. An EMPTY delegate is a row that does nothing - a separator or an
			/// explanation - which is what makes it a different thing from a control.
			/// </summary>
			public Action Action { get; }

			/// <summary>False draws it as unavailable and no press reaches it.</summary>
			public bool IsEnabled { get; set; } = true;

			/// <summary>True when the row draws a tick (a mode the item is currently in).</summary>
			public bool IsChecked { get; set; }
		}

		/// <summary>One menu of the bar: its title and the rows it opens onto.</summary>
		public sealed class Menu
		{
			public Menu(string title)
			{
				Title = title ?? string.Empty;
			}

			/// <summary>What the bar shows.</summary>
			public string Title { get; }

			/// <summary>The rows, in the order they drop down.</summary>
			public System.Collections.Generic.List<MenuItem> Items { get; } = new System.Collections.Generic.List<MenuItem>();
		}

		private readonly System.Collections.Generic.List<Menu> menus = new System.Collections.Generic.List<Menu>();
		private int openMenuIndex = -1;

		/// <summary>The menus, in the order they appear across the bar.</summary>
		public System.Collections.Generic.IReadOnlyList<Menu> Menus => menus;

		/// <summary>What the right end of the bar says; empty draws nothing.</summary>
		public string RightText { get; set; } = string.Empty;

		/// <summary>Rows the bar drew on the last frame, including an open drop-down.</summary>
		public int DrawnItemCount { get; private set; }

		/// <summary>Title of the menu that is open, or an empty string while none is.</summary>
		public string OpenMenuTitle => openMenuIndex >= 0 && openMenuIndex < menus.Count
			? menus[openMenuIndex].Title
			: string.Empty;

		/// <summary>Adds a menu and returns it, so a caller can fill it as it builds.</summary>
		public Menu AddMenu(string title)
		{
			Menu menu = new Menu(title);
			menus.Add(menu);
			return menu;
		}

		/// <summary>Closes whatever is open.</summary>
		public void Close() => openMenuIndex = -1;

		/// <summary>
		/// Draws the bar across the top of <paramref name="viewportBounds" />. Returns the
		/// height a caller should lay the rest of the editor below - the bar itself, or
		/// the bar plus the open drop-down, so an open menu is never covered by a window.
		/// </summary>
		public float Draw(ImmediateUi ui, Font? font, UiRect viewportBounds)
		{
			DrawnItemCount = 0;
			if (ui == null || !ui.IsFrameOpen || viewportBounds.Width <= 0.0f)
			{
				return 0.0f;
			}

			UiRect barBounds = new UiRect(viewportBounds.Left, viewportBounds.Top, viewportBounds.Width, BarHeight);
			ui.Rectangle(barBounds, EditorPalette.HeaderBackground);
			ui.Rectangle(
				new UiRect(barBounds.Left, barBounds.Bottom - ui.Theme.LineThickness, barBounds.Width, ui.Theme.LineThickness),
				EditorPalette.Border);

			float menuLeft = barBounds.Left + 4.0f;
			float widestMenuItem = 0.0f;

			for (int menuIndex = 0; menuIndex < menus.Count; ++menuIndex)
			{
				Menu menu = menus[menuIndex];
				float titleWidth = EditorDraw.MeasureText(font, menu.Title) + 20.0f;
				if (titleWidth < 46.0f)
				{
					titleWidth = 46.0f;
				}

				UiRect titleBounds = new UiRect(menuLeft, barBounds.Top + 2.0f, titleWidth, BarHeight - 4.0f);
				bool isOpen = menuIndex == openMenuIndex;

				// The TITLE is an ordinary button, so a press that lands on it and a release
				// that lands on it open the menu - the same rule every other control follows.
				int titleId = MenuIdBase + menuIndex;
				if (ui.ButtonControl(titleId, titleBounds))
				{
					openMenuIndex = isOpen ? -1 : menuIndex;
					isOpen = openMenuIndex == menuIndex;
				}

				// The editor's own surface goes over the control's: the design has one
				// flat strip, so what a person sees is the fill, not a button.
				Color titleFill = isOpen
					? EditorPalette.Selection
					: (ui.HotId == titleId ? EditorPalette.Hover : EditorPalette.HeaderBackground);
				ui.Rectangle(titleBounds, titleFill);
				EditorDraw.Text(ui, font, titleBounds, menu.Title, EditorPalette.Text);
				++DrawnItemCount;

				float itemWidth = MeasureWidestItem(font, menu);
				if (itemWidth > widestMenuItem)
				{
					widestMenuItem = itemWidth;
				}

				menuLeft += titleWidth + 2.0f;
			}

			DrawRightMarks(ui, font, barBounds, menuLeft);

			// THE DROP-DOWN is drawn LAST so it lies over whatever the rest of the frame
			// drew - a menu an editor window could cover would not be a menu.
			if (openMenuIndex < 0 || openMenuIndex >= menus.Count)
			{
				return BarHeight;
			}

			Menu openMenu = menus[openMenuIndex];
			float panelWidth = widestMenuItem + 24.0f;
			float panelHeight = (openMenu.Items.Count * MenuRowHeight) + 6.0f;

			// The drop-down hangs under the TITLE that opened it, which is what a person
			// expects; its left edge is found by walking the titles again.
			float panelLeft = barBounds.Left + 4.0f;
			for (int menuIndex = 0; menuIndex < openMenuIndex; ++menuIndex)
			{
				Menu earlierMenu = menus[menuIndex];
				float earlierWidth = EditorDraw.MeasureText(font, earlierMenu.Title) + 20.0f;
				if (earlierWidth < 46.0f)
				{
					earlierWidth = 46.0f;
				}
				panelLeft += earlierWidth + 2.0f;
			}

			UiRect panelBounds = new UiRect(panelLeft, barBounds.Bottom, panelWidth, panelHeight);
			ui.Rectangle(panelBounds, EditorPalette.PanelBackground);
			ui.Border(panelBounds, EditorPalette.Border, ui.Theme.LineThickness);

			float rowTop = panelBounds.Top + 3.0f;
			for (int itemIndex = 0; itemIndex < openMenu.Items.Count; ++itemIndex)
			{
				MenuItem item = openMenu.Items[itemIndex];
				UiRect rowBounds = new UiRect(panelBounds.Left + 3.0f, rowTop, panelBounds.Width - 6.0f, MenuRowHeight);

				if (item.Action == NoAction)
				{
					// A row with nothing to do is an EXPLANATION, not a control: it is drawn as
					// muted text so it reads as one instead of looking broken.
					EditorDraw.Text(ui, font, new UiRect(rowBounds.Left + 10.0f, rowBounds.Top, rowBounds.Width - 14.0f, rowBounds.Height),
						item.Label, EditorPalette.TextFaint);
					rowTop += MenuRowHeight;
					++DrawnItemCount;
					continue;
				}

				int itemId = MenuIdBase + 100 + (openMenuIndex * 20) + itemIndex;
				bool wasClicked = ui.ButtonControl(itemId, rowBounds, isEnabled: item.IsEnabled);

				// The row's own fill, drawn over the control's surface: hovered while the
				// pointer is on it, and nothing at all otherwise.
				if (ui.HotId == itemId && item.IsEnabled)
				{
					ui.Rectangle(rowBounds, EditorPalette.Selection);
				}
				else
				{
					ui.Rectangle(rowBounds, EditorPalette.PanelBackground);
				}

				if (item.IsChecked)
				{
					EditorDraw.SquareIcon(ui, rowBounds.Left + 3.0f, rowBounds.Top + ((rowBounds.Height - EditorPalette.IconSize) * 0.5f),
						EditorPalette.IconSize, EditorPalette.TextBright);
				}

				EditorDraw.Text(ui, font, new UiRect(rowBounds.Left + 10.0f, rowBounds.Top, rowBounds.Width - 14.0f, rowBounds.Height),
					item.Label, item.IsEnabled ? EditorPalette.Text : EditorPalette.TextFaint);

				if (wasClicked)
				{
					// A menu CLOSES behind the item it ran: leaving it open would ask the next
					// click to dismiss a menu the person already used.
					openMenuIndex = -1;
					item.Action.Invoke();
				}

				rowTop += MenuRowHeight;
				++DrawnItemCount;
			}

			return BarHeight + panelHeight;
		}

		/// <summary>
		/// What the right end of the bar shows: the design's three marks - the services,
		/// the cloud and the account - and, when it fits to the left of them, the readout
		/// of what the editor has open.
		///
		/// THE MARKS ARE NOT CONTROLS. The design draws them where a person would click
		/// them, and this editor has no service to sign in to; a mark that opened nothing
		/// would be decoration pretending to be a control, so it is drawn as exactly the
		/// decoration it is and the readout beside it is what a person can act on.
		/// </summary>
		private void DrawRightMarks(ImmediateUi ui, Font? font, UiRect barBounds, float menusRight)
		{
			float marksLeft = barBounds.Right - MarkInset - (MarkSize * 3.0f) - (MarkGap * 2.0f);
			if (marksLeft < menusRight + 12.0f)
			{
				// No room for the marks: the readout goes first, and the marks are what a
				// narrow target loses.
				marksLeft = barBounds.Right;
			}
			else
			{
				EditorIcon[] marks = { EditorIcon.Services, EditorIcon.Cloud, EditorIcon.Account };
				for (int markIndex = 0; markIndex < marks.Length; ++markIndex)
				{
					EditorDraw.Icon(
						ui,
						marks[markIndex],
						new UiRect(marksLeft + (markIndex * (MarkSize + MarkGap)), barBounds.Top + ((barBounds.Height - MarkSize) * 0.5f), MarkSize, MarkSize),
						EditorPalette.TextDim);
				}
			}

			if (string.IsNullOrEmpty(RightText))
			{
				return;
			}

			float textWidth = EditorDraw.MeasureText(font, RightText);
			float textLeft = marksLeft - textWidth - 12.0f;
			if (textLeft < menusRight + 12.0f)
			{
				return;
			}

			EditorDraw.Text(ui, font, new UiRect(textLeft, barBounds.Top + 2.0f, textWidth, barBounds.Height - 4.0f),
				RightText, EditorPalette.TextFaint);
		}

		// The design's marks: 13 pixels each, four apart, twelve from the right edge.
		private const float MarkSize = 13.0f;
		private const float MarkGap = 4.0f;
		private const float MarkInset = 10.0f;

		private const float MenuRowHeight = 20.0f;

		/// <summary>
		/// The action a row that is NOT a control carries: a separator or a line of
		/// explanation. Comparing against it is how this class tells the two apart, so an
		/// item always HAS an action and a caller cannot forget to give it one.
		/// </summary>
		internal static readonly Action NoAction = DoNothing;

		private static void DoNothing()
		{
		}

		private static float MeasureWidestItem(Font? font, Menu menu)
		{
			float widest = 60.0f;
			for (int itemIndex = 0; itemIndex < menu.Items.Count; ++itemIndex)
			{
				float width = EditorDraw.MeasureText(font, menu.Items[itemIndex].Label);
				if (width > widest)
				{
					widest = width;
				}
			}
			return widest;
		}
	}
}
