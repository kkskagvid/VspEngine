using System.Numerics;
using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// A filled rectangle: the flat style's only shape.
	///
	/// An image with no texture is a solid panel or bar, which is what most of a
	/// minimal interface is made of. Given a <see cref="Texture"/> it samples
	/// that texture's coverage and multiplies it by <see cref="Color"/>, which is
	/// how an icon or a glyph atlas becomes a widget.
	///
	/// <see cref="BorderColor"/> with a non-zero alpha draws a hairline inside
	/// the rectangle - one more quad, no shader work.
	/// </summary>
	public class Image : UiElement
	{
		// THE DEFAULT COLOURS ARE CONFIGURATION (Resource/ui.yaml, "widgets"): a tint
		// that multiplies a texture, and a border whose alpha 0 means "draw none".
		// A layout or a caller that assigns its own colour still wins.
		private static readonly Color DefaultColor =
			EngineConfiguration.GetColor(EngineConfiguration.UiFileName, "widgets.defaultImageColor");

		internal static readonly Color DefaultBorderColor =
			EngineConfiguration.GetColor(EngineConfiguration.UiFileName, "widgets.defaultImageBorderColor");

		public Image()
		{
			Name = "Image";
			Color = DefaultColor;
			BorderColor = DefaultBorderColor;
		}

		/// <summary>Tint multiplied into the texture (or the fill colour).</summary>
		public Color Color { get; set; }

		/// <summary>Hairline drawn inside the rectangle; alpha 0 draws none.</summary>
		public Color BorderColor { get; set; }

		/// <summary>Thickness of the hairline in pixels.</summary>
		public float BorderThickness { get; set; } = 1.0f;

		/// <summary>Texture to sample, or null for a solid fill.</summary>
		public Texture2D? Texture { get; set; }

		/// <summary>Region of the texture to sample, in normalized coordinates.</summary>
		public Vector2 UvMin { get; set; } = Vector2.Zero;

		public Vector2 UvMax { get; set; } = Vector2.One;

		/// <summary>
		/// Fits the sampled image INSIDE the element at the texture's own
		/// proportions instead of stretching it to the element's rectangle. Used by
		/// <see cref="ShowRawTexture"/>; a caller that wants the image filled to the
		/// edges leaves it false.
		/// </summary>
		public bool PreserveAspectRatio { get; set; }

		/// <summary>
		/// Shows a texture AS IT IS: no tint, the whole UV range, and - unless
		/// <paramref name="preserveAspectRatio"/> is false - the image fitted inside
		/// the element rather than distorted to its shape.
		///
		/// This is what an inspector or a preview wants: the picture the texture
		/// holds, centred in whatever rectangle the layout gave the element, with the
		/// element's own frame (and its <see cref="BorderColor"/>) untouched. The
		/// layout therefore never has to know the texture's size.
		/// </summary>
		public void ShowRawTexture(Texture2D texture, bool preserveAspectRatio = true)
		{
			Texture = texture;
			Color = DefaultColor;
			UvMin = Vector2.Zero;
			UvMax = Vector2.One;
			PreserveAspectRatio = preserveAspectRatio;
		}

		protected override void OnDraw(UiDrawList drawList, UiTheme theme, Matrix4x4 projection)
		{
			if (WidthOrHeightIsEmpty())
			{
				return;
			}

			int textureBindlessSlot = Texture?.BindlessSlot ?? OwningCanvas?.SolidTextureBindlessSlot ?? -1;
			if (textureBindlessSlot < 0)
			{
				// No texture to sample and no solid-colour texture either: there
				// is nothing a draw could read, so the element stays invisible
				// rather than drawing undefined pixels.
				return;
			}

			// The image may be letterboxed inside the element; the hairline below
			// still follows the element's own frame, which is what the layout asked
			// for and what the border describes.
			UiRect drawBounds = ResolveDrawBounds();

			Vector4 color = UiTheme.ToVector(Color);
			drawList.AddQuad(
				drawBounds.Min, drawBounds.Max,
				UvMin, UvMax,
				color, color, color, color,
				textureBindlessSlot, projection);

			if (BorderColor.A > 0.0f && BorderThickness > 0.0f)
			{
				Vector4 borderColor = UiTheme.ToVector(BorderColor);
				int solidSlot = OwningCanvas?.SolidTextureBindlessSlot ?? -1;
				if (solidSlot < 0)
				{
					return;
				}

				float thickness = BorderThickness;
				UiRect bounds = AbsoluteBounds;

				// Four hairlines: top, bottom, left, right.
				drawList.AddRectangle(new UiRect(bounds.Left, bounds.Top, bounds.Width, thickness), borderColor, solidSlot, projection);
				drawList.AddRectangle(new UiRect(bounds.Left, bounds.Bottom - thickness, bounds.Width, thickness), borderColor, solidSlot, projection);
				drawList.AddRectangle(new UiRect(bounds.Left, bounds.Top + thickness, thickness, bounds.Height - (thickness * 2.0f)), borderColor, solidSlot, projection);
				drawList.AddRectangle(new UiRect(bounds.Right - thickness, bounds.Top + thickness, thickness, bounds.Height - (thickness * 2.0f)), borderColor, solidSlot, projection);
			}
		}

		/// <summary>
		/// Where the image is actually drawn. It is the element's whole rectangle
		/// unless the texture's proportions are being preserved, in which case it is
		/// the largest rectangle of the texture's shape that fits inside it -
		/// centred, never cropped and never stretched.
		/// </summary>
		private UiRect ResolveDrawBounds()
		{
			Texture2D? texture = Texture;
			if (!PreserveAspectRatio || texture == null || texture.Width == 0 || texture.Height == 0)
			{
				return AbsoluteBounds;
			}

			float sourceAspect = (float)texture.Width / texture.Height;
			if (AbsoluteBounds.Height <= 0.0f)
			{
				return AbsoluteBounds;
			}

			float boundsAspect = AbsoluteBounds.Width / AbsoluteBounds.Height;
			float width = AbsoluteBounds.Width;
			float height = AbsoluteBounds.Height;

			// Fit, not fill: the whole image is always inside the element, so a
			// texture wider than the element is limited by width and a taller one by
			// height.
			if (boundsAspect > sourceAspect)
			{
				width = height * sourceAspect;
			}
			else
			{
				height = width / sourceAspect;
			}

			return new UiRect(
				AbsoluteBounds.Left + ((AbsoluteBounds.Width - width) * 0.5f),
				AbsoluteBounds.Top + ((AbsoluteBounds.Height - height) * 0.5f),
				width,
				height);
		}

		private bool WidthOrHeightIsEmpty() => AbsoluteBounds.Width <= 0.0f || AbsoluteBounds.Height <= 0.0f;
	}
}