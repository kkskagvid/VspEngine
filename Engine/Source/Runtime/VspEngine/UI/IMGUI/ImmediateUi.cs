using System;
using System.Numerics;
using System.Text;
using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE OTHER WAY TO BUILD AN INTERFACE: immediate mode.
	///
	/// The retained-mode layer (VspEngine.UI, in UI/GUI) keeps a TREE of elements:
	/// a widget is created once, it holds its own state, and a frame walks it twice
	/// - once to resolve positions and hit-test, once to draw. This class keeps
	/// NOTHING: a frame calls the widgets it wants, in the order it wants them, and
	/// what each call draws is the whole of the widget's life. Nothing is created,
	/// nothing is destroyed, and a widget that is not called this frame does not
	/// exist.
	///
	/// The two coexist by construction, because they share the same three things:
	/// the frame's <see cref="UiDrawList"/>, the frame's <see cref="UiInputState"/>
	/// and the <see cref="UiTheme"/>. An interface can therefore hand one panel to
	/// a JSON layout and draw another with this class in the same frame, and both
	/// land in one draw list, in submission order.
	///
	/// WHAT IMMEDIATE MODE COSTS. A widget has no memory, so its IDENTITY is an
	/// argument: the <c>id</c> every widget takes is what lets the layer remember
	/// which one is hovered and which one is being pressed while the pointer is
	/// down. Two widgets that pass the same id are one widget as far as this layer
	/// is concerned.
	///
	/// A frame is <see cref="BeginFrame"/> ... <see cref="EndFrame"/>, once, and
	/// every call in between belongs to it. Nothing throws: a call outside a frame
	/// is ignored (with the reason logged where a caller can see it), and a widget
	/// that cannot be drawn (no draw list, no solid-colour texture) draws nothing
	/// rather than undefined pixels.
	/// </summary>
	public sealed class ImmediateUi
	{
		private UiInputState input;
		private UiTheme theme = UiTheme.CreateDefault();
		private UiDrawList? drawList;
		private Matrix4x4 projection = Matrix4x4.Identity;
		private int solidTextureBindlessSlot = -1;
		private bool isFrameOpen;

		private int hotId;
		private int activeId;

		/// <summary>True between <see cref="BeginFrame"/> and <see cref="EndFrame"/>.</summary>
		public bool IsFrameOpen => isFrameOpen;

		/// <summary>The widget the pointer was over when this frame's calls were made.</summary>
		public int HotId => hotId;

		/// <summary>The widget holding the press, or 0 when none is.</summary>
		public int ActiveId => activeId;

		/// <summary>The look a frame is drawn with.</summary>
		public UiTheme Theme
		{
			get => theme;
			set => theme = value ?? UiTheme.CreateDefault();
		}

		/// <summary>
		/// Opens a frame. The input, the draw list, the pixel-space projection and
		/// the canvas's solid-colour texture slot are handed over because immediate
		/// mode has no tree to ask; they are the frame's, and the caller owns them.
		/// </summary>
		public void BeginFrame(UiInputState frameInput, UiDrawList frameDrawList, Matrix4x4 frameProjection, int frameSolidTextureBindlessSlot)
		{
			if (isFrameOpen)
			{
				// One frame at a time is the whole contract: a second BeginFrame would
				// silently re-base the hot/active tracking onto a different input.
				Debug.LogError("ImmediateUi: BeginFrame was called while a frame is open; the call is ignored. "
					+ "Every frame is BeginFrame ... EndFrame, once.");
				return;
			}

			isFrameOpen = true;
			input = frameInput;
			drawList = frameDrawList;
			projection = frameProjection;
			solidTextureBindlessSlot = frameSolidTextureBindlessSlot;

			// One widget is hot per frame and which one is decided as the widgets are
			// submitted, so it starts empty instead of carrying last frame's answer.
			hotId = 0;
		}

		/// <summary>Closes the frame and forgets the frame's resources.</summary>
		public void EndFrame()
		{
			if (!isFrameOpen)
			{
				return;
			}

			isFrameOpen = false;
			drawList = null;

			// A press no widget claimed - or one whose widget was not submitted this
			// frame - ends here. Without this a widget that stops being called would
			// stay "pressed" forever.
			if (!input.IsMouseButtonDown)
			{
				activeId = 0;
			}
		}

		// -----------------------------------------------------------------
		// Primitives
		// -----------------------------------------------------------------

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

		/// <summary>A texture, drawn as it is inside the rectangle.</summary>
		public void Image(UiRect rect, Texture2D? texture, Color tint)
		{
			if (!CanDraw() || texture == null || texture.BindlessSlot < 0 || rect.Width <= 0.0f || rect.Height <= 0.0f)
			{
				return;
			}

			Vector4 color = UiTheme.ToVector(tint);
			drawList!.AddQuad(
				rect.Min, rect.Max,
				Vector2.Zero, Vector2.One,
				color, color, color, color,
				texture.BindlessSlot,
				projection);
		}

		/// <summary>
		/// A run of text. The font is an ARGUMENT because immediate mode has no
		/// canvas to resolve one from; a caller that has none draws no text.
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

		// -----------------------------------------------------------------
		// Widgets
		// -----------------------------------------------------------------

		/// <summary>
		/// A button. True on the frame it was CLICKED - a press that began inside it
		/// and a release that lands inside it still - which is the same rule the
		/// retained-mode Button follows, so the two feel the same.
		/// </summary>
		public bool Button(int id, UiRect rect, bool isEnabled = true)
		{
			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);

			bool wasClicked = false;
			if (isPressed && input.WasMouseButtonReleased)
			{
				wasClicked = isHovered;
				activeId = 0;
			}

			Rectangle(rect, ResolveSurfaceColor(isEnabled, isHovered, isPressed));
			Border(rect, theme.BorderColor, theme.LineThickness);
			return wasClicked;
		}

		/// <summary>
		/// A check box. True on the frame the value CHANGED. The new value is written
		/// through <paramref name="value"/>, which is what makes it immediate mode:
		/// the caller's own variable is the widget's state.
		/// </summary>
		public bool Toggle(int id, UiRect rect, ref bool value, bool isEnabled = true)
		{
			const float BoxSize = 16.0f;

			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);

			bool wasChanged = false;
			if (isPressed && input.WasMouseButtonReleased)
			{
				if (isHovered)
				{
					value = !value;
					wasChanged = true;
				}
				activeId = 0;
			}

			Rectangle(rect, ResolveSurfaceColor(isEnabled, isHovered, isPressed));

			float boxTop = rect.Top + ((rect.Height - BoxSize) * 0.5f);
			UiRect box = new UiRect(rect.Left + theme.ControlPaddingX, boxTop, BoxSize, BoxSize);
			Rectangle(box, !isEnabled
				? theme.SurfaceDisabledColor
				: (value ? theme.AccentColor : theme.SurfacePressedColor));
			Border(box, theme.BorderColor, theme.LineThickness);
			return wasChanged;
		}

		/// <summary>
		/// A horizontal slider. True on the frame the value CHANGED; the value is
		/// written through <paramref name="value"/>. Dragging is a press that began
		/// inside it and is still down, so the pointer may leave the rectangle
		/// without the drag stopping - which is what a slider is for.
		/// </summary>
		public bool Slider(int id, UiRect rect, ref float value, float minimum, float maximum, bool isEnabled = true)
		{
			const float ThumbHalfWidth = 6.0f;

			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);

			// The track the pointer travels: the rectangle less the thumb, so the two
			// ends are reachable.
			float travel = MathF.Max(1.0f, rect.Width - (ThumbHalfWidth * 2.0f));

			bool wasChanged = false;
			if (isPressed && input.IsMouseButtonDown)
			{
				float t = Math.Clamp((input.MousePosition.X - (rect.Left + ThumbHalfWidth)) / travel, 0.0f, 1.0f);
				float newValue = minimum + ((maximum - minimum) * t);
				if (newValue != value)
				{
					value = newValue;
					wasChanged = true;
				}
			}

			if (isPressed && input.WasMouseButtonReleased)
			{
				activeId = 0;
			}

			float fraction = maximum > minimum ? Math.Clamp((value - minimum) / (maximum - minimum), 0.0f, 1.0f) : 0.0f;
			float thumbLeft = rect.Left + ThumbHalfWidth + (fraction * travel) - ThumbHalfWidth;

			Rectangle(rect, !isEnabled ? theme.SurfaceDisabledColor : theme.SurfacePressedColor);
			Rectangle(
				new UiRect(thumbLeft, rect.Top, ThumbHalfWidth * 2.0f, rect.Height),
				!isEnabled ? theme.SurfaceDisabledColor : (isPressed || isHovered ? theme.AccentColor : theme.SurfaceHoverColor));
			return wasChanged;
		}

		// -----------------------------------------------------------------
		// Internals
		// -----------------------------------------------------------------

		private bool CanDraw()
		{
			return isFrameOpen && drawList != null && solidTextureBindlessSlot >= 0;
		}

		/// <summary>
		/// The hover/press bookkeeping every widget shares: marks this widget hot
		/// when the pointer is over it, takes the press when one starts inside, and
		/// reports whether this widget is the one being pressed.
		/// </summary>
		private bool UpdateInteraction(int id, UiRect rect, bool isEnabled, out bool isPressed)
		{
			bool isHovered = isFrameOpen && isEnabled && rect.Contains(input.MousePosition);
			if (isHovered)
			{
				hotId = id;
			}

			if (isHovered && input.WasMouseButtonPressed)
			{
				activeId = id;
			}

			isPressed = isFrameOpen && activeId == id;
			return isHovered;
		}

		private Color ResolveSurfaceColor(bool isEnabled, bool isHovered, bool isPressed)
		{
			if (!isEnabled)
			{
				return theme.SurfaceDisabledColor;
			}
			if (isPressed)
			{
				return theme.SurfacePressedColor;
			}
			return isHovered ? theme.SurfaceHoverColor : theme.SurfaceColor;
		}

		/// <summary>
		/// Draws a frame's worth of widgets into a scratch draw list and checks what
		/// came out. Immediate mode has no tree to inspect, so the DRAW LIST is the
		/// evidence: how many quads a rectangle, a button, a toggle and a slider are
		/// made of, and that the hover/press state machine reports exactly the clicks
		/// it should - including the ones it should NOT (a release outside, a
		/// disabled widget).
		///
		/// Nothing here touches the screen or the GPU: the projection is the
		/// identity and the solid-colour slot is 0, which is all the draw list needs
		/// to build vertices. Returns the number of checks that FAILED.
		/// </summary>
		public static int RunSelfTest(out string reportText)
		{
			UiDrawList drawList = new UiDrawList();
			ImmediateUi ui = new ImmediateUi();

			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			UiRect rect = new UiRect(10.0f, 10.0f, 120.0f, 30.0f);
			Color white = new Color(1.0f, 1.0f, 1.0f, 1.0f);

			UiInputState idle = new UiInputState(new Vector2(5.0f, 5.0f), false, false, false, string.Empty, false, false);
			UiInputState pressInside = new UiInputState(new Vector2(20.0f, 20.0f), true, true, false, string.Empty, false, false);
			UiInputState holdInside = new UiInputState(new Vector2(20.0f, 20.0f), true, false, false, string.Empty, false, false);
			UiInputState releaseInside = new UiInputState(new Vector2(20.0f, 20.0f), false, false, true, string.Empty, false, false);
			UiInputState releaseOutside = new UiInputState(new Vector2(500.0f, 500.0f), false, false, true, string.Empty, false, false);

			// 1 - one rectangle is one quad.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.Rectangle(rect, white);
			ui.EndFrame();
			Check(drawList.QuadCount == 1, "a rectangle is one quad");

			// 2 - an idle button is a surface and four border lines.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool idleClicked = ui.Button(101, rect);
			ui.EndFrame();
			Check(!idleClicked && drawList.QuadCount == 5,
				"a button draws its surface and its four border lines, and is not clicked without a press");

			// 3 - a press and a release INSIDE is exactly one click, on the release.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool pressClicked = ui.Button(102, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool releaseClicked = ui.Button(102, rect);
			ui.EndFrame();
			Check(!pressClicked && releaseClicked, "a click is reported on the release, once");

			// 4 - a release OUTSIDE the button is not a click (the press wandered off).
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.Button(103, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseOutside, drawList, Matrix4x4.Identity, 0);
			bool dragOffClicked = ui.Button(103, rect);
			ui.EndFrame();
			Check(!dragOffClicked, "a release outside the button is not a click");

			// 5 - a disabled button is never clicked.
			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool disabledClicked = ui.Button(104, rect, false);
			ui.EndFrame();
			Check(!disabledClicked, "a disabled button is not clicked");

			// 6 - a toggle writes through the caller's variable, once.
			bool toggleValue = false;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool togglePressedChanged = ui.Toggle(105, rect, ref toggleValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool toggleChanged = ui.Toggle(105, rect, ref toggleValue);
			ui.EndFrame();
			Check(!togglePressedChanged && toggleChanged && toggleValue,
				"a toggle flips the caller's value on the release");

			// 7 - a slider follows the pointer while the button is held, and its thumb
			//     is what moved (one more quad than the plain track).
			float sliderValue = 0.5f;
			UiRect sliderRect = new UiRect(0.0f, 0.0f, 100.0f, 20.0f);

			// INSIDE the rectangle on purpose: containment is [left, right) - the right
			// edge is the first pixel that is NOT in it - and a slider only takes a drag
			// that begins inside. 95 of 100 is past the middle and short of the edge.
			UiInputState holdInsideNearTheEnd = new UiInputState(new Vector2(95.0f, 10.0f), true, true, false, string.Empty, false, false);

			drawList.Clear();
			ui.BeginFrame(holdInsideNearTheEnd, drawList, Matrix4x4.Identity, 0);
			bool sliderChanged = ui.Slider(106, sliderRect, ref sliderValue, 0.0f, 1.0f);
			ui.EndFrame();
			Check(sliderChanged && sliderValue > 0.5f && drawList.QuadCount == 2,
				"a slider follows the held pointer and draws a track and a thumb");

			// 8 - the frame itself: open while it is open, closed after EndFrame, and
			//     EndFrame twice is harmless.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool openDuringFrame = ui.IsFrameOpen;
			ui.EndFrame();
			ui.EndFrame();
			Check(openDuringFrame && !ui.IsFrameOpen, "a frame is open only between BeginFrame and EndFrame");

			// 9 - a call outside a frame draws nothing (and is not an exception).
			drawList.Clear();
			ui.Rectangle(rect, white);
			Check(drawList.QuadCount == 0, "a draw outside a frame emits nothing");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
