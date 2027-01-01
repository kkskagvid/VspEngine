using System;
using System.Collections.Generic;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// ONE ROW of a menu: what it says and what it does.
	///
	/// A row with NO action is a SEPARATOR or a line of explanation rather than a
	/// control, which is what makes it a different thing from a disabled item: it is
	/// drawn as muted text and no press ever reaches it.
	/// </summary>
	public sealed class MenuItem
	{
		public MenuItem(string label, Action? action)
		{
			Label = label ?? string.Empty;
			Action = action;
		}

		/// <summary>What the row says.</summary>
		public string Label { get; }

		/// <summary>What it does; null makes the row a separator.</summary>
		public Action? Action { get; }

		/// <summary>False draws it as unavailable and no press reaches it.</summary>
		public bool IsEnabled { get; set; } = true;

		/// <summary>True draws a tick: a mode the row is currently in.</summary>
		public bool IsChecked { get; set; }
	}

	/// <summary>ONE MENU of a bar: its title and the rows it opens onto.</summary>
	public sealed class Menu
	{
		public Menu(string title)
		{
			Title = title ?? string.Empty;
		}

		/// <summary>What the bar shows.</summary>
		public string Title { get; }

		/// <summary>The rows, in the order they drop down.</summary>
		public List<MenuItem> Items { get; } = new List<MenuItem>();
	}

	/// <summary>
	/// THE MENU BAR: the titles across the top and the OPEN menu's rows below them.
	///
	/// IT OWNS ONE THING: which menu is open (<see cref="OpenMenuIndex"/>), because
	/// that is the one piece of an editor's chrome that has to survive the pointer
	/// leaving the title it opened. Everything a row DOES belongs to the caller - a
	/// row hands its work to its own <see cref="MenuItem.Action"/> - so the bar never
	/// reaches into the project, the scene or the play state.
	///
	/// The open menu is drawn LAST, so it lies over whatever the rest of the frame
	/// drew: a menu an editor window could cover would not be a menu.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>Height of a menu bar's titles when the caller names none.</summary>
		public float MenuBarHeight { get; set; } = 22.0f;

		/// <summary>Height of one menu row when the caller names none.</summary>
		public float MenuRowHeight { get; set; } = 20.0f;

		/// <summary>Smallest width a menu title takes, so a one-letter menu is still clickable.</summary>
		public float MenuTitleMinimumWidth { get; set; } = 46.0f;

		/// <summary>Which menu of the bar is open; -1 while none is.</summary>
		public int OpenMenuIndex { get; private set; } = -1;

		/// <summary>Rows the bar drew on the last frame, an open menu included.</summary>
		public int DrawnMenuItemCount { get; private set; }

		/// <summary>Closes whatever menu is open.</summary>
		public void CloseMenu() => OpenMenuIndex = -1;

		/// <summary>
		/// Draws the bar and, when one is open, its menu. Returns the height the
		/// caller should lay the rest of the frame below - the bar itself, or the bar
		/// plus the open menu, so an open menu is never covered by what follows.
		/// </summary>
		public float MenuBarControl(int idBase, UiRect bounds, IReadOnlyList<Menu> menus, Font? font = null)
		{
			DrawnMenuItemCount = 0;
			if (menus == null || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				OpenMenuIndex = -1;
				return 0.0f;
			}

			float barHeight = MathF.Min(MenuBarHeight, bounds.Height);
			UiRect barBounds = new UiRect(bounds.Left, bounds.Top, bounds.Width, barHeight);
			Rectangle(barBounds, theme.PanelColor);

			float titleLeft = barBounds.Left + 4.0f;
			float widestMenuItem = 0.0f;
			float[] titleWidths = new float[menus.Count];

			for (int menuIndex = 0; menuIndex < menus.Count; ++menuIndex)
			{
				Menu menu = menus[menuIndex];
				float titleWidth = MathF.Max(MenuTitleMinimumWidth, MeasureTextWidth(font, menu.Title) + 20.0f);
				titleWidths[menuIndex] = titleWidth;

				UiRect titleBounds = new UiRect(titleLeft, barBounds.Top + 2.0f, titleWidth, MathF.Max(0.0f, barHeight - 4.0f));
				int titleId = idBase + menuIndex;
				bool isOpen = menuIndex == OpenMenuIndex;
				if (ButtonControl(titleId, titleBounds, isEnabled: true))
				{
					OpenMenuIndex = isOpen ? -1 : menuIndex;
					isOpen = OpenMenuIndex == menuIndex;
				}

				// The bar's own fill goes over the button's surface: a menu bar is a
				// flat strip, so what a person sees is the title, not a button.
				UiRect pillBounds = new UiRect(titleBounds.Left, titleBounds.Top + 1.0f, titleBounds.Width, MathF.Max(0.0f, titleBounds.Height - 2.0f));
				Rectangle(titleBounds, theme.PanelColor);
				if (isOpen || HotId == titleId)
				{
					Rectangle(pillBounds, isOpen ? theme.AccentMutedColor : theme.SurfaceHoverColor);
					if (isOpen)
					{
						Border(pillBounds, theme.AccentColor, theme.LineThickness);
					}
				}
				if (font != null && font.IsValid)
				{
					LabelCentered(font, menu.Title, titleBounds, isOpen ? theme.TextOnAccentColor : theme.TextColor);
				}

				++DrawnMenuItemCount;
				widestMenuItem = MathF.Max(widestMenuItem, MeasureWidestMenuItem(font, menu));
				titleLeft += titleWidth + 2.0f;
			}

			Rectangle(
				new UiRect(barBounds.Left, barBounds.Bottom - theme.LineThickness, barBounds.Width, theme.LineThickness),
				theme.BorderColor);

			if (OpenMenuIndex < 0 || OpenMenuIndex >= menus.Count)
			{
				return barHeight;
			}

			Menu openMenu = menus[OpenMenuIndex];
			float panelWidth = MathF.Min(widestMenuItem + 28.0f, MathF.Max(60.0f, barBounds.Width));
			float panelHeight = (openMenu.Items.Count * MenuRowHeight) + 6.0f;
			float panelLeft = barBounds.Left + 4.0f;
			for (int menuIndex = 0; menuIndex < OpenMenuIndex; ++menuIndex)
			{
				panelLeft += titleWidths[menuIndex] + 2.0f;
			}
			if (panelLeft + panelWidth > barBounds.Right)
			{
				panelLeft = MathF.Max(barBounds.Left, barBounds.Right - panelWidth);
			}

			UiRect panelBounds = new UiRect(panelLeft, barBounds.Bottom, panelWidth, panelHeight);
			Rectangle(new UiRect(panelBounds.Left + 3.0f, panelBounds.Top + 3.0f, panelBounds.Width, panelBounds.Height), theme.ShadowColor);
			Rectangle(panelBounds, theme.PanelColor);
			Border(panelBounds, theme.BorderColor, theme.LineThickness);

			float rowTop = panelBounds.Top + 3.0f;
			for (int itemIndex = 0; itemIndex < openMenu.Items.Count; ++itemIndex)
			{
				UiRect rowBounds = new UiRect(panelBounds.Left + 3.0f, rowTop, MathF.Max(0.0f, panelBounds.Width - 6.0f), MenuRowHeight);
				int rowId = idBase + 100 + (OpenMenuIndex * 20) + itemIndex;
				if (MenuItemControl(rowId, rowBounds, openMenu.Items[itemIndex], font))
				{
					// A menu CLOSES behind the row it ran: leaving it open would ask the
					// next click to dismiss a menu the person already used.
					OpenMenuIndex = -1;
				}

				++DrawnMenuItemCount;
				rowTop += MenuRowHeight;
			}

			return barHeight + panelHeight;
		}

		/// <summary>
		/// ONE row of an open menu: a separator, a disabled row or a control. Returns
		/// true on the frame the row was CLICKED, and runs nothing itself - what a row
		/// does is its own action, which the CALLER invokes so the bar stays free of
		/// the editor's state.
		/// </summary>
		public bool MenuItemControl(int id, UiRect bounds, MenuItem item, Font? font = null)
		{
			if (item == null || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return false;
			}

			// A ROW WITH NOTHING TO DO IS AN EXPLANATION, not a control: it is drawn as
			// muted text so it reads as one instead of looking broken.
			if (item.Action == null)
			{
				Rectangle(bounds, theme.PanelColor);
				if (string.IsNullOrWhiteSpace(item.Label) || item.Label == "-")
				{
					Rectangle(new UiRect(bounds.Left + 6.0f, bounds.Center.Y, MathF.Max(0.0f, bounds.Width - 12.0f), theme.LineThickness), theme.DividerColor);
				}
				else if (font != null && font.IsValid)
				{
					Label(font, Ellipsize(font, item.Label, MathF.Max(0.0f, bounds.Width - (theme.ControlPaddingX * 2.0f))),
						new System.Numerics.Vector2(bounds.Left + theme.ControlPaddingX, bounds.Top + MathF.Max(0.0f, (bounds.Height - font.LineHeight) * 0.5f)),
						theme.TextDisabledColor);
				}
				return false;
			}

			bool isHovered = UpdateInteraction(id, bounds, item.IsEnabled, out bool isPressed);
			bool wasClicked = CompleteClick(id, isHovered, isPressed);

			bool bHighlighted = isHovered && item.IsEnabled;
			Rectangle(bounds, bHighlighted ? theme.AccentMutedColor : theme.PanelColor);
			if (item.IsChecked)
			{
				Checkmark(new UiRect(bounds.Left + 5.0f, bounds.Center.Y - 4.5f, 9.0f, 9.0f), theme.AccentColor, 1.7f);
			}

			if (font != null && font.IsValid)
			{
				Label(font, Ellipsize(font, item.Label, MathF.Max(0.0f, bounds.Width - (theme.ControlPaddingX * 2.0f) - 10.0f)),
					new System.Numerics.Vector2(bounds.Left + theme.ControlPaddingX + 10.0f, bounds.Top + MathF.Max(0.0f, (bounds.Height - font.LineHeight) * 0.5f)),
					item.IsEnabled ? (bHighlighted ? theme.TextOnAccentColor : theme.TextColor) : theme.TextDisabledColor);
			}

			if (wasClicked && item.IsEnabled)
			{
				item.Action.Invoke();
			}
			return wasClicked;
		}

		/// <summary>The width an open menu needs: its widest row, or a readable minimum.</summary>
		private static float MeasureWidestMenuItem(Font? font, Menu menu)
		{
			float widest = ConfiguredMenuMinimumWidth;
			for (int itemIndex = 0; itemIndex < menu.Items.Count; ++itemIndex)
			{
				widest = MathF.Max(widest, MeasureTextWidth(font, menu.Items[itemIndex].Label));
			}
			return widest;
		}
	}
}
