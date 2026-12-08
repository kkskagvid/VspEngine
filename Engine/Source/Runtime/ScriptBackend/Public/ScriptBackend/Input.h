#pragma once

#include "Core/Core.h"
#include "Core/Input/KeyCode.h"
#include "Core/Math/Vector2.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Input
	// -------------------------------------------------------------------------
	// The engine's INPUT API, as the rest of the engine and every script reaches
	// it. It is a facade and nothing else: the state it answers about is owned by
	// Core/Input/InputManager, which turns the window's events into it, and the
	// two calls that bound a frame are driven by GameEngine (Core/Engine.h).
	//
	// Why the facade exists at all: InputManager is a Core service with a
	// frame-scoped lifecycle, and Classes/ is the layer game code and scripts are
	// written against. Naming the queries ONCE, here, is what keeps a script, an
	// editor panel and the engine's own demo asking the same question the same way
	// instead of three of them reading the manager differently.
	//
	// What it answers, and what it means:
	//   * a KEY is down / went down / came up this frame (KeyCode);
	//   * a MODIFIER is down / went down / came up, both GENERICALLY (Shift) and
	//     per SIDE (LeftShift, RightShift), so one shortcut can accept either
	//     shift while another tells them apart;
	//   * the POINTER: its client position, the movement between this frame and
	//     the previous one, and the wheel;
	//   * RAW input: whether the platform can report the DEVICE's own movement
	//     (independent of the cursor, of the screen edges and of the pointer's
	//     acceleration), whether it was asked for, and the movement itself.
	//
	// Every query reports the state of the CURRENT frame; the edges and the
	// movement are cleared once the frame ends, so two scripts in one frame can
	// never disagree about what happened.
	//
	// Nothing here throws and nothing is stored here.
	// -------------------------------------------------------------------------
	class RUNTIME_API Input
	{
	public:
		// -------- Keyboard --------
		static bool IsKeyDown(KeyCode eKey);
		static bool WasKeyPressed(KeyCode eKey);
		static bool WasKeyReleased(KeyCode eKey);

		// -------- Modifier keys --------
		// A generic modifier (Shift, Control, Alt, Super) is down while EITHER of
		// its sides is; a side is down only for itself.
		static bool IsModifierDown(InputModifier eModifier);
		static bool WasModifierPressed(InputModifier eModifier);
		static bool WasModifierReleased(InputModifier eModifier);
		static bool IsAnyModifierDown();

		// -------- Mouse --------
		static bool IsMouseButtonDown(int32 nButton);
		static bool WasMouseButtonPressed(int32 nButton);
		static bool WasMouseButtonReleased(int32 nButton);

		// Client position of the pointer, in pixels.
		static float GetMousePositionX();
		static float GetMousePositionY();

		// Movement between the previous frame and this one, in pixels of cursor
		// movement. This is the number a camera turns by unless it asked for raw
		// input: it stops at the edge of the screen, which is why a mouse look
		// either locks the cursor (InputManager::CursorMode::Locked) or reads the
		// raw delta below instead.
		static float GetMouseDeltaX();
		static float GetMouseDeltaY();

		// -------- Raw input --------
		// IsRawInputAvailable() is a property of the platform and the window;
		// SetRawInputEnabled() asks for it and reports whether the request was
		// accepted. While it is enabled and available, the raw delta is the
		// device's own movement; everywhere else it equals the cursor-derived
		// delta, so a caller that reads it always reads a movement.
		static bool IsRawInputAvailable();
		static bool IsRawInputEnabled();
		static bool SetRawInputEnabled(bool bIsEnabled);
		static float GetRawMouseDeltaX();
		static float GetRawMouseDeltaY();

		// -------- Wheel --------
		static float GetScrollX();
		static float GetScrollY();

		// -------- Typed text --------
		// Pops the oldest typed code point of the frame; false when none is left.
		static bool PopTypedCharacter(uint32& outCodePoint);
	};
}
