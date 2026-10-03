#include "RuntimePCH.h"

#include <functional>
#include <memory>

#include "WindowHost.h"
#include "Core/Input/InputManager.h"
#include "Core/Logging/Log.h"
#include "Templates/Delegate.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "WindowHost";

	WindowHost::WindowHost(const WindowHostArguments& args)
		: WindowHost(args, WindowProperties())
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

	void WindowHost::OnWindowClose(WindowCloseEvent & event)
	{
		m_IsRunning = false;
	}
}
