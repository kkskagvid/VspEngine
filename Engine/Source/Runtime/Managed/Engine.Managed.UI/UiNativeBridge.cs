using System;
using System.Collections.Generic;
using System.Text;

using VspEngine.UI.Native;

namespace VspEngine.UI.NativeUi
{
	/// <summary>
	/// A handle to one native retained-mode widget. The low 32 bits are the
	/// slot and the high 32 bits are its generation, so a handle to a destroyed
	/// widget does not address whatever recycles the slot.
	/// </summary>
	public readonly struct LayoutHandle : IEquatable<LayoutHandle>
	{
		public static readonly LayoutHandle Invalid = new LayoutHandle(0);

		public LayoutHandle(ulong value) { Value = value; }

		public ulong Value { get; }

		public bool IsValid => Value != 0 && UiNativeApi.VspLayout_IsValid(Value) != 0;

		public bool Equals(LayoutHandle other) => Value == other.Value;
		public override bool Equals(object? obj) => obj is LayoutHandle other && Equals(other);
		public override int GetHashCode() => Value.GetHashCode();
		public override string ToString() => "LayoutHandle(0x" + Value.ToString("X16") + ")";
	}

	public enum WidgetType : uint
	{
		Panel = 0,
		Label = 1,
		Image = 2,
		Button = 3,
	}

	public enum WidgetProperty : uint
	{
		Visible = 0,
		WidthMode = 1,
		WidthValue = 2,
		HeightMode = 3,
		HeightValue = 4,
		PaddingLeft = 5,
		PaddingTop = 6,
		PaddingRight = 7,
		PaddingBottom = 8,
		Spacing = 9,
		Direction = 10,
		Color = 11,
		CornerRadius = 12,
		FontHandle = 13,
		TextureId = 14,
		Text = 15,
	}

	public enum PointerEventType : uint
	{
		Move = 0,
		Down = 1,
		Up = 2,
	}

	public enum UiEventType : uint
	{
		PointerEnter = 0,
		PointerLeave = 1,
		PointerDown = 2,
		PointerUp = 3,
		Click = 4,
		PointerMove = 5,
	}

	public readonly struct UiNativeEvent
	{
		internal UiNativeEvent(UiEventType type, uint button, LayoutHandle widget, float x, float y)
		{
			Type = type;
			Button = button;
			Widget = widget;
			X = x;
			Y = y;
		}

		public UiEventType Type { get; }
		public uint Button { get; }
		public LayoutHandle Widget { get; }
		public float X { get; }
		public float Y { get; }
	}

	/// <summary>
	/// The C# side of one native retained widget. Property changes are BATCHED:
	/// every setter only queues the change, and ApplyUpdates() crosses the
	/// boundary once per frame (the design's "Layout_ApplyUpdates once a frame").
	/// </summary>
	public sealed class NativeUiWidget
	{
		private readonly List<(WidgetProperty Property, float FloatValue, int IntValue, bool IsInt)> pendingProperties = new();

		internal NativeUiWidget(LayoutHandle handle) { Handle = handle; }

		public LayoutHandle Handle { get; }

		public NativeUiWidget CreateChild(WidgetType type)
		{
			return new NativeUiWidget(new LayoutHandle(UiNativeApi.VspLayout_Create(Handle.Value, (uint)type)));
		}

		public bool Destroy() => UiNativeApi.VspLayout_Destroy(Handle.Value) != 0;

		public void SetFloat(WidgetProperty property, float value)
		{
			pendingProperties.Add((property, value, 0, false));
		}

		public void SetInt(WidgetProperty property, int value)
		{
			pendingProperties.Add((property, 0.0f, value, true));
		}

		public void SetColor(float r, float g, float b, float a)
		{
			UiNativeApi.VspLayout_SetPropertyColor(Handle.Value, r, g, b, a);
		}

		public void SetText(string text)
		{
			byte[] utf8 = Encoding.UTF8.GetBytes(text ?? string.Empty);
			int offset = UiNativeApi.VspLayout_AppendText(utf8, utf8.Length);
			if (offset >= 0)
			{
				UiNativeApi.VspLayout_SetPropertyText(Handle.Value, (uint)offset, (uint)utf8.Length);
			}
		}

		/// <summary>Applies the queued property changes in one pass.</summary>
		public void ApplyUpdates()
		{
			foreach ((WidgetProperty property, float floatValue, int intValue, bool isInt) in pendingProperties)
			{
				if (isInt)
				{
					UiNativeApi.VspLayout_SetPropertyInt(Handle.Value, (uint)property, intValue);
				}
				else
				{
					UiNativeApi.VspLayout_SetPropertyFloat(Handle.Value, (uint)property, floatValue);
				}
			}
			pendingProperties.Clear();
		}

		public bool TryGetBounds(out float x, out float y, out float width, out float height)
		{
			float[] bounds = new float[4];
			if (UiNativeApi.VspLayout_GetBounds(Handle.Value, bounds) == 0)
			{
				x = y = width = height = 0.0f;
				return false;
			}
			x = bounds[0];
			y = bounds[1];
			width = bounds[2];
			height = bounds[3];
			return true;
		}
	}

	/// <summary>
	/// The retained-mode UI tree. The native side owns the view; the data stays
	/// in C# and only reaches native as property batches.
	/// </summary>
	public static class NativeUiLayout
	{
		public static NativeUiWidget Root => new NativeUiWidget(new LayoutHandle(UiNativeApi.VspLayout_GetRoot()));

		public static NativeUiWidget CreateWidget(LayoutHandle parent, WidgetType type)
		{
			return new NativeUiWidget(new LayoutHandle(UiNativeApi.VspLayout_Create(parent.Value, (uint)type)));
		}

		public static void Clear() => UiNativeApi.VspLayout_Clear();
		public static void ApplyUpdates() => UiNativeApi.VspLayout_ApplyUpdates();
		public static void Layout(float width, float height) => UiNativeApi.VspLayout_Layout(width, height);
		public static int WidgetCount => UiNativeApi.VspLayout_GetWidgetCount();

		public static bool HitTest(float x, float y, out LayoutHandle handle)
		{
			int found = UiNativeApi.VspLayout_HitTest(x, y, out ulong nativeHandle);
			handle = new LayoutHandle(nativeHandle);
			return found != 0;
		}
	}

	/// <summary>
	/// The immediate-mode frame. Widgets accumulate commands in
	/// <see cref="WidgetCommandBuffer"/> on the C# side and cross the boundary
	/// once per frame through SubmitFrame() - never one call per widget.
	/// </summary>
	public static class NativeUiFrame
	{
		public static void BeginFrame(float width, float height) => UiNativeApi.VspUI_BeginFrame(width, height);
		public static void SubmitFrame() => UiNativeApi.VspUI_SubmitFrame();
		public static int DrawListCommandCount => UiNativeApi.VspUI_GetDrawListCommandCount();
		public static void SetBuildLayoutDrawList(bool enabled) => UiNativeApi.VspUI_SetBuildLayoutDrawList(enabled ? 1 : 0);

		public static void PushPointerEvent(PointerEventType type, float x, float y, uint button)
		{
			UiNativeApi.VspUI_PushPointerEvent((uint)type, x, y, button);
		}

		public static bool TryPopEvent(out UiNativeEvent outEvent)
		{
			if (UiNativeApi.VspUI_PopEvent(out UiNativeApi.NativeUiEvent nativeEvent) == 0)
			{
				outEvent = default;
				return false;
			}
			outEvent = new UiNativeEvent(
				(UiEventType)nativeEvent.EventType,
				nativeEvent.Button,
				new LayoutHandle(nativeEvent.Widget),
				nativeEvent.X,
				nativeEvent.Y);
			return true;
		}

		public static int PendingEventCount => UiNativeApi.VspUI_GetPendingEventCount();
		public static LayoutHandle HoveredWidget => new LayoutHandle(UiNativeApi.VspUI_GetHoveredWidget());
		public static LayoutHandle PressedWidget => new LayoutHandle(UiNativeApi.VspUI_GetPressedWidget());
	}

	/// <summary>
	/// The C# immediate-mode command buffer: Button()/Label()/... push POD
	/// commands here during a frame, and the whole buffer is submitted to the
	/// native UI once, in Submit(). This is the managed half of the design's
	/// WidgetCommand contract; the native side turns the commands into the
	/// DrawList the renderer consumes.
	/// </summary>
	public sealed class WidgetCommandBuffer
	{
		public enum Kind : uint { Rect, Text, Texture, ClipPush, ClipPop }

		public readonly struct Command
		{
			internal Command(Kind kind, float x, float y, float width, float height,
				float r, float g, float b, float a, uint texture, string? text, float cornerRadius)
			{
				Kind = kind; X = x; Y = y; Width = width; Height = height;
				R = r; G = g; B = b; A = a; Texture = texture; Text = text; CornerRadius = cornerRadius;
			}

			public Kind Kind { get; }
			public float X { get; }
			public float Y { get; }
			public float Width { get; }
			public float Height { get; }
			public float R { get; }
			public float G { get; }
			public float B { get; }
			public float A { get; }
			public uint Texture { get; }
			public string? Text { get; }
			public float CornerRadius { get; }
		}

		private readonly List<Command> commands = new();

		public int Count => commands.Count;

		public void PushRect(float x, float y, float width, float height, float r, float g, float b, float a, float cornerRadius = 0.0f)
		{
			commands.Add(new Command(Kind.Rect, x, y, width, height, r, g, b, a, 0, null, cornerRadius));
		}

		public void PushText(float x, float y, float width, float height, float r, float g, float b, float a, string text)
		{
			commands.Add(new Command(Kind.Text, x, y, width, height, r, g, b, a, 0, text, 0.0f));
		}

		public void PushTexture(uint texture, float x, float y, float width, float height, float r, float g, float b, float a)
		{
			commands.Add(new Command(Kind.Texture, x, y, width, height, r, g, b, a, texture, null, 0.0f));
		}

		public void PushClipRect(float x, float y, float width, float height)
		{
			commands.Add(new Command(Kind.ClipPush, x, y, width, height, 0, 0, 0, 0, 0, null, 0));
		}

		public void PopClipRect()
		{
			commands.Add(new Command(Kind.ClipPop, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0));
		}

		public void Clear() => commands.Clear();

		/// <summary>
		/// Submits every accumulated command to the native UI in one pass and
		/// clears the buffer for the next frame.
		/// </summary>
		public void Submit(int fontHandle)
		{
			foreach (Command command in commands)
			{
				switch (command.Kind)
				{
					case Kind.Rect:
						UiNativeApi.VspUI_PushRect(command.X, command.Y, command.Width, command.Height,
							command.R, command.G, command.B, command.A, command.CornerRadius);
						break;
					case Kind.Text:
						if (command.Text != null)
						{
							byte[] utf8 = Encoding.UTF8.GetBytes(command.Text);
							UiNativeApi.VspUI_PushText((uint)fontHandle, command.X, command.Y, command.Width, command.Height,
								command.R, command.G, command.B, command.A, utf8, utf8.Length);
						}
						break;
					case Kind.Texture:
						UiNativeApi.VspUI_PushTexture(command.Texture, command.X, command.Y, command.Width, command.Height,
							command.R, command.G, command.B, command.A, 0.0f, 0.0f, 1.0f, 1.0f);
						break;
					case Kind.ClipPush:
						UiNativeApi.VspUI_PushClipRect(command.X, command.Y, command.Width, command.Height);
						break;
					case Kind.ClipPop:
						UiNativeApi.VspUI_PopClipRect();
						break;
				}
			}
			commands.Clear();
		}
	}
}
