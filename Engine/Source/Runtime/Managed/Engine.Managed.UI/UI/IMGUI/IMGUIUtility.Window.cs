namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// WINDOW FOCUS for immediate mode: which one of the windows a caller draws is
	/// the one in FRONT.
	///
	/// WHY IT LIVES HERE. A window is a rectangle that survives the frame, which is
	/// the caller's business (VspEditor.EditorWindow), but WHICH window the pointer
	/// last took is a fact about this frame's interaction - and the same fact decides
	/// both what the pointer acts on and what is drawn last. Keeping it here means
	/// the layer that owns the windows has ONE number to raise a window by instead
	/// of a second hit-test of its own.
	///
	/// THE RULE: the window that was clicked comes to the front. A caller calls
	/// <see cref="SetWindowFocus"/> when one of its windows took this frame's press
	/// and draws its windows bottom to top by that number, so the window a person
	/// just clicked is the one nothing else covers.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>The window in front, or <see cref="InvalidId"/> while none was clicked yet.</summary>
		public int FocusedWindowId { get; private set; } = InvalidId;

		/// <summary>
		/// Raises a window: it becomes the one in front. A caller calls it on the
		/// frame its window took the press, so the layer's answer and the drawn order
		/// are the same fact.
		/// </summary>
		public void SetWindowFocus(int windowId) => FocusedWindowId = windowId;

		/// <summary>True while the given window is the one in front.</summary>
		public bool IsWindowFocused(int windowId) => windowId != InvalidId && FocusedWindowId == windowId;

		/// <summary>Forgets the focused window (a window was closed, or a new frame's chrome began).</summary>
		public void ClearWindowFocus() => FocusedWindowId = InvalidId;
	}
}
