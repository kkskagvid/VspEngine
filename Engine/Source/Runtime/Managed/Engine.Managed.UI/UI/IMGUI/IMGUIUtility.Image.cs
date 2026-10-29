using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE IMAGE: a picture (or a flat rectangle) inside a rectangle, optionally
	/// framed and optionally clickable.
	///
	/// It comes in the two currencies the interface already uses: a
	/// <see cref="Texture2D"/> a caller loaded, and a BINDLESS SLOT - which is what
	/// a render target is, because an offscreen picture is not a Texture2D and never
	/// will be. The slot overload is the one the editor's viewports use.
	///
	/// A missing texture, a negative slot and an empty rectangle all draw nothing
	/// rather than undefined pixels, and with <c>id</c> left at
	/// <see cref="IMGUIUtility.InvalidId"/> the image is read-only.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>True on the frame this image was clicked (false when it has no id).</summary>
		public bool ImageControl(
			int id,
			UiRect bounds,
			Texture2D? texture,
			Color tint,
			bool isEnabled = true,
			bool showBorder = false)
		{
			if (texture == null)
			{
				return InvalidId != id && IsClicked(id, bounds, isEnabled);
			}

			return ImageControl(id, bounds, texture.BindlessSlot, tint, isEnabled, showBorder);
		}

		/// <summary>True on the frame this image was clicked (false when it has no id).</summary>
		public bool ImageControl(
			int id,
			UiRect bounds,
			int slotIndex,
			Color tint,
			bool isEnabled = true,
			bool showBorder = false)
		{
			bool wasClicked = id != InvalidId && IsClicked(id, bounds, isEnabled);

			if (slotIndex >= 0)
			{
				Image(bounds, slotIndex, isEnabled ? tint : theme.SurfaceDisabledColor);
			}
			else if (bounds.Width > 0.0f && bounds.Height > 0.0f)
			{
				// No picture: the frame is drawn as an empty surface, so a viewport
				// that has nothing to show is visibly empty rather than invisible.
				Rectangle(bounds, theme.SurfacePressedColor);
			}

			if (showBorder)
			{
				Border(bounds, theme.BorderColor, theme.LineThickness);
			}

			return wasClicked;
		}
	}
}
