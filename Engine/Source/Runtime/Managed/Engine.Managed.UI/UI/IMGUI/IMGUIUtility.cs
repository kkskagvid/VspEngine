using System;
using System.Numerics;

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
	///
	/// ONE FILE PER RESPONSIBILITY, one file per control. This file owns the FRAME
	/// and the state a frame carries (the input, the theme, the hot/active/focused
	/// identity and the caller's <see cref="Cursor"/>);
	/// <c>IMGUIUtilityDrawing.cs</c> owns the shape primitives;
	/// <c>IMGUIUtilityInteraction.cs</c> owns the hover/press/drag/focus state
	/// machine; <c>IMGUIUtilityEvents.cs</c> owns the events; and EVERY CONTROL is
	/// its own class in its own file - <c>IMGUIUtilityLabel</c>,
	/// <c>IMGUIUtilityButton</c>, <c>IMGUIUtilityImage</c>, <c>IMGUIUtilityPanel</c>,
	/// <c>IMGUIUtilityInputField</c>, <c>IMGUIUtilityScrollbar</c>,
	/// <c>IMGUIUtilityToggle</c>, <c>IMGUIUtilitySlider</c> - so a reader finds a
	/// control without scrolling through the others, and two controls can never
	/// grow into one another.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>
		/// The state a widget's id can carry. Immediate mode remembers hover, press,
		/// drag and focus by ID, and this is the number every control here is
		/// submitted with; it stays a plain <c>int</c> so a caller can build one out
		/// of its own data (a handle, a hash) without this layer knowing what it is.
		/// </summary>
		public const int InvalidId = 0;

		private UiInputState input;
		private UiTheme theme = UiTheme.CreateFromConfiguration();
		private UiDrawList? drawList;
		private Matrix4x4 projection = Matrix4x4.Identity;
		private int solidTextureBindlessSlot = -1;
		private bool isFrameOpen;

		// The layout cursor: where the next control this frame is placed when a
		// caller asks for the flow layout rather than handing over a rectangle.
		private UiRect cursorBounds;
		private float cursorRowHeight;

		// THE WIDGET DEFAULTS ARE CONFIGURATION (Resource/ui.yaml, "widgets"/"text"):
		// the size a panel's title bar defaults to, how much of a list a scrollbar
		// thumb shows, how narrow a menu may get, how many decimals a numeric field
		// prints and how finely the colour picker slices its square and hue strip.
		// They are read once; a caller that passes its own value still wins.
		private static readonly float ConfiguredPanelTitleHeight =
			EngineConfiguration.GetFloat(EngineConfiguration.UiFileName, "widgets.panelTitleHeight");
		private static readonly float ConfiguredScrollbarThumbFraction =
			EngineConfiguration.GetFloat(EngineConfiguration.UiFileName, "widgets.scrollbarThumbFraction");
		private static readonly float ConfiguredMenuMinimumWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.UiFileName, "widgets.menuMinimumWidth");
		private static readonly int ConfiguredNumericFieldDecimals =
			EngineConfiguration.GetInt(EngineConfiguration.UiFileName, "widgets.numericFieldDecimals");
		private static readonly int ConfiguredColorPickerCheckerSteps =
			Math.Max(1, EngineConfiguration.GetInt(EngineConfiguration.UiFileName, "widgets.colorPickerCheckerSteps"));
		private static readonly int ConfiguredColorPickerHueSteps =
			Math.Max(1, EngineConfiguration.GetInt(EngineConfiguration.UiFileName, "widgets.colorPickerHueSteps"));
		private static readonly string ConfiguredEllipsis =
			EngineConfiguration.GetString(EngineConfiguration.UiFileName, "text.ellipsis");

		private int hotId;
		private int activeId;
		private int focusedId;
		private int caretIndex;

		// What the pointer did, kept between frames so Enter, Exit and Drag can be
		// told apart from the hover state the current frame is still building.
		private int previousFrameHotId;
		private Vector2 activePressPosition;
		private bool isDraggingActive;

		/// <summary>True between <see cref="BeginFrame"/> and <see cref="EndFrame"/>.</summary>
		public bool IsFrameOpen => isFrameOpen;

		/// <summary>The widget the pointer was over when this frame's calls were made.</summary>
		public int HotId => hotId;

		/// <summary>The widget holding the press, or 0 when none is.</summary>
		public int ActiveId => activeId;

		/// <summary>The widget receiving typed characters, or 0 when none is.</summary>
		public int FocusedId => focusedId;

		/// <summary>True when some widget has the keyboard focus.</summary>
		public bool HasFocus => focusedId != InvalidId;

		/// <summary>The look a frame is drawn with.</summary>
		public UiTheme Theme
		{
			get => theme;
			set => theme = value ?? UiTheme.CreateFromConfiguration();
		}

		/// <summary>
		/// The frame's draw list, or null outside a frame. A caller that draws
		/// RETAINED-MODE elements into the same frame (the editor's dock) needs it;
		/// the widgets of this class never expose it.
		/// </summary>
		public UiDrawList? DrawList => drawList;

		/// <summary>The frame's pixel-space projection, or the identity outside a frame.</summary>
		public Matrix4x4 Projection => projection;

		/// <summary>
		/// WHERE THE NEXT CONTROL GOES when a caller uses the flow layout
		/// (<see cref="Layout"/> instead of passing a rectangle). A caller that lays
		/// its own controls out never reads this.
		/// </summary>
		public UiRect Cursor => cursorBounds;

		/// <summary>
		/// The rectangle the flow layout's next row starts at - the left edge and
		/// the full width of the region <see cref="BeginChild"/> or
		/// <see cref="BeginLayout"/> was given.
		/// </summary>
		public UiRect LayoutRegion { get; private set; }

		/// <summary>Opens a frame. The input, the draw list, the pixel-space projection and
		/// the canvas's solid-colour texture slot are handed over because immediate
		/// mode has no tree to ask; they are the frame's, and the caller owns them.</summary>
		public void BeginFrame(UiInputState frameInput, UiDrawList frameDrawList, Matrix4x4 frameProjection, int frameSolidTextureBindlessSlot)
		{
			if (isFrameOpen)
			{
				// One frame at a time is the whole contract: a second BeginFrame would
				// silently re-base the hot/active tracking onto a different input.
				Debug.LogError("IMGUIUtility: BeginFrame was called while a frame is open; the call is ignored. "
					+ "Every frame is BeginFrame ... EndFrame, once.");
				return;
			}

			m_pPopupDrawList.Clear();
			m_bPopupSubmitted = false;
			IsInputBlocked = false;
			isFrameOpen = true;
			input = frameInput;
			previousEdit = currentEdit;
			currentEdit = default;
			submitId = InvalidId;
			drawList = frameDrawList;
			projection = frameProjection;
			solidTextureBindlessSlot = frameSolidTextureBindlessSlot;

			// One widget is hot per frame and which one is decided as the widgets are
			// submitted, so it starts empty instead of carrying last frame's answer.
			hotId = InvalidId;
		}

		/// <summary>Closes the frame and forgets the frame's resources.</summary>
		public void EndFrame()
		{
			if (!isFrameOpen)
			{
				return;
			}

			drawList?.Append(m_pPopupDrawList);
			if (!m_bPopupSubmitted) openDropdownId = InvalidId;
			isFrameOpen = false;
			drawList = null;

			// A widget that was hot last frame and is not hot now has been left,
			// whether or not it was submitted this frame - so Exit can still fire
			// for a widget that just disappeared.
			if (previousFrameHotId != InvalidId && previousFrameHotId != hotId)
			{
				RaisePointerEvent(previousFrameHotId, UiPointerEventKind.Exit);
			}
			previousFrameHotId = hotId;

			// A press no widget claimed - or one whose widget was not submitted this
			// frame - ends here. Without this a widget that stops being called would
			// stay "pressed" forever.
			if (!input.IsMouseButtonDown)
			{
				activeId = InvalidId;
				isDraggingActive = false;
			}
		}

		/// <summary>True when this frame can draw (open, with a list and a solid texture).</summary>
		internal bool CanDraw()
		{
			return isFrameOpen && drawList != null && solidTextureBindlessSlot >= 0;
		}

		/// <summary>
		/// Starts a FLOW LAYOUT inside the given region: the cursor is placed at the
		/// region's top-left and every <see cref="Layout(float)"/> call moves it down
		/// by the height it asked for. A caller that positions its controls itself
		/// never calls this.
		/// </summary>
		public void BeginLayout(UiRect region)
		{
			LayoutRegion = region;
			cursorBounds = region;
			cursorRowHeight = 0.0f;
		}

		/// <summary>
		/// The next control's rectangle in the flow layout: full width of the layout
		/// region, <paramref name="height"/> tall, and the cursor advanced past it by
		/// the theme's spacing. The LAST call to this in a frame leaves the cursor one
		/// row past the content, which is why nothing has to tidy it up.
		/// </summary>
		public UiRect Layout(float height)
		{
			if (LayoutRegion.Width <= 0.0f || height <= 0.0f)
			{
				return new UiRect(cursorBounds.Left, cursorBounds.Top, MathF.Max(0.0f, LayoutRegion.Width), MathF.Max(0.0f, height));
			}

			UiRect next = new UiRect(
				LayoutRegion.Left,
				cursorBounds.Top,
				LayoutRegion.Width,
				height);
			cursorBounds = new UiRect(
				LayoutRegion.Left,
				cursorBounds.Top + height + theme.Spacing,
				LayoutRegion.Width,
				MathF.Max(0.0f, LayoutRegion.Height - (cursorBounds.Top - LayoutRegion.Top) - height - theme.Spacing));
			cursorRowHeight = height;
			return next;
		}

		/// <summary>The next control's rectangle with a standard control height.</summary>
		public UiRect Layout() => Layout(theme.ControlHeight);

		/// <summary>
		/// The next control's rectangle in the CURRENT row: it takes what is left of
		/// the row after <paramref name="width"/> pixels, and does not move the cursor.
		/// A caller uses it to put two controls side by side, then calls
		/// <see cref="Layout(float)"/> for the next row.
		/// </summary>
		public UiRect LayoutInline(float width)
		{
			UiRect next = new UiRect(
				cursorBounds.Left,
				cursorBounds.Top,
				MathF.Max(0.0f, MathF.Min(width, cursorBounds.Width)),
				cursorRowHeight > 0.0f ? cursorRowHeight : theme.ControlHeight);
			cursorBounds = new UiRect(
				cursorBounds.Left + next.Width + theme.Spacing,
				cursorBounds.Top,
				MathF.Max(0.0f, cursorBounds.Width - next.Width - theme.Spacing),
				cursorBounds.Height);
			return next;
		}

		/// <summary>Skips <paramref name="height"/> pixels of the flow layout - a gap or a divider.</summary>
		public void AdvanceLayout(float height)
		{
			cursorBounds = new UiRect(
				cursorBounds.Left,
				cursorBounds.Top + height,
				cursorBounds.Width,
				MathF.Max(0.0f, cursorBounds.Height - height));
		}

		/// <summary>
		/// Takes the keyboard focus for the widget with this id (0 clears it). An
		/// <see cref="IMGUIUtilityInputField"/> is the widget that uses it; a control
		/// that does not read typed text never has to ask.
		/// </summary>
		public void SetFocus(int id)
		{
			focusedId = id;
			caretIndex = 0;
		}

		/// <summary>The caret the focused input field is editing at, in UTF-16 units.</summary>
		public int CaretIndex
		{
			get => caretIndex;
			set => caretIndex = Math.Max(0, value);
		}
	}
}