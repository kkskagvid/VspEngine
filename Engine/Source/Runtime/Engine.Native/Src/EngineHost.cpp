// ---------------------------------------------------------------------------
// EngineHost C ABI implementation.
//
// Engine.Native.dll is the aggregation layer: it links every static runtime module
// and owns the lifecycle order. The Launch executables only see the POD C ABI in
// Runtime/Engine.Native/Public/Engine.Native/EngineHost.h.
// ---------------------------------------------------------------------------

#include "Engine.Native/EngineHost.h"

#include <ctime>
#include <memory>

#include "Core/Application.h"
#include "Core/Config.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/EngineSettings.h"
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"
#include "Core/Logging/LogBackend.h"
#include "Core/Output/OutputDevice.h"
#include "Core/PlatformMisc.h"
#include "Core/Profiler.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/VspPathBuilder.h"
#include "Engine.Native/EngineInstance.h"
#include "ScriptBackend/ScriptHost.h"
#include "RHI/RenderCore.h"
#include "ScriptBackend/ScriptBackend.h"
#include "Platforms/Platforms.h"
#include "Resource/SubsystemConfig.h"
#include "Resource/VspPaths.h"

#pragma warning(disable : 4996)   // localtime: standard call; result is checked.

namespace
{
	constexpr const char* kLogTag = "EngineHost";

	struct HostContext
	{
		Vsp::GameEngineConfig Config;
		Vsp::ArrayList<Vsp::String> Assemblies;

		std::unique_ptr<Vsp::GameEngine> pEngine;

		Vsp::String sPathConfigurationPath;
		Vsp::String sLogDirectoryPath;

		// The automation schedule exactly as the shell passed it. The DEFAULT
		// cursor offsets are not the shell's business: Initialize assigns them
		// from engine.yaml (automation.*) after the configuration is loaded.
		Vsp::ArrayList<EngineHostInputStep> RawInputSteps;
		Vsp::ArrayList<uint32> RawCaptureFrames;
		Vsp::ArrayList<Vsp::String> RawCapturePaths;

		bool bInitialized = false;
		bool bShutdown = false;

		// ---- The one shutdown entry (M-12) --------------------------------
		// Set by EngineHost_RequestExit (which every exit path calls) and read by
		// EngineHost_Tick before it decides to end the run.
		bool bExitRequested = false;
		int32 nExitReason = ENGINEHOST_EXIT_REASON_UNKNOWN;

		// The managed AppExit notification is delivered exactly once; this is the
		// flag that makes a second request a no-op.
		bool bShutdownStarted = false;

		// True while the ordered teardown is running: a fatal error raised during
		// teardown must be reported, not re-entered.
		bool bTearingDown = false;
	};

	// -------- Logging backends ------------------------------------------------
	// The host owns the output devices the engine logs through. Backends are
	// plain borrowed pointers registered with the Log facade.
	Vsp::OutputDeviceRegistry& GetDeviceRegistry()
	{
		return Vsp::OutputDeviceRegistry::Get();
	}

	// Pointer to each backend that was registered, so Shutdown can REMOVE them
	// before the OutputDeviceRegistry service (which owns the console and
	// debugger devices the backends write through) is destroyed.
	Vsp::OutputDeviceLogBackend* g_pDebugLogBackend = nullptr;
	Vsp::OutputDeviceLogBackend* g_pConsoleLogBackend = nullptr;
	Vsp::OutputDeviceLogBackend* g_pFileLogBackend = nullptr;
	Vsp::OutputDeviceLogBackend* g_pMemoryLogBackend = nullptr;

	void InitializeLogging(const Vsp::EngineSettings& settings, const Vsp::String& sLogDirectoryPath)
	{
		static Vsp::FileOutputDevice s_FileOutputDevice;
		static Vsp::MemoryOutputDevice s_MemoryOutputDevice;
		static Vsp::OutputDeviceLogBackend s_ConsoleLogBackend(GetDeviceRegistry().FindDeviceByName("Console"));
		static Vsp::OutputDeviceLogBackend s_FileLogBackend(&s_FileOutputDevice);
		static Vsp::OutputDeviceLogBackend s_MemoryLogBackend(&s_MemoryOutputDevice);
#if !defined(NDEBUG)
		static Vsp::OutputDeviceLogBackend s_DebugLogBackend(GetDeviceRegistry().FindDeviceByName("Debug"));
		if (settings.Logging.bEnableDebug)
		{
			Vsp::Log::AddBackend(&s_DebugLogBackend);
			g_pDebugLogBackend = &s_DebugLogBackend;
		}
#endif
		if (settings.Logging.bEnableConsole)
		{
			Vsp::Log::AddBackend(&s_ConsoleLogBackend);
			g_pConsoleLogBackend = &s_ConsoleLogBackend;
		}
		Vsp::Log::AddBackend(&s_MemoryLogBackend);
		g_pMemoryLogBackend = &s_MemoryLogBackend;
		GetDeviceRegistry().RegisterDevice(&s_MemoryOutputDevice);

		if (!settings.Logging.bEnableFile || sLogDirectoryPath.IsEmpty())
		{
			return;
		}

		// The log file's NAME is configuration too: the timestamp format and the
		// file extension come from engine.yaml (logging.timeStampFormat /
		// logging.fileExtension).
		Vsp::String sTimeStampText("unknown-time");
		const time_t nNowTime = time(nullptr);
		if (nNowTime != static_cast<time_t>(-1))
		{
			const tm* pLocalTime = localtime(&nNowTime);
			if (pLocalTime != nullptr)
			{
				sTimeStampText = Vsp::VspFormat::Format(settings.Logging.sTimeStampFormat.GetData(),
					pLocalTime->tm_year + 1900, pLocalTime->tm_mon + 1, pLocalTime->tm_mday,
					pLocalTime->tm_hour, pLocalTime->tm_min, pLocalTime->tm_sec);
			}
		}

		const uint64 uProcessId = Vsp::PlatformMisc::GetCurrentProcessId();
		const Vsp::String sLogFileName = uProcessId != 0
			? Vsp::VspFormat::Format("{}-{}{}", sTimeStampText.GetData(), uProcessId, settings.Logging.sFileExtension.GetData())
			: sTimeStampText + settings.Logging.sFileExtension;
		const Vsp::String sLogFilePath = Vsp::VspPathBuilder(sLogDirectoryPath).ToPathWith(sLogFileName);
		if (s_FileOutputDevice.Open(sLogFilePath))
		{
			Vsp::Log::AddBackend(&s_FileLogBackend);
			g_pFileLogBackend = &s_FileLogBackend;
		}
		else
		{
			LOG_WARNING(kLogTag, "Failed to open the log file {}; file logging is disabled.", sLogFilePath.GetData());
		}
	}

	// Copies the shell's POD schedule into the engine's typed schedule. A step
	// without an explicit start gets the configured default cursor and gap, so
	// those timings live in engine.yaml (automation.*), not in the shell.
	void ApplyAutomationSchedule(HostContext& host)
	{
		const Vsp::EngineSettings& settings = Vsp::EngineSettings::Get();
		const Vsp::AutomationSettings& automation = settings.Automation;

		uint32 uKeyCursor = automation.uKeyCursorMilliseconds;
		uint32 uMouseCursor = automation.uMouseCursorMilliseconds;
		uint32 uResizeCursor = automation.uResizeCursorMilliseconds;

		for (size_t nIndex = 0; nIndex < host.RawInputSteps.GetSize(); ++nIndex)
		{
			const EngineHostInputStep& step = host.RawInputSteps[nIndex];
			switch (step.type)
			{
			case 0u:
			{
				const uint32 uStart = (step.startMilliseconds != UINT32_MAX) ? step.startMilliseconds : uKeyCursor;
				Vsp::GameEngineConfig::KeySimulationStep keyStep;
				keyStep.uVirtualKeyCode = step.valueA;
				keyStep.uHoldMilliseconds = step.valueB;
				keyStep.uStartMilliseconds = uStart;
				host.Config.KeySimulationSteps.Add(keyStep);
				uKeyCursor = uStart + step.valueB + automation.uKeyCursorGapMilliseconds;
				break;
			}
			case 1u:
			{
				const uint32 uStart = (step.startMilliseconds != UINT32_MAX) ? step.startMilliseconds : uMouseCursor;
				Vsp::GameEngineConfig::MouseSimulationStep mouseStep;
				mouseStep.nClientX = static_cast<int32>(step.valueA);
				mouseStep.nClientY = static_cast<int32>(step.valueB);
				mouseStep.uStartMilliseconds = uStart;
				mouseStep.bHasExplicitStartTime = true;
				host.Config.MouseSimulationSteps.Add(mouseStep);
				uMouseCursor = uStart + automation.uMouseCursorGapMilliseconds;
				break;
			}
			case 2u:
			{
				const uint32 uStart = (step.startMilliseconds != UINT32_MAX) ? step.startMilliseconds : uResizeCursor;
				Vsp::GameEngineConfig::ResizeSimulationStep resizeStep;
				resizeStep.uClientWidth = step.valueA;
				resizeStep.uClientHeight = step.valueB;
				resizeStep.uStartMilliseconds = uStart;
				host.Config.ResizeSimulationSteps.Add(resizeStep);
				uResizeCursor = uStart + automation.uResizeCursorGapMilliseconds;
				break;
			}
			default:
				break;
			}
		}

		for (size_t nIndex = 0; nIndex < host.RawCaptureFrames.GetSize(); ++nIndex)
		{
			Vsp::GameEngineConfig::FrameCapture frameCapture;
			frameCapture.uFrameIndex = host.RawCaptureFrames[nIndex];
			frameCapture.sFilePath = host.RawCapturePaths[nIndex];
			host.Config.FrameCaptures.Add(frameCapture);
		}
	}

	void ShutdownLogging()
	{
		// The backends are removed BEFORE EngineServices::ShutdownAll(): the
		// OutputDeviceRegistry service owns the console/debugger devices, so a
		// backend left registered would write through a destroyed device while
		// the services are torn down.
		Vsp::Log::Flush();
		if (g_pFileLogBackend != nullptr) { Vsp::Log::RemoveBackend(g_pFileLogBackend); g_pFileLogBackend = nullptr; }
		if (g_pMemoryLogBackend != nullptr) { Vsp::Log::RemoveBackend(g_pMemoryLogBackend); g_pMemoryLogBackend = nullptr; }
		if (g_pConsoleLogBackend != nullptr) { Vsp::Log::RemoveBackend(g_pConsoleLogBackend); g_pConsoleLogBackend = nullptr; }
		if (g_pDebugLogBackend != nullptr) { Vsp::Log::RemoveBackend(g_pDebugLogBackend); g_pDebugLogBackend = nullptr; }
	}

	Vsp::String CopyString(const char* pTextUtf8)
	{
		return (pTextUtf8 != nullptr) ? Vsp::String(pTextUtf8) : Vsp::String();
	}

	// -------- The one shutdown entry (M-12) --------------------------------
	// The POD enum of the header and the engine's own enum are the SAME numbers:
	// the managed AppExit notification carries the number across both sides, so a
	// drift here would make a shutdown log lie. The assertions below make a drift
	// a compile error.
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::Unknown) == ENGINEHOST_EXIT_REASON_UNKNOWN,
		"the host and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::WindowClosed) == ENGINEHOST_EXIT_REASON_WINDOW_CLOSED,
		"the host and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::ApplicationRequest) == ENGINEHOST_EXIT_REASON_APPLICATION_REQUEST,
		"the host and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::FrameBudget) == ENGINEHOST_EXIT_REASON_FRAME_BUDGET,
		"the host and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::FatalError) == ENGINEHOST_EXIT_REASON_FATAL_ERROR,
		"the host and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::External) == ENGINEHOST_EXIT_REASON_EXTERNAL,
		"the host and engine ExitReason values must agree (ABI)");

	const char* GetExitReasonName(int32 nExitReason)
	{
		switch (nExitReason)
		{
		case ENGINEHOST_EXIT_REASON_WINDOW_CLOSED: return "window closed";
		case ENGINEHOST_EXIT_REASON_APPLICATION_REQUEST: return "application requested exit";
		case ENGINEHOST_EXIT_REASON_FRAME_BUDGET: return "frame budget reached";
		case ENGINEHOST_EXIT_REASON_FATAL_ERROR: return "fatal error";
		case ENGINEHOST_EXIT_REASON_EXTERNAL: return "external request";
		default: return "unknown";
		}
	}

	// Records WHY the run is ending. The FIRST request wins, so a window close
	// that lands while the run is already ending cannot rewrite the reason the
	// shutdown log and the managed AppExit notification report.
	void RecordExitRequest(HostContext* pInstance, EngineHostExitReason eReason)
	{
		if (pInstance == nullptr || pInstance->bShutdown)
		{
			return;
		}

		if (!pInstance->bExitRequested)
		{
			pInstance->bExitRequested = true;
			pInstance->nExitReason = static_cast<int32>(eReason);
			LOG_INFO(kLogTag, "Exit requested (reason: {}).", GetExitReasonName(pInstance->nExitReason));
		}
	}

	// THE MANAGED SIDE LEARNS SHUTDOWN STARTED HERE - exactly once, before any
	// script instance is destroyed. This is the first step of the ordered
	// teardown: the managed AppExit handler releases the game module and the
	// bridges that must not outlive the run, and only then do the script
	// OnDestroy calls happen (in EngineHost_Shutdown, through GameEngine's
	// destructor).
	void NotifyShutdownStarted(HostContext* pInstance)
	{
		if (pInstance == nullptr || pInstance->bShutdownStarted)
		{
			return;
		}
		pInstance->bShutdownStarted = true;

		LOG_INFO(kLogTag, "Ordered shutdown started (reason: {}).", GetExitReasonName(pInstance->nExitReason));
		Vsp::ScriptBackend::Get().NotifyAppExit(pInstance->nExitReason);
	}

	// The handler the ENGINE calls for every exit reason (Application owns the
	// registration; the ABI's public face is EngineHost_RequestExit). For a fatal
	// error the request runs the ordered teardown before returning, which is what
	// ProcessFailedExit relies on.
	bool HandleApplicationExitRequest(void* pHandlerUserData, Vsp::Application::ExitReason eReason)
	{
		HostContext* pInstance = static_cast<HostContext*>(pHandlerUserData);
		if (pInstance == nullptr)
		{
			return false;
		}
		return EngineHost_RequestExit(
			reinterpret_cast<EngineHostHandle>(pInstance),
			static_cast<EngineHostExitReason>(static_cast<int32>(eReason)));
	}
}

extern "C" {

EngineHostHandle EngineHost_Create(const EngineHostConfig* pConfig)
{
	// THE CONFIG STRUCT IS VERSIONED BY structSize (M-11). A caller built from
	// another revision is the ordinary way this library is misused, so:
	//   * SMALLER than this build's struct -> refuse: reading the missing fields
	//     would read past the caller's object;
	//   * LARGER -> accept: the fields this build knows are a prefix, and the
	//     extra bytes are the caller's newer contract, ignored (and said so).
	if (pConfig != nullptr && pConfig->structSize < sizeof(EngineHostConfig))
	{
		LOG_ERROR(kLogTag, "EngineHost_Create: the configuration struct is {} byte(s) but this build requires {}; the caller was built against a different EngineHost.h.",
			pConfig->structSize, static_cast<uint32>(sizeof(EngineHostConfig)));
		return nullptr;
	}

	HostContext* pInstance = new (std::nothrow) HostContext();
	if (pInstance == nullptr)
	{
		return nullptr;
	}

	if (pConfig != nullptr)
	{
		if (pConfig->structSize > sizeof(EngineHostConfig))
		{
			LOG_WARNING(kLogTag, "EngineHost_Create: the configuration struct is {} byte(s) but this build knows {}; the extra bytes are ignored.",
				pConfig->structSize, static_cast<uint32>(sizeof(EngineHostConfig)));
		}

		if (pConfig->windowWidth > 0u) { pInstance->Config.uWindowWidth = pConfig->windowWidth; }
		if (pConfig->windowHeight > 0u) { pInstance->Config.uWindowHeight = pConfig->windowHeight; }
		pInstance->Config.uMaxFrameCount = pConfig->maxFrameCount;
		pInstance->Config.bAllowCursorLock = (pConfig->allowCursorLock != 0u);
		pInstance->Config.fFixedDeltaSeconds = pConfig->fixedDeltaSeconds;
		pInstance->Config.uBindlessTextureCapacity = 0u;

		if (pConfig->windowTitleUtf8 != nullptr && pConfig->windowTitleUtf8[0] != '\0')
		{
			pInstance->Config.sWindowTitle = CopyString(pConfig->windowTitleUtf8);
		}
		pInstance->Config.sRuntimeConfigPath = CopyString(pConfig->runtimeConfigPathUtf8);
		pInstance->Config.sDotNetRootPath = CopyString(pConfig->dotNetRootPathUtf8);
		pInstance->sPathConfigurationPath = CopyString(pConfig->pathConfigurationPathUtf8);
		pInstance->sLogDirectoryPath = CopyString(pConfig->logDirectoryUtf8);
		Vsp::Log::SetCrashPromptEnabled(pConfig->showErrorDialog != 0u);

		// The schedule is RECORDED as passed. The default cursors are applied by
		// Initialize once engine.yaml's automation section has been read.
		if (pConfig->inputSteps != nullptr)
		{
			for (uint32_t uStepIndex = 0; uStepIndex < pConfig->inputStepCount; ++uStepIndex)
			{
				pInstance->RawInputSteps.Add(pConfig->inputSteps[uStepIndex]);
			}
		}
		if (pConfig->frameCaptures != nullptr)
		{
			for (uint32_t uCaptureIndex = 0; uCaptureIndex < pConfig->frameCaptureCount; ++uCaptureIndex)
			{
				pInstance->RawCaptureFrames.Add(pConfig->frameCaptures[uCaptureIndex].frameIndex);
				pInstance->RawCapturePaths.Add(CopyString(pConfig->frameCaptures[uCaptureIndex].filePathUtf8));
			}
		}
	}

	return reinterpret_cast<EngineHostHandle>(pInstance);
}

bool EngineHost_LoadAssembly(EngineHostHandle handle, const char* pPathUtf8)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr || pPathUtf8 == nullptr || pPathUtf8[0] == '\0')
	{
		LOG_ERROR(kLogTag, "LoadAssembly: the handle or the assembly path is null.");
		return false;
	}

	if (pInstance->bShutdown)
	{
		LOG_ERROR(kLogTag, "LoadAssembly: the host is already shut down.");
		return false;
	}

	const Vsp::String sAssemblyPath(pPathUtf8);

	// Before initialization the manifest is only RECORDED: the managed runtime
	// does not exist yet. Initialize loads the list in order, after Interop is
	// registered.
	if (!pInstance->bInitialized)
	{
		pInstance->Assemblies.Add(sAssemblyPath);
		return true;
	}

	Vsp::String sErrorText;
	if (!Vsp::ScriptBackend::Get().LoadAssembly(sAssemblyPath, sErrorText))
	{
		LOG_ERROR(kLogTag, "LoadAssembly failed for '{}': {}", sAssemblyPath.GetData(), sErrorText.GetData());
		return false;
	}
	return true;
}

bool EngineHost_Initialize(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr)
	{
		return false;
	}
	if (pInstance->bInitialized)
	{
		LOG_WARNING(kLogTag, "Initialize called twice; the second call is ignored.");
		return true;
	}
	if (pInstance->bShutdown)
	{
		LOG_ERROR(kLogTag, "Initialize: the host is already shut down.");
		return false;
	}

	// THE ONE SHUTDOWN ENTRY IS REGISTERED BEFORE ANY SUBSYSTEM STARTS, so a
	// fatal error raised during initialization still runs through the ordered
	// teardown (which treats a half-initialized host as a host with nothing but
	// the parts it started to tear down). EngineHost_Shutdown clears it again.
	Vsp::Application::SetExitRequestHandler(&HandleApplicationExitRequest, pInstance);

	// ---- 1. Core ----------------------------------------------------------
	// The path configuration is read first because the log file, the resource
	// directory, the .NET root and engine.yaml itself come out of it. A run
	// without VspPaths.yaml is refused: every path is configuration now, so
	// there is no built-in fallback to run with.
	if (!Vsp::VspPaths::Get().Initialize(pInstance->sPathConfigurationPath) ||
		!Vsp::VspPaths::Get().IsLoaded())
	{
		const char* pReason = "VspPaths.yaml could not be read; every path is configuration and the run cannot start.";
		LOG_ERROR(kLogTag, "{}", pReason);
		return false;
	}

	// engine.yaml: the typed native settings. Missing required keys are listed
	// and the run is refused (no silent built-in defaults).
	Vsp::Config::Get().SetDirectory(Vsp::VspPaths::Get().ResolveResourceDirectory());
	Vsp::String sConfigError;
	if (!Vsp::Config::Get().LoadFile("engine.yaml", sConfigError) ||
		!Vsp::EngineSettings::Get().Load("engine.yaml", sConfigError))
	{
		LOG_ERROR(kLogTag, "engine.yaml could not be loaded: {}", sConfigError.GetData());
		return false;
	}

	if (!Vsp::EngineSettings::Get().Graphics.sBackend.Equals("vulkan"))
	{
		LOG_ERROR(kLogTag, "the configured graphics backend '{}' is not available.",
			Vsp::EngineSettings::Get().Graphics.sBackend.GetData());
		return false;
	}

	// SUBSYSTEM CONFIGURATION (M-13) is loaded and validated ONCE here - before
	// any renderer or UI service exists - and a failure names EVERY missing key in
	// one report rather than failing module by module at first use. The validator
	// logs nothing itself, so this is the one message.
	Vsp::String sSubsystemConfigReport;
	if (!Vsp::LoadAndValidateSubsystemConfigs(sSubsystemConfigReport))
	{
		LOG_ERROR(kLogTag, "Subsystem configuration is incomplete: {}", sSubsystemConfigReport.GetData());
		return false;
	}

	// The host's configuration (window overrides, frame budget) is applied over
	// the standing values from engine.yaml.
	if (pInstance->Config.sWindowTitle.IsEmpty())
	{
		pInstance->Config.sWindowTitle = Vsp::EngineSettings::Get().Window.sTitle;
	}
	if (pInstance->Config.uWindowWidth == 0u)
	{
		pInstance->Config.uWindowWidth = Vsp::EngineSettings::Get().Window.uWidth;
	}
	if (pInstance->Config.uWindowHeight == 0u)
	{
		pInstance->Config.uWindowHeight = Vsp::EngineSettings::Get().Window.uHeight;
	}
	pInstance->Config.uBindlessTextureCapacity = Vsp::EngineSettings::Get().Graphics.uBindlessCapacityOverride;
	ApplyAutomationSchedule(*pInstance);

	if (pInstance->sLogDirectoryPath.IsEmpty())
	{
		pInstance->sLogDirectoryPath = Vsp::VspPaths::Get().GetLogDirectory();
	}
	InitializeLogging(Vsp::EngineSettings::Get(), pInstance->sLogDirectoryPath);
	Vsp::SetCrashLogDirectory(pInstance->sLogDirectoryPath);
	LOG_INFO(kLogTag, "Core initialized.");

	// ---- 2. Platforms -----------------------------------------------------
	Vsp::Platforms::Register();
	LOG_INFO(kLogTag, "Platforms initialized.");

	// ---- 3. Jobs ----------------------------------------------------------
	if (!Vsp::JobSystem::Get().Initialize(Vsp::EngineSettings::Get().Jobs.uWorkerCount))
	{
		LOG_ERROR(kLogTag, "The job system could not start.");
		return false;
	}
	LOG_INFO(kLogTag, "Jobs initialized ({} worker thread(s)).", Vsp::JobSystem::Get().GetWorkerCount());

	// ---- 4. Event ---------------------------------------------------------
	LOG_INFO(kLogTag, "Event initialized.");

	// ---- 5. Profiler (before RHI) ----------------------------------------
	Vsp::Profiler::Get().Initialize();
	LOG_INFO(kLogTag, "Profiler initialized ({}).",
		Vsp::Profiler::Get().IsEnabled() ? "enabled" : "no-op build");

	// ---- 6. Resource (the path service and the loading layer) ------------
	// The path service was read at the top because logging needs it; the
	// resource layer is reported here, before the world, as the lifecycle says.
	LOG_INFO(kLogTag, "Resource initialized (root: {}).",
		Vsp::VspPaths::Get().GetEngineRootDirectory().GetData());

	// ---- 7. RHI, World, Physics, Render, ScriptBackend, Interop -----------
	// The instance creates the window (RHI needs it), selects the Vulkan
	// backend, initializes the scene/physics, attaches Render, starts the
	// managed runtime and creates the script instances. It follows the same
	// order and logs each step.
	pInstance->Config.Assemblies = pInstance->Assemblies;
	if (!pInstance->Config.sRuntimeConfigPath.IsEmpty())
	{
		// keep the explicit path
	}
	else
	{
		pInstance->Config.sRuntimeConfigPath = Vsp::VspPaths::Get().ResolveRuntimeConfigPath();
	}
	if (pInstance->Config.sDotNetRootPath.IsEmpty())
	{
		pInstance->Config.sDotNetRootPath = Vsp::VspPaths::Get().ResolveDotNetRoot();
	}
	if (pInstance->Config.sDotNetRootPath.IsEmpty())
	{
		const char* pReason = "No .NET runtime root was found (VspPaths.yaml dotNetRootCandidates); the managed runtime cannot start.";
		LOG_ERROR(kLogTag, "{}", pReason);
		return false;
	}

	pInstance->pEngine = std::make_unique<Vsp::GameEngine>();
	Vsp::String sErrorText;
	if (!pInstance->pEngine->Initialize(pInstance->Config, sErrorText))
	{
		LOG_ERROR(kLogTag, "Engine initialization failed: {}", sErrorText.GetData());
		Vsp::Log::Flush();
		pInstance->pEngine.reset();
		return false;
	}

	pInstance->bInitialized = true;
	LOG_INFO(kLogTag, "EngineHost initialized.");
	return true;
}

bool EngineHost_Tick(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr || !pInstance->bInitialized || pInstance->bShutdown || pInstance->pEngine == nullptr)
	{
		return false;
	}

	const bool bKeepRunning = pInstance->pEngine->TickFrame();
	if (bKeepRunning)
	{
		return true;
	}

	// THE RUN IS OVER: run the ordered teardown BEFORE answering false. The
	// managed AppExit notification, the script OnDestroy calls, the log flush and
	// the managed runtime close all happen here, so a caller that stops at the
	// first false cannot skip teardown (and a later EngineHost_Shutdown is an
	// idempotent no-op).
	if (!pInstance->bExitRequested)
	{
		// The engine stopped for a reason none of the exit paths recorded (a
		// platform window that died without a close event, for example).
		RecordExitRequest(pInstance, ENGINEHOST_EXIT_REASON_UNKNOWN);
	}

	EngineHost_Shutdown(handle);
	return false;
}

bool EngineHost_RequestExit(EngineHostHandle handle, EngineHostExitReason reason)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr || pInstance->bShutdown)
	{
		return false;
	}

	RecordExitRequest(pInstance, reason);

	// THE FATAL PATH RUNS THE ORDERED TEARDOWN SYNCHRONOUSLY. ProcessFailedExit
	// logs and saves the log first, then calls this; when it returns, the managed
	// AppExit notification, the script destruction, the log flush and the runtime
	// close have all happened, and only then may the process terminate. A fatal
	// error raised while the teardown is already running must not recurse, which
	// is what bTearingDown refuses.
	if (reason == ENGINEHOST_EXIT_REASON_FATAL_ERROR)
	{
		if (pInstance->bTearingDown)
		{
			LOG_ERROR(kLogTag, "EngineHost_RequestExit: a fatal error arrived while the ordered shutdown is already running; the teardown is not re-entered.");
			return false;
		}

		LOG_INFO(kLogTag, "The ordered shutdown runs synchronously before the process exits (fatal error).");
		EngineHost_Shutdown(handle);
		return true;
	}

	return true;
}

void EngineHost_SimulateFatalError(EngineHostHandle handle, const char* pReasonUtf8)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr)
	{
		return;
	}

	// The real fatal path: report, save, tear down in order, terminate. It never
	// returns, so the header's declaration needs no exit code from here.
	VSP_FATAL_ERROR(kLogTag, "simulated fatal error: {}",
		(pReasonUtf8 != nullptr) ? pReasonUtf8 : "no reason given");
}

void EngineHost_Shutdown(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr || pInstance->bShutdown)
	{
		return;
	}
	pInstance->bShutdown = true;
	pInstance->bTearingDown = true;

	// THE MANAGED APPEXIT NOTIFICATION COMES FIRST, before the engine instance
	// (and with it every script instance) is destroyed: the managed side releases
	// its game module and per-run state while the scripts and the graphics
	// backend are still alive.
	NotifyShutdownStarted(pInstance);

	// The RENDER BATCHER measures itself HERE, at the place a run actually ends:
	// the frame loop is the EngineHost_Tick loop, not GameEngine::Run(), so this
	// is the one place on the host path that reports what the batcher did - how
	// many state changes it did not have to record (the same pipeline or buffer
	// bound twice in a row) and how many material blocks it did not have to
	// upload again (two draws sharing one material read the one slot that already
	// holds it). RenderCore is alive until EngineServices::ShutdownAll below.
	if (pInstance->pEngine != nullptr)
	{
		const Vsp::RenderCore& renderBatcher = Vsp::RenderCore::Get();
		LOG_INFO(kLogTag, "Render batcher: {} redundant state change(s) skipped and {} material block(s) reused over {} frame(s).",
			renderBatcher.GetSkippedStateChangeCount(),
			renderBatcher.GetReusedMaterialBlockCount(),
			pInstance->pEngine->GetFrameCount());
		Vsp::Log::Flush();
	}

	// Reverse order. GameEngine's destructor destroys the managed instances and
	// lets the managed render pipeline release its GPU resources; the runtime
	// context closes after the instance is gone.
	LOG_INFO(kLogTag, "Shutdown: destroying the engine instance.");
	Vsp::Log::Flush();
	if (pInstance->pEngine != nullptr)
	{
		pInstance->pEngine.reset();
	}
	LOG_INFO(kLogTag, "Shutdown: engine instance destroyed.");
	Vsp::Log::Flush();

	Vsp::ScriptBackend::Get().Shutdown();
	LOG_INFO(kLogTag, "Shutdown: managed runtime closed.");
	Vsp::Log::Flush();

	Vsp::Profiler::Get().Shutdown();
	Vsp::JobSystem::Get().Shutdown();
	LOG_INFO(kLogTag, "Shutdown: jobs and profiler stopped.");
	Vsp::Log::Flush();

	// The logging backends point at devices the OutputDeviceRegistry service
	// owns; they must be unregistered before that service is destroyed.
	LOG_INFO(kLogTag, "Shutdown: engine services are next; logging stops here.");
	ShutdownLogging();

	// Every remaining engine service (scene, clock, path service, ...) is
	// destroyed in reverse creation order.
	Vsp::EngineServices::ShutdownAll();

	Vsp::Platforms::Unregister();

	// The engine's exit hook pointed at this host instance; it must not outlive
	// the host (a fatal error during process teardown would otherwise call into
	// deleted state). The ordered teardown has already run.
	Vsp::Application::SetExitRequestHandler(nullptr, nullptr);
	pInstance->bTearingDown = false;
}

void EngineHost_Destroy(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr)
	{
		return;
	}
	if (!pInstance->bShutdown)
	{
		EngineHost_Shutdown(handle);
	}
	delete pInstance;
}

} // extern "C"