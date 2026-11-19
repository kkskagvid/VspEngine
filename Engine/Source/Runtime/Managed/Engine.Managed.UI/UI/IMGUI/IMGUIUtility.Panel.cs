using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE PANEL: a container - a background, an optional title bar and an optional
	/// hairline border - that hands back the rectangle its CONTENT goes in.
	///
	/// It is the immediate-mode counterpart of the retained-mode Panel, and it is
	/// deliberately HALF of it: a panel here OWNS NOTHING and DRAGS NOTHING. Moving,
	/// resizing and docking are the EDITOR WINDOW's business
	/// (<c>VspEditor.EditorWindow</c>), which carries the state a panel cannot have -
	/// a rectangle that survives the frame, a drag grab point and a z-order. Keeping
	/// the container's LOOK here and its LIFETIME there is what stops two paradigms
	/// from both owning a window's position.
	///
	/// The return value is the content rectangle: below the title bar when there is
	/// one, inset by the theme's panel padding.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>The rectangle the panel's content goes in.</summary>
		public UiRect PanelControl(
			UiRect bounds,
			string title = "",
			Font? font = null,
			float titleHeight = 0.0f,
			Color? backgroundFill = null,
			Color? titleFill = null,
			bool showBorder = true,
			float padding = -1.0f)
		{
			float contentPadding = padding >= 0.0f ? padding : theme.PanelPadding;
			if (bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return new UiRect(bounds.Left, bounds.Top, 0.0f, 0.0f);
			}

			Rectangle(bounds, backgroundFill ?? theme.PanelColor);

			float usedTitleHeight = string.IsNullOrEmpty(title) ? 0.0f
				: (titleHeight > 0.0f ? titleHeight : ConfiguredPanelTitleHeight);
			if (usedTitleHeight > 0.0f)
			{
				UiRect titleBounds = new UiRect(bounds.Left, bounds.Top, bounds.Width, usedTitleHeight);
				Rectangle(titleBounds, titleFill ?? theme.SurfaceColor);
				Rectangle(
					new UiRect(titleBounds.Left, titleBounds.Bottom - theme.LineThickness, titleBounds.Width, theme.LineThickness),
					theme.BorderColor);

				if (font != null && font.IsValid)
				{
					LabelCentered(font, title, titleBounds, theme.TextColor);
				}
			}

			if (showBorder)
			{
				Border(bounds, theme.BorderColor, theme.LineThickness);
			}

			float contentTop = bounds.Top + usedTitleHeight + contentPadding;
			return new UiRect(
				bounds.Left + contentPadding,
				contentTop,
				MathF.Max(0.0f, bounds.Width - (contentPadding * 2.0f)),
				MathF.Max(0.0f, bounds.Bottom - contentPadding - contentTop));
		}
	}
}
