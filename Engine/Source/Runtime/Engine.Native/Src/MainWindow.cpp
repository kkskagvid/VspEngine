#include "Core/RuntimePCH.h"
#include "Engine.Native/MainWindow.h"

#include "Core/Application.h"
#include "Core/Events/WindowEvents.h"
#include "Core/Input/InputManager.h"
#include "Core/Logging/Log.h"
#include "Core/Viewport.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "MainWindow";

	MainWindow::~MainWindow()
	{
		Close();
	}

	void MainWindow::Close()
	{
		if (m_Window)
		{
			m_Window->SetEventCallback({});
			m_Window->Destroy();
			m_Window.reset();
		}
	}

	bool MainWindow::Open(const WindowProperties& properties)
	{
		m_Window = Window::Create(properties);
		if (!m_Window || !m_Window->IsValid())
			return false;

		m_Window->SetEventCallback([this](Event& event) { OnEvent(event); });
		Application::PublishWindowTitle(properties.Title);
		RefreshSize();
		return true;
	}

	bool MainWindow::PumpEvents()
	{
		m_Window->Update();
		return !m_Closed && m_Window->IsValid();
	}

	bool MainWindow::RefreshSize()
	{
		// Display mode changes can suppress resize events. Read the final size once.
		int width = 0, height = 0;
		m_Window->GetClientSize(width, height);
		const auto w = static_cast<uint32>(width);
		const auto h = static_cast<uint32>(height);
		if (w == Application::GetWindowWidth() && h == Application::GetWindowHeight())
			return false;

		Application::PublishWindowSize(w, h);
		Viewport::PublishWindowExtent(w, h);
		return true;
	}

	void MainWindow::OnEvent(Event& event)
	{
		if (event.IsInCategory(EventCategory::Input))
		{
			InputManager::Get().OnEvent(event);
			return;
		}

		switch (event.GetEventType())
		{
		case EventType::WindowMove:
		{
			const auto& move = static_cast<const WindowMoveEvent&>(event);
			Application::PublishWindowPosition(move.positionX, move.positionY);
			LOG_DEBUG(kLogTag, "The window was moved to ({}, {}).", move.positionX, move.positionY);
			break;
		}
		case EventType::WindowFocus:
		{
			const bool focused = static_cast<const WindowFocusEvent&>(event).isFocused;
			Application::PublishWindowFocus(focused);
			LOG_DEBUG(kLogTag, "The window {}.", focused ? "gained focus" : "lost focus");
			break;
		}
		case EventType::WindowResize:
		{
			const auto& size = static_cast<const WindowResizeEvent&>(event);
			LOG_DEBUG(kLogTag, "The window was resized to {}x{}.", size.width, size.height);
			break;
		}
		case EventType::WindowClose:
			m_Closed = true;
			Application::RequestExit(Application::ExitReason::WindowClosed);
			LOG_INFO(kLogTag, "The window was closed; an ordered shutdown was requested.");
			break;
		default:
			break;
		}
	}
}
