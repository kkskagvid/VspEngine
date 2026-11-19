#include "Core/RuntimePCH.h"

#include <cstring>
#include <functional>
#include <memory>

#include "EngineHost/WindowHost.h"
#include "Core/Application.h"
#include "Core/Input/InputManager.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/String/VspStringFormat.h"
#include "Core/Templates/Delegate.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "WindowHost";

	namespace
	{
		// Appends one line to the self-test report and counts it.
		void AppendCheck(VspString& outReport, bool bHasPassed, const char* pDescription, int32& nCheckCount, int32& nFailedCheckCount)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}

			outReport.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			outReport.Append(pDescription);
			outReport.Append("\n");
		}
	}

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
		m_IsRunning = false;
	}

	// -------------------------------------------------------------------------
	// Self-test
	// -------------------------------------------------------------------------

	int32 RunWindowEventSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		VspString sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		// 1 - a move event carries WHERE the window went, and nothing else.
		WindowMoveEvent moveEvent(320, 240);
		AppendCheck(sReport,
			moveEvent.positionX == 320 && moveEvent.positionY == 240,
			"a move event carries the position it was made with",
			nCheckCount, nFailedCheckCount);

		// 2 - and it is an APPLICATION event: the window is not input.
		AppendCheck(sReport,
			moveEvent.GetEventType() == EventType::WindowMove &&
				moveEvent.GetCategory() == EventCategory::Application,
			"a move event is a window event of the application category",
			nCheckCount, nFailedCheckCount);

		// 3 - a focus event carries WHICH WAY the focus went.
		WindowFocusEvent focusedEvent(true);
		WindowFocusEvent unfocusedEvent(false);
		AppendCheck(sReport,
			focusedEvent.isFocused && !unfocusedEvent.isFocused,
			"a focus event carries the focus it was made with",
			nCheckCount, nFailedCheckCount);

		// 4 - it is an application event too, and its own type.
		AppendCheck(sReport,
			focusedEvent.GetEventType() == EventType::WindowFocus &&
				focusedEvent.GetCategory() == EventCategory::Application,
			"a focus event is a window event of the application category",
			nCheckCount, nFailedCheckCount);

		// 5 - the four window events are four distinct types: a listener for one
		//     is never handed another.
		AppendCheck(sReport,
			EventType::WindowClose != EventType::WindowResize &&
				EventType::WindowResize != EventType::WindowMove &&
				EventType::WindowMove != EventType::WindowFocus &&
				EventType::WindowFocus != EventType::WindowClose,
			"the window events are distinct event types",
			nCheckCount, nFailedCheckCount);

		// What the application answered BEFORE this check ran: the run's own window
		// has not been created yet, and the self-test must not leave the values it
		// wrote behind.
		const int32 nPreviousPositionX = Application::GetWindowPositionX();
		const int32 nPreviousPositionY = Application::GetWindowPositionY();
		const bool bWasFocused = Application::IsWindowFocused();

		// 6 - what the host publishes is what a game reads back.
		Application::PublishWindowPosition(128, 96);
		AppendCheck(sReport,
			Application::GetWindowPositionX() == 128 && Application::GetWindowPositionY() == 96,
			"a published window position is what the application answers",
			nCheckCount, nFailedCheckCount);

		// 7 - focus goes both ways.
		Application::PublishWindowFocus(false);
		const bool bReadUnfocused = !Application::IsWindowFocused();
		Application::PublishWindowFocus(true);
		AppendCheck(sReport,
			bReadUnfocused && Application::IsWindowFocused(),
			"published focus is what the application answers",
			nCheckCount, nFailedCheckCount);

		// 8 - publishing the window's place does not disturb the size and the title
		//     the engine published: the four values are separate records.
		const uint32 uWidth = Application::GetWindowWidth();
		const uint32 uHeight = Application::GetWindowHeight();
		const VspString sTitle = Application::GetWindowTitle();
		Application::PublishWindowPosition(7, 9);
		Application::PublishWindowFocus(false);
		AppendCheck(sReport,
			Application::GetWindowWidth() == uWidth &&
				Application::GetWindowHeight() == uHeight &&
				Application::GetWindowTitle() == sTitle,
			"publishing a position or a focus leaves the size and the title alone",
			nCheckCount, nFailedCheckCount);

		Application::PublishWindowPosition(nPreviousPositionX, nPreviousPositionY);
		Application::PublishWindowFocus(bWasFocused);

		sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

		const size_t nReportByteCount = sReport.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return nFailedCheckCount;
	}
}
