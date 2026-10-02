#include "RuntimePCH.h"

#include <cstring>

#include "Classes/Application.h"
#include "Classes/Cursor.h"
#include "Classes/Time.h"
#include "Common/PlatformMisc.h"
#include "Core/Input/InputManager.h"
#include "Core/Logging/Log.h"
#include "Scripting/ScriptExport.h"

// -------------------------------------------------------------------------
// Native exports consumed by managed code (C# -> C++ direction).
// VspEngine's NativeApi.cs P/Invokes these exact names from VspCore.dll.
// This file covers input, time and logging; the scene object model lives in
// SceneExport.cpp and the wrapped graphics API in RhiExport.cpp.
// Everything is plain data in/out - no exceptions cross the boundary.
// -------------------------------------------------------------------------

// True when the value names one of the modifier keys the engine knows. An
// unknown value is a caller mistake: it is reported and treated as "no".
static bool IsKnownInputModifier(int32 nModifier)
{
	return nModifier >= static_cast<int32>(Vsp::InputModifier::Shift)
		&& nModifier <= static_cast<int32>(Vsp::InputModifier::RightSuper);
}

// -------- Input (keyboard) --------

CSHARP_EXPORT int32 VspInput_IsKeyDown(int32 nKeyCode)
{
	return Vsp::InputManager::Get().IsKeyDown(static_cast<Vsp::KeyCode>(nKeyCode)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_WasKeyPressed(int32 nKeyCode)
{
	return Vsp::InputManager::Get().WasKeyPressed(static_cast<Vsp::KeyCode>(nKeyCode)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_WasKeyReleased(int32 nKeyCode)
{
	return Vsp::InputManager::Get().WasKeyReleased(static_cast<Vsp::KeyCode>(nKeyCode)) ? 1 : 0;
}

// One typed character per call, DRAINING the queue; 0 means the queue is empty.
// U+0000 is never something a person types, which is what lets one return value
// say both "here is a character" and "there are no more" without an out-parameter.
CSHARP_EXPORT uint32 VspInput_PopTypedCharacter()
{
	uint32 uCodePoint = 0;
	if (!Vsp::InputManager::Get().PopTypedCharacter(uCodePoint))
	{
		return 0;
	}
	return uCodePoint;
}

// -------- Input (mouse) --------

CSHARP_EXPORT int32 VspInput_IsMouseButtonDown(int32 nButton)
{
	return Vsp::InputManager::Get().IsMouseButtonDown(nButton) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_WasMouseButtonPressed(int32 nButton)
{
	return Vsp::InputManager::Get().WasMouseButtonPressed(nButton) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_WasMouseButtonReleased(int32 nButton)
{
	return Vsp::InputManager::Get().WasMouseButtonReleased(nButton) ? 1 : 0;
}

CSHARP_EXPORT float VspInput_GetMousePositionX()
{
	return Vsp::InputManager::Get().GetMousePositionX();
}

CSHARP_EXPORT float VspInput_GetMousePositionY()
{
	return Vsp::InputManager::Get().GetMousePositionY();
}

CSHARP_EXPORT float VspInput_GetMouseDeltaX()
{
	return Vsp::InputManager::Get().GetMouseDeltaX();
}

CSHARP_EXPORT float VspInput_GetMouseDeltaY()
{
	return Vsp::InputManager::Get().GetMouseDeltaY();
}

CSHARP_EXPORT float VspInput_GetScrollX()
{
	return Vsp::InputManager::Get().GetScrollX();
}

CSHARP_EXPORT float VspInput_GetScrollY()
{
	return Vsp::InputManager::Get().GetScrollY();
}

// -------- Modifier keys --------
// Shift, Control, Alt and the platform key, generically AND per side. An
// unknown modifier value is reported and answered "not down".

CSHARP_EXPORT int32 VspInput_IsModifierDown(int32 nModifier)
{
	if (!IsKnownInputModifier(nModifier))
	{
		LOG_ERROR("Input", "VspInput_IsModifierDown: {} is not an input modifier.", nModifier);
		return 0;
	}
	return Vsp::InputManager::Get().IsModifierDown(static_cast<Vsp::InputModifier>(nModifier)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_WasModifierPressed(int32 nModifier)
{
	if (!IsKnownInputModifier(nModifier))
	{
		LOG_ERROR("Input", "VspInput_WasModifierPressed: {} is not an input modifier.", nModifier);
		return 0;
	}
	return Vsp::InputManager::Get().WasModifierPressed(static_cast<Vsp::InputModifier>(nModifier)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_WasModifierReleased(int32 nModifier)
{
	if (!IsKnownInputModifier(nModifier))
	{
		LOG_ERROR("Input", "VspInput_WasModifierReleased: {} is not an input modifier.", nModifier);
		return 0;
	}
	return Vsp::InputManager::Get().WasModifierReleased(static_cast<Vsp::InputModifier>(nModifier)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_IsAnyModifierDown()
{
	return Vsp::InputManager::Get().IsAnyModifierDown() ? 1 : 0;
}

// -------- Raw input --------
// The device's own movement, and whether this platform can report it. A run
// that cannot enable it keeps the cursor-derived delta, which is what the
// managed side is told so it does not mistake one quantity for the other.

CSHARP_EXPORT int32 VspInput_IsRawInputAvailable()
{
	return Vsp::InputManager::Get().IsRawInputAvailable() ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_IsRawInputEnabled()
{
	return Vsp::InputManager::Get().IsRawInputEnabled() ? 1 : 0;
}

CSHARP_EXPORT int32 VspInput_SetRawInputEnabled(int32 bIsEnabled)
{
	return Vsp::InputManager::Get().SetRawInputEnabled(bIsEnabled != 0) ? 1 : 0;
}

CSHARP_EXPORT float VspInput_GetRawMouseDeltaX()
{
	return Vsp::InputManager::Get().GetRawMouseDeltaX();
}

CSHARP_EXPORT float VspInput_GetRawMouseDeltaY()
{
	return Vsp::InputManager::Get().GetRawMouseDeltaY();
}

// -------- Cursor --------
// How the pointer behaves while the game is played. The engine owns the pointer's
// visibility and its freedom of movement; a game asks for the mode it wants.

CSHARP_EXPORT int32 VspInput_GetCursorMode()
{
	return static_cast<int32>(Vsp::Cursor::GetMode());
}

CSHARP_EXPORT void VspInput_SetCursorMode(int32 nCursorMode)
{
	// Anything the engine does not know is the ordinary pointer, which is the safe
	// answer: it is the mode that leaves the user in control of their machine.
	Vsp::CursorMode eCursorMode = Vsp::CursorMode::Visible;
	if (nCursorMode == static_cast<int32>(Vsp::CursorMode::Confined))
	{
		eCursorMode = Vsp::CursorMode::Confined;
	}
	else if (nCursorMode == static_cast<int32>(Vsp::CursorMode::Locked))
	{
		eCursorMode = Vsp::CursorMode::Locked;
	}

	Vsp::Cursor::SetMode(eCursorMode);
}

// What is ACTUALLY happening, not what the game asked for: a run that refused the
// pointer (--no-cursor-lock) answers 0 here even while the game's requested mode is
// Locked, which is exactly what an interface drawing its own pointer must know.
CSHARP_EXPORT int32 VspInput_IsCursorLocked()
{
	return Vsp::Cursor::IsPointerTaken() ? 1 : 0;
}

// -------- Time --------
// The engine clock (Classes/Time) is the single source of frame timing; these
// exports are the whole surface managed code sees of it.

CSHARP_EXPORT float VspTime_GetDeltaTime()
{
	return Vsp::Time::Get().GetDeltaTime();
}

CSHARP_EXPORT float VspTime_GetUnscaledDeltaTime()
{
	return Vsp::Time::Get().GetUnscaledDeltaTime();
}

CSHARP_EXPORT float VspTime_GetElapsedTime()
{
	return Vsp::Time::Get().GetElapsedTime();
}

CSHARP_EXPORT float VspTime_GetUnscaledElapsedTime()
{
	return Vsp::Time::Get().GetUnscaledElapsedTime();
}

CSHARP_EXPORT int64 VspTime_GetFrameCount()
{
	return static_cast<int64>(Vsp::Time::Get().GetFrameCount());
}

CSHARP_EXPORT float VspTime_GetFramesPerSecond()
{
	return Vsp::Time::Get().GetFramesPerSecond();
}

CSHARP_EXPORT float VspTime_GetTimeScale()
{
	return Vsp::Time::Get().GetTimeScale();
}

CSHARP_EXPORT void VspTime_SetTimeScale(float fTimeScale)
{
	Vsp::Time::Get().SetTimeScale(fTimeScale);
}

CSHARP_EXPORT int32 VspTime_IsFixedTimeStep()
{
	return Vsp::Time::Get().IsFixedTimeStep() ? 1 : 0;
}

CSHARP_EXPORT float VspTime_GetFixedDeltaTime()
{
	return Vsp::Time::Get().GetFixedDeltaSeconds();
}

// -------- Engine paths --------

// Directory the executable lives in, as UTF-8. Managed code uses it to find the
// assets that are staged next to the executable - the compiled shaders above all.
CSHARP_EXPORT int32 VspPlatform_GetExecutableDirectoryUtf8(char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pBufferUtf8 == nullptr || nBufferCapacityBytes <= 0)
	{
		return 0;
	}

	const Vsp::VspString sExecutableDirectory = Vsp::PlatformMisc::GetExecutableDirectoryPath();
	const size_t nTextByteCount = strlen(sExecutableDirectory.GetData());
	const size_t nMaxCopyByteCount = static_cast<size_t>(nBufferCapacityBytes) - 1u;
	const size_t nCopyByteCount = nTextByteCount < nMaxCopyByteCount ? nTextByteCount : nMaxCopyByteCount;

	if (nCopyByteCount > 0)
	{
		memcpy(pBufferUtf8, sExecutableDirectory.GetData(), nCopyByteCount);
	}
	pBufferUtf8[nCopyByteCount] = '\0';
	return static_cast<int32>(nCopyByteCount);
}

// -------- Logging --------

CSHARP_EXPORT void VspLog_Message(const char* pMessageUtf8)
{
	if (pMessageUtf8 != nullptr)
	{
		LOG_INFO("Script", "{}", pMessageUtf8);
	}
}

CSHARP_EXPORT void VspLog_Debug(const char* pMessageUtf8)
{
	if (pMessageUtf8 != nullptr)
	{
		LOG_DEBUG("Script", "{}", pMessageUtf8);
	}
}

CSHARP_EXPORT void VspLog_Info(const char* pMessageUtf8)
{
	if (pMessageUtf8 != nullptr)
	{
		LOG_INFO("Script", "{}", pMessageUtf8);
	}
}

CSHARP_EXPORT void VspLog_Warning(const char* pMessageUtf8)
{
	if (pMessageUtf8 != nullptr)
	{
		LOG_WARNING("Script", "{}", pMessageUtf8);
	}
}

CSHARP_EXPORT void VspLog_Error(const char* pMessageUtf8)
{
	if (pMessageUtf8 != nullptr)
	{
		LOG_ERROR("Script", "{}", pMessageUtf8);
	}
}

// -------- Application --------
// The run itself, as a game reaches it: Classes/Application holds what the engine
// published (the window's size and title) and the flag that says whether the run
// is still going. These exports are the whole surface managed code sees of it.

CSHARP_EXPORT uint32 VspApplication_GetWindowWidth()
{
	return Vsp::Application::GetWindowWidth();
}

CSHARP_EXPORT uint32 VspApplication_GetWindowHeight()
{
	return Vsp::Application::GetWindowHeight();
}

CSHARP_EXPORT float VspApplication_GetAspectRatio()
{
	return Vsp::Application::GetAspectRatio();
}

CSHARP_EXPORT int32 VspApplication_IsRunning()
{
	return Vsp::Application::IsRunning() ? 1 : 0;
}

CSHARP_EXPORT void VspApplication_RequestExit()
{
	Vsp::Application::RequestExit();
}

// Whether this run has the in-game editor on (--editor / launch.json). The editor's
// views live in Runtime/VspEngine/Editor and draw only when this answers 1.
CSHARP_EXPORT int32 VspApplication_IsEditorEnabled()
{
	return Vsp::Application::IsEditorEnabled() ? 1 : 0;
}

// The window title into a caller-owned buffer; the same buffer contract as the
// other string exports. False (with the reason logged) when it does not fit.
CSHARP_EXPORT int32 VspApplication_GetWindowTitle(char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pBufferUtf8 == nullptr || nBufferCapacityBytes <= 0)
	{
		LOG_ERROR("Script", "VspApplication_GetWindowTitle: a buffer of at least one byte is required.");
		return 0;
	}

	const Vsp::VspString& sTitle = Vsp::Application::GetWindowTitle();
	const size_t nByteCount = sTitle.GetByteLength();
	if (nByteCount + 1u > static_cast<size_t>(nBufferCapacityBytes))
	{
		LOG_ERROR("Script", "VspApplication_GetWindowTitle: the title holds {} byte(s); the buffer holds {}.",
			nByteCount, nBufferCapacityBytes);
		return 0;
	}

	std::memcpy(pBufferUtf8, sTitle.GetData(), nByteCount);
	pBufferUtf8[nByteCount] = '\0';
	return 1;
}

