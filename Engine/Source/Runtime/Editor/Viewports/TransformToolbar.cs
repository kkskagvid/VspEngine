using System;
using System.Globalization;
using System.Numerics;

using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor.Viewports
{
	/// <summary>Which of an object's three transform triples a field edits.</summary>
	internal enum TransformChannel
	{
		/// <summary>Where the object is, in world units.</summary>
		Position = 0,

		/// <summary>How the object is turned, in Euler degrees.</summary>
		Rotation = 1,

		/// <summary>How the object is scaled.</summary>
		Scale = 2,
	}

	/// <summary>
	/// AN OBJECT'S TRANSFORM AS VALUES, with no object attached: what lets the
	/// toolbar's edit rule be checked without a scene.
	/// </summary>
	internal readonly struct TransformValues
	{
		public readonly Vector3 Position;
		public readonly Vector3 EulerAngles;
		public readonly Vector3 LocalScale;

		public TransformValues(Vector3 position, Vector3 eulerAngles, Vector3 localScale)
		{
			Position = position;
			EulerAngles = eulerAngles;
			LocalScale = localScale;
		}

		/// <summary>The triple a channel names.</summary>
		public Vector3 Get(TransformChannel channel)
		{
			switch (channel)
			{
				case TransformChannel.Rotation:
					return EulerAngles;
				case TransformChannel.Scale:
					return LocalScale;
				default:
					return Position;
			}
		}

		/// <summary>The same values with one channel replaced, and the other two kept.</summary>
		public TransformValues With(TransformChannel channel, Vector3 value)
		{
			switch (channel)
			{
				case TransformChannel.Rotation:
					return new TransformValues(Position, value, LocalScale);
				case TransformChannel.Scale:
					return new TransformValues(Position, EulerAngles, value);
				default:
					return new TransformValues(value, EulerAngles, LocalScale);
			}
		}

		/// <summary>
		/// The same vector with ONE component replaced: the whole of what an edit to
		/// a single field does, which is why nothing else in it can move.
		/// </summary>
		public static Vector3 WithComponent(Vector3 value, int axis, float component)
		{
			switch (axis)
			{
				case 0:
					return new Vector3(component, value.Y, value.Z);
				case 1:
					return new Vector3(value.X, component, value.Z);
				case 2:
					return new Vector3(value.X, value.Y, component);
				default:
					return value;
			}
		}
	}

	/// <summary>
	/// WHAT THE TOOLBAR WRITES THROUGH.
	///
	/// The edit rule - replace one component of one channel, leave everything else
	/// exactly as it was - is the part worth checking, and checking it against a
	/// live scene object would need a scene, a native library and a running engine.
	/// This seam is what the engine's own <see cref="ISceneAssetCodec"/> does for the
	/// .assets encoding: the rule is written once, the live implementation is one
	/// adapter (see <see cref="TransformTarget"/>), and a self-test can supply a
	/// recorder that counts exactly what was read and written.
	/// </summary>
	internal interface ITransformTarget
	{
		/// <summary>False when there is nothing to edit (no selection, or a dead transform).</summary>
		bool IsValid { get; }

		/// <summary>The channel's current triple. Reading never changes anything.</summary>
		Vector3 Read(TransformChannel channel);

		/// <summary>Replaces the channel's triple - the only write the toolbar makes.</summary>
		void Write(TransformChannel channel, Vector3 value);
	}

	/// <summary>
	/// THE LIVE TARGET: a real <see cref="Transform"/>, read and written through the
	/// properties the engine exposes.
	///
	/// WHICH PROPERTIES, AND WHY NOT THE ONES THE BRIEF NAMES. Position, rotation
	/// and scale are written through <c>Transform.Position</c>,
	/// <c>Transform.LocalEulerAngles</c> and <c>Transform.LocalScale</c>. The engine's
	/// <c>Transform.EulerAngles</c> and <c>Camera.Position</c> are READ-ONLY in the
	/// managed API, so world Euler angles cannot be written at all; the local Euler
	/// triple is the only writable rotation the engine has, and reading the same
	/// property back is what keeps a field from drifting every frame on a parented
	/// object. For the scene-root objects an inspector normally edits, the local and
	/// the world values are the same numbers.
	/// </summary>
	internal sealed class TransformTarget : ITransformTarget
	{
		private Transform? transform;

		public TransformTarget(Transform? transform) => this.transform = transform;

		/// <summary>Points the target at another transform (or at nothing).</summary>
		public void SetTransform(Transform? value) => transform = value;

		/// <summary>The transform being edited, or null.</summary>
		public Transform? Transform => transform;

		public bool IsValid => transform != null && transform.IsValid;

		/// <summary>
		/// WHICH FRAME THE POSITION CHANNEL IS READ AND WRITTEN IN: the object's own
		/// local space, or the world's (the default). Position is the one channel where
		/// the two really are different answers - a rotation and a scale are the object's
		/// own in this engine, and there is no second setter for either - so the editor's
		/// "Local / Global" control chooses the frame of exactly this channel.
		/// </summary>
		public bool IsLocalSpace { get; set; }

		public Vector3 Read(TransformChannel channel)
		{
			if (transform == null)
			{
				return Vector3.Zero;
			}

			switch (channel)
			{
				case TransformChannel.Rotation:
					return transform.LocalEulerAngles;
				case TransformChannel.Scale:
					return transform.LocalScale;
				default:
					return IsLocalSpace ? transform.LocalPosition : transform.Position;
			}
		}

		public void Write(TransformChannel channel, Vector3 value)
		{
			if (transform == null || !transform.IsValid)
			{
				return;
			}

			switch (channel)
			{
				case TransformChannel.Rotation:
					transform.LocalEulerAngles = value;
					break;
				case TransformChannel.Scale:
					transform.LocalScale = value;
					break;
				default:
					if (IsLocalSpace)
					{
						transform.LocalPosition = value;
					}
					else
					{
						transform.Position = value;
					}
					break;
			}
		}
	}

	/// <summary>
	/// THE TRANSFORM TOOLBAR: the selected object's Position, Rotation and Scale,
	/// editable, in ONE row across the top of the Scene view's picture.
	///
	/// WHAT IT SHOWS. Three channels, each with its three components, and each
	/// component's current value printed inside its control, so the row is a READOUT
	/// of the object as well as a set of handles on it. A field is never written
	/// unless that field was edited: an edit reads its channel, replaces the one
	/// component and writes the channel back through
	/// <see cref="TransformTarget"/> (Position / LocalEulerAngles / LocalScale),
	/// which is why editing Y cannot disturb Z or the other two channels.
	///
	/// WHICH CONTROL, AND THE TRADE-OFF THAT CHOOSES IT. Immediate mode carries a
	/// button, a check box and a slider - and no numeric entry - so a slider is the
	/// only existing widget that edits a number, and it is used wherever a slider is
	/// the RIGHT widget: ROTATION (a bounded angle, -180 to 180 degrees) and SCALE (a
	/// bounded factor). For POSITION a slider is the wrong widget: its value follows
	/// the pointer's x absolutely, so a range wide enough to hold world coordinates
	/// would move the object by tens of units for every pixel of drag and would jump
	/// the moment the thumb was grabbed. Position therefore uses the fallback the
	/// brief allows - a control the press owns (a button) plus the pointer's OWN
	/// movement, which is precise, unbounded and does not jump. A drag of 20 pixels
	/// moves the object one world unit; holding the press and moving the pointer in
	/// small steps is how a value is nudged.
	///
	/// WHAT IT LOOKS LIKE WHEN IT CANNOT EDIT. With nothing selected the row keeps its
	/// chrome and its three channel captions in the disabled colour, and says WHY in
	/// the space the controls would have taken.
	///
	/// IT NEVER THROWS. A refused edit is reported through
	/// <see cref="TryApplyComponent"/> and logged where it is a fault.
	/// </summary>
	internal sealed class TransformToolbar
	{
		/// <summary>How tall the row is: the strip it takes off the top of the picture.</summary>
		public const float ToolbarHeight = 26.0f;

		// The ids the fields are remembered by. They are one range of their own so
		// the toolbar cannot collide with the hierarchy, the project view or a
		// widget the game drew in the same frame.
		private const int ToolbarIdBase = 20000;
		private const int ChannelButtonIdBase = 20100;

		private const float ChannelGap = 6.0f;
		private const float CaptionWidth = 26.0f;
		private const float ControlGap = 3.0f;

		// Below this a component control is too narrow to hold its own value, so
		// the row shows ONE channel at a time instead of all three.
		private const float MinimumControlWidth = 40.0f;

		/// <summary>How many world units one pixel of a drag on a Position field is.</summary>
		private const float DragUnitsPerPixel = 0.05f;

		private const float ValueRightPadding = 3.0f;
		private const float ValueLeftPadding = 3.0f;
		private const float AxisLetterWidth = 11.0f;

		// The formats a value is written in, widest first: the first one that fits
		// the control is the one drawn. Static so drawing a frame allocates nothing.
		private static readonly string[] ValueFormats = { "0.###", "0.##", "0.#", "0" };

		private TransformChannel activeChannel = TransformChannel.Position;

		// The drag field currently holding the press, and where the pointer was when
		// it was read last: the difference between the two frames is the movement.
		private int dragFieldId;
		private Vector2 dragFieldPointer;

		/// <summary>
		/// The channel a NARROW row edits. A wide row draws all three channels at
		/// once and ignores this; a narrow one shows it and nothing else.
		/// </summary>
		public TransformChannel ActiveChannel
		{
			get => activeChannel;
			set => activeChannel = value;
		}

		/// <summary>Draws the row for the target, disabled when there is nothing to edit.</summary>
		public void Draw(ImmediateUi ui, Font? font, UiRect rowBounds, ITransformTarget? target)
		{
			if (ui == null || !ui.IsFrameOpen || rowBounds.Width <= 0.0f || rowBounds.Height <= 0.0f)
			{
				return;
			}

			ui.Rectangle(rowBounds, ui.Theme.SurfaceColor);
			ui.Border(rowBounds, ui.Theme.BorderColor, ui.Theme.LineThickness);

			UiRect inner = new UiRect(
				rowBounds.Left + 4.0f,
				rowBounds.Top + 2.0f,
				MathF.Max(0.0f, rowBounds.Width - 8.0f),
				MathF.Max(0.0f, rowBounds.Height - 4.0f));
			if (inner.Width <= 0.0f || inner.Height <= 0.0f)
			{
				return;
			}

			if (target == null || !target.IsValid)
			{
				DrawDisabled(ui, font, inner, target);
				return;
			}

			float channelWidth = (inner.Width - (ChannelGap * 2.0f)) / 3.0f;
			float controlWidth = (channelWidth - CaptionWidth - (ControlGap * 2.0f)) / 3.0f;
			if (controlWidth >= MinimumControlWidth)
			{
				// WIDE: every channel's every component, which is the whole point of
				// a transform toolbar.
				for (int channelIndex = 0; channelIndex < 3; ++channelIndex)
				{
					UiRect slot = new UiRect(
						inner.Left + (channelIndex * (channelWidth + ChannelGap)),
						inner.Top,
						channelWidth,
						inner.Height);
					DrawChannel(ui, font, slot, target, (TransformChannel)channelIndex, true);
				}
				return;
			}

			// NARROW: one channel at a time, chosen by the three captions, so every
			// control is still wide enough to read and to grab.
			const float ChannelButtonWidth = 26.0f;
			for (int channelIndex = 0; channelIndex < 3; ++channelIndex)
			{
				TransformChannel channel = (TransformChannel)channelIndex;
				UiRect button = new UiRect(
					inner.Left + (channelIndex * (ChannelButtonWidth + 2.0f)),
					inner.Top,
					ChannelButtonWidth,
					inner.Height);

				bool wasClicked = ui.ButtonControl(ChannelButtonIdBase + channelIndex, button);
				if (wasClicked)
				{
					activeChannel = channel;
				}

				bool isActive = channel == activeChannel;
				if (isActive)
				{
					ui.Rectangle(button.Deflate(1.0f), ui.Theme.AccentColor);
				}
				ui.Label(font, ShortCaption(channel), new Vector2(button.Left + 8.0f, button.Top + 3.0f),
					isActive ? ui.Theme.TextOnAccentColor : ui.Theme.TextColor);
			}

			float controlsLeft = inner.Left + (3.0f * (ChannelButtonWidth + 2.0f)) + 4.0f;
			UiRect controls = new UiRect(
				controlsLeft,
				inner.Top,
				MathF.Max(0.0f, inner.Right - controlsLeft),
				inner.Height);
			DrawChannel(ui, font, controls, target, activeChannel, false);
		}

		/// <summary>Why the toolbar cannot edit anything, as one line.</summary>
		public static string DescribeDisabledReason(ITransformTarget? target) =>
			target == null
				? "No object is selected: pick one in the Hierarchy to edit its Position, Rotation and Scale."
				: "The selected object has no live transform to edit.";

		/// <summary>
		/// THE EDIT RULE, as one call: replace ONE component of ONE channel and leave
		/// the other two components and the other two channels exactly as they were.
		///
		/// It returns false (with the reason) instead of changing anything when there
		/// is nothing selected, when the axis is not 0, 1 or 2, or when the value is
		/// not a real number - which is what keeps a broken frame from writing a NaN
		/// into the scene for the game to read.
		/// </summary>
		public static bool TryApplyComponent(
			ITransformTarget? target,
			TransformChannel channel,
			int axis,
			float value,
			out string errorText)
		{
			errorText = string.Empty;

			if (target == null || !target.IsValid)
			{
				errorText = "nothing is selected, so there is no transform to edit";
				return false;
			}

			if (axis < 0 || axis > 2)
			{
				errorText = "axis " + axis + " is not one of the three components";
				Debug.LogError("TransformToolbar: " + errorText + "; the edit is ignored.");
				return false;
			}

			if (!float.IsFinite(value))
			{
				errorText = "the value for " + channel + " axis " + axis + " is not a real number";
				Debug.LogError("TransformToolbar: " + errorText + "; the edit is ignored.");
				return false;
			}

			// The channel is READ first and written back whole, so the two components
			// that were not edited keep the value the object has RIGHT NOW.
			Vector3 current = target.Read(channel);
			target.Write(channel, TransformValues.WithComponent(current, axis, value));
			return true;
		}

		/// <summary>A one-letter caption: as much of a channel name as a row can hold.</summary>
		private static string ShortCaption(TransformChannel channel)
		{
			switch (channel)
			{
				case TransformChannel.Rotation:
					return "R";
				case TransformChannel.Scale:
					return "S";
				default:
					return "P";
			}
		}

		private static string AxisLetter(int axis)
		{
			switch (axis)
			{
				case 0:
					return "X";
				case 1:
					return "Y";
				default:
					return "Z";
			}
		}

		private static float ComponentOf(Vector3 value, int axis)
		{
			switch (axis)
			{
				case 0:
					return value.X;
				case 1:
					return value.Y;
				default:
					return value.Z;
			}
		}

		/// <summary>The range a slider covers. Position is not a slider; see the class notes.</summary>
		private static void GetSliderRange(TransformChannel channel, out float minimum, out float maximum)
		{
			switch (channel)
			{
				case TransformChannel.Rotation:
					minimum = -180.0f;
					maximum = 180.0f;
					break;
				case TransformChannel.Scale:
					minimum = 0.01f;
					maximum = 10.0f;
					break;
				default:
					minimum = -1000.0f;
					maximum = 1000.0f;
					break;
			}
		}

		/// <summary>
		/// The disabled row: the captions stay where the fields are so a person can
		/// see the shape of the toolbar, and the reason takes the place of the
		/// controls.
		/// </summary>
		private static void DrawDisabled(ImmediateUi ui, Font? font, UiRect inner, ITransformTarget? target)
		{
			float textTop = inner.Top + 3.0f;
			ui.Label(font, "P", new Vector2(inner.Left + 2.0f, textTop), ui.Theme.TextDisabledColor);
			ui.Label(font, "R", new Vector2(inner.Left + 16.0f, textTop), ui.Theme.TextDisabledColor);
			ui.Label(font, "S", new Vector2(inner.Left + 30.0f, textTop), ui.Theme.TextDisabledColor);
			ui.Label(font, DescribeDisabledReason(target), new Vector2(inner.Left + 48.0f, textTop), ui.Theme.TextDisabledColor);
		}

		/// <summary>
		/// One channel: its caption and its three component controls. A channel
		/// without a caption is what a narrow row shows (the caption buttons above it
		/// already name it).
		/// </summary>
		private void DrawChannel(
			ImmediateUi ui,
			Font? font,
			UiRect slot,
			ITransformTarget target,
			TransformChannel channel,
			bool showCaption)
		{
			float captionWidth = showCaption ? CaptionWidth : 0.0f;
			if (showCaption)
			{
				ui.Label(font, ShortCaption(channel), new Vector2(slot.Left + 2.0f, slot.Top + 3.0f), ui.Theme.TextMutedColor);
			}

			float controlWidth = (slot.Width - captionWidth - (ControlGap * 2.0f)) / 3.0f;
			if (controlWidth <= 2.0f)
			{
				return;
			}

			Vector3 value = target.Read(channel);
			for (int axis = 0; axis < 3; ++axis)
			{
				UiRect control = new UiRect(
					slot.Left + captionWidth + (axis * (controlWidth + ControlGap)),
					slot.Top,
					controlWidth,
					slot.Height);

				DrawComponent(ui, font, control, target, channel, axis, ComponentOf(value, axis));
			}
		}

		/// <summary>
		/// One component: a drag field for a position, a slider for everything else,
		/// each printing the value it holds.
		/// </summary>
		private void DrawComponent(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			ITransformTarget target,
			TransformChannel channel,
			int axis,
			float component)
		{
			int fieldId = ToolbarIdBase + ((int)channel * 3) + axis;
			if (channel == TransformChannel.Position)
			{
				DrawDragField(ui, font, bounds, target, channel, axis, component, fieldId);
				return;
			}

			GetSliderRange(channel, out float minimum, out float maximum);
			float value = component;
			bool wasChanged = ui.SliderControl(fieldId, bounds, ref value, minimum, maximum);
			DrawComponentText(ui, font, bounds, value, AxisLetter(axis));

			if (wasChanged)
			{
				TryApplyComponent(target, channel, axis, value, out string _);
			}
		}

		/// <summary>
		/// A POSITION field: the press is a button's, the movement is the pointer's
		/// own, and the value follows the movement rather than the pointer's
		/// position - which is what makes an unbounded world coordinate editable
		/// without the jump an absolute slider would take on the grab.
		/// </summary>
		private void DrawDragField(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			ITransformTarget target,
			TransformChannel channel,
			int axis,
			float component,
			int fieldId)
		{
			ui.ButtonControl(fieldId, bounds);
			DrawComponentText(ui, font, bounds, component, AxisLetter(axis));

			bool isHeld = ui.ActiveId == fieldId;
			if (!isHeld)
			{
				if (dragFieldId == fieldId)
				{
					dragFieldId = 0;
				}
				return;
			}

			Vector2 pointer = Input.MousePosition;
			if (dragFieldId != fieldId)
			{
				// The press has just begun: where it began is what the movement is
				// measured from, so the field does not jump to a stale pointer.
				dragFieldId = fieldId;
				dragFieldPointer = pointer;
				return;
			}

			float movement = pointer.X - dragFieldPointer.X;
			dragFieldPointer = pointer;
			if (movement == 0.0f)
			{
				return;
			}

			TryApplyComponent(target, channel, axis, component + (movement * DragUnitsPerPixel), out string _);
		}

		/// <summary>The axis letter and the value, over the control that owns them.</summary>
		private static void DrawComponentText(ImmediateUi ui, Font? font, UiRect bounds, float value, string axisLetter)
		{
			ui.Label(font, axisLetter, new Vector2(bounds.Left + ValueLeftPadding, bounds.Top + 3.0f), ui.Theme.TextMutedColor);

			string text = FormatValue(font, value, bounds.Width - AxisLetterWidth - ValueRightPadding);
			if (text.Length == 0)
			{
				return;
			}

			float textWidth = 0.0f;
			if (font != null && font.IsValid)
			{
				font.Measure(text, out textWidth, out float _);
			}

			ui.Label(font, text, new Vector2(bounds.Right - textWidth - ValueRightPadding, bounds.Top + 3.0f), ui.Theme.TextColor);
		}

		/// <summary>
		/// The value in the most precise form that fits the control, or nothing when
		/// even a whole number would not - a number that ran into its neighbour would
		/// be worse than no number.
		/// </summary>
		private static string FormatValue(Font? font, float value, float availableWidth)
		{
			bool canMeasure = font != null && font.IsValid;
			for (int formatIndex = 0; formatIndex < ValueFormats.Length; ++formatIndex)
			{
				string text = value.ToString(ValueFormats[formatIndex], CultureInfo.InvariantCulture);
				if (!canMeasure)
				{
					return text;
				}

				if (font!.Measure(text, out float width, out float _) && width <= availableWidth)
				{
					return text;
				}
			}
			return string.Empty;
		}
	}
}
