#include "Core/RuntimePCH.h"

#include <chrono>
#include <cstdlib>
#include <filesystem>
#include <string>

#include "Core/Logging/Log.h"
#include "Core/PlatformMisc.h"

#if VSP_PLATFORM_WINDOWS
	#define WIN32_LEAN_AND_MEAN
	#include <Windows.h>
	#include <shellapi.h>
#endif

namespace Vsp
{
	static constexpr const char* kLogTag = "PlatformMisc";

	// -------------------------------------------------------------------------
	// Executable / module handles
	// -------------------------------------------------------------------------

	static std::filesystem::path ReadExecutablePath()
	{
#if VSP_PLATFORM_WINDOWS
		std::wstring buffer(MAX_PATH, L'\0');
		for (;;)
		{
			const DWORD length = ::GetModuleFileNameW(nullptr, buffer.data(), static_cast<DWORD>(buffer.size()));
			if (length == 0)
			{
				LOG_ERROR(kLogTag, "GetModuleFileNameW failed.");
				return {};
			}
			if (length < buffer.size())
				return buffer.c_str();
			buffer.resize(buffer.size() * 2);
		}
#else
		LOG_ERROR(kLogTag, "ReadExecutablePath is not implemented on this platform.");
		return {};
#endif
	}

	static const std::filesystem::path& ExecutablePath()
	{
		static const auto path = ReadExecutablePath();
		return path;
	}

	String PlatformMisc::GetExecutableDirectoryPath()
	{
		return String(ExecutablePath().parent_path().c_str());
	}

	String PlatformMisc::GetExecutableFileName()
	{
		return String(ExecutablePath().filename().c_str());
	}

	void* PlatformMisc::GetProcessModuleHandle()
	{
#if VSP_PLATFORM_WINDOWS
		return static_cast<void*>(::GetModuleHandleW(nullptr));
#else
		return nullptr;
#endif
	}

	// -------------------------------------------------------------------------
	// Environment variables
	// -------------------------------------------------------------------------

	void PlatformMisc::SetEnvironmentVariableValue(const String& sName, const String& sValue)
	{
#if VSP_PLATFORM_WINDOWS
		::SetEnvironmentVariableW(sName.ToWideText().GetData(), sValue.ToWideText().GetData());
#else
		LOG_ERROR(kLogTag, "SetEnvironmentVariableValue is not implemented on this platform.");
#endif
	}

	uint32 PlatformMisc::GetEnvironmentVariableValue(const char* pName, char* pBuffer, uint32 uBufferSize)
	{
		if (pName == nullptr || pBuffer == nullptr || uBufferSize == 0)
		{
			return 0;
		}

#if VSP_PLATFORM_WINDOWS
		return ::GetEnvironmentVariableA(pName, pBuffer, uBufferSize);
#else
		pBuffer[0] = '\0';
		return 0;
#endif
	}

	// -------------------------------------------------------------------------
	// File system
	// -------------------------------------------------------------------------

	FILE* PlatformMisc::OpenFileForReading(const String& sFilePath)
	{
		if (sFilePath.IsEmpty())
		{
			LOG_ERROR(kLogTag, "OpenFileForReading was given an empty path.");
			return nullptr;
		}

#if defined(_MSC_VER)
		// fopen_s reports through its return value, which is what this boundary
		// wants (exceptions are on, but this call has no reason to throw); the
		// standard call is the only one elsewhere.
		FILE* pFile = nullptr;
		if (fopen_s(&pFile, sFilePath.GetData(), "rb") != 0)
		{
			return nullptr;
		}
		return pFile;
#else
		return fopen(sFilePath.GetData(), "rb");
#endif
	}

	bool PlatformMisc::DoesFileExist(const String& sFilePath)
	{
		if (sFilePath.IsEmpty())
		{
			return false;
		}

#if VSP_PLATFORM_WINDOWS
		const DWORD nAttributes = ::GetFileAttributesW(sFilePath.ToWideText().GetData());
		return nAttributes != INVALID_FILE_ATTRIBUTES && (nAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
#else
		LOG_ERROR(kLogTag, "DoesFileExist is not implemented on this platform.");
		return false;
#endif
	}

	bool PlatformMisc::DoesDirectoryExist(const String& sDirectoryPath)
	{
		if (sDirectoryPath.IsEmpty())
		{
			return false;
		}

#if VSP_PLATFORM_WINDOWS
		const DWORD nAttributes = ::GetFileAttributesW(sDirectoryPath.ToWideText().GetData());
		return nAttributes != INVALID_FILE_ATTRIBUTES && (nAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
#else
		LOG_ERROR(kLogTag, "DoesDirectoryExist is not implemented on this platform.");
		return false;
#endif
	}

	String PlatformMisc::GetParentDirectoryPath(const String& sPath)
	{
		const size_t nByteCount = sPath.GetByteLength();
		if (nByteCount == 0)
		{
			return String();
		}

		// Walk back over a trailing separator first, so "C:\a\b\" and "C:\a\b"
		// both answer "C:\a" rather than "C:\a\b".
		size_t nIndex = nByteCount;
		while (nIndex > 0)
		{
			const char cCharacter = sPath.GetData()[nIndex - 1];
			if (cCharacter == '\\' || cCharacter == '/')
			{
				--nIndex;
				continue;
			}
			break;
		}
		if (nIndex == 0)
		{
			return String();   // Nothing but separators: there is no parent.
		}

		// Then walk back to the separator in front of that name. A drive root
		// ("C:\") and a share root ("\\server\share") keep their separator: they
		// are where the walk stops.
		size_t nSeparatorIndex = nIndex;
		while (nSeparatorIndex > 0)
		{
			const char cCharacter = sPath.GetData()[nSeparatorIndex - 1];
			if (cCharacter == '\\' || cCharacter == '/')
			{
				break;
			}
			--nSeparatorIndex;
		}
		if (nSeparatorIndex == 0)
		{
			return String();
		}
		if (nSeparatorIndex == 1)
		{
			return sPath.GetSubString(0, 1);   // A rooted path: the root itself.
		}
		if (nSeparatorIndex == 3 && sPath.GetData()[1] == ':')
		{
			return sPath.GetSubString(0, 3);   // "C:\", the root of a drive.
		}
		return sPath.GetSubString(0, nSeparatorIndex - 1);
	}

	uint64 PlatformMisc::GetFileByteSize(const String& sFilePath)
	{
		if (sFilePath.IsEmpty())
		{
			return 0;
		}

#if VSP_PLATFORM_WINDOWS
		WIN32_FILE_ATTRIBUTE_DATA attributes = {};
		if (!::GetFileAttributesExW(sFilePath.ToWideText().GetData(), GetFileExInfoStandard, &attributes))
		{
			return 0;
		}
		if ((attributes.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
		{
			return 0;   // A directory is not a file the readers can take.
		}
		return (static_cast<uint64>(attributes.nFileSizeHigh) << 32) | static_cast<uint64>(attributes.nFileSizeLow);
#else
		LOG_ERROR(kLogTag, "GetFileByteSize is not implemented on this platform.");
		return 0;
#endif
	}

	bool PlatformMisc::DeleteFilePath(const String& sFilePath)
	{
		if (sFilePath.IsEmpty())
		{
			LOG_ERROR(kLogTag, "DeleteFilePath was given an empty path.");
			return false;
		}

#if VSP_PLATFORM_WINDOWS
		if (!::DeleteFileW(sFilePath.ToWideText().GetData()))
		{
			const DWORD nError = ::GetLastError();

			// "There was nothing to delete" is an ANSWER, not a failure: a caller
			// that wanted the file gone has what it wanted, and a caller that wants
			// to know whether anything was there reads the false. Logging it as an
			// error would fill the log of every cleanup path in the engine.
			if (nError == ERROR_FILE_NOT_FOUND || nError == ERROR_PATH_NOT_FOUND)
			{
				return false;
			}

			LOG_ERROR(kLogTag, "DeleteFileW failed for '{}' (error {}).", sFilePath.GetData(), nError);
			return false;
		}
		return true;
#else
		LOG_ERROR(kLogTag, "DeleteFilePath is not implemented on this platform.");
		return false;
#endif
	}

	bool PlatformMisc::CreateDirectoryPath(const String& sDirectoryPath)
	{
		if (sDirectoryPath.IsEmpty())
		{
			LOG_ERROR(kLogTag, "CreateDirectoryPath was given an empty path.");
			return false;
		}

#if VSP_PLATFORM_WINDOWS
		if (!::CreateDirectoryW(sDirectoryPath.ToWideText().GetData(), nullptr))
		{
			const DWORD nError = ::GetLastError();
			if (nError == ERROR_ALREADY_EXISTS)
			{
				// The directory is what the caller asked for; it was simply already
				// there, which is a success for a "make sure it exists" caller.
				return true;
			}
			LOG_ERROR(kLogTag, "CreateDirectoryW failed for '{}' (error {}).", sDirectoryPath.GetData(), nError);
			return false;
		}
		return true;
#else
		LOG_ERROR(kLogTag, "CreateDirectoryPath is not implemented on this platform.");
		return false;
#endif
	}

	// -------------------------------------------------------------------------
	// Dynamic libraries
	// -------------------------------------------------------------------------

	void* PlatformMisc::LoadDynamicLibrary(const String& sFilePath)
	{
#if VSP_PLATFORM_WINDOWS
		void* pLibraryHandle = static_cast<void*>(::LoadLibraryW(sFilePath.ToWideText().GetData()));
		if (pLibraryHandle == nullptr)
		{
			LOG_ERROR(kLogTag, "LoadLibraryW failed for '{}'.", sFilePath.GetData());
		}
		return pLibraryHandle;
#else
		LOG_ERROR(kLogTag, "LoadDynamicLibrary is not implemented on this platform.");
		return nullptr;
#endif
	}

	void PlatformMisc::UnloadDynamicLibrary(void* pLibraryHandle)
	{
		if (pLibraryHandle == nullptr)
		{
			return;
		}

#if VSP_PLATFORM_WINDOWS
		::FreeLibrary(static_cast<HMODULE>(pLibraryHandle));
#endif
	}

	void* PlatformMisc::GetDynamicLibraryFunction(void* pLibraryHandle, const char* pFunctionName)
	{
		if (pLibraryHandle == nullptr || pFunctionName == nullptr)
		{
			return nullptr;
		}

#if VSP_PLATFORM_WINDOWS
		return reinterpret_cast<void*>(
			::GetProcAddress(static_cast<HMODULE>(pLibraryHandle), pFunctionName));
#else
		return nullptr;
#endif
	}

	// -------------------------------------------------------------------------
	// Window message injection
	// -------------------------------------------------------------------------

	void PlatformMisc::PostWindowKeyMessage(void* pWindowHandle, uint32 uVirtualKeyCode, bool bKeyDown)
	{
		if (pWindowHandle == nullptr)
		{
			return;
		}

#if VSP_PLATFORM_WINDOWS
		const UINT uMessage = bKeyDown ? WM_KEYDOWN : WM_KEYUP;
		::PostMessageW(
			static_cast<HWND>(pWindowHandle),
			uMessage,
			static_cast<WPARAM>(uVirtualKeyCode),
			0);
#else
		LOG_ERROR(kLogTag, "PostWindowKeyMessage is not implemented on this platform.");
#endif
	}

	void PlatformMisc::ResizeWindow(void* pWindowHandle, uint32 uClientWidth, uint32 uClientHeight)
	{
		if (pWindowHandle == nullptr)
		{
			return;
		}
		if (uClientWidth == 0 || uClientHeight == 0)
		{
			LOG_ERROR(kLogTag, "A window cannot be resized to {}x{}.", uClientWidth, uClientHeight);
			return;
		}

#if VSP_PLATFORM_WINDOWS
		// SetWindowPos takes the size of the WHOLE window (border and caption
		// included), so the client size the caller asked for is turned into the
		// window size the frame it asks for implies: the current frame is measured
		// and its difference is added. A window with no frame (a borderless one)
		// is the identity case, which is why the difference is measured rather
		// than assumed.
		HWND hWindow = static_cast<HWND>(pWindowHandle);

		RECT currentClientRect = {};
		RECT currentWindowRect = {};
		if (!::GetClientRect(hWindow, &currentClientRect) || !::GetWindowRect(hWindow, &currentWindowRect))
		{
			LOG_ERROR(kLogTag, "The window's size could not be read, so it was not resized.");
			return;
		}

		const int32 nFrameWidth =
			(currentWindowRect.right - currentWindowRect.left) - (currentClientRect.right - currentClientRect.left);
		const int32 nFrameHeight =
			(currentWindowRect.bottom - currentWindowRect.top) - (currentClientRect.bottom - currentClientRect.top);

		::SetWindowPos(
			hWindow,
			nullptr,
			0,
			0,
			static_cast<int32>(uClientWidth) + nFrameWidth,
			static_cast<int32>(uClientHeight) + nFrameHeight,
			SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
#else
		LOG_ERROR(kLogTag, "ResizeWindow is not implemented on this platform.");
#endif
	}

	void PlatformMisc::PostWindowMouseMoveMessage(void* pWindowHandle, int32 nClientX, int32 nClientY)
	{
		if (pWindowHandle == nullptr)
		{
			return;
		}

#if VSP_PLATFORM_WINDOWS
		// lParam carries the client coordinate as two 16-bit halves, which is
		// what GET_X_LPARAM/GET_Y_LPARAM read back.
		const LPARAM nPackedCoordinate =
			MAKELPARAM(static_cast<WORD>(static_cast<SHORT>(nClientX)),
				static_cast<WORD>(static_cast<SHORT>(nClientY)));
		::PostMessageW(static_cast<HWND>(pWindowHandle), WM_MOUSEMOVE, 0, nPackedCoordinate);
#else
		LOG_ERROR(kLogTag, "PostWindowMouseMoveMessage is not implemented on this platform.");
#endif
	}

	// -------------------------------------------------------------------------
	// Cursor
	// -------------------------------------------------------------------------
	// The pointer belongs to the window the user is working in, so every call here
	// is best effort: a window in the background, or a platform without the
	// notion, simply leaves the pointer alone.

	void PlatformMisc::SetCursorVisible(bool bIsVisible)
	{
#if VSP_PLATFORM_WINDOWS
		if (bIsVisible)
		{
			// The display counter is a COUNT, not a flag: it is raised until the
			// cursor is shown again, whatever hid it before, and the shape is put
			// back so the next frame draws the familiar arrow.
			while (::ShowCursor(TRUE) < 0)
			{
			}
			::SetCursor(::LoadCursorW(nullptr, IDC_ARROW));
		}
		else
		{
			// ... and lowered until it is gone, with the shape cleared as well so
			// it disappears on THIS frame rather than on the next WM_SETCURSOR.
			while (::ShowCursor(FALSE) >= 0)
			{
			}
			::SetCursor(nullptr);
		}
#else
		(void)bIsVisible;
#endif
	}

	bool PlatformMisc::IsWindowFocused(void* pWindowHandle)
	{
#if VSP_PLATFORM_WINDOWS
		if (pWindowHandle == nullptr)
		{
			return false;
		}

		// "The player is in the game" means the keyboard goes to THIS window: it is
		// the active window of this thread and it (or one of its children) holds the
		// focus. GetForegroundWindow would answer a different question - another
		// process' window that merely sits in front would pass it - and the pointer
		// belongs to whoever the user is typing to, not to whoever is on top.
		const HWND hWindow = static_cast<HWND>(pWindowHandle);
		if (::GetActiveWindow() != hWindow)
		{
			return false;
		}

		const HWND hFocusedWindow = ::GetFocus();
		return (hFocusedWindow == hWindow) || (::IsChild(hWindow, hFocusedWindow) != FALSE);
#else
		(void)pWindowHandle;
		return false;
#endif
	}

	void PlatformMisc::ConfineCursorToWindow(void* pWindowHandle)
	{
#if VSP_PLATFORM_WINDOWS
		if (pWindowHandle == nullptr)
		{
			return;
		}

		// ClipCursor works in SCREEN coordinates, so the client rectangle is
		// mapped through ClientToScreen first - including the window's borders.
		const HWND hWindow = static_cast<HWND>(pWindowHandle);
		RECT clientRectangle = {};
		if (!::GetClientRect(hWindow, &clientRectangle))
		{
			return;
		}

		POINT topLeft = { clientRectangle.left, clientRectangle.top };
		POINT bottomRight = { clientRectangle.right, clientRectangle.bottom };
		if (!::ClientToScreen(hWindow, &topLeft) || !::ClientToScreen(hWindow, &bottomRight))
		{
			return;
		}

		const RECT screenRectangle = { topLeft.x, topLeft.y, bottomRight.x, bottomRight.y };
		::ClipCursor(&screenRectangle);
#else
		(void)pWindowHandle;
#endif
	}

	void PlatformMisc::ReleaseCursorConfinement()
	{
#if VSP_PLATFORM_WINDOWS
		// The confinement is per-process in Win32 and outlives the window it was
		// asked for, so it is released explicitly rather than by closing anything.
		::ClipCursor(nullptr);
#endif
	}

	bool PlatformMisc::CentreCursorInWindow(void* pWindowHandle, int32& outClientX, int32& outClientY)
	{
        outClientX = 0;
        outClientY = 0;

#if VSP_PLATFORM_WINDOWS
        if (pWindowHandle == nullptr)
        {
            return false;
        }

        const HWND hWindow = static_cast<HWND>(pWindowHandle);

        // Only the window the user is working in may move the pointer: taking it
        // away from whatever they are really doing would be a bug, not a feature.
        if (::GetForegroundWindow() != hWindow)
        {
            return false;
        }

        RECT clientRectangle = {};
        if (!::GetClientRect(hWindow, &clientRectangle))
        {
            return false;
        }

        const int32 nClientX = (clientRectangle.right - clientRectangle.left) / 2;
        const int32 nClientY = (clientRectangle.bottom - clientRectangle.top) / 2;
        POINT screenPoint = { nClientX, nClientY };
        if (!::ClientToScreen(hWindow, &screenPoint))
        {
            return false;
        }

        if (!::SetCursorPos(screenPoint.x, screenPoint.y))
        {
            return false;
        }

        POINT actualPoint = {};
        if (::GetCursorPos(&actualPoint) && ::ScreenToClient(hWindow, &actualPoint))
        {
            outClientX = static_cast<int32>(actualPoint.x);
            outClientY = static_cast<int32>(actualPoint.y);
        }
        else
        {
            // Fall back to the requested centre if the read-back fails; the
            // recentre still works, the caller just tracks the intent instead
            // of the outcome.
            outClientX = nClientX;
            outClientY = nClientY;
        }

        return true;
#else
        (void)pWindowHandle;
        return false;
#endif
	}

	// -------------------------------------------------------------------------
	// Raw input
	// -------------------------------------------------------------------------

	bool PlatformMisc::IsRawInputAvailable()
	{
#if VSP_PLATFORM_WINDOWS
		// Windows has reported raw input through WM_INPUT since XP; the engine window
		// registers the two devices on request (see SetRawInputEnabled below).
		return true;
#else
		// No raw-input path is implemented for this platform yet. Saying so is what
		// keeps the fallback honest: the caller reads the cursor-derived delta and
		// knows that is what it is reading.
		return false;
#endif
	}

	bool PlatformMisc::SetRawInputEnabled(void* pWindowHandle, bool bIsEnabled)
	{
#if VSP_PLATFORM_WINDOWS
		if (pWindowHandle == nullptr)
		{
			LOG_ERROR(kLogTag, "SetRawInputEnabled was called without a window.");
			return false;
		}

		// Two devices, registered for THIS window: the mouse, whose movement then
		// arrives as WM_INPUT with the cursor left out of it, and the keyboard, whose
		// raw events keep a key's SCAN CODE - which is what makes a left/right
		// modifier distinction possible even when the window message would not say.
		RAWINPUTDEVICE sDevices[2] = {};

		sDevices[0].usUsagePage = 0x01;   // Generic desktop controls.
		sDevices[0].usUsage = 0x02;       // Mouse.
		sDevices[0].dwFlags = bIsEnabled ? 0u : static_cast<DWORD>(RIDEV_REMOVE);
		sDevices[0].hwndTarget = bIsEnabled ? static_cast<HWND>(pWindowHandle) : nullptr;

		sDevices[1].usUsagePage = 0x01;   // Generic desktop controls.
		sDevices[1].usUsage = 0x06;       // Keyboard.
		sDevices[1].dwFlags = bIsEnabled ? 0u : static_cast<DWORD>(RIDEV_REMOVE);
		sDevices[1].hwndTarget = bIsEnabled ? static_cast<HWND>(pWindowHandle) : nullptr;

		// RIDEV_REMOVE wants a null target, which is what the branches above do. A
		// refused registration is reported and the caller keeps working with the
		// cursor-derived delta.
		if (::RegisterRawInputDevices(sDevices, 2, sizeof(RAWINPUTDEVICE)) == FALSE)
		{
			LOG_ERROR(kLogTag, "RegisterRawInputDevices failed with error {}; raw input is not enabled.",
				static_cast<uint32>(::GetLastError()));
			return false;
		}
		return true;
#else
		(void)pWindowHandle;
		(void)bIsEnabled;
		return false;
#endif
	}

	// -------------------------------------------------------------------------
	// Debugger / user prompts
	// -------------------------------------------------------------------------

	void PlatformMisc::WriteToDebugOutput(const char* pMessageUtf8)
	{
		if (pMessageUtf8 == nullptr)
		{
			return;
		}

#if VSP_PLATFORM_WINDOWS
		::OutputDebugStringA(pMessageUtf8);
#endif
	}

	void PlatformMisc::ShowErrorPrompt(const char* pTitleUtf8, const char* pMessageUtf8)
	{
#if VSP_PLATFORM_WINDOWS
		::MessageBoxA(
			nullptr,
			pMessageUtf8 != nullptr ? pMessageUtf8 : "",
			pTitleUtf8 != nullptr ? pTitleUtf8 : "Error",
			MB_OK | MB_ICONERROR);
#else
		LOG_ERROR(kLogTag, "{}: {}", pTitleUtf8 != nullptr ? pTitleUtf8 : "Error",
			pMessageUtf8 != nullptr ? pMessageUtf8 : "");
#endif
	}

	// -------------------------------------------------------------------------
	// Process lifetime
	// -------------------------------------------------------------------------

	void PlatformMisc::TerminateProcess(int32 nExitCode)
	{
#if VSP_PLATFORM_WINDOWS
		// ExitProcess (not ::TerminateProcess on our own handle) so the CRT and
		// every loaded DLL still get their detach notification, which is what
		// closes the log file cleanly.
		::ExitProcess(static_cast<UINT>(nExitCode));
#else
		// Portable fallback: a normal, non-zero exit.
		std::exit(static_cast<int>(nExitCode));
#endif
	}

	// -------------------------------------------------------------------------
	// Time
	// -------------------------------------------------------------------------

	uint64 PlatformMisc::GetElapsedMilliseconds()
	{
#if VSP_PLATFORM_WINDOWS
		return static_cast<uint64>(::GetTickCount64());
#else
		return 0;
#endif
	}

	// -------------------------------------------------------------------------
	// Threads
	// -------------------------------------------------------------------------

	uint64 PlatformMisc::GetCurrentThreadId()
	{
#if VSP_PLATFORM_WINDOWS
		return static_cast<uint64>(::GetCurrentThreadId());
#else
		// No thread identity on this platform yet: report 0, which the callers
		// read as "unknown" and never report on - refusing to guess keeps the
		// engine's own thread rule honest instead of producing false reports.
		return 0;
#endif
	}

	// -------------------------------------------------------------------------
	// Process
	// -------------------------------------------------------------------------

	uint64 PlatformMisc::GetCurrentProcessId()
	{
#if VSP_PLATFORM_WINDOWS
		return static_cast<uint64>(::GetCurrentProcessId());
#else
		// No process identity on this platform yet: report 0, and a caller that
		// builds a unique name from it falls back to the name it already had.
		return 0;
#endif
	}

	// -------------------------------------------------------------------------
	// HighResolutionTimer
	// -------------------------------------------------------------------------

	float HighResolutionTimer::Tick()
	{
#if VSP_PLATFORM_WINDOWS
		if (!m_bHasLastTick)
		{
			LARGE_INTEGER nTimerFrequency;
			LARGE_INTEGER nLastTickCounter;
			QueryPerformanceFrequency(&nTimerFrequency);
			QueryPerformanceCounter(&nLastTickCounter);
			m_nTimerFrequency = nTimerFrequency.QuadPart;
			m_nLastTickCounter = nLastTickCounter.QuadPart;
			m_bHasLastTick = true;
			return 0.0f;
		}

		LARGE_INTEGER nCurrentTickCounter;
		QueryPerformanceCounter(&nCurrentTickCounter);

		const double dDeltaSeconds =
			static_cast<double>(nCurrentTickCounter.QuadPart - m_nLastTickCounter) /
			static_cast<double>(m_nTimerFrequency);
		m_nLastTickCounter = nCurrentTickCounter.QuadPart;

		float fDeltaSeconds = static_cast<float>(dDeltaSeconds);
		if (fDeltaSeconds > k_fMaximumDeltaSeconds)
		{
			fDeltaSeconds = k_fMaximumDeltaSeconds;
		}
		return fDeltaSeconds;
#else
		// Portable fallback with the SAME contract as the Windows path: the first
		// tick only seeds the clock and reports 0.0, and a jump beyond the clamp is
		// reported AS the clamp. The state lives in this INSTANCE (the members
		// above) rather than in a function-local static, so two timers in the same
		// process each measure their own interval instead of sharing one.
		using namespace std::chrono;
		const steady_clock::time_point nCurrentTick = steady_clock::now();
		const int64 nCurrentTickCounter = static_cast<int64>(
			duration_cast<nanoseconds>(nCurrentTick.time_since_epoch()).count());

		if (!m_bHasLastTick)
		{
			m_nTimerFrequency = 1000000000;   // One tick per nanosecond, as above.
			m_nLastTickCounter = nCurrentTickCounter;
			m_bHasLastTick = true;
			return 0.0f;
		}

		const double dDeltaSeconds =
			static_cast<double>(nCurrentTickCounter - m_nLastTickCounter) /
			static_cast<double>(m_nTimerFrequency);
		m_nLastTickCounter = nCurrentTickCounter;

		const float fDeltaSeconds = static_cast<float>(dDeltaSeconds);
		return fDeltaSeconds > k_fMaximumDeltaSeconds ? k_fMaximumDeltaSeconds : fDeltaSeconds;
#endif
	}
}
