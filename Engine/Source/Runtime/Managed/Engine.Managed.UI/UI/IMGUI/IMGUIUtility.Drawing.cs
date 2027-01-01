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

		/// <summary>A filled solid-coloured triangle in pixel space.</summary>
		public void Triangle(Vector2 p0, Vector2 p1, Vector2 p2, Color color)
		{
			if (!CanDraw())
			{
				return;
			}

			drawList!.AddTriangle(p0, p1, p2, UiTheme.ToVector(color), solidTextureBindlessSlot, projection);
		}

		/// <summary>A filled convex polygon in pixel space.</summary>
		public void Polygon(ReadOnlySpan<Vector2> points, Color color)
		{
			if (!CanDraw())
			{
				return;
			}

			drawList!.AddPolygon(points, UiTheme.ToVector(color), solidTextureBindlessSlot, projection);
		}

		/// <summary>A line segment with explicit thickness in pixel space.</summary>
		public void Line(Vector2 start, Vector2 end, float thickness, Color color)
		{
			if (!CanDraw() || thickness <= 0.0f)
			{
				return;
			}

			Vector2 vDelta = end - start;
			float fLength = vDelta.Length();
			if (fLength <= 0.001f)
			{
				return;
			}

			Vector2 vNormal = new Vector2(-vDelta.Y, vDelta.X) * (thickness * 0.5f / fLength);
			ReadOnlySpan<Vector2> vCorners = stackalloc Vector2[]
			{
				start - vNormal,
				end - vNormal,
				end + vNormal,
				start + vNormal,
			};
			drawList!.AddPolygon(vCorners, UiTheme.ToVector(color), solidTextureBindlessSlot, projection);
		}

		/// <summary>A filled disc approximated with <paramref name="segments"/> edges.</summary>
		public void Circle(Vector2 center, float radius, Color color, int segments = 12)
		{
			if (!CanDraw() || radius <= 0.0f)
			{
				return;
			}

			int iCount = Math.Clamp(segments, 6, 24);
			Span<Vector2> vPoints = stackalloc Vector2[iCount];
			float fStep = (MathF.PI * 2.0f) / iCount;
			for (int iIndex = 0; iIndex < iCount; ++iIndex)
			{
				float fAngle = iIndex * fStep;
				vPoints[iIndex] = center + new Vector2(MathF.Cos(fAngle) * radius, MathF.Sin(fAngle) * radius);
			}
			drawList!.AddPolygon(vPoints, UiTheme.ToVector(color), solidTextureBindlessSlot, projection);
		}

		/// <summary>A crisp ring outline built from <paramref name="segments"/> trapezoidal quads.</summary>
		public void Ring(Vector2 center, float outerRadius, float innerRadius, Color color, int segments = 12)
		{
			if (!CanDraw() || outerRadius <= innerRadius || innerRadius <= 0.0f)
			{
				return;
			}

			int iCount = Math.Clamp(segments, 6, 24);
			float fStep = (MathF.PI * 2.0f) / iCount;
			Vector4 vColor = UiTheme.ToVector(color);
			Span<Vector2> vQuad = stackalloc Vector2[4];
			for (int iIndex = 0; iIndex < iCount; ++iIndex)
			{
				float fA0 = iIndex * fStep;
				float fA1 = (iIndex + 1) * fStep;
				Vector2 vDir0 = new Vector2(MathF.Cos(fA0), MathF.Sin(fA0));
				Vector2 vDir1 = new Vector2(MathF.Cos(fA1), MathF.Sin(fA1));
				vQuad[0] = center + (vDir0 * outerRadius);
				vQuad[1] = center + (vDir1 * outerRadius);
				vQuad[2] = center + (vDir1 * innerRadius);
				vQuad[3] = center + (vDir0 * innerRadius);
				drawList!.AddPolygon(vQuad, vColor, solidTextureBindlessSlot, projection);
			}
		}

		/// <summary>A crisp vector checkmark centred inside <paramref name="bounds"/>.</summary>
		public void Checkmark(UiRect bounds, Color color, float thickness = 1.6f)
		{
			if (!CanDraw() || bounds.Width <= 2.0f || bounds.Height <= 2.0f)
			{
				return;
			}

			Vector2 vStart = new Vector2(bounds.Left + bounds.Width * 0.14f, bounds.Top + bounds.Height * 0.52f);
			Vector2 vMid = new Vector2(bounds.Left + bounds.Width * 0.42f, bounds.Top + bounds.Height * 0.80f);
			Vector2 vEnd = new Vector2(bounds.Left + bounds.Width * 0.88f, bounds.Top + bounds.Height * 0.22f);
			Line(vStart, vMid, thickness, color);
			Line(vMid - new Vector2(thickness * 0.25f, 0.0f), vEnd, thickness, color);
		}

		/// <summary>A crisp diagonal cross inside <paramref name="bounds"/>.</summary>
		public void Cross(UiRect bounds, float thickness, Color color)
		{
			if (!CanDraw() || bounds.Width <= 2.0f || bounds.Height <= 2.0f)
			{
				return;
			}

			Line(new Vector2(bounds.Left, bounds.Top), new Vector2(bounds.Right, bounds.Bottom), thickness, color);
			Line(new Vector2(bounds.Right, bounds.Top), new Vector2(bounds.Left, bounds.Bottom), thickness, color);
		}

		/// <summary>A vector disclosure triangle pointing down or right.</summary>
		public void Chevron(UiRect bounds, bool pointDown, Color color)
		{
			if (!CanDraw() || bounds.Width <= 2.0f || bounds.Height <= 2.0f)
			{
				return;
			}

			Vector2 vCenter = bounds.Center;
			float fHalf = MathF.Min(bounds.Width, bounds.Height) * 0.34f;
			if (pointDown)
			{
				Triangle(
					new Vector2(vCenter.X - fHalf, vCenter.Y - fHalf * 0.55f),
					new Vector2(vCenter.X + fHalf, vCenter.Y - fHalf * 0.55f),
					new Vector2(vCenter.X, vCenter.Y + fHalf * 0.75f),
					color);
				return;
			}

			Triangle(
				new Vector2(vCenter.X - fHalf * 0.55f, vCenter.Y - fHalf),
				new Vector2(vCenter.X + fHalf * 0.75f, vCenter.Y),
				new Vector2(vCenter.X - fHalf * 0.55f, vCenter.Y + fHalf),
				color);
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
