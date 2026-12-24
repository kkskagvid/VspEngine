#pragma once

#include "Core/Window.h"

namespace Vsp
{
	class MainWindow
	{
	public:
		~MainWindow();
		void Close();
		bool Open(const WindowProperties& properties);
		bool PumpEvents();
		bool RefreshSize();
		void* NativeHandle() const { return m_Window->GetNativeWindowHandle(); }

	private:
		void OnEvent(Event& event);

		std::unique_ptr<Window> m_Window;
		bool m_Closed = false;
	};
}
