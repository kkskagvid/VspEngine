using System;
using System.Collections.Generic;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// A RECTANGULAR CONTAINER: a title bar, a background and border from the
	/// theme, a content rect its children lay out inside, and a title bar that
	/// moves it - plus a corner grip that resizes it and a close box that hides it.
	///
	/// It is the container the docked views are built on, in the spirit of the
	/// other widgets: it draws itself from <see cref="UiTheme"/> and reports what a
	/// person did to it through <see cref="WidgetEvent"/> and its own
	/// <see cref="Moved"/>/<see cref="Resized"/>/<see cref="VisibilityChanged"/>
	/// events. It holds no children of its own beyond the title LABEL, so a caller
	/// puts whatever it wants inside and the panel stacks it in the content rect.
	///
	/// The panel is MOVED and RESIZED by the pointer, not by code: a press on the
	/// title bar drags it, a press on the bottom-right grip resizes it, and a press
	/// on the close box hides it. Moving and resizing keep the grab point under the
	/// pointer, so nothing jumps.
	///
	/// Nothing throws.
	/// </summary>
	public class Panel : UiElement
	{
		private bool isDraggingTitle;
		private bool isResizing;
		private Vector2 dragStartMouse;
		private UiRect dragStartBounds;

		public Panel()
			: this(string.Empty)
		{
		}

		public Panel(string title)
		{
			Name = "Panel";

			// The title is a child Text, exactly like a button's label, so it goes
			// through the canvas's font and localisation like every other string.
			TitleLabel = new Text
			{
				Name = "PanelTitle",
				Literal = string.Empty,
				VerticalAlignment = UiTextVerticalAlignment.Middle,
			};
			AddChild(TitleLabel);

			Title = title;
		}

		/// <summary>Raised while the title bar is dragging the panel.</summary>
		public event Action<Panel>? Moved;

		/// <summary>Raised while the corner grip is resizing the panel.</summary>
		public event Action<Panel>? Resized;

		/// <summary>Raised when the panel was shown or hidden.</summary>
		public event Action<Panel>? VisibilityChanged;

		/// <summary>The label the title bar draws.</summary>
		public Text TitleLabel { get; }

		/// <summary>Text shown in the title bar.</summary>
		public string Title
		{
			get => TitleLabel.Literal;
			set => TitleLabel.Literal = value ?? string.Empty;
		}

		/// <summary>Draws the title bar (and lets it move the panel).</summary>
		public bool ShowTitleBar { get; set; } = true;

		/// <summary>Draws the hairline border around the panel.</summary>
		public bool ShowBorder { get; set; } = true;

		/// <summary>Draws the close box that hides the panel.</summary>
		public bool ShowCloseButton { get; set; } = true;

		/// <summary>Whether a press on the title bar may move the panel.</summary>
		public bool CanMove { get; set; } = true;

		/// <summary>Whether a press on the corner grip may resize the panel.</summary>
		public bool CanResize { get; set; } = true;

		/// <summary>Height of the title bar, in pixels.</summary>
		public float TitleHeight { get; set; } = 24.0f;

		/// <summary>Padding between the panel's edge and its content.</summary>
		public float Padding { get; set; } = 6.0f;

		/// <summary>Gap between two stacked children of the content rect.</summary>
		public float ChildSpacing { get; set; } = 4.0f;

		/// <summary>Side of the bottom-right resize grip.</summary>
		public float ResizeGripSize { get; set; } = 12.0f;

		public float MinimumWidth { get; set; } = 80.0f;
		public float MinimumHeight { get; set; } = 48.0f;

		/// <summary>Fill of the panel; null follows the theme's panel colour.</summary>
		public Color? BackgroundOverride { get; set; }

		/// <summary>Fill of the title bar; null follows the theme's surface colour.</summary>
		public Color? TitleBackgroundOverride { get; set; }

		/// <summary>True while the title bar is dragging the panel.</summary>
		public bool IsMoving => isDraggingTitle;

		/// <summary>True while the corner grip is resizing the panel.</summary>
		public bool IsResizing => isResizing;

		/// <summary>
		/// The rectangle inside the panel its children lay out in, in the panel's
		/// own coordinates (below the title bar and inside the padding).
		/// </summary>
		public UiRect ContentBounds
		{
			get
			{
				float titleHeight = ShowTitleBar ? TitleHeight : 0.0f;
				float top = titleHeight + Padding;
				return new UiRect(
					Padding,
					top,
					MathF.Max(0.0f, Bounds.Width - (Padding * 2.0f)),
					MathF.Max(0.0f, Bounds.Height - top - Padding));
			}
		}

		/// <summary>Shows the panel, reporting the change once.</summary>
		public void Show()
		{
			if (IsVisible)
			{
				return;
			}
			IsVisible = true;
			RaiseWidgetEvent(UiWidgetEventKind.VisibilityChanged, 1.0f);
			VisibilityChanged?.Invoke(this);
		}

		/// <summary>Hides the panel, reporting the change once.</summary>
		public void Hide()
		{
			if (!IsVisible)
			{
				return;
			}
			IsVisible = false;
			RaiseWidgetEvent(UiWidgetEventKind.VisibilityChanged, 0.0f);
			VisibilityChanged?.Invoke(this);
		}

		protected override void OnUpdate(UiInputState input, UiTheme theme)
		{
			if (!IsEnabled)
			{
				isDraggingTitle = false;
				isResizing = false;
				return;
			}

			// Children are laid out inside the content rect first, so the areas
			// tested below cannot move under the press.
			LayoutChildren(theme);
			LayoutTitle(theme);

			UiRect titleBarBounds = GetTitleBarBounds();
			UiRect closeAreaBounds = GetCloseAreaBounds();
			UiRect resizeGripBounds = GetResizeGripBounds();

			if (input.WasMouseButtonPressed && IsHovered)
			{
				if (ShowTitleBar && ShowCloseButton && closeAreaBounds.Contains(input.MousePosition))
				{
					Hide();
					return;
				}

				if (ShowTitleBar && CanMove && titleBarBounds.Contains(input.MousePosition))
				{
					isDraggingTitle = true;
					dragStartMouse = input.MousePosition;
					dragStartBounds = Bounds;
				}
				else if (CanResize && resizeGripBounds.Contains(input.MousePosition))
				{
					isResizing = true;
					dragStartMouse = input.MousePosition;
					dragStartBounds = Bounds;
				}
			}

			if (isDraggingTitle)
			{
				if (!input.IsMouseButtonDown)
				{
					isDraggingTitle = false;
				}
				else
				{
					Bounds = MoveFromDrag(input.MousePosition);
					RaiseWidgetEvent(UiWidgetEventKind.Moved);
					Moved?.Invoke(this);
				}
			}
			else if (isResizing)
			{
				if (!input.IsMouseButtonDown)
				{
					isResizing = false;
				}
				else
				{
					Bounds = ResizeFromDrag(input.MousePosition);
					RaiseWidgetEvent(UiWidgetEventKind.Resized);
					Resized?.Invoke(this);
				}
			}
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

			drawList.AddRectangle(AbsoluteBounds, UiTheme.ToVector(BackgroundOverride ?? theme.PanelColor), solidSlot, projection);

			if (ShowTitleBar)
			{
				UiRect titleBarBounds = GetTitleBarBounds();
				drawList.AddRectangle(titleBarBounds, UiTheme.ToVector(TitleBackgroundOverride ?? theme.SurfaceColor), solidSlot, projection);

				// The hairline under the title bar is what separates it from the
				// content at the flat style's one-pixel thickness.
				drawList.AddRectangle(
					new UiRect(titleBarBounds.Left, titleBarBounds.Bottom - theme.LineThickness, titleBarBounds.Width, theme.LineThickness),
					UiTheme.ToVector(theme.BorderColor), solidSlot, projection);

				if (ShowCloseButton)
				{
					// A small filled square in the close area: at this size a cross
					// would be four more quads and read no better.
					UiRect closeAreaBounds = GetCloseAreaBounds();
					float inset = MathF.Max(3.0f, closeAreaBounds.Width * 0.3f);
					drawList.AddRectangle(closeAreaBounds.Deflate(inset), UiTheme.ToVector(theme.TextMutedColor), solidSlot, projection);
				}
			}

			if (ShowBorder)
			{
				Vector4 borderColor = UiTheme.ToVector(theme.BorderColor);
				float thickness = theme.LineThickness;
				UiRect bounds = AbsoluteBounds;
				drawList.AddRectangle(new UiRect(bounds.Left, bounds.Top, bounds.Width, thickness), borderColor, solidSlot, projection);
				drawList.AddRectangle(new UiRect(bounds.Left, bounds.Bottom - thickness, bounds.Width, thickness), borderColor, solidSlot, projection);
				drawList.AddRectangle(new UiRect(bounds.Left, bounds.Top, thickness, bounds.Height), borderColor, solidSlot, projection);
				drawList.AddRectangle(new UiRect(bounds.Right - thickness, bounds.Top, thickness, bounds.Height), borderColor, solidSlot, projection);
			}
		}

		/// <summary>Stacks the panel's children inside its content rect.</summary>
		private void LayoutChildren(UiTheme theme)
		{
			UiRect contentBounds = ContentBounds;
			float childTop = contentBounds.Top;
			IReadOnlyList<UiElement> children = Children;
			for (int childIndex = 0; childIndex < children.Count; ++childIndex)
			{
				UiElement child = children[childIndex];
				if (ReferenceEquals(child, TitleLabel))
				{
					continue;
				}

				float childHeight = child.Bounds.Height > 0.0f ? child.Bounds.Height : theme.ControlHeight;
				child.Bounds = new UiRect(contentBounds.Left, childTop, contentBounds.Width, childHeight);
				childTop += childHeight + ChildSpacing;
			}
		}

		private void LayoutTitle(UiTheme theme)
		{
			TitleLabel.IsVisible = ShowTitleBar;
			if (!ShowTitleBar)
			{
				return;
			}

			float reservedRight = ShowCloseButton ? TitleHeight : 0.0f;
			TitleLabel.Bounds = new UiRect(
				theme.ControlPaddingX,
				0.0f,
				MathF.Max(0.0f, Bounds.Width - theme.ControlPaddingX - reservedRight),
				TitleHeight);
		}

		private UiRect GetTitleBarBounds() =>
			new UiRect(AbsoluteBounds.Left, AbsoluteBounds.Top, AbsoluteBounds.Width, TitleHeight);

		private UiRect GetCloseAreaBounds() =>
			new UiRect(AbsoluteBounds.Right - TitleHeight, AbsoluteBounds.Top, TitleHeight, TitleHeight);

		private UiRect GetResizeGripBounds() =>
			new UiRect(AbsoluteBounds.Right - ResizeGripSize, AbsoluteBounds.Bottom - ResizeGripSize, ResizeGripSize, ResizeGripSize);

		private UiRect MoveFromDrag(Vector2 pointerPosition)
		{
			return new UiRect(
				dragStartBounds.X + (pointerPosition.X - dragStartMouse.X),
				dragStartBounds.Y + (pointerPosition.Y - dragStartMouse.Y),
				dragStartBounds.Width,
				dragStartBounds.Height);
		}

		private UiRect ResizeFromDrag(Vector2 pointerPosition)
		{
			return new UiRect(
				dragStartBounds.X,
				dragStartBounds.Y,
				MathF.Max(MinimumWidth, dragStartBounds.Width + (pointerPosition.X - dragStartMouse.X)),
				MathF.Max(MinimumHeight, dragStartBounds.Height + (pointerPosition.Y - dragStartMouse.Y)));
		}
	}
}
