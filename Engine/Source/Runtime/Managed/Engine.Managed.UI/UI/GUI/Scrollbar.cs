using System;
using System.Numerics;
using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>Which way a <see cref="Scrollbar"/> runs.</summary>
	public enum UiScrollbarOrientation
	{
		Vertical,
		Horizontal,
	}

	/// <summary>
	/// A scrollbar: a track, a thumb whose length says how much of the content is
	/// visible, and a <see cref="Value"/> in [0, 1] that says how far along it is.
	///
	/// Both ways of driving a scrollbar are here, because both are expected:
	/// dragging the THUMB keeps the pixel the pointer grabbed (the thumb does not
	/// jump under the hand), while pressing the TRACK jumps the thumb so its
	/// centre lands under the pointer. The press that starts a drag is the same
	/// edge <see cref="UiInputState.WasMouseButtonPressed"/> a button uses, so a
	/// scrollbar and a button never fight over one click.
	///
	/// The widget owns no content: a caller binds <see cref="Value"/> to whatever
	/// it scrolls (a list's offset, a text view's first line) and reacts to
	/// <see cref="ValueChanged"/>. Keeping the scroll out of the widget is what
	/// lets one scrollbar drive a list, a panel and a text view without three
	/// copies of the same maths.
	/// </summary>
	public class Scrollbar : UiElement
	{
		private float scrollValue;
		private bool isDragging;
		private float dragOffsetPixels;

		public Scrollbar()
		{
			Name = "Scrollbar";
		}

		/// <summary>Raised whenever <see cref="Value"/> changes.</summary>
		public event Action<Scrollbar>? ValueChanged;

		/// <summary>How far along the track the thumb sits, 0 at the start and 1 at the end.</summary>
		public float Value
		{
			get => scrollValue;
			set
			{
				float clamped = Math.Clamp(value, 0.0f, 1.0f);
				if (clamped == scrollValue)
				{
					return;
				}
				scrollValue = clamped;
				ValueChanged?.Invoke(this);
			}
		}

		/// <summary>Which way the bar runs.</summary>
		public UiScrollbarOrientation Orientation { get; set; } = UiScrollbarOrientation.Vertical;

		/// <summary>
		/// Fraction of the track the thumb covers - how much of the content is
		/// visible. Clamped to [0.05, 1]; 1 means "nothing to scroll".
		/// </summary>
		public float ThumbFraction { get; set; } = 0.25f;

		/// <summary>Thickness of the bar across its axis, in pixels.</summary>
		public float Thickness { get; set; } = 12.0f;

		/// <summary>Shortest the thumb is allowed to become, in pixels.</summary>
		public float MinimumThumbPixels { get; set; } = 24.0f;

		/// <summary>True while the pointer is holding the thumb or the track.</summary>
		public bool IsDragging => isDragging;

		protected override void OnUpdate(UiInputState input, UiTheme theme)
		{
			if (!IsEnabled)
			{
				isDragging = false;
				return;
			}

			bool isVertical = Orientation == UiScrollbarOrientation.Vertical;
			float trackLength = GetTrackLength(isVertical);
			UiRect thumb = GetThumbBounds(trackLength, isVertical);

			if (input.WasMouseButtonPressed && IsHovered)
			{
				if (thumb.Contains(input.MousePosition))
				{
					// Grab the thumb where the pointer is, so it does not jump.
					isDragging = true;
					dragOffsetPixels = isVertical
						? input.MousePosition.Y - thumb.Top
						: input.MousePosition.X - thumb.Left;
				}
				else
				{
					// A press on the track centres the thumb under the pointer and
					// keeps dragging from there.
					dragOffsetPixels = (isVertical ? thumb.Height : thumb.Width) * 0.5f;
					SetValueFromPointer(input.MousePosition, trackLength, isVertical);
					isDragging = true;
				}
			}

			if (!isDragging)
			{
				return;
			}

			if (!input.IsMouseButtonDown)
			{
				isDragging = false;
				return;
			}

			SetValueFromPointer(input.MousePosition, trackLength, isVertical);
		}

		protected override void OnDraw(UiDrawList drawList, UiTheme theme, Matrix4x4 projection)
		{
			if (AbsoluteBounds.Width <= 0.0f || AbsoluteBounds.Height <= 0.0f)
			{
				return;
			}

			int solidSlot = OwningCanvas?.SolidTextureBindlessSlot ?? -1;
			if (solidSlot < 0)
			{
				return;
			}

			bool isVertical = Orientation == UiScrollbarOrientation.Vertical;
			float trackLength = GetTrackLength(isVertical);

			// The track is the recessed surface, so a scrollbar reads as a groove
			// even when its thumb is at an end.
			drawList.AddRectangle(AbsoluteBounds, UiTheme.ToVector(theme.SurfacePressedColor), solidSlot, projection);

			UiRect thumb = GetThumbBounds(trackLength, isVertical);
			Color thumbColor = ResolveThumbColor(theme);
			drawList.AddRectangle(thumb, UiTheme.ToVector(thumbColor), solidSlot, projection);
		}

		/// <summary>Length of the axis the bar runs along, never zero.</summary>
		private float GetTrackLength(bool isVertical)
		{
			return MathF.Max(1.0f, isVertical ? AbsoluteBounds.Height : AbsoluteBounds.Width);
		}

		/// <summary>
		/// The thumb's rectangle in pixel space: as long as <see cref="ThumbFraction"/>
		/// says (but never shorter than <see cref="MinimumThumbPixels"/>), centred on
		/// the bar's thickness, and slid along the track by <see cref="Value"/>.
		/// </summary>
		private UiRect GetThumbBounds(float trackLength, bool isVertical)
		{
			float fraction = Math.Clamp(ThumbFraction, 0.05f, 1.0f);
			float thumbLength = MathF.Min(trackLength, MathF.Max(MinimumThumbPixels, trackLength * fraction));
			float travel = MathF.Max(0.0f, trackLength - thumbLength);
			float offset = travel * scrollValue;

			if (isVertical)
			{
				float width = MathF.Min(Thickness, AbsoluteBounds.Width);
				float left = AbsoluteBounds.Left + ((AbsoluteBounds.Width - width) * 0.5f);
				return new UiRect(left, AbsoluteBounds.Top + offset, width, thumbLength);
			}

			float height = MathF.Min(Thickness, AbsoluteBounds.Height);
			float top = AbsoluteBounds.Top + ((AbsoluteBounds.Height - height) * 0.5f);
			return new UiRect(AbsoluteBounds.Left + offset, top, thumbLength, height);
		}

		/// <summary>
		/// Places the thumb from the pointer's position, keeping the pixel the drag
		/// grabbed. The travel is what the track has left once the thumb is on it,
		/// so the thumb can never be dragged past either end.
		/// </summary>
		private void SetValueFromPointer(Vector2 pointerPosition, float trackLength, bool isVertical)
		{
			UiRect thumb = GetThumbBounds(trackLength, isVertical);
			float thumbLength = isVertical ? thumb.Height : thumb.Width;
			float travel = MathF.Max(0.0f, trackLength - thumbLength);
			if (travel <= 0.0f)
			{
				// Nothing to scroll: the thumb fills the track and stays at the start.
				Value = 0.0f;
				return;
			}

			float pointerAlongTrack = (isVertical ? pointerPosition.Y : pointerPosition.X) -
				(isVertical ? AbsoluteBounds.Top : AbsoluteBounds.Left);
			Value = (pointerAlongTrack - dragOffsetPixels) / travel;
		}

		private Color ResolveThumbColor(UiTheme theme)
		{
			if (!IsEnabled)
			{
				return theme.SurfaceDisabledColor;
			}
			if (isDragging || IsHovered)
			{
				return theme.AccentColor;
			}
			return theme.SurfaceHoverColor;
		}
	}
}
