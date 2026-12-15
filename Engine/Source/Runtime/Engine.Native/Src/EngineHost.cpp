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
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"
#include "Core/Logging/LogBackend.h"
#include "Core/Output/OutputDevice.h"
#include "Core/PlatformMisc.h"
#include "Core/Profiler.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Engine.Native/GameEngine.h"
#include "ScriptBackend/ScriptHost.h"
#include "RHI/RenderCore.h"
#include "ScriptBackend/ScriptBackend.h"
#include "Platforms/Platforms.h"

#pragma warning(disable : 4996)   // localtime: standard call; result is checked.

namespace
{
	constexpr const char* kLogTag = "EngineHost";

	struct HostContext
	{
		enum class State
		{
			Created,
			Initializing,
			Running,
			ExitRequested,
			ShuttingDown,
			Stopped,
		};

		Vsp::ApplicationArguments Config;
		Vsp::ArrayList<Vsp::String> Assemblies;

		std::unique_ptr<Vsp::GameEngine> pEngine;

		bool bLaunched = false;
		State CurrentState = State::Created;
		int32 nExitReason = ENGINEHOST_EXIT_REASON_UNKNOWN;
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

	void InitializeLogging(const Vsp::String& sLogDirectoryPath)
	{
		static Vsp::FileOutputDevice s_FileOutputDevice;
		static Vsp::MemoryOutputDevice s_MemoryOutputDevice;
		static Vsp::OutputDeviceLogBackend s_ConsoleLogBackend(GetDeviceRegistry().FindDeviceByName("Console"));
		static Vsp::OutputDeviceLogBackend s_FileLogBackend(&s_FileOutputDevice);
		static Vsp::OutputDeviceLogBackend s_MemoryLogBackend(&s_MemoryOutputDevice);
#if !defined(NDEBUG)
		static Vsp::OutputDeviceLogBackend s_DebugLogBackend(GetDeviceRegistry().FindDeviceByName("Debug"));
		Vsp::Log::AddBackend(&s_DebugLogBackend);
		g_pDebugLogBackend = &s_DebugLogBackend;
#endif
		Vsp::Log::AddBackend(&s_ConsoleLogBackend);
		g_pConsoleLogBackend = &s_ConsoleLogBackend;
		Vsp::Log::AddBackend(&s_MemoryLogBackend);
		g_pMemoryLogBackend = &s_MemoryLogBackend;
		GetDeviceRegistry().RegisterDevice(&s_MemoryOutputDevice);

		if (sLogDirectoryPath.IsEmpty())
		{
			return;
		}

		Vsp::String sTimeStampText("unknown-time");
		const time_t nNowTime = time(nullptr);
		if (nNowTime != static_cast<time_t>(-1))
		{
			const tm* pLocalTime = localtime(&nNowTime);
			if (pLocalTime != nullptr)
			{
				sTimeStampText = Vsp::VspFormat::Format("{:04}-{:02}-{:02}-{:02}-{:02}-{:02}",
					pLocalTime->tm_year + 1900, pLocalTime->tm_mon + 1, pLocalTime->tm_mday,
					pLocalTime->tm_hour, pLocalTime->tm_min, pLocalTime->tm_sec);
			}
		}

		const uint64 uProcessId = Vsp::PlatformMisc::GetCurrentProcessId();
		const Vsp::String sLogFileName = uProcessId != 0
			? Vsp::VspFormat::Format("{}-{}.log", sTimeStampText.GetData(), uProcessId)
			: sTimeStampText + ".log";
		const Vsp::String sLogFilePath = sLogDirectoryPath + "/" + sLogFileName;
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
		if (pInstance == nullptr || pInstance->CurrentState >= HostContext::State::ShuttingDown)
		{
			return;
		}

		if (pInstance->CurrentState != HostContext::State::ExitRequested)
		{
			pInstance->CurrentState = HostContext::State::ExitRequested;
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
		if (pInstance == nullptr)
		{
			return;
		}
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

int EngineHost_Run(const wchar_t* commandLine, const char* manifestFileName)
{
	if (!commandLine || !manifestFileName) return 1;
	EngineHostHandle host = EngineHost_Create(nullptr);
	if (!host) return 1;

	auto& context = *reinterpret_cast<HostContext*>(host);
	context.bLaunched = true;
	auto& options = context.Config;
	Vsp::String error;
	auto& config = Vsp::Config::Get();
	const auto manifest = Vsp::Application::ResolvePath(manifestFileName);
	bool ok = Vsp::Application::ProcessArguments(commandLine, options) &&
		config.LoadFileAtPath(manifestFileName, manifest, error);
	if (ok)
	{
		const auto assemblies = config.GetStringArray(manifestFileName, "assemblies");
		ok = !assemblies.IsEmpty();
		for (size_t i = 0; ok && i < assemblies.GetSize(); ++i)
		{
			ok = !assemblies[i].IsEmpty() &&
				EngineHost_LoadAssembly(host, Vsp::Application::ResolvePath(assemblies[i]).GetData());
		}
	}
	if (!ok)
	{
		fprintf(stderr, "Cannot start from %s. %s\n", manifest.GetData(), error.GetData());
	}
	else if ((ok = EngineHost_Initialize(host)))
	{
#if VSP_ENGINE_DEBUG
		if (options.bFatalExit)
			EngineHost_SimulateFatalError(host, "simulated fatal error from the launch command line");
#endif
		while (EngineHost_Tick(host)) {}
	}
	EngineHost_Destroy(host);
	return ok ? 0 : 1;
}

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
		pInstance->Config.sLogDirectory = CopyString(pConfig->logDirectoryUtf8);
		pInstance->Config.bShowErrorDialog = pConfig->showErrorDialog != 0u;

		if (pConfig->inputSteps != nullptr)
		{
			for (uint32_t uStepIndex = 0; uStepIndex < pConfig->inputStepCount; ++uStepIndex)
			{
				const auto& step = pConfig->inputSteps[uStepIndex];
				pInstance->Config.AddInputStep(step.type, step.valueA, step.valueB, step.startMilliseconds);
			}
		}
		if (pConfig->frameCaptures != nullptr)
		{
			for (uint32_t uCaptureIndex = 0; uCaptureIndex < pConfig->frameCaptureCount; ++uCaptureIndex)
			{
				const auto& capture = pConfig->frameCaptures[uCaptureIndex];
				pInstance->Config.FrameCaptures.Add({ capture.frameIndex, CopyString(capture.filePathUtf8) });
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

	if (pInstance->CurrentState >= HostContext::State::ShuttingDown)
	{
		LOG_ERROR(kLogTag, "LoadAssembly: the host is already shut down.");
		return false;
	}

	const Vsp::String sAssemblyPath(pPathUtf8);

	// Before initialization the manifest is only RECORDED: the managed runtime
	// does not exist yet. Initialize loads the list in order, after Interop is
	// registered.
	if (pInstance->CurrentState != HostContext::State::Running)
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
	if (pInstance->CurrentState != HostContext::State::Created)
	{
		LOG_ERROR(kLogTag, "Initialize requires a newly created host.");
		return false;
	}

	pInstance->CurrentState = HostContext::State::Initializing;

	// THE ONE SHUTDOWN ENTRY IS REGISTERED BEFORE ANY SUBSYSTEM STARTS, so a
	// fatal error raised during initialization still runs through the ordered
	// teardown (which treats a half-initialized host as a host with nothing but
	// the parts it started to tear down). EngineHost_Shutdown clears it again.
	Vsp::Application::SetExitRequestHandler(&HandleApplicationExitRequest, pInstance);
	if (!Vsp::Application::SetEnvironment(pInstance->Config, pInstance->bLaunched))
	{
		LOG_ERROR(kLogTag, "Could not set the working directory to the executable directory.");
		return false;
	}
	Vsp::Log::SetCrashPromptEnabled(pInstance->Config.bShowErrorDialog);
	Vsp::Config::Get().SetDirectory(Vsp::Application::GetPath("resourceDirectory"));
	InitializeLogging(pInstance->Config.sLogDirectory);
	Vsp::SetCrashLogDirectory(pInstance->Config.sLogDirectory);
	LOG_INFO(kLogTag, "Core initialized.");

	// ---- 2. Platforms -----------------------------------------------------
	Vsp::Platforms::Register();
	LOG_INFO(kLogTag, "Platforms initialized.");

	// ---- 3. Jobs ----------------------------------------------------------
	if (!Vsp::JobSystem::Get().Initialize(0u))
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

	pInstance->pEngine = std::make_unique<Vsp::GameEngine>();
	Vsp::String sErrorText;
	if (!pInstance->pEngine->Initialize(pInstance->Config, pInstance->Assemblies, sErrorText))
	{
		LOG_ERROR(kLogTag, "Engine initialization failed: {}", sErrorText.GetData());
		Vsp::Log::Flush();
		pInstance->pEngine.reset();
		return false;
	}

	pInstance->CurrentState = HostContext::State::Running;
	LOG_INFO(kLogTag, "EngineHost initialized.");
	return true;
}

bool EngineHost_Tick(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr)
	{
		return false;
	}
	if (pInstance->CurrentState == HostContext::State::ExitRequested)
	{
		EngineHost_Shutdown(handle);
		return false;
	}
	if (pInstance->CurrentState != HostContext::State::Running || pInstance->pEngine == nullptr)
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
	if (pInstance->CurrentState != HostContext::State::ExitRequested)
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
	if (pInstance == nullptr || pInstance->CurrentState >= HostContext::State::ShuttingDown)
	{
		return false;
	}

	RecordExitRequest(pInstance, reason);

	// THE FATAL PATH RUNS THE ORDERED TEARDOWN SYNCHRONOUSLY. ProcessFailedExit
	// logs and saves the log first, then calls this; when it returns, the managed
	// AppExit notification, the script destruction, the log flush and the runtime
	// close have all happened, and only then may the process terminate. A fatal
	// error raised while the teardown is already running must not recurse, which
	// is what the ShuttingDown state refuses.
	if (reason == ENGINEHOST_EXIT_REASON_FATAL_ERROR)
	{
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
	if (pInstance == nullptr || pInstance->CurrentState >= HostContext::State::ShuttingDown)
	{
		return;
	}
	pInstance->CurrentState = HostContext::State::ShuttingDown;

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
	pInstance->CurrentState = HostContext::State::Stopped;
}

void EngineHost_Destroy(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr)
	{
		return;
	}
	if (pInstance->CurrentState != HostContext::State::Stopped)
	{
		EngineHost_Shutdown(handle);
	}
	delete pInstance;
}

} // extern "C"
