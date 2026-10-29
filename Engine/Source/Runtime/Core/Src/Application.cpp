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

		VspString& GetWindowTitleStorage()
		{
			static VspString s_sWindowTitle;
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

	const VspString& Application::GetWindowTitle()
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

	void Application::RequestExit()
	{
		GetIsRunningStorage() = false;
	}

	void Application::PublishWindowSize(uint32 uWidth, uint32 uHeight)
	{
		GetWindowWidthStorage() = uWidth;
		GetWindowHeightStorage() = uHeight;
	}

	void Application::PublishWindowTitle(const VspString& sTitle)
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
