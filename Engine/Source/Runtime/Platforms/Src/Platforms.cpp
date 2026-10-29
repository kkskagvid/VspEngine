#include "Core/RuntimePCH.h"

#include <memory>

#include "Core/Logging/Log.h"
#include "Core/Window.h"
#include "Platforms/Platforms.h"

#if VSP_PLATFORM_WINDOWS
	#include "Platforms/Windows/WindowsWindow.h"
#endif

namespace Vsp
{
	static constexpr const char* kLogTag = "Platforms";

	namespace
	{
		std::unique_ptr<Window> CreatePlatformWindow(const WindowProperties& properties)
		{
#if VSP_PLATFORM_WINDOWS
			return std::make_unique<WindowsWindow>(properties);
#else
			(void)properties;
			LOG_ERROR(kLogTag, "No window implementation exists for this platform.");
			return nullptr;
#endif
		}
	}

	void Platforms::Register()
	{
		Window::RegisterFactory(&CreatePlatformWindow);
		LOG_INFO(kLogTag, "Platform implementation registered (Windows).");
	}

	void Platforms::Unregister()
	{
		Window::RegisterFactory(nullptr);
	}
}
