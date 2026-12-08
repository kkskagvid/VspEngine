#pragma once

#include "Core/Core.h"
#include "Core/Input/CursorMode.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Cursor
	// -------------------------------------------------------------------------
	// THE POINTER, as a game reaches it: a facade over the manager that owns the
	// state (Core/Input/InputManager), in the same shape as Classes/Input.
	//
	// TWO QUESTIONS, TWO ANSWERS, and the difference matters:
	//
	//   * GetMode() is what the game ASKED FOR. It is kept from frame to frame and
	//     survives the window losing focus, because the engine re-applies it when
	//     the window comes back;
	//   * IsPointerTaken() is what is ACTUALLY happening right now - the request,
	//     if the run allows it AND the window is the one the player is working in.
	//
	// A game that draws its own pointer must ask the SECOND one. An interface that
	// hides its pointer because it asked for a lock - while the run refused it -
	// leaves the player with no pointer at all.
	//
	// Nothing here throws and nothing is stored here.
	// -------------------------------------------------------------------------
	class RUNTIME_API Cursor
	{
	public:
		// What the game asked for; it is re-applied every frame.
		static CursorMode GetMode();
		static void SetMode(CursorMode eMode);

		// What is happening: the pointer is hidden and recentred after every frame.
		static bool IsPointerTaken();

		// Whether a game may take the pointer at all. False for an automated run on
		// someone's desktop, which must leave the machine's pointer alone.
		static bool IsPointerAllowed();
		static void SetPointerAllowed(bool bIsAllowed);
	};
}
