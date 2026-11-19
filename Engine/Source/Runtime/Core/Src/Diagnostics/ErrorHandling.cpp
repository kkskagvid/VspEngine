#include "Core/RuntimePCH.h"

#include <ctime>

#include "Core/PlatformMisc.h"
#include "Core/VspPathBuilder.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/Output/OutputDevice.h"

// localtime is the STANDARD call and the one a ported build has; MSVC prefers
// localtime_s and reports the portable spelling as an error under /sdl. The same
// suppression LaunchLoop uses keeps the standard call (its result is checked for
// null either way, so the "unsafe" part of the warning does not apply here).
#pragma warning(disable : 4996)

namespace Vsp
{
	static constexpr const char* kLogTag = "ProcessFailedExit";

	// Where the fatal path writes a release run's collected log. The host sets
	// it once; an empty value means "next to the executable", which is where a
	// staged run keeps everything it writes.
	static VspString& GetCrashLogDirectoryStorage()
	{
		static VspString s_sCrashLogDirectory;
		return s_sCrashLogDirectory;
	}

	void SetCrashLogDirectory(const VspString& sDirectoryPath)
	{
		GetCrashLogDirectoryStorage() = sDirectoryPath;
	}

	// A RELEASE build keeps its log in memory (MemoryOutputDevice) and writes it
	// out only when the process exits abnormally - which is here. A DEBUG build
	// has already written every line to its log file, so no memory device is
	// registered: the lookup finds nothing and this is a no-op.
	static void SaveCollectedLogOnFailure()
	{
		OutputDevice* pDeferredDevice = OutputDeviceRegistry::Get().FindDeviceByName("Memory");
		if (pDeferredDevice == nullptr)
		{
			return;
		}

		// The name says a crash produced the file, and the timestamp keeps the next
		// one from overwriting it. The clock is READ and CHECKED for the same reason
		// Launch checks it: a machine whose clock is out of range still gets the log.
		const LoggingSettings& settings = EngineSettings::Get().Logging;

		VspString sTimeStampText("unknown-time");
		const time_t nNowTime = time(nullptr);
		if (nNowTime != static_cast<time_t>(-1))
		{
			const tm* pLocalTime = localtime(&nNowTime);
			if (pLocalTime != nullptr)
			{
				sTimeStampText = VspFormat::Format(settings.sTimeStampFormat.GetData(),
					pLocalTime->tm_year + 1900, pLocalTime->tm_mon + 1, pLocalTime->tm_mday,
					pLocalTime->tm_hour, pLocalTime->tm_min, pLocalTime->tm_sec);
			}
		}

		VspString sLogDirectory = GetCrashLogDirectoryStorage();
		if (sLogDirectory.IsEmpty())
		{
			sLogDirectory = PlatformMisc::GetExecutableDirectoryPath();
		}

		// The crash file's SUFFIX is configuration too (logging.crashFileSuffix).
		const VspString sLogFilePath = VspPathBuilder(sLogDirectory)
			.ToPathWith(sTimeStampText + settings.sCrashFileSuffix);
		pDeferredDevice->SaveToFile(sLogFilePath);
	}

	void ProcessFailedExit(const char* pTag, const VspString& sReason)
	{
		// 1. The fatal entry. Log::Write collects the recent history into a
		//    crash report and forwards it to every registered backend, so the
		//    log file (or the debugger) has the reason AND what led to it.
		Log::Write(LogLevel::Fatal, pTag, sReason);

		// 2. Make sure what was just written really left the process.
		Log::Flush();

		// 2b. A release build's log lived in memory until now; save it, so the one
		//     run that failed is the one run that leaves a log file behind.
		SaveCollectedLogOnFailure();

		// 3. The crash prompt, unless it was switched off (automation runs use
		//    --silent, where a modal dialog would block a headless run).
		if (Log::IsCrashPromptEnabled())
		{
			VspString sReport;
			sReport.Append("A fatal error occurred and the engine will terminate.\n");
			sReport.Append("========================================\n");
			sReport.Append(sReason);
			sReport.Append("\n========================================\n");

			VspString sHistoryText;
			Log::CollectHistory(sHistoryText);
			sReport.Append("Collected log history:\n");
			sReport.Append(sHistoryText);
			sReport.Append("========================================\n");

			PlatformMisc::ShowErrorPrompt("Vsp Engine - Fatal Error", sReport.GetData());
		}
		else
		{
			// Prompts are off: the backends have the whole report already, but
			// a reader of a console log should still see where it stopped.
			LOG_ERROR(kLogTag, "Process terminates here: '{}' is fatal.", pTag != nullptr ? pTag : "");
		}

		// 4. Terminate. The exit code is non-zero so a scheduled run (and the
		//    acceptance script that watches it) sees the failure.
		PlatformMisc::TerminateProcess(1);

		// PlatformMisc::TerminateProcess never returns; the loop keeps the
		// [[noreturn]] contract provable to the compiler even if a future
		// implementation of it does return.
		while (true)
		{
			PlatformMisc::TerminateProcess(1);
		}
	}

	void ProcessFailedExit(const char* pTag, const char* pReasonUtf8)
	{
		ProcessFailedExit(pTag, VspString(pReasonUtf8));
	}
}