using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE SHAPE PRIMITIVES of immediate mode: the quads a frame is made of.
	///
	/// They append to the frame's <see cref="UiDrawList"/> and do nothing else -
	/// no hit testing, no state, no widget identity. Every one of them is a no-op
	/// outside a frame or when the frame cannot draw (no list, no solid-colour
	/// texture), which is what keeps a call in the wrong place from being an
	/// exception.
	///
	/// A PRIMITIVE IS NOT A CONTROL. <see cref="Rectangle"/>, <see cref="Border"/>
	/// and <see cref="Label(Font?, string, Vector2, Color)"/> draw at a position the
	/// caller chose and remember nothing; the CONTROLS - one class per control in
	/// this directory - are the ones that take an id, hit-test, and react.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>A flat-coloured rectangle: a panel, a bar, a fill.</summary>
		public void Rectangle(UiRect rect, Color color)
		{
			if (!CanDraw() || rect.Width <= 0.0f || rect.Height <= 0.0f)
			{
				return;
			}

			drawList!.AddRectangle(rect, UiTheme.ToVector(color), solidTextureBindlessSlot, projection);
		}

		/// <summary>A hairline inside a rectangle, as four thin quads.</summary>
		public void Border(UiRect rect, Color color, float thickness)
		{
			if (!CanDraw() || thickness <= 0.0f || rect.Width <= 0.0f || rect.Height <= 0.0f)
			{
				return;
			}

			Vector4 colorVector = UiTheme.ToVector(color);
			drawList!.AddRectangle(new UiRect(rect.Left, rect.Top, rect.Width, thickness), colorVector, solidTextureBindlessSlot, projection);
			drawList.AddRectangle(new UiRect(rect.Left, rect.Bottom - thickness, rect.Width, thickness), colorVector, solidTextureBindlessSlot, projection);
			drawList.AddRectangle(new UiRect(rect.Left, rect.Top, thickness, rect.Height), colorVector, solidTextureBindlessSlot, projection);
			drawList.AddRectangle(new UiRect(rect.Right - thickness, rect.Top, thickness, rect.Height), colorVector, solidTextureBindlessSlot, projection);
		}

		/// <summary>
		/// A run of text at a position the caller chose. The font is an ARGUMENT
		/// because immediate mode has no canvas to resolve one from; a caller that
		/// has none draws no text. This is the PRIMITIVE - the positioned run; the
		/// LABEL control is <see cref="IMGUIUtilityLabel"/>.
		/// </summary>
		public void Label(Font? font, string text, Vector2 position, Color color)
		{
			if (!CanDraw() || font == null || !font.IsValid || string.IsNullOrEmpty(text))
			{
				return;
			}

			int atlasBindlessSlot = font.AtlasBindlessSlot;
			if (atlasBindlessSlot < 0)
			{
				return;
			}

			ReadOnlySpan<float> glyphQuads = font.Layout(text);
			if (glyphQuads.IsEmpty)
			{
				return;
			}

			// The layout measures from the first BASELINE, so the ascent is what
			// turns the given top-left corner into the origin it expects.
			drawList!.AddGlyphs(
				glyphQuads,
				new Vector2(position.X, position.Y + font.Ascent),
				UiTheme.ToVector(color),
				atlasBindlessSlot,
				projection);
		}

		/// <summary>
		/// One line of text centred on the given point - what a button's label and a
		/// list row want. The measurement comes from the face's own advance widths,
		/// so the text is centred on the glyphs rather than on the character count.
		/// </summary>
		public void LabelCentered(Font? font, string text, UiRect bounds, Color color)
		{
			if (!CanDraw() || font == null || !font.IsValid || string.IsNullOrEmpty(text) || bounds.Width <= 0.0f)
			{
				return;
			}

			float textWidth = MeasureTextWidth(font, text);
			float left = bounds.Left + MathF.Max(0.0f, (bounds.Width - textWidth) * 0.5f);
			float top = bounds.Top + MathF.Max(0.0f, (bounds.Height - font.LineHeight) * 0.5f);
			Label(font, text, new Vector2(left, top), color);
		}

		/// <summary>A texture, drawn as it is inside the rectangle.</summary>
		public void Image(UiRect rect, Texture2D? texture, Color tint)
		{
			if (texture == null)
			{
				return;
			}
			Image(rect, texture.BindlessSlot, tint);
		}

		/// <summary>
		/// An image drawn FROM ITS BINDLESS SLOT: what a render target is.
		///
		/// A slot is the currency the whole interface already uses - the solid
		/// texture and a font atlas are slots too - and it is what lets an interface
		/// draw a picture the frame rendered into an offscreen target, which is not
		/// a <see cref="Texture2D"/> and never will be.
		/// </summary>
		public void Image(UiRect rect, int bindlessSlot, Color tint)
		{
			if (!CanDraw() || bindlessSlot < 0 || rect.Width <= 0.0f || rect.Height <= 0.0f)
			{
				return;
			}

			Vector4 color = UiTheme.ToVector(tint);
			drawList!.AddQuad(
				rect.Min, rect.Max,
				Vector2.Zero, Vector2.One,
				color, color, color, color,
				bindlessSlot,
				projection);
		}
	}
}
