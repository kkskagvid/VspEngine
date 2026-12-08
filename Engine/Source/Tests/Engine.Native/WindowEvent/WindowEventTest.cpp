// Moved from Engine/Source/Runtime/Engine.Native/Src/WindowHost.cpp so test code lives under Engine/Source/Tests.
#include <cstring>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "Core/Application.h"
#include "Core/Events/WindowEvents.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "WindowEventTests";

	namespace
	{
		void AppendCheck(String& outReport, bool bHasPassed, const char* pDescription, int32& nCheckCount, int32& nFailedCheckCount)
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

		String sReport;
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
		const String sTitle = Application::GetWindowTitle();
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
