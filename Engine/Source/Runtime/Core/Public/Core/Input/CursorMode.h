#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// CursorMode
	// -------------------------------------------------------------------------
	// How the mouse pointer behaves while a game is played. The engine owns the
	// pointer's freedom of movement, which is what a camera the mouse turns needs:
	// while the pointer is LOCKED it is hidden and put back at the centre of the
	// window after every frame, so what it reports is a movement of the HAND and
	// never runs out of screen.
	//
	// It sits beside KeyCode.h because it is VOCABULARY, not state: the input
	// manager acts on it, Classes/Cursor answers with it, and the script backend
	// exports marshal it as an integer - so managed VspEngine.CursorMode mirrors
	// these values and changing one changes both.
	// -------------------------------------------------------------------------
	enum class CursorMode : uint32
	{
		// The ordinary pointer: visible, and free to leave the window.
		Visible = 0,

		// Visible, but held inside the window's client area.
		Confined = 1,

		// Hidden, and recentred after every frame: the mode a mouse look uses.
		Locked = 2,
	};
}
