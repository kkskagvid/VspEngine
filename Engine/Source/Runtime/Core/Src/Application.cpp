#include "Core/RuntimePCH.h"

#include "Core/Application.h"

namespace Vsp
{
	namespace
	{
		// The published state. Function-local statics, so a read made from another
		// translation unit's static initializer cannot see a value that was never
		// written - it sees the default instead.
		uint32& GetWindowWidthStorage()
		{
			static uint32 s_uWindowWidth = 0u;
			return s_uWindowWidth;
		}

		uint32& GetWindowHeightStorage()
		{
			static uint32 s_uWindowHeight = 0u;
			return s_uWindowHeight;
		}

		String& GetWindowTitleStorage()
		{
			static String s_sWindowTitle;
			return s_sWindowTitle;
		}

		int32& GetWindowPositionXStorage()
		{
			static int32 s_nWindowPositionX = 0;
			return s_nWindowPositionX;
		}

		int32& GetWindowPositionYStorage()
		{
			static int32 s_nWindowPositionY = 0;
			return s_nWindowPositionY;
		}

		// A window that has said nothing about focus is the one the user is looking
		// at: a run reports itself focused rather than unfocused until the platform
		// window says otherwise.
		bool& GetWindowFocusStorage()
		{
			static bool s_bIsWindowFocused = true;
			return s_bIsWindowFocused;
		}

		// A run starts running: the flag says "the engine has not been asked to
		// stop", and an engine that was never started answers the same way.
		bool& GetIsRunningStorage()
		{
			static bool s_bIsRunning = true;
			return s_bIsRunning;
		}

		// The host's ordered-shutdown handler and its user data (the host
		// instance). A null handler is legal: a unit test or an embedding that only
		// polls IsRunning still ends its run, it just has nothing to tear down.
		Application::ExitRequestHandler& GetExitRequestHandlerStorage()
		{
			static Application::ExitRequestHandler s_pExitRequestHandler = nullptr;
			return s_pExitRequestHandler;
		}

		void*& GetExitRequestHandlerUserDataStorage()
		{
			static void* s_pExitRequestHandlerUserData = nullptr;
			return s_pExitRequestHandlerUserData;
		}

		// WHY the run is ending, recorded once: the first reason wins, so a window
		// close that lands while a fatal error is tearing the process down cannot
		// rewrite the reason the log reports.
		Application::ExitReason& GetExitReasonStorage()
		{
			static Application::ExitReason s_eExitReason = Application::ExitReason::Unknown;
			return s_eExitReason;
		}
	}

	uint32 Application::GetWindowWidth()
	{
		return GetWindowWidthStorage();
	}

	uint32 Application::GetWindowHeight()
	{
		return GetWindowHeightStorage();
	}

	float Application::GetAspectRatio()
	{
		const uint32 uHeight = GetWindowHeightStorage();
		if (uHeight == 0u)
		{
			return 0.0f;
		}

		return static_cast<float>(GetWindowWidthStorage()) / static_cast<float>(uHeight);
	}

	const String& Application::GetWindowTitle()
	{
		return GetWindowTitleStorage();
	}

	int32 Application::GetWindowPositionX()
	{
		return GetWindowPositionXStorage();
	}

	int32 Application::GetWindowPositionY()
	{
		return GetWindowPositionYStorage();
	}

	bool Application::IsWindowFocused()
	{
		return GetWindowFocusStorage();
	}

	bool Application::IsRunning()
	{
		return GetIsRunningStorage();
	}

	void Application::SetExitRequestHandler(ExitRequestHandler pHandler, void* pHandlerUserData)
	{
		GetExitRequestHandlerStorage() = pHandler;
		GetExitRequestHandlerUserDataStorage() = pHandlerUserData;
	}

	bool Application::RequestExit(ExitReason eReason)
	{
		// Record WHY first: the reason is what the shutdown log line and the
		// managed AppExit notification carry, and the FIRST request wins.
		if (GetExitReasonStorage() == ExitReason::Unknown)
		{
			GetExitReasonStorage() = eReason;
		}

		// The flag is what IsRunning() answers, whether or not a host is
		// installed: a run with no host still stops.
		GetIsRunningStorage() = false;

		// The HOST is the one that tears down. For a fatal error its handler runs
		// the ordered teardown before returning; every other reason only records
		// the request, so the frame in flight finishes first.
		ExitRequestHandler pHandler = GetExitRequestHandlerStorage();
		if (pHandler == nullptr)
		{
			return false;
		}
		return pHandler(GetExitRequestHandlerUserDataStorage(), eReason);
	}

	void Application::RequestExit()
	{
		RequestExit(ExitReason::ApplicationRequest);
	}

	Application::ExitReason Application::GetExitReason()
	{
		return GetExitReasonStorage();
	}

	void Application::PublishWindowSize(uint32 uWidth, uint32 uHeight)
	{
		GetWindowWidthStorage() = uWidth;
		GetWindowHeightStorage() = uHeight;
	}

	void Application::PublishWindowTitle(const String& sTitle)
	{
		GetWindowTitleStorage() = sTitle;
	}

	void Application::PublishWindowPosition(int32 nPositionX, int32 nPositionY)
	{
		GetWindowPositionXStorage() = nPositionX;
		GetWindowPositionYStorage() = nPositionY;
	}

	void Application::PublishWindowFocus(bool bIsFocused)
	{
		GetWindowFocusStorage() = bIsFocused;
	}
}
