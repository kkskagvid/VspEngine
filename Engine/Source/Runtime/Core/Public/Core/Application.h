#pragma once

#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Application
	// -------------------------------------------------------------------------
	// THE RUN ITSELF, as a game reaches it: the window it draws into, and whether
	// it is still going.
	//
	// Two halves, and the names say which is which:
	//
	//   * the ENGINE PUBLISHES. PublishWindowSize/PublishWindowTitle are called by
	//     GameEngine when the window is created and when it is resized, because the
	//     engine is the only thing that sees the platform window;
	//   * a GAME READS. The size, the aspect ratio and the title answer "what is
	//     the window doing" without the rest of the engine - and every script -
	//     having to reach the platform to find out. A game may also ASK for the run
	//     to end with RequestExit.
	//
	// It owns NO window: Core/WindowHost does, and this class holds only what that
	// host last published plus the run flag.
	//
	// Nothing throws and nothing is allocated. The values live in one place, so
	// "the window is 1280x720" is answered the same way everywhere.
	// -------------------------------------------------------------------------
	class RUNTIME_API Application
	{
	public:
		// -------- A game reads --------

		// The window's client area, in pixels. 0 until the engine has published it.
		static uint32 GetWindowWidth();
		static uint32 GetWindowHeight();

		// Width / height, or 0 when the height is 0 - which is what a caller that
		// divides by it wants, instead of an infinity.
		static float GetAspectRatio();

		// The window's title, as the configuration named it.
		static const String& GetWindowTitle();

		// Where the window sits on the desktop, in screen pixels, as the last move
		// event reported it. 0 until the engine has published a position.
		static int32 GetWindowPositionX();
		static int32 GetWindowPositionY();

		// True while the platform window reports focus. It starts true: a run whose
		// window has not said otherwise is the one the user is looking at.
		static bool IsWindowFocused();

		// False once the run has been asked to end, or the window was closed.
		static bool IsRunning();

		// -----------------------------------------------------------------
		// The one shutdown entry (M-12)
		// -----------------------------------------------------------------
		// WHY a run is ending. The numeric values are part of the host ABI: the
		// EngineHost POD header mirrors them (EngineHostExitReason), and the
		// managed bridge receives the same number in its AppExit notification.
		enum class ExitReason : int32
		{
			Unknown = 0,
			WindowClosed = 1,
			ApplicationRequest = 2,
			FrameBudget = 3,
			FatalError = 4,
			External = 5,
		};

		// The HOST installs this handler once (EngineHost's public face is
		// EngineHost_RequestExit). It records the reason and, for
		// ExitReason::FatalError, runs the ORDERED TEARDOWN SYNCHRONOUSLY before it
		// returns - which is what lets the fatal path log, save the log, tear down
		// and only then terminate the process. Returns true when the host accepted
		// the request.
		using ExitRequestHandler = bool (*)(void* pHandlerUserData, ExitReason eReason);

		static void SetExitRequestHandler(ExitRequestHandler pHandler, void* pHandlerUserData);

		// Asks the run to end AFTER the frame in flight. The engine finishes the
		// frame it is in - so the input edges and the frame bookkeeping stay
		// balanced - and then leaves the loop. Every exit path calls THIS with its
		// reason: the window's close event, a game's RequestExit, the frame budget
		// and the fatal-error path. The first reason wins; a later request (for
		// example a window close while a fatal error is tearing down) cannot
		// rewrite why the run is ending.
		static bool RequestExit(ExitReason eReason);

		// The compatibility spelling of RequestExit(ExitReason::ApplicationRequest).
		static void RequestExit();

		// The recorded reason, or Unknown before anything asked the run to end.
		static ExitReason GetExitReason();

		// -------- The engine publishes --------
		static void PublishWindowSize(uint32 uWidth, uint32 uHeight);
		static void PublishWindowTitle(const String& sTitle);
		static void PublishWindowPosition(int32 nPositionX, int32 nPositionY);
		static void PublishWindowFocus(bool bIsFocused);
	};
}
