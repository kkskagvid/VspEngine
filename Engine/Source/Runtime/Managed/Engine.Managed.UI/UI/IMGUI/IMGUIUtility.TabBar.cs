using System;
using System.Collections.Generic;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE TAB BAR: a strip of titles with one of them in front.
	///
	/// Which tab is in front is the CALLER's index, and the return value is the tab
	/// that was CLICKED this frame (-1 when none was) - so the caller decides what
	/// switching tabs means and this control keeps nothing beyond a small animation
	/// of its own. That is the same split the editor's panel tabs use.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>Height of a tab when the caller gives the bar less room than this.</summary>
		public float TabMinimumWidth { get; set; } = 48.0f;

		/// <summary>
		/// Draws the tabs across the strip and returns the tab that was clicked, or -1.
		/// The active tab is filled and carries an accent rule along its bottom edge,
		/// which is what says which one is in front without a second indicator.
		/// </summary>
		public int TabBarControl(int idBase, UiRect bounds, IReadOnlyList<string> titles, int activeIndex, Font? font = null)
		{
			if (titles == null || titles.Count == 0 || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return -1;
			}

			Rectangle(bounds, theme.PanelColor);
			Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - theme.LineThickness, bounds.Width, theme.LineThickness),
				theme.BorderColor);

			float tabWidth = MathF.Max(TabMinimumWidth, bounds.Width / titles.Count);
			int clickedIndex = -1;

			for (int tabIndex = 0; tabIndex < titles.Count; ++tabIndex)
			{
				float tabLeft = bounds.Left + (tabIndex * tabWidth);
				UiRect tabBounds = new UiRect(tabLeft, bounds.Top, MathF.Min(tabWidth, bounds.Right - tabLeft), bounds.Height);
				int tabId = idBase + tabIndex;
				bool wasClicked = ButtonControl(tabId, tabBounds, isEnabled: true);
				bool isActive = tabIndex == activeIndex;

				// The tab's own fill goes over the button's surface: the strip is flat,
				// and being in front is said by the accent rule rather than by a bevel.
				Rectangle(tabBounds, isActive
					? theme.SurfaceHoverColor
					: (HotId == tabId ? theme.SurfaceHoverColor : theme.PanelColor));
				if (isActive)
				{
					Rectangle(
						new UiRect(tabBounds.Left, tabBounds.Bottom - (theme.LineThickness * 2.0f), tabBounds.Width, theme.LineThickness * 2.0f),
						theme.AccentColor);
				}

				if (font != null && font.IsValid)
				{
					LabelCentered(font, Ellipsize(font, titles[tabIndex], MathF.Max(0.0f, tabBounds.Width - 8.0f)), tabBounds,
						isActive ? theme.TextColor : theme.TextMutedColor);
				}

				if (wasClicked)
				{
					clickedIndex = tabIndex;
				}
			}

			Border(bounds, theme.BorderColor, theme.LineThickness);
			return clickedIndex;
		}
	}
}
