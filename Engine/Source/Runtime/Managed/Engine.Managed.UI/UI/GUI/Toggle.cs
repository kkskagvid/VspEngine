using System;
using System.Numerics;
using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// A check box and a label in one control: a <see cref="Button"/> whose click
	/// flips a boolean instead of reporting a press.
	///
	/// It is a BUTTON, not a second state machine. A toggle has to hover, press,
	/// cancel a drag and fire on release exactly as a button does, so it inherits
	/// that behaviour (and the theme's surface colours with it) and adds the two
	/// things that make it a toggle: the box it draws on the left and the
	/// <see cref="IsOn"/> state the click flips. The label is pushed right to make
	/// room for the box.
	///
	/// <see cref="Toggled"/> fires for BOTH a click and a programmatic
	/// <see cref="IsOn"/> assignment, so a caller that binds a value to the control
	/// does not have to remember which one it used.
	/// </summary>
	public class Toggle : Button
	{
		private bool isOn;
		private float boxSize = 16.0f;

		public Toggle()
			: this(string.Empty)
		{
		}

		public Toggle(string translationKey)
			: base(translationKey)
		{
			Name = "Toggle";

			// The box marks the state, so the button's press accent would be a
			// second, redundant mark on the same row.
			ShowPressAccent = false;

			Clicked += OnClicked;
		}

		/// <summary>Raised whenever <see cref="IsOn"/> changes.</summary>
		public event Action<Toggle>? Toggled;

		/// <summary>The state the box shows. Setting it raises <see cref="Toggled"/>.</summary>
		public bool IsOn
		{
			get => isOn;
			set
			{
				if (isOn == value)
				{
					return;
				}
				isOn = value;
				Toggled?.Invoke(this);
				RaiseWidgetEvent(UiWidgetEventKind.ValueChanged, isOn ? 1.0f : 0.0f);
			}
		}

		/// <summary>Side of the check box, in pixels.</summary>
		public float BoxSize
		{
			get => boxSize;
			set => boxSize = MathF.Max(8.0f, value);
		}

		/// <summary>Flips the state, as a click would.</summary>
		public void Flip() => IsOn = !isOn;

		protected override void OnUpdate(UiInputState input, UiTheme theme)
		{
			base.OnUpdate(input, theme);

			// The label starts after the box. It is set here, AFTER the base class
			// gave it the whole row, so this is what decides where it sits.
			float labelLeft = theme.ControlPaddingX + boxSize + theme.Spacing;
			Label.Bounds = new UiRect(labelLeft, 0.0f, MathF.Max(0.0f, Bounds.Width - labelLeft), Bounds.Height);
		}

		protected override void OnDraw(UiDrawList drawList, UiTheme theme, Matrix4x4 projection)
		{
			// The base draws the row's surface and hairline; the box goes on top.
			base.OnDraw(drawList, theme, projection);

			int solidSlot = OwningCanvas?.SolidTextureBindlessSlot ?? -1;
			if (solidSlot < 0 || AbsoluteBounds.Width <= 0.0f || AbsoluteBounds.Height <= 0.0f)
			{
				return;
			}

			float boxTop = AbsoluteBounds.Top + ((AbsoluteBounds.Height - boxSize) * 0.5f);
			UiRect box = new UiRect(AbsoluteBounds.Left + theme.ControlPaddingX, boxTop, boxSize, boxSize);

			Vector4 boxColor = UiTheme.ToVector(ResolveBoxColor(theme));
			drawList.AddRectangle(box, boxColor, solidSlot, projection);

			// Four thin quads rather than a texture with a border in it: the flat
			// style's hairline is the same everywhere and needs no new asset.
			Vector4 borderColor = UiTheme.ToVector(theme.BorderColor);
			float thickness = theme.LineThickness;
			drawList.AddRectangle(new UiRect(box.Left, box.Top, box.Width, thickness), borderColor, solidSlot, projection);
			drawList.AddRectangle(new UiRect(box.Left, box.Bottom - thickness, box.Width, thickness), borderColor, solidSlot, projection);
			drawList.AddRectangle(new UiRect(box.Left, box.Top, thickness, box.Height), borderColor, solidSlot, projection);
			drawList.AddRectangle(new UiRect(box.Right - thickness, box.Top, thickness, box.Height), borderColor, solidSlot, projection);

			if (!isOn)
			{
				return;
			}

			// The mark: a filled square inset into the box. At sixteen pixels a
			// tick would need several more quads and read no better.
			float inset = MathF.Max(2.0f, boxSize * 0.25f);
			UiRect mark = new UiRect(
				box.Left + inset,
				box.Top + inset,
				MathF.Max(0.0f, box.Width - (inset * 2.0f)),
				MathF.Max(0.0f, box.Height - (inset * 2.0f)));
			drawList.AddRectangle(mark, UiTheme.ToVector(theme.TextOnAccentColor), solidSlot, projection);
		}

		/// <summary>The box's fill for this frame: the accent when it is on.</summary>
		private Color ResolveBoxColor(UiTheme theme)
		{
			if (!IsEnabled)
			{
				return theme.SurfaceDisabledColor;
			}
			if (IsOn)
			{
				return IsHovered ? theme.AccentColor : theme.AccentMutedColor;
			}
			return IsHovered ? theme.SurfaceHoverColor : theme.SurfacePressedColor;
		}

		private void OnClicked(Button button) => Flip();
	}
}
