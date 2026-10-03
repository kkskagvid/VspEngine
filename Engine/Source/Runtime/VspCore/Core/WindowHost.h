#pragma once

#include <memory>

#include "Core/Core.h"
#include "Core/Window.h"
#include "Core/Templates/ArrayList.h"
#include "Core/String/VspString.h"
#include "Events/WindowEvents.h"
#include "Events/EventDispatcher.h"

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

	private:
		void OnWindowResize(WindowResizeEvent& event);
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
	};
#pragma warning(pop)
}
