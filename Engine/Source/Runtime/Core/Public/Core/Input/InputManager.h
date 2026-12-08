#pragma once

#include "Core/Core.h"
#include "Core/Events/Event.h"
#include "Core/Input/CursorMode.h"
#include "Core/Input/KeyCode.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// InputManager
	// -------------------------------------------------------------------------
	// Engine-wide input state. Window messages arrive as events, this class
	// turns them into pollable state:
	//   - IsKeyDown / WasKeyPressed / WasKeyReleased   (keyboard)
	//   - IsModifierDown / edges, for Shift, Control, Alt and the platform key,
	//     each BOTH as a generic modifier and per SIDE (left / right)
	//   - mouse button equivalents, cursor position, movement delta, wheel
	//   - RAW mouse movement: the device's own movement, independent of where the
	//     cursor is and of the screen edges (see the raw-input section below)
	//   - a queue of typed Unicode characters
	// Edge state (pressed/released), the mouse delta and the wheel accumulate
	// during a frame and are cleared by EndInputFrame(), so scripts always see
	// one consistent snapshot per frame.
	//
	// CROSS-PLATFORM RULE: the state this class reports means the same thing on
	// every platform, and the platform supplies it through events. A platform that
	// cannot report the side of a modifier, or has no raw input at all, says so
	// (IsModifierDown(generic) still answers, IsRawInputAvailable() returns false)
	// instead of quietly reporting something different.
	//
	// The FRAME itself belongs to GameEngine (Core/Engine.h), which opens
	// and closes this input window as part of the frame it owns - the input
	// system never decides where a frame starts or ends.
	// -------------------------------------------------------------------------
	class RUNTIME_API InputManager
	{
	public:
		static constexpr int32 k_nKeyStateCount = 256;
		static constexpr int32 k_nMouseButtonCount = 8;
		static constexpr int32 k_nTypedCharacterQueueCapacity = 64;

		// -----------------------------------------------------------------
		// Cursor
		// -----------------------------------------------------------------
		// How the pointer behaves while the game is played. The vocabulary lives in
		// Core/Input/CursorMode.h, beside KeyCode.h, because it is shared: this
		// manager acts on it and Classes/Cursor is what code and scripts ask.
		// -----------------------------------------------------------------

		static InputManager& Get();

		// -------- Input accumulation window --------
		// The window in which the events of ONE engine frame accumulate. It is
		// opened and closed by GameEngine::BeginFrame / EndFrame - the frame has
		// one owner - and these two calls are the input half of it:
		//
		//   BeginInputFrame()  opens the window. Nothing to reset: the previous
		//                      frame's edges were already cleared when it ended,
		//                      and the state a game keeps reading (is the key
		//                      held?) survives from frame to frame.
		//   EndInputFrame()    closes it: the per-frame edges, the mouse delta,
		//                      the wheel and the unread typed characters are
		//                      cleared, and a locked cursor is recentred for the
		//                      next frame - after everyone who reads the mouse
		//                      this frame has read it.
		//
		// Window messages must be pumped BETWEEN the two, which is what makes
		// them belong to exactly one frame.
		void BeginInputFrame();
		void EndInputFrame();

		// -------- Cursor --------
		// The window the pointer belongs to. The host sets it once, when the
		// window exists; without one the cursor calls do nothing at all.
		// Setting it also asks the platform whether raw input is available for it
		// (see the raw-input section below), because a capability question needs a
		// window to be asked about.
		void SetCursorWindowHandle(void* pWindowHandle);
		void* GetCursorWindowHandle() const { return m_pCursorWindowHandle; }

		// What the game ASKED FOR. It is re-applied every frame, so it survives the
		// window losing focus and coming back.
		CursorMode GetCursorMode() const { return m_eCursorMode; }
		void SetCursorMode(CursorMode eCursorMode);

		// What is ACTUALLY happening: the pointer is hidden and recentred every
		// frame. That needs three things at once - the game asking for Locked, the
		// run allowing it, and the window being the one the player is working in -
		// and ApplyCursorMode() is what decides it. A caller that draws its own
		// pointer asks THIS, not GetCursorMode(): asking for a lock that was
		// refused would leave the player with no pointer at all.
		bool IsPointerTaken() const { return m_bIsCursorLocked; }

		// Whether a game may take the pointer at all. True for a player at the
		// controls; a run that must leave the machine alone - an automated test on
		// someone's desktop - turns it off, and a game asking for a locked cursor
		// then keeps the ordinary one (which the engine says once, in the log).
		bool IsCursorLockAllowed() const { return m_bIsCursorLockAllowed; }
		void SetCursorLockAllowed(bool bIsCursorLockAllowed);

		// Forwards engine events into the input state.
		void OnEvent(Event& eEvent);

		// -------- Keyboard --------
		bool IsKeyDown(KeyCode eKey) const;
		bool WasKeyPressed(KeyCode eKey) const;
		bool WasKeyReleased(KeyCode eKey) const;

		// -------- Modifier keys --------
		// Answered from the key state of the frame, so a modifier that is held
		// while its own edge happened in an earlier frame still reads as down, and
		// a generic query cannot be broken by a keyboard that reports only the
		// specific keys (or the other way round).
		bool IsModifierDown(InputModifier eModifier) const;
		bool WasModifierPressed(InputModifier eModifier) const;
		bool WasModifierReleased(InputModifier eModifier) const;

		// True while any shift / control / alt is held: the shortcut every caller
		// would otherwise write itself.
		bool IsAnyModifierDown() const;

		// -------- Raw input (device-relative movement) --------
		// Raw input is what a mouse-look wants: the movement of the DEVICE, in
		// device units, whether or not the cursor could move - no screen edge, no
		// pointer acceleration, and no recentring trick needed to keep it going.
		//
		// It is a capability, not a guarantee: a platform (or a run) that cannot
		// provide it answers false everywhere, IsRawInputAvailable() says so, and
		// the raw delta then equals the cursor-derived delta - which is the same
		// measurement in pixels, and the documented fallback rather than a
		// silently different one.
		bool IsRawInputAvailable() const { return m_bIsRawInputAvailable; }
		bool IsRawInputEnabled() const { return m_bIsRawInputEnabled; }

		// Asks the platform to start (or stop) reporting raw input for the window
		// the pointer belongs to. Returns true when the request was accepted; the
		// caller can always keep reading the cursor-derived delta.
		bool SetRawInputEnabled(bool bIsEnabled);

		float GetRawMouseDeltaX() const { return m_fRawMouseDeltaX; }
		float GetRawMouseDeltaY() const { return m_fRawMouseDeltaY; }

		// Report of the platform's raw-input capability, made once when the window
		// is set (a platform without raw input leaves it false).
		void SetRawInputAvailable(bool bIsAvailable) { m_bIsRawInputAvailable = bIsAvailable; }

		// -------- Mouse --------
		bool IsMouseButtonDown(int32 nButton) const;
		bool WasMouseButtonPressed(int32 nButton) const;
		bool WasMouseButtonReleased(int32 nButton) const;

		float GetMousePositionX() const { return m_fMousePositionX; }
		float GetMousePositionY() const { return m_fMousePositionY; }
		float GetMouseDeltaX() const { return m_fMouseDeltaX; }
		float GetMouseDeltaY() const { return m_fMouseDeltaY; }

		// Forgets where the pointer was, so the NEXT position reported for it reads
		// as the first one and produces no delta. A scheduled run places the
		// pointer at absolute positions, and measuring the first of them against
		// wherever the user's own pointer happened to be would make the run depend
		// on the machine it started on - which is the one thing a reproducible run
		// must not do.
		void ForgetMousePosition();

		// -------- Scripted mouse input (automation) --------
		// A run whose pointer positions are SCHEDULED (--mouse, or the same steps in
		// launch.yaml) is driven BY that schedule. A hand on the mouse would make
		// the run depend on the machine it started on, so while scripted input is
		// active a mouse message that is not one of the schedule's own positions
		// updates nothing: the schedule is the input.
		void SetScriptedMouseInputEnabled(bool bIsEnabled);

		// Names a position the schedule is about to post, so the message it
		// produces is recognised as the schedule's rather than the user's. Up to
		// k_nScriptedPositionCount positions may be outstanding at once, which
		// covers every step one frame can be due.
		static constexpr uint32 k_nScriptedPositionCount = 4;
		void ExpectScriptedMousePosition(int32 nClientX, int32 nClientY);
		float GetScrollX() const { return m_fScrollX; }
		float GetScrollY() const { return m_fScrollY; }

		// -------- Typed characters --------
		// Pops the oldest typed code point; returns false when the queue is empty.
		bool PopTypedCharacter(uint32& outCodePoint);

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		InputManager() = default;

		// Pushes the current mode onto the platform: the pointer's visibility and
		// whether it is held inside the window. Called when the mode changes and
		// again every frame, so a window that was in the background catches up by
		// itself as soon as it is not.
		void ApplyCursorMode();

		void HandleKeyPressed(int32 nKeyCode, int32 nRepeatCount);
		void HandleKeyReleased(int32 nKeyCode);
		void HandleMouseMoved(float fPositionX, float fPositionY);
		void HandleRawMouseMoved(float fDeltaX, float fDeltaY);
		void HandleMouseButtonPressed(int32 nButton);
		void HandleMouseButtonReleased(int32 nButton);
		void HandleMouseScrolled(float fOffsetX, float fOffsetY);
		void HandleCharacterTyped(uint32 uCodePoint);

		static bool IsValidKeyIndex(int32 nKeyCode) { return nKeyCode >= 0 && nKeyCode < k_nKeyStateCount; }
		static bool IsValidButtonIndex(int32 nButton) { return nButton >= 0 && nButton < k_nMouseButtonCount; }

		// Keyboard state: held / pressed-this-frame / released-this-frame.
		bool m_bKeyDownStates[k_nKeyStateCount] = {};
		bool m_bKeyPressedEdges[k_nKeyStateCount] = {};
		bool m_bKeyReleasedEdges[k_nKeyStateCount] = {};

		// Mouse button state: held / pressed-this-frame / released-this-frame.
		bool m_bMouseButtonDownStates[k_nMouseButtonCount] = {};
		bool m_bMouseButtonPressedEdges[k_nMouseButtonCount] = {};
		bool m_bMouseButtonReleasedEdges[k_nMouseButtonCount] = {};

		float m_fMousePositionX = 0.0f;
		float m_fMousePositionY = 0.0f;
		bool m_bIsScriptedMouseInputEnabled = false;
		uint32 m_nScriptedPositionHead = 0;
		uint32 m_nScriptedPositionCount = 0;
		float m_vScriptedPositionX[k_nScriptedPositionCount] = {};
		float m_vScriptedPositionY[k_nScriptedPositionCount] = {};

		float m_fMouseDeltaX = 0.0f;
		float m_fMouseDeltaY = 0.0f;
		float m_fScrollX = 0.0f;
		float m_fScrollY = 0.0f;
		bool m_bHasMousePosition = false;

		// Raw input: the device's own movement, accumulated for the frame, and the
		// capability the platform reported for the window that is being read.
		float m_fRawMouseDeltaX = 0.0f;
		float m_fRawMouseDeltaY = 0.0f;
		bool m_bIsRawInputAvailable = false;
		bool m_bIsRawInputEnabled = false;

		// Window the pointer belongs to, and how it is allowed to behave.
		void* m_pCursorWindowHandle = nullptr;
		CursorMode m_eCursorMode = CursorMode::Visible;

		// Where the engine last put the pointer while the cursor was locked. A move
		// that reports exactly this place is the engine's own recentring rather
		// than a movement of the hand, and turns nothing.
		float m_fCursorCentreX = 0.0f;
		float m_fCursorCentreY = 0.0f;
		bool m_bHasCursorCentre = false;

		// What the pointer is doing right now, so the mode is only pushed onto the
		// platform - and reported - when it actually changes.
		bool m_bIsCursorLocked = false;

		// Host policy: whether a game is allowed to take the pointer.
		bool m_bIsCursorLockAllowed = true;

		// True once the engine has explained that it kept the pointer because the
		// run does not allow taking it, so the line is written once and not per frame.
		bool m_bHasReportedLockRefusal = false;

		// Ring buffer of typed Unicode code points.
		uint32 m_TypedCharacterQueue[k_nTypedCharacterQueueCapacity] = {};
		uint32 m_nTypedCharacterCount = 0;
		uint32 m_nTypedCharacterReadIndex = 0;
	};
}
