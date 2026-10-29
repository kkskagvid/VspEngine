using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE IMAGE BUTTON: a button whose surface IS a picture - a texture, or the
	/// bindless slot of a render target - with the same click rule every other button
	/// follows (a press that began inside and a release that lands inside it).
	///
	/// The tint is what makes the STATES readable on a picture: a picture cannot be
	/// dimmed the way a flat colour can be, so the hover and the press are drawn as
	/// a translucent wash over it, and the frame is drawn like any other control's.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>True on the frame this image button was clicked.</summary>
		public bool ImageButtonControl(int id, UiRect bounds, Texture2D? texture, Color tint, bool isEnabled = true)
		{
			if (texture == null)
			{
				Debug.LogError("IMGUIUtility: an image button was given no texture, so it draws as an empty surface.");
				return ImageButtonControl(id, bounds, -1, tint, isEnabled);
			}

			return ImageButtonControl(id, bounds, texture.BindlessSlot, tint, isEnabled);
		}

		/// <summary>True on the frame this image button was clicked; a negative slot draws an empty surface.</summary>
		public bool ImageButtonControl(int id, UiRect bounds, int bindlessSlot, Color tint, bool isEnabled = true)
		{
			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);
			bool wasClicked = CompleteClick(id, isHovered, isPressed);

			// The surface first, so a picture with an alpha channel is composed over the
			// control's own colour instead of over whatever was drawn before it.
			Rectangle(bounds, ResolveSurfaceColor(isEnabled, isHovered, isPressed));
			if (bindlessSlot >= 0)
			{
				Image(bounds, bindlessSlot, tint);
			}

			if (!isEnabled)
			{
				Rectangle(bounds, new Color(0.0f, 0.0f, 0.0f, 0.45f));
			}
			else if (isPressed)
			{
				Rectangle(bounds, new Color(0.0f, 0.0f, 0.0f, 0.25f));
			}
			else if (isHovered)
			{
				Rectangle(bounds, new Color(1.0f, 1.0f, 1.0f, 0.10f));
			}

			Border(bounds, isPressed ? theme.AccentColor : theme.BorderColor, theme.LineThickness);
			return wasClicked;
		}
	}
}
