#pragma once

#include <memory>

#include "Core/Core.h"
#include "Core/Window.h"
#include "Core/Templates/ArrayList.h"
#include "Core/String/VspString.h"
#include "Core/Events/WindowEvents.h"
#include "Core/Events/EventDispatcher.h"

namespace Vsp
{
	struct WindowHostArguments
	{
		ArrayList<VspString> ArgsName;
		ArrayList<VspString> Args;
	};

	// Owns the window, pumps its messages and routes the resulting events:
	// input events are forwarded into the InputManager, window events are
	// dispatched to the registered listeners.
#pragma warning(push)
#pragma warning(disable : 4251)   // Member classes without dll-interface: window + dispatcher.
	class RUNTIME_API WindowHost
	{
	public:
		WindowHost(const WindowHostArguments& args);
		WindowHost(const WindowHostArguments& args, const WindowProperties& windowProperties);
		bool IsRunning() { return m_IsRunning; }

		void Update();
		void OnEvent(Event& e);

		Window* GetWindow() const { return m_Window.get(); }

		// Where the last move event put the window, in screen pixels.
		int32 GetWindowX() const { return m_nWindowX; }
		int32 GetWindowY() const { return m_nWindowY; }

		// True while the window reports focus. It starts true: a window that has
		// said nothing yet is the one the user is looking at.
		bool IsWindowFocused() const { return m_bIsWindowFocused; }

	private:
		void OnWindowResize(WindowResizeEvent& event);
		void OnWindowMove(WindowMoveEvent& event);
		void OnWindowFocus(WindowFocusEvent& event);
		void OnWindowClose(WindowCloseEvent& event);

	private:
		bool m_IsRunning = true;
		EventDispatcher m_EventDispatcher;
		std::unique_ptr<Window> m_Window;

		// The size the last resize event carried. The window host owns the RECORD
		// of the size; rebuilding the swapchain belongs to the renderer, which
		// does it at the top of the next frame rather than from a message handler.
		uint32 m_nWindowWidth = 0;
		uint32 m_nWindowHeight = 0;

		// The position and the focus the platform window last reported. They are
		// records of what the window SAID, exactly like the size above, and they
		// are the same values the game-facing Application publishes.
		int32 m_nWindowX = 0;
		int32 m_nWindowY = 0;
		bool m_bIsWindowFocused = true;
	};
#pragma warning(pop)

	// Runs the window-event checks: what a move and a focus event carry, and
	// what the game-facing Application answers after they are published. Writes
	// one PASS/FAIL line per check and a summary into the buffer, and returns
	// the number of checks that FAILED (0 when everything answered).
	RUNTIME_API int32 RunWindowEventSelfTest(char* pOutUtf8, int32 nCapacityBytes);
}
