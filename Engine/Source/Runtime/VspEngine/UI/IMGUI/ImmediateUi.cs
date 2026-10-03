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
	/// THE TYPE IS SPLIT ACROSS FILES, one responsibility each - the frame and its
	/// state here, the drawing primitives in ImmediateUiDrawList.cs, the
	/// hover/press/drag state machine and the events in ImmediateUiInteraction.cs,
	/// the widgets in ImmediateUiWidgets.cs and the self-test in
	/// ImmediateUiSelfTest.cs - so a reader can find a responsibility without
	/// scrolling through the others.
	/// </summary>
	public sealed partial class ImmediateUi
	{
		private UiInputState input;
		private UiTheme theme = UiTheme.CreateDefault();
		private UiDrawList? drawList;
		private Matrix4x4 projection = Matrix4x4.Identity;
		private int solidTextureBindlessSlot = -1;
		private bool isFrameOpen;

		private int hotId;
		private int activeId;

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

		/// <summary>The look a frame is drawn with.</summary>
		public UiTheme Theme
		{
			get => theme;
			set => theme = value ?? UiTheme.CreateDefault();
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

			// A widget that was hot last frame and is not hot now has been left,
			// whether or not it was submitted this frame - so Exit can still fire
			// for a widget that just disappeared.
			if (previousFrameHotId != 0 && previousFrameHotId != hotId)
			{
				RaisePointerEvent(previousFrameHotId, UiPointerEventKind.Exit);
			}
			previousFrameHotId = hotId;

			// A press no widget claimed - or one whose widget was not submitted this
			// frame - ends here. Without this a widget that stops being called would
			// stay "pressed" forever.
			if (!input.IsMouseButtonDown)
			{
				activeId = 0;
				isDraggingActive = false;
			}
		}

		/// <summary>True when this frame can draw (open, with a list and a solid texture).</summary>
		private bool CanDraw()
		{
			return isFrameOpen && drawList != null && solidTextureBindlessSlot >= 0;
		}
	}
}
