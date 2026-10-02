#include "RuntimePCH.h"

#include "Classes/Application.h"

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

		// A run starts running: the flag says "the engine has not been asked to
		// stop", and an engine that was never started answers the same way.
		bool& GetIsRunningStorage()
		{
			static bool s_bIsRunning = true;
			return s_bIsRunning;
		}

		// Off until the engine publishes the run's configuration: a game that asks
		// before anything started is told "no editor", which is the safe answer.
		bool& GetIsEditorEnabledStorage()
		{
			static bool s_bIsEditorEnabled = false;
			return s_bIsEditorEnabled;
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

	bool Application::IsEditorEnabled()
	{
		return GetIsEditorEnabledStorage();
	}

	void Application::PublishEditorEnabled(bool bIsEditorEnabled)
	{
		GetIsEditorEnabledStorage() = bIsEditorEnabled;
	}
}
