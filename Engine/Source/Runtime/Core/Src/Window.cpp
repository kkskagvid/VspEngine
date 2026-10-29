#include "Core/RuntimePCH.h"

#include <memory>

#include "Core/Logging/Log.h"
#include "Core/Window.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Window";

	namespace
	{
		Window::WindowFactory& GetWindowFactoryStorage()
		{
			static Window::WindowFactory s_pFactory = nullptr;
			return s_pFactory;
		}
	}

	void Window::RegisterFactory(WindowFactory factory)
	{
		GetWindowFactoryStorage() = factory;
	}

	std::unique_ptr<Window> Window::Create(const WindowProperties& properties)
	{
		WindowFactory factory = GetWindowFactoryStorage();
		if (factory == nullptr)
		{
			LOG_ERROR(kLogTag, "No window factory is registered; call Platforms::Register() before creating a window.");
			return nullptr;
		}
		return factory(properties);
	}
}
