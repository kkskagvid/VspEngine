#pragma once

#include <memory>

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Events/Event.h"

namespace Vsp
{
    /**
     * @brief 窗口的属性
     */
    struct WindowProperties
    {
        /**
         * @brief 窗口标题。
         */
        VspString Title;

        /**
         * @brief 窗口宽度。
         */
        uint32 Width;

        /**
         * @brief 窗口宽度。
         */
        uint32 Height;

        /**
         * @brief 窗口状态。
         */
        enum class WindowState : uint32
        {
            Normal,
            Minimized,
            Maximized,
            FullScreen
        };
        WindowState State;

        enum class WindowDisplayMode : uint32
        {
            Windowed,
            WindowedBorderless,
            FullScreen,
        };
        WindowDisplayMode DisplayMode;

        // Title and size are REQUIRED: the engine's defaults are configuration
        // (engine.yaml window.*), never a literal in this type.
        WindowProperties(
            const VspString& title,
            uint32 width,
            uint32 height,
            WindowState state = WindowState::Normal,
            WindowDisplayMode mode = WindowDisplayMode::Windowed
        ) : Title(title), Width(width), Height(height), State(state), DisplayMode(mode)
        {
        }
    };

    class Window
    {
    public:
        virtual ~Window() = default;

        /**
         * @brief 销毁窗口
         */
        virtual void Destroy() = 0;

        virtual WindowProperties GetProperties() const = 0;
        virtual bool IsValid() const { return true; }
        virtual void* GetNativeWindowHandle() const = 0;
        virtual void* GetNativeDisplayHandle() const = 0;
        virtual void GetClientSize(int& outWidth, int& outHeight) const = 0;

        virtual void SetEventCallback(EventCallback callback) = 0;

        virtual void Update() = 0;

        /**
         * @brief Dynamically switch the window display mode at runtime.
         *
         * Transitions the window between Windowed, WindowedBorderless, and
         * FullScreen (exclusive) modes without recreating the window.
         *
         * @param mode             Target display mode.
         * @param fullscreenWidth  Width for exclusive fullscreen (0 = current desktop).
         * @param fullscreenHeight Height for exclusive fullscreen (0 = current desktop).
         * @param refreshRate      Refresh rate in Hz for exclusive fullscreen (0 = current desktop).
         */
        virtual void SetDisplayMode(
            WindowProperties::WindowDisplayMode mode,
            uint32 fullscreenWidth  = 0,
            uint32 fullscreenHeight = 0,
            uint32 refreshRate      = 0) = 0;

        /** @brief Return the current display mode. */
        virtual WindowProperties::WindowDisplayMode GetDisplayMode() const = 0;

        // Creates the platform window. The IMPLEMENTATION of the platform is
        // registered by the Platforms module at startup (Platforms::Register),
        // so Core never includes a platform header and a second platform only
        // registers a different factory.
        using WindowFactory = std::unique_ptr<Window> (*)(const WindowProperties& properties);

        static void RegisterFactory(WindowFactory factory);

        static std::unique_ptr<Window> Create(const WindowProperties& properties);
    };
}