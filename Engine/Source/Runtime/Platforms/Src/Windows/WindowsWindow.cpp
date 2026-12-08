#include "Core/RuntimePCH.h"

// Core/Platform.h is included before the guard because it is what defines
// VSP_PLATFORM_WINDOWS; the translation unit then stays EMPTY on a platform
// whose window implementation is not Windows, rather than failing on <Windows.h>.
#include "Core/Platform.h"

#if VSP_PLATFORM_WINDOWS

#include <Windowsx.h>

#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/Window.h"
#include "Core/Events/WindowEvents.h"
#include "Core/Events/InputEvents.h"

#include "Platforms/Windows/WindowsWindow.h"

namespace Vsp
{
    static constexpr const char* kLogTag = "WindowsWindow";

    namespace
    {
        // Resolves the GENERIC modifier keys to the side that produced them.
        //
        // Windows reports a shift/control/alt press with the generic virtual key
        // (VK_SHIFT / VK_CONTROL / VK_MENU) and leaves the side to the message:
        // bits 16..23 of lParam carry the SCAN CODE and bit 24 the EXTENDED flag.
        // Without this step the input state can only say "a shift is down", which
        // is exactly the missing-modifier problem the raw-input path also fixes
        // from the other end (a raw keyboard event keeps the scan code).
        int ResolveModifierVirtualKey(WPARAM uVirtualKey, LPARAM lParam)
        {
            const UINT uScanCode = static_cast<UINT>((lParam >> 16) & 0xFF);
            const bool bIsExtended = (lParam & (1 << 24)) != 0;

            switch (uVirtualKey)
            {
            case VK_SHIFT:
                // The right shift is the one with scan code 0x36; every other
                // shift scan code belongs to the left one.
                return (uScanCode == 0x36) ? VK_RSHIFT : VK_LSHIFT;

            case VK_CONTROL:
                return bIsExtended ? VK_RCONTROL : VK_LCONTROL;

            case VK_MENU:
                return bIsExtended ? VK_RMENU : VK_LMENU;

            default:
                return static_cast<int>(uVirtualKey);
            }
        }
    }

    WindowProperties WindowsWindow::GetProperties() const
    {
        return m_Properties;
    }

    WindowsWindow::WindowsWindow(const WindowProperties& properties)
        : m_Properties(properties)
    {
        if (!Create(properties))
        {
            LOG_ERROR(kLogTag, "Failed to create window.");
        }
    }

    bool WindowsWindow::Create(const WindowProperties& properties)
    {
        m_Properties = properties;

        m_HInstance = ::GetModuleHandleW(nullptr);

        // The class-name SUFFIX is deployment data (engine.yaml window section):
        // a project that runs two builds side by side names them differently
        // there instead of editing the platform layer.
        const EngineSettings& settings = EngineSettings::Get();
        if (settings.Window.sClassNameSuffix.IsEmpty())
        {
            LOG_ERROR(kLogTag, "The engine settings declare no window class-name suffix (window.classNameSuffix).");
        }
        String className = properties.Title + settings.Window.sClassNameSuffix;
        m_ClassName = className;

        ArrayList<wchar_t> wideClassName = m_ClassName.ToWideText();
        ArrayList<wchar_t> wideWindowTitle = properties.Title.ToWideText();

        WNDCLASSEXW windowClass = {};
        windowClass.cbSize = sizeof(WNDCLASSEXW);
        windowClass.style = CS_HREDRAW | CS_VREDRAW;
        windowClass.lpfnWndProc = WindowProc;
        windowClass.cbClsExtra = 0;
        windowClass.cbWndExtra = 0;
        windowClass.hInstance = m_HInstance;
        windowClass.hIcon = LoadIconW(m_HInstance, MAKEINTRESOURCEW(105));
        windowClass.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        windowClass.hbrBackground = nullptr;
        windowClass.lpszMenuName = nullptr;
        windowClass.lpszClassName = wideClassName.GetData();
        windowClass.hIconSm = LoadIconW(m_HInstance, MAKEINTRESOURCEW(101));

        if (!RegisterClassExW(&windowClass))
        {
            LOG_ERROR(kLogTag, "RegisterClassExW failed (Win32 error {}).", static_cast<int>(::GetLastError()));
            return false;
        }

        LOG_INFO(kLogTag, "Registered window class '{}' (hInstance {:#x}).",
            className.GetData(), reinterpret_cast<uintptr_t>(m_HInstance));

        DWORD windowStyle = 0;
        DWORD windowExStyle = WS_EX_APPWINDOW | WS_EX_WINDOWEDGE;

        RECT windowRect = {};
        int  windowX = CW_USEDEFAULT;
        int  windowY = CW_USEDEFAULT;

        switch (m_Properties.DisplayMode)
        {
        case WindowProperties::WindowDisplayMode::Windowed:
        {
            windowStyle = WS_OVERLAPPEDWINDOW | WS_VISIBLE;
            windowRect.right = static_cast<LONG>(m_Properties.Width);
            windowRect.bottom = static_cast<LONG>(m_Properties.Height);
            AdjustWindowRectEx(&windowRect, windowStyle, FALSE, windowExStyle);

            // Center on the primary monitor's work area (excludes taskbar)
            HMONITOR monitor = MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY);
            MONITORINFO mi = {};
            mi.cbSize = sizeof(MONITORINFO);
            if (GetMonitorInfoW(monitor, &mi))
            {
                const RECT& work = mi.rcWork;
                LONG winW = windowRect.right - windowRect.left;
                LONG winH = windowRect.bottom - windowRect.top;
                windowX = work.left + (work.right - work.left - winW) / 2;
                windowY = work.top + (work.bottom - work.top - winH) / 2;
                if (windowX < work.left) windowX = work.left;
                if (windowY < work.top)  windowY = work.top;
            }
            break;
        }

        case WindowProperties::WindowDisplayMode::WindowedBorderless:
        {
            windowStyle = WS_POPUP | WS_VISIBLE;

            // Size to the primary monitor
            HMONITOR monitor = MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY);
            MONITORINFO mi = {};
            mi.cbSize = sizeof(MONITORINFO);
            if (GetMonitorInfoW(monitor, &mi))
            {
                windowRect = mi.rcMonitor;
                windowX = mi.rcMonitor.left;
                windowY = mi.rcMonitor.top;
            }
            break;
        }

        case WindowProperties::WindowDisplayMode::FullScreen:
        {
            windowStyle = WS_POPUP | WS_VISIBLE;

            // Try to switch to the requested display mode first
            uint32 fsW = m_Properties.Width;
            uint32 fsH = m_Properties.Height;
            if (ChangeToFullscreenDisplayMode(fsW, fsH, 0))
            {
                windowRect.right = static_cast<LONG>(fsW);
                windowRect.bottom = static_cast<LONG>(fsH);
            }
            else
            {
                // Fallback: use desktop resolution as a borderless window
                LOG_WARNING(kLogTag, "Failed to set exclusive fullscreen display mode; falling back to borderless.");
                HMONITOR monitor = MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY);
                MONITORINFO mi = {};
                mi.cbSize = sizeof(MONITORINFO);
                if (GetMonitorInfoW(monitor, &mi))
                {
                    windowRect = mi.rcMonitor;
                    windowX = mi.rcMonitor.left;
                    windowY = mi.rcMonitor.top;
                }
                RestoreDisplaySettings();
                m_Properties.DisplayMode = WindowProperties::WindowDisplayMode::WindowedBorderless;
            }
            break;
        }
        }

        WNDCLASSEXW lookupClass = {};
        const BOOL bClassFound = GetClassInfoExW(m_HInstance, wideClassName.GetData(), &lookupClass);
        LOG_INFO(kLogTag, "Class lookup before CreateWindowExW: {} (error {}).",
            bClassFound ? "found" : "NOT FOUND", static_cast<int>(::GetLastError()));

        m_HWnd = CreateWindowExW(
            windowExStyle,
            wideClassName.GetData(),
            wideWindowTitle.GetData(),
            windowStyle,
            windowX,
            windowY,
            windowRect.right - windowRect.left,
            windowRect.bottom - windowRect.top,
            nullptr,
            nullptr,
            m_HInstance,
            this);

        if (!m_HWnd)
        {
            LOG_ERROR(kLogTag, "CreateWindowExW failed (Win32 error {}, class '{}', hInstance {:#x}).",
                static_cast<int>(::GetLastError()), m_ClassName.GetData(),
                reinterpret_cast<uintptr_t>(m_HInstance));
            return false;
        }

        m_HDC = GetDC(m_HWnd);

        if (m_Properties.DisplayMode == WindowProperties::WindowDisplayMode::Windowed)
        {
            SaveWindowedState();
        }
        else
        {
            // When starting in borderless/fullscreen, seed the windowed
            // state with sensible defaults so we can return to windowed later.
            m_WindowedState.Style = WS_OVERLAPPEDWINDOW | WS_VISIBLE;
            m_WindowedState.ExStyle = WS_EX_APPWINDOW | WS_EX_WINDOWEDGE;
            m_WindowedState.Width = static_cast<int>(properties.Width);
            m_WindowedState.Height = static_cast<int>(properties.Height);
            m_WindowedState.X = CW_USEDEFAULT;
            m_WindowedState.Y = CW_USEDEFAULT;
        }

        ShowWindow(m_HWnd, SW_SHOW);
        UpdateWindow(m_HWnd);

        return true;
    }

    void WindowsWindow::Destroy()
    {
        // Restore display settings before destroying (important for
        // exclusive fullscreen — prevents leaving the desktop at a
        // non-native resolution after the process exits).
        RestoreDisplaySettings();

        if (m_HDC)
        {
            ReleaseDC(m_HWnd, m_HDC);
            m_HDC = nullptr;
        }
        if (m_HWnd)
        {
            DestroyWindow(m_HWnd);
            m_HWnd = nullptr;
        }

        UnregisterClassW(m_ClassName.ToWideText().GetData(), m_HInstance);
    }

    void WindowsWindow::Update()
    {
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE))
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    void WindowsWindow::GetClientSize(int& outWidth, int& outHeight) const
    {
        if (m_HWnd)
        {
            RECT rect;
            GetClientRect(m_HWnd, &rect);
            outWidth = rect.right - rect.left;
            outHeight = rect.bottom - rect.top;
        }
        else
        {
            outWidth = outHeight = 0;
        }
    }

    void WindowsWindow::SetDisplayMode(
        WindowProperties::WindowDisplayMode mode,
        uint32 fullscreenWidth,
        uint32 fullscreenHeight,
        uint32 refreshRate)
    {
        if (!m_HWnd)
            return;

        // No-op if already in the requested mode
        if (m_Properties.DisplayMode == mode)
            return;

        // Store the requested fullscreen configuration
        m_FullscreenConfig.Width = fullscreenWidth;
        m_FullscreenConfig.Height = fullscreenHeight;
        m_FullscreenConfig.RefreshRate = refreshRate;

        // If the window is minimized, restore it first so the transition
        // rectangle captures the correct screen coordinates.
        if (IsIconic(m_HWnd))
            ShowWindow(m_HWnd, SW_RESTORE);

        switch (mode)
        {
        case WindowProperties::WindowDisplayMode::Windowed:
            EnterWindowed();
            break;

        case WindowProperties::WindowDisplayMode::WindowedBorderless:
            EnterBorderless();
            break;

        case WindowProperties::WindowDisplayMode::FullScreen:
            EnterExclusiveFullscreen();
            break;
        }
    }

    void WindowsWindow::EnterWindowed()
    {
        // ── 1.  Restore the desktop display mode (if we changed it) ─────
        RestoreDisplaySettings();

        // ── 2.  Ensure we have a valid saved state ─────────────────────
        // The saved state always reflects the last-known windowed
        // configuration. If it was never saved (edge case), use defaults.
        if (m_WindowedState.Width <= 0 || m_WindowedState.Height <= 0)
        {
            m_WindowedState.Style = WS_OVERLAPPEDWINDOW | WS_VISIBLE;
            m_WindowedState.ExStyle = WS_EX_APPWINDOW | WS_EX_WINDOWEDGE;
            m_WindowedState.X = static_cast<int>(CW_USEDEFAULT);
            m_WindowedState.Y = static_cast<int>(CW_USEDEFAULT);
            m_WindowedState.Width = static_cast<int>(m_Properties.Width);
            m_WindowedState.Height = static_cast<int>(m_Properties.Height);
        }

        m_IsTransitioning = true;

        // ── 3.  Restore the windowed style, extended-style, and rect ──
        DWORD style = m_WindowedState.Style;
        DWORD exStyle = m_WindowedState.ExStyle;

        SetWindowLongPtrW(m_HWnd, GWL_STYLE, static_cast<LONG_PTR>(style));
        SetWindowLongPtrW(m_HWnd, GWL_EXSTYLE, static_cast<LONG_PTR>(exStyle));

        // ── 4.  The saved rect is already a window rect (from
        // rcNormalPosition); use its dimensions directly without
        // re-running AdjustWindowRectEx.
        LONG x = m_WindowedState.X;
        LONG y = m_WindowedState.Y;
        LONG width = m_WindowedState.Width;
        LONG height = m_WindowedState.Height;

        // Clamp to a minimum sensible size
        if (width < 200) width = 200;
        if (height < 150) height = 150;

        UINT flags = SWP_FRAMECHANGED | SWP_NOZORDER | SWP_NOACTIVATE;

        // CW_USEDEFAULT is only meaningful for CreateWindowEx, not
        // SetWindowPos. If the saved position was CW_USEDEFAULT (e.g. the
        // window started in fullscreen), pick a sensible cascade position.
        if (x == CW_USEDEFAULT || y == CW_USEDEFAULT)
        {
            x = 100;
            y = 100;
        }

        SetWindowPos(m_HWnd, HWND_NOTOPMOST, x, y, width, height, flags);

        // ── 5.  If the window was previously maximized, maximize it ────
        if (m_WindowedState.WasMaximized)
            ShowWindow(m_HWnd, SW_MAXIMIZE);

        m_IsTransitioning = false;
        m_Properties.DisplayMode = WindowProperties::WindowDisplayMode::Windowed;
    }

    void WindowsWindow::EnterBorderless()
    {
        // ── 1.  Restore display mode if leaving exclusive fullscreen ────
        RestoreDisplaySettings();

        // ── 2.  Save current state if coming from windowed mode ─────────
        if (m_Properties.DisplayMode == WindowProperties::WindowDisplayMode::Windowed)
        {
            SaveWindowedState();
        }

        // ── 3.  Determine target monitor and its full bounds ────────────
        HMONITOR monitor = GetTargetMonitor();
        MONITORINFO mi = {};
        mi.cbSize = sizeof(MONITORINFO);
        if (!GetMonitorInfoW(monitor, &mi))
        {
            LOG_ERROR(kLogTag, "GetMonitorInfoW failed in EnterBorderless.");
            return;
        }

        const RECT& area = mi.rcMonitor;
        int x = area.left;
        int y = area.top;
        int width = area.right - area.left;
        int height = area.bottom - area.top;

        m_IsTransitioning = true;
        ApplyWindowStyleAndPos(
            WS_POPUP | WS_VISIBLE,
            WS_EX_APPWINDOW,
            x, y, width, height);
        m_IsTransitioning = false;

        m_Properties.DisplayMode = WindowProperties::WindowDisplayMode::WindowedBorderless;
    }

    void WindowsWindow::EnterExclusiveFullscreen()
    {
        // ── 1.  Only save state when coming directly from windowed mode.
        // If we are already in borderless the original windowed state
        // was saved by EnterBorderless and must not be overwritten.
        if (m_Properties.DisplayMode == WindowProperties::WindowDisplayMode::Windowed)
        {
            SaveWindowedState();
        }

        // ── 2.  Determine target resolution ────────────────────────────
        uint32 targetWidth = m_FullscreenConfig.Width;
        uint32 targetHeight = m_FullscreenConfig.Height;
        uint32 targetRate = m_FullscreenConfig.RefreshRate;

        // If no explicit resolution was provided, query the monitor's
        // current (desktop) resolution so we match it 1:1.
        if (targetWidth == 0 || targetHeight == 0)
        {
            HMONITOR monitor = GetTargetMonitor();
            MONITORINFOEXW mi = {};
            mi.cbSize = sizeof(MONITORINFOEXW);
            if (GetMonitorInfoW(monitor, &mi))
            {
                DEVMODEW dm = {};
                dm.dmSize = sizeof(DEVMODEW);
                if (EnumDisplaySettingsW(mi.szDevice, ENUM_CURRENT_SETTINGS, &dm))
                {
                    targetWidth = dm.dmPelsWidth;
                    targetHeight = dm.dmPelsHeight;
                    if (targetRate == 0)
                        targetRate = dm.dmDisplayFrequency;
                }
                else
                {
                    targetWidth = static_cast<uint32>(mi.rcMonitor.right - mi.rcMonitor.left);
                    targetHeight = static_cast<uint32>(mi.rcMonitor.bottom - mi.rcMonitor.top);
                }
            }
        }

        m_FullscreenConfig.Width = targetWidth;
        m_FullscreenConfig.Height = targetHeight;
        m_FullscreenConfig.RefreshRate = targetRate;

        // ── 3.  Attempt to change the display mode ──────────────────────
        if (!ChangeToFullscreenDisplayMode(targetWidth, targetHeight, targetRate))
        {
            LOG_ERROR(kLogTag, "ChangeToFullscreenDisplayMode failed; falling back to borderless.");
            EnterBorderless();
            return;
        }

        // ── 4.  Apply borderless, topmost window at the target resolution
        m_IsTransitioning = true;

        HMONITOR monitor = GetTargetMonitor();
        MONITORINFO mi = {};
        mi.cbSize = sizeof(MONITORINFO);
        GetMonitorInfoW(monitor, &mi);

        ApplyWindowStyleAndPos(
            WS_POPUP | WS_VISIBLE,
            WS_EX_APPWINDOW | WS_EX_TOPMOST,
            mi.rcMonitor.left,
            mi.rcMonitor.top,
            static_cast<int>(targetWidth),
            static_cast<int>(targetHeight));

        m_IsTransitioning = false;

        m_Properties.DisplayMode = WindowProperties::WindowDisplayMode::FullScreen;
    }

    void WindowsWindow::SaveWindowedState()
    {
        m_WindowedState.Style = static_cast<DWORD>(GetWindowLongPtrW(m_HWnd, GWL_STYLE));
        m_WindowedState.ExStyle = static_cast<DWORD>(GetWindowLongPtrW(m_HWnd, GWL_EXSTYLE));

        // Use WINDOWPLACEMENT to record the normal (restored) position and
        // whether the window is currently maximized.
        WINDOWPLACEMENT wp = {};
        wp.length = sizeof(WINDOWPLACEMENT);
        GetWindowPlacement(m_HWnd, &wp);
        m_WindowedState.WasMaximized = (wp.showCmd == SW_SHOWMAXIMIZED);

        // rcNormalPosition is the window rect in workspace coordinates for
        // the normal (restored) state — exactly what we need for restoring.
        m_WindowedState.Rect = wp.rcNormalPosition;
        m_WindowedState.X = wp.rcNormalPosition.left;
        m_WindowedState.Y = wp.rcNormalPosition.top;
        m_WindowedState.Width = wp.rcNormalPosition.right - wp.rcNormalPosition.left;
        m_WindowedState.Height = wp.rcNormalPosition.bottom - wp.rcNormalPosition.top;
    }

    HMONITOR WindowsWindow::GetTargetMonitor() const
    {
        if (m_HWnd)
            return MonitorFromWindow(m_HWnd, MONITOR_DEFAULTTONEAREST);
        return MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY);
    }

    bool WindowsWindow::ChangeToFullscreenDisplayMode(
        uint32 width, uint32 height, uint32 refreshRate)
    {
        HMONITOR monitor = GetTargetMonitor();

        MONITORINFOEXW mi = {};
        mi.cbSize = sizeof(MONITORINFOEXW);
        if (!GetMonitorInfoW(monitor, &mi))
        {
            LOG_ERROR(kLogTag, "GetMonitorInfoW failed in ChangeToFullscreenDisplayMode.");
            return false;
        }

        DEVMODEW dm = {};
        dm.dmSize = sizeof(DEVMODEW);

        // Query the current mode first so we inherit any fields we don't
        // explicitly override (colour depth, etc.)
        if (!EnumDisplaySettingsW(mi.szDevice, ENUM_CURRENT_SETTINGS, &dm))
        {
            LOG_ERROR(kLogTag, "EnumDisplaySettingsW failed for the target display device.");
            return false;
        }

        dm.dmPelsWidth = width;
        dm.dmPelsHeight = height;
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT;

        if (refreshRate > 0)
        {
            dm.dmDisplayFrequency = refreshRate;
            dm.dmFields |= DM_DISPLAYFREQUENCY;
        }

        LONG result = ChangeDisplaySettingsExW(
            mi.szDevice,
            &dm,
            nullptr,
            CDS_FULLSCREEN,
            nullptr);

        if (result != DISP_CHANGE_SUCCESSFUL)
        {
            LOG_ERROR(kLogTag, "ChangeDisplaySettingsExW failed with result: {}", static_cast<int>(result));
            return false;
        }

        m_DisplaySettingsChanged = true;
        return true;
    }

    void WindowsWindow::RestoreDisplaySettings()
    {
        if (m_DisplaySettingsChanged)
        {
            ChangeDisplaySettingsExW(nullptr, nullptr, nullptr, 0, nullptr);
            m_DisplaySettingsChanged = false;
        }
    }

    void WindowsWindow::ApplyWindowStyleAndPos(
        DWORD style, DWORD exStyle,
        int x, int y, int width, int height,
        UINT extraFlags)
    {
        SetWindowLongPtrW(m_HWnd, GWL_STYLE, static_cast<LONG_PTR>(style));
        SetWindowLongPtrW(m_HWnd, GWL_EXSTYLE, static_cast<LONG_PTR>(exStyle));

        UINT flags = SWP_FRAMECHANGED | SWP_NOZORDER | extraFlags;
        SetWindowPos(m_HWnd, nullptr, x, y, width, height, flags);
    }

    LRESULT CALLBACK WindowsWindow::WindowProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam)
    {
        switch (uMsg)
        {
        case WM_CREATE:
        {
            CREATESTRUCTW* cs = reinterpret_cast<CREATESTRUCTW*>(lParam);
            WindowsWindow* pThis = reinterpret_cast<WindowsWindow*>(cs->lpCreateParams);
            SetWindowLongPtrW(hWnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(pThis));
            break;
        }

        case WM_NCDESTROY:
        {
            SetWindowLongPtrW(hWnd, GWLP_USERDATA, 0);
            break;
        }

        default:
        {
            WindowsWindow* pThis = reinterpret_cast<WindowsWindow*>(::GetWindowLongPtrW(hWnd, GWLP_USERDATA));
            if (pThis)
            {
                return pThis->HandleMessage(hWnd, uMsg, wParam, lParam);
            }
        }
        }

        return DefWindowProcW(hWnd, uMsg, wParam, lParam);
    }

    LRESULT WindowsWindow::HandleMessage(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam)
    {
        switch (uMsg)
        {
            // ── Window Lifecycle ────────────────────────────────────────────

        case WM_CREATE:
            break;

        case WM_CLOSE:
        {
            // A close request ENDS THE RUN; it does not destroy the window. The
            // engine's ordered teardown owns destruction (it releases the renderer
            // and the managed runtime, and only then calls Window::Destroy()), so
            // the close is reported once and the message is consumed here.
            // Falling through to DefWindowProcW would DestroyWindow() immediately
            // and skip that order - the bug this case used to have.
            if (!m_bCloseEventDispatched)
            {
                m_bCloseEventDispatched = true;
                if (m_EventCallback)
                {
                    WindowCloseEvent e;
                    m_EventCallback(e);
                }
            }
            return 0;
        }

        case WM_DESTROY:
        {
            // The window is going away now: end this thread's message loop. The
            // close was already reported from WM_CLOSE (a user close) or is not
            // this path's business (the engine is already tearing down).
            PostQuitMessage(0);
            return 0;
        }

        case WM_ENTERSIZEMOVE:
            // The user has grabbed the frame or an edge: Windows now runs its
            // MODAL move/size loop, which keeps dispatching messages from inside
            // the engine's own message pump while the engine's frame loop is
            // suspended in DispatchMessage. Rebuilding the swapchain for every
            // intermediate WM_SIZE of that loop is what made a drag stutter, so
            // the intermediate sizes are recorded and ONE resize is reported
            // when the user lets go (WM_EXITSIZEMOVE).
            m_IsSizeMoveActive = true;
            break;

        case WM_EXITSIZEMOVE:
            // The modal loop is over. The size the user settled on is reported
            // once, and it is reported AFTER the loop: a renderer that rebuilds
            // its swapchain for this size is rebuilding it outside the loop
            // rather than in the middle of it.
            m_IsSizeMoveActive = false;
            if (m_EventCallback && !m_IsTransitioning)
            {
                RECT settledClientRect;
                GetClientRect(hWnd, &settledClientRect);
                WindowResizeEvent e(settledClientRect.right - settledClientRect.left,
                    settledClientRect.bottom - settledClientRect.top);
                m_EventCallback(e);
            }
            break;

        case WM_SIZE:
        {
            if (m_IsTransitioning)
                break;   // Suppress spurious resize events while changing modes

            RECT clientRect;
            GetClientRect(hWnd, &clientRect);
            int w = clientRect.right - clientRect.left;
            int h = clientRect.bottom - clientRect.top;

            // Track window state
            switch (wParam)
            {
            case SIZE_MINIMIZED:
                m_Properties.State = WindowProperties::WindowState::Minimized;
                break;
            case SIZE_MAXIMIZED:
                m_Properties.State = WindowProperties::WindowState::Maximized;
                break;
            case SIZE_RESTORED:
                m_Properties.State = WindowProperties::WindowState::Normal;
                break;
            }

            // While the user is dragging the frame, only the FINAL size matters:
            // WM_EXITSIZEMOVE reports it. The exception is the transition into or
            // out of the minimized state, which the renderer has to learn about
            // immediately because it is what stops it presenting at all.
            const bool bIsMinimizeTransition =
                (wParam == SIZE_MINIMIZED) || (m_Properties.State == WindowProperties::WindowState::Minimized);

            if (m_IsSizeMoveActive && !bIsMinimizeTransition)
            {
                break;
            }

            if (m_EventCallback)
            {
                WindowResizeEvent e(w, h);
                m_EventCallback(e);
            }
            break;
        }

        // ── Activation ──────────────────────────────────────────────────

        case WM_MOVE:
        {
            // Where the window's client area now sits, in screen pixels. A move is
            // reported exactly like a resize: the host keeps the record and the
            // game reads it through Classes/Application, so no platform value has
            // to be reached for.
            if (m_EventCallback)
            {
                WindowMoveEvent e(static_cast<int>(LOWORD(lParam)), static_cast<int>(HIWORD(lParam)));
                m_EventCallback(e);
            }
            break;
        }

        case WM_SETFOCUS:
            if (m_EventCallback) { WindowFocusEvent e(true); m_EventCallback(e); }
            break;

        case WM_KILLFOCUS:
            if (m_EventCallback) { WindowFocusEvent e(false); m_EventCallback(e); }
            break;

        case WM_ACTIVATE:
        {
            // When an exclusive-fullscreen window loses focus, minimize it
            // so the user can interact with other applications.
            if (m_Properties.DisplayMode == WindowProperties::WindowDisplayMode::FullScreen)
            {
                if (LOWORD(wParam) == WA_INACTIVE)
                {
                    // Minimize rather than keeping a fullscreen window
                    // that obscures the desktop while defocused.
                    ShowWindow(hWnd, SW_MINIMIZE);
                }
            }
            break;
        }

        case WM_ACTIVATEAPP:
            break;

            // ── Display Change ──────────────────────────────────────────────

        case WM_DISPLAYCHANGE:
        {
            // The display resolution changed externally. It is forwarded as a
            // RESIZE and nothing else is done here: the swapchain is rebuilt from
            // the size the resize path records, which is the same path every other
            // size change takes, so an exclusive-fullscreen window needs no second
            // reaction of its own.
            int newWidth = static_cast<int>(LOWORD(lParam));
            int newHeight = static_cast<int>(HIWORD(lParam));

            if (m_EventCallback && !m_IsTransitioning)
            {
                WindowResizeEvent e(newWidth, newHeight);
                m_EventCallback(e);
            }
            break;
        }

        case WM_PAINT:
        {
            //PAINTSTRUCT ps;
            //BeginPaint(hWnd, &ps);
            //EndPaint(hWnd, &ps);
            break;
        }

        case WM_LBUTTONDOWN:
            if (m_EventCallback) { MouseButtonPressedEvent e(0); m_EventCallback(e); }
            break;

        case WM_RBUTTONDOWN:
            if (m_EventCallback) { MouseButtonPressedEvent e(1); m_EventCallback(e); }
            break;

        case WM_MBUTTONDOWN:
            if (m_EventCallback) { MouseButtonPressedEvent e(2); m_EventCallback(e); }
            break;

        case WM_LBUTTONUP:
            if (m_EventCallback) { MouseButtonReleasedEvent e(0); m_EventCallback(e); }
            break;

        case WM_RBUTTONUP:
            if (m_EventCallback) { MouseButtonReleasedEvent e(1); m_EventCallback(e); }
            break;

        case WM_MBUTTONUP:
            if (m_EventCallback) { MouseButtonReleasedEvent e(2); m_EventCallback(e); }
            break;

        case WM_MOUSEMOVE:
            if (m_EventCallback)
            {
                MouseMovedEvent e(static_cast<float>(GET_X_LPARAM(lParam)),
                    static_cast<float>(GET_Y_LPARAM(lParam)));
                m_EventCallback(e);
            }
            break;

        case WM_MOUSEWHEEL:
            if (m_EventCallback)
            {
                float delta = static_cast<float>(GET_WHEEL_DELTA_WPARAM(wParam)) / static_cast<float>(WHEEL_DELTA);
                MouseScrolledEvent e(0.0f, delta);
                m_EventCallback(e);
            }
            break;

        case WM_INPUT:
        {
            // Raw input: what the DEVICE did, not where the cursor went. It is
            // reported only while a caller asked for it (PlatformMisc::
            // SetRawInputEnabled) and only for a mouse that reports RELATIVE
            // movement; anything else is ignored rather than turned into a
            // movement it is not.
            if (!m_EventCallback)
                break;

            UINT uDataByteCount = 0;
            if (::GetRawInputData(reinterpret_cast<HRAWINPUT>(lParam), RID_INPUT, nullptr, &uDataByteCount,
                sizeof(RAWINPUTHEADER)) == static_cast<UINT>(-1) || uDataByteCount == 0)
            {
                break;   // Nothing readable in this message; the next one carries it.
            }

            BYTE sRawInputBytes[sizeof(RAWINPUT)] = {};
            UINT uBufferByteCount = static_cast<UINT>(sizeof(sRawInputBytes));
            if (::GetRawInputData(reinterpret_cast<HRAWINPUT>(lParam), RID_INPUT, sRawInputBytes, &uBufferByteCount,
                sizeof(RAWINPUTHEADER)) == static_cast<UINT>(-1))
            {
                break;
            }

            const RAWINPUT* pRawInput = reinterpret_cast<const RAWINPUT*>(sRawInputBytes);
            if (pRawInput->header.dwType != RIM_TYPEMOUSE)
            {
                // A raw KEYBOARD event is not forwarded: the key state already
                // comes from WM_KEYDOWN/WM_KEYUP with the scan code resolved, and
                // forwarding both would report every key twice.
                break;
            }

            const RAWMOUSE& rawMouse = pRawInput->data.mouse;
            if ((rawMouse.usFlags & MOUSE_MOVE_ABSOLUTE) != 0)
            {
                // An absolute device (a tablet, a remote session) reports a
                // position rather than a movement, which is what the cursor path
                // already gives the caller.
                break;
            }
            if (rawMouse.lLastX == 0 && rawMouse.lLastY == 0)
            {
                break;   // A button-only event.
            }

            RawMouseMovedEvent e(static_cast<float>(rawMouse.lLastX), static_cast<float>(rawMouse.lLastY));
            m_EventCallback(e);
            break;
        }

        case WM_KEYDOWN:
            if (m_EventCallback)
            {
                int repeatCount = static_cast<int>(lParam & 0xFFFF);
                KeyPressedEvent e(ResolveModifierVirtualKey(wParam, lParam), repeatCount);
                m_EventCallback(e);
            }
            break;

        case WM_KEYUP:
            if (m_EventCallback)
            {
                KeyReleasedEvent e(ResolveModifierVirtualKey(wParam, lParam));
                m_EventCallback(e);
            }
            break;

        case WM_CHAR:
        {
            // Typed text arrives as UTF-16 code units (BMP code points map 1:1;
            // surrogate pairs are delivered as two events and can be stitched
            // together by a consumer that needs astral characters).
            if (m_EventCallback)
            {
                KeyTypedEvent e(static_cast<unsigned int>(wParam));
                m_EventCallback(e);
            }
            break;
        }

        // ── System Commands ─────────────────────────────────────────────

        case WM_SYSKEYDOWN:
        {
            // Alt+Enter must not reach the system (DXGI has been configured not to
            // handle it, and the system would beep), and Alt+F4 keeps its meaning.
            if (wParam == VK_RETURN && (lParam & (1 << 29)))
                return 0;

            if (wParam == VK_F4 && (lParam & (1 << 29)))
                return DefWindowProcW(hWnd, uMsg, wParam, lParam);

            // Every OTHER system key is an ordinary key as far as the engine is
            // concerned - the ALT modifiers above all, which used to be handed to
            // the system and therefore never reached the input state at all.
            if (m_EventCallback)
            {
                int repeatCount = static_cast<int>(lParam & 0xFFFF);
                KeyPressedEvent e(ResolveModifierVirtualKey(wParam, lParam), repeatCount);
                m_EventCallback(e);
            }
            return 0;
        }

        case WM_SYSKEYUP:
        {
            if (m_EventCallback)
            {
                KeyReleasedEvent e(ResolveModifierVirtualKey(wParam, lParam));
                m_EventCallback(e);
            }
            return 0;
        }

        default:
            break;
        }

        return DefWindowProcW(hWnd, uMsg, wParam, lParam);
    }
}

#endif // VSP_PLATFORM_WINDOWS
