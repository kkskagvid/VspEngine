using System.Numerics;
using System.Text;

namespace VspEngine
{
	/// <summary>Unity-style polling input facade. State is owned by the native engine.</summary>
	public static class Input
	{
		/// <summary>True while the key is held down.</summary>
		public static bool GetKey(KeyCode key) => NativeApi.VspInput_IsKeyDown((int)key) != 0;

		/// <summary>True only on the frame the key went down.</summary>
		public static bool GetKeyDown(KeyCode key) => NativeApi.VspInput_WasKeyPressed((int)key) != 0;

		/// <summary>True only on the frame the key was released.</summary>
		public static bool GetKeyUp(KeyCode key) => NativeApi.VspInput_WasKeyReleased((int)key) != 0;

		/// <summary>True while the mouse button (0 = left, 1 = right, 2 = middle) is held down.</summary>
		public static bool GetMouseButton(int button) => NativeApi.VspInput_IsMouseButtonDown(button) != 0;

		/// <summary>True only on the frame the mouse button went down.</summary>
		public static bool GetMouseButtonDown(int button) => NativeApi.VspInput_WasMouseButtonPressed(button) != 0;

		/// <summary>True only on the frame the mouse button was released.</summary>
		public static bool GetMouseButtonUp(int button) => NativeApi.VspInput_WasMouseButtonReleased(button) != 0;

		/// <summary>Mouse cursor position in window client coordinates.</summary>
		public static Vector2 MousePosition =>
			new Vector2(NativeApi.VspInput_GetMousePositionX(), NativeApi.VspInput_GetMousePositionY());

		/// <summary>
		/// The characters typed since this was last called, as text, and it DRAINS
		/// the engine's queue: a typed character is an event, not a keystate, so
		/// exactly one reader gets it. The UI captures it once per frame and hands
		/// the same text to every widget that wants it.
		///
		/// Nothing is allocated when nothing was typed, which is the common frame.
		/// </summary>
		public static string ReadTypedText()
		{
			StringBuilder? typedText = null;
			uint codePoint = NativeApi.VspInput_PopTypedCharacter();
			while (codePoint != 0)
			{
				typedText ??= new StringBuilder(8);
				typedText.Append(char.ConvertFromUtf32((int)codePoint));
				codePoint = NativeApi.VspInput_PopTypedCharacter();
			}
			return typedText?.ToString() ?? string.Empty;
		}

		/// <summary>Mouse movement between the previous and the current frame.</summary>
		public static Vector2 MouseDelta =>
			new Vector2(NativeApi.VspInput_GetMouseDeltaX(), NativeApi.VspInput_GetMouseDeltaY());

		/// <summary>Mouse wheel scroll amount accumulated this frame.</summary>
		public static Vector2 MouseScroll =>
			new Vector2(NativeApi.VspInput_GetScrollX(), NativeApi.VspInput_GetScrollY());

		// -----------------------------------------------------------------
		// Modifier keys
		// -----------------------------------------------------------------

		/// <summary>
		/// True while the modifier is held. A generic modifier (Shift, Control,
		/// Alt, Super) is held while either of its sides is; a side is held only
		/// for itself.
		/// </summary>
		public static bool GetModifier(InputModifier modifier) =>
			NativeApi.VspInput_IsModifierDown((int)modifier) != 0;

		/// <summary>True only on the frame the modifier went down.</summary>
		public static bool GetModifierDown(InputModifier modifier) =>
			NativeApi.VspInput_WasModifierPressed((int)modifier) != 0;

		/// <summary>True only on the frame the modifier was released.</summary>
		public static bool GetModifierUp(InputModifier modifier) =>
			NativeApi.VspInput_WasModifierReleased((int)modifier) != 0;

		/// <summary>True while any shift, control, alt or platform key is held.</summary>
		public static bool IsAnyModifierDown => NativeApi.VspInput_IsAnyModifierDown() != 0;

		// -----------------------------------------------------------------
		// Raw input
		// -----------------------------------------------------------------

		/// <summary>
		/// Whether this platform can report the mouse DEVICE's own movement - the
		/// movement with the cursor, its screen edges and the pointer's
		/// acceleration left out of it. A platform without it keeps working:
		/// <see cref="RawMouseDelta"/> then equals <see cref="MouseDelta"/>.
		/// </summary>
		public static bool IsRawInputAvailable => NativeApi.VspInput_IsRawInputAvailable() != 0;

		/// <summary>True once raw input was asked for AND the platform accepted.</summary>
		public static bool IsRawInputEnabled => NativeApi.VspInput_IsRawInputEnabled() != 0;

		/// <summary>
		/// Asks the engine for the device's own movement and reports whether the
		/// request was accepted. A run that cannot have it (a platform without raw
		/// input, a window that is not there yet) returns false and leaves
		/// <see cref="MouseDelta"/> as the answer - which is why the two are
		/// different properties and not one.
		/// </summary>
		public static bool SetRawInputEnabled(bool isEnabled) =>
			NativeApi.VspInput_SetRawInputEnabled(isEnabled ? 1 : 0) != 0;

		/// <summary>
		/// The device's own movement this frame while raw input is enabled and
		/// available; otherwise the cursor-derived delta, so a caller always reads
		/// a movement.
		/// </summary>
		public static Vector2 RawMouseDelta =>
			new Vector2(NativeApi.VspInput_GetRawMouseDeltaX(), NativeApi.VspInput_GetRawMouseDeltaY());
	}
}
