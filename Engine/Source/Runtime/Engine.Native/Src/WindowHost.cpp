#include "Core/RuntimePCH.h"

#include <cstring>
#include <functional>
#include <memory>

#include "Engine.Native/WindowHost.h"
#include "Core/Application.h"
#include "Core/Input/InputManager.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/String/StringFormat.h"
#include "Core/Templates/Delegate.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "WindowHost";

	WindowHost::WindowHost(const WindowHostArguments& args)
		: WindowHost(args, WindowProperties(
			EngineSettings::Get().Window.sTitle,
			EngineSettings::Get().Window.uWidth,
			EngineSettings::Get().Window.uHeight))
	{
	}

	WindowHost::WindowHost(const WindowHostArguments& args, const WindowProperties& windowProperties)
	{
		m_Window = Window::Create(windowProperties);
		if (!m_Window)
		{
			// The one thing an application cannot run without: report it here, in
			// the function that detected it, so the caller's "the window is not
			// valid" is a consequence rather than the only evidence.
			LOG_ERROR(kLogTag, "The application window '{}' ({}x{}) could not be created.",
				windowProperties.Title.GetData(), windowProperties.Width, windowProperties.Height);
			return;
		}

		m_Window->SetEventCallback(std::bind(&WindowHost::OnEvent, this, std::placeholders::_1));
		m_EventDispatcher.AddListener<WindowResizeEvent>(std::bind(&WindowHost::OnWindowResize, this, std::placeholders::_1));
		m_EventDispatcher.AddListener<WindowMoveEvent>(std::bind(&WindowHost::OnWindowMove, this, std::placeholders::_1));
		m_EventDispatcher.AddListener<WindowFocusEvent>(std::bind(&WindowHost::OnWindowFocus, this, std::placeholders::_1));
		m_EventDispatcher.AddListener<WindowCloseEvent>(std::bind(&WindowHost::OnWindowClose, this, std::placeholders::_1));
	}

	void WindowHost::Update()
	{
		if (m_Window)
		{
			m_Window->Update();
		}
	}

	void WindowHost::OnEvent(Event& e)
	{
		m_EventDispatcher.Dispatch(e);

		// Forward input events into the engine-wide input state.
		const EventCategory eCategory = e.GetCategory();
		if ((eCategory & EventCategory::Input) != EventCategory::None)
		{
			InputManager::Get().OnEvent(e);
		}
	}

	void WindowHost::OnWindowResize(WindowResizeEvent& event)
	{
		// A resize is REPORTED here and acted on by whoever owns the presentation:
		// the renderer rebuilds its swapchain, and it does so at the top of the
		// next frame (see VulkanRenderer::ApplyPendingWindowSize) rather than from
		// inside this handler, because this handler runs from the message pump -
		// where a frame may still be in flight. What the window host owns is the
		// record of the size, so a caller that asks the window how big it is gets
		// the size the last event carried.
		m_nWindowWidth = static_cast<uint32>(event.width > 0 ? event.width : 0);
		m_nWindowHeight = static_cast<uint32>(event.height > 0 ? event.height : 0);

		LOG_DEBUG(kLogTag, "The window was resized to {}x{}.", m_nWindowWidth, m_nWindowHeight);
	}

	void WindowHost::OnWindowMove(WindowMoveEvent& event)
	{
		// The same contract as the size: the host keeps what the window SAID, and
		// the game-facing Application is told, so a game can read where its window
		// is without reaching the platform.
		m_nWindowX = event.positionX;
		m_nWindowY = event.positionY;
		Application::PublishWindowPosition(event.positionX, event.positionY);

		LOG_DEBUG(kLogTag, "The window was moved to ({}, {}).", m_nWindowX, m_nWindowY);
	}

	void WindowHost::OnWindowFocus(WindowFocusEvent& event)
	{
		m_bIsWindowFocused = event.isFocused;
		Application::PublishWindowFocus(event.isFocused);

		LOG_DEBUG(kLogTag, "The window {}.", event.isFocused ? "gained focus" : "lost focus");
	}

	void WindowHost::OnWindowClose(WindowCloseEvent & event)
	{
		// THE WINDOW'S CLOSE IS A SHUTDOWN REQUEST, not a local flag. It goes
		// through the engine's ONE shutdown entry, exactly as a game's
		// Application::RequestExit does, so the host runs the ordered teardown
		// (managed AppExit, script OnDestroy, log flush, runtime close) for a
		// window close just as for every other exit path. m_IsRunning stays the
		// "the window is gone" record this class owns.
		m_IsRunning = false;
		Application::RequestExit(Application::ExitReason::WindowClosed);

		LOG_INFO(kLogTag, "The window was closed; an ordered shutdown was requested.");
	}
}
