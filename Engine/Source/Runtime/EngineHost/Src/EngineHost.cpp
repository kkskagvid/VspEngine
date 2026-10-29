// ---------------------------------------------------------------------------
// EngineHost C ABI implementation.
//
// EngineHost.dll is the aggregation layer: it links every static runtime module
// and owns the lifecycle order. The Launch executables only see the POD C ABI in
// EngineHost/Public/EngineHost/EngineHost.h.
// ---------------------------------------------------------------------------

#include "EngineHost/EngineHost.h"

#include <ctime>
#include <memory>

#include "Core/Application.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"
#include "Core/Logging/LogBackend.h"
#include "Core/Output/OutputDevice.h"
#include "Core/PlatformMisc.h"
#include "Core/Profiler.h"
#include "Core/String/VspString.h"
#include "Core/String/VspStringFormat.h"
#include "Core/VspPathBuilder.h"
#include "DotnetHost/DotnetHost.h"
#include "EngineHost/EngineInstance.h"
#include "Interop/ScriptHost.h"
#include "Platforms/Platforms.h"
#include "Resource/VspPaths.h"

#pragma warning(disable : 4996)   // localtime: standard call; result is checked.

namespace
{
	constexpr const char* kLogTag = "EngineHost";

	struct HostContext
	{
		Vsp::GameEngineConfig Config;
		Vsp::ArrayList<Vsp::VspString> Assemblies;

		std::unique_ptr<Vsp::GameEngine> pEngine;

		Vsp::VspString sPathConfigurationPath;
		Vsp::VspString sLogDirectoryPath;

		bool bInitialized = false;
		bool bShutdown = false;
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

	void InitializeLogging(const Vsp::VspString& sLogDirectoryPath)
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
		Vsp::Log::AddBackend(&s_MemoryLogBackend);
		g_pConsoleLogBackend = &s_ConsoleLogBackend;
		g_pMemoryLogBackend = &s_MemoryLogBackend;
		GetDeviceRegistry().RegisterDevice(&s_MemoryOutputDevice);

		if (sLogDirectoryPath.IsEmpty())
		{
			return;
		}

		Vsp::VspString sTimeStampText("unknown-time");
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
		const Vsp::VspString sLogFileName = uProcessId != 0
			? Vsp::VspFormat::Format("{}-{}.log", sTimeStampText.GetData(), uProcessId)
			: sTimeStampText + ".log";
		const Vsp::VspString sLogFilePath = Vsp::VspPathBuilder(sLogDirectoryPath).ToPathWith(sLogFileName);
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

	Vsp::VspString CopyString(const char* pTextUtf8)
	{
		return (pTextUtf8 != nullptr) ? Vsp::VspString(pTextUtf8) : Vsp::VspString();
	}
}

extern "C" {

EngineHostHandle EngineHost_Create(const EngineHostConfig* pConfig)
{
	HostContext* pInstance = new (std::nothrow) HostContext();
	if (pInstance == nullptr)
	{
		return nullptr;
	}

	if (pConfig != nullptr)
	{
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

		// The automation schedule is copied out of the caller's POD arrays; the
		// caller keeps ownership and the engine never sees its pointers again.
		if (pConfig->inputSteps != nullptr)
		{
			for (uint32_t uStepIndex = 0; uStepIndex < pConfig->inputStepCount; ++uStepIndex)
			{
				const EngineHostInputStep& step = pConfig->inputSteps[uStepIndex];
				switch (step.type)
				{
				case 0u:   // key
				{
					Vsp::GameEngineConfig::KeySimulationStep keyStep;
					keyStep.uVirtualKeyCode = step.valueA;
					keyStep.uHoldMilliseconds = step.valueB;
					keyStep.uStartMilliseconds = step.startMilliseconds;
					pInstance->Config.KeySimulationSteps.Add(keyStep);
					break;
				}
				case 1u:   // mouse move
				{
					Vsp::GameEngineConfig::MouseSimulationStep mouseStep;
					mouseStep.nClientX = static_cast<int32>(step.valueA);
					mouseStep.nClientY = static_cast<int32>(step.valueB);
					mouseStep.uStartMilliseconds = step.startMilliseconds;
					mouseStep.bHasExplicitStartTime = true;
					pInstance->Config.MouseSimulationSteps.Add(mouseStep);
					break;
				}
				case 2u:   // window resize
				{
					Vsp::GameEngineConfig::ResizeSimulationStep resizeStep;
					resizeStep.uClientWidth = step.valueA;
					resizeStep.uClientHeight = step.valueB;
					resizeStep.uStartMilliseconds = step.startMilliseconds;
					pInstance->Config.ResizeSimulationSteps.Add(resizeStep);
					break;
				}
				default:
					break;
				}
			}
		}

		if (pConfig->frameCaptures != nullptr)
		{
			for (uint32_t uCaptureIndex = 0; uCaptureIndex < pConfig->frameCaptureCount; ++uCaptureIndex)
			{
				const EngineHostFrameCapture& capture = pConfig->frameCaptures[uCaptureIndex];
				Vsp::GameEngineConfig::FrameCapture frameCapture;
				frameCapture.uFrameIndex = capture.frameIndex;
				frameCapture.sFilePath = CopyString(capture.filePathUtf8);
				pInstance->Config.FrameCaptures.Add(frameCapture);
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

	const Vsp::VspString sAssemblyPath(pPathUtf8);

	// Before initialization the manifest is only RECORDED: the managed runtime
	// does not exist yet. Initialize loads the list in order, after Interop is
	// registered.
	if (!pInstance->bInitialized)
	{
		pInstance->Assemblies.Add(sAssemblyPath);
		return true;
	}

	Vsp::VspString sErrorText;
	if (!Vsp::DotnetHost::Get().LoadAssembly(sAssemblyPath, sErrorText))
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

	// ---- 1. Core ----------------------------------------------------------
	// No service is alive yet. The path configuration is read first because the
	// log file, the resource directory and the .NET root all come out of it.
	Vsp::VspPaths::Get().Initialize(pInstance->sPathConfigurationPath);

	if (pInstance->sLogDirectoryPath.IsEmpty())
	{
		pInstance->sLogDirectoryPath = Vsp::VspPaths::Get().GetLogDirectory();
	}
	InitializeLogging(pInstance->sLogDirectoryPath);
	Vsp::SetCrashLogDirectory(pInstance->sLogDirectoryPath);
	LOG_INFO(kLogTag, "Core initialized.");

	// ---- 2. Platforms -----------------------------------------------------
	Vsp::Platforms::Register();
	LOG_INFO(kLogTag, "Platforms initialized.");

	// ---- 3. Jobs ----------------------------------------------------------
	if (!Vsp::JobSystem::Get().Initialize())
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

	// ---- 7. RHI, World, Physics, Render, DotnetHost, Interop --------------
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

	pInstance->pEngine = std::make_unique<Vsp::GameEngine>();
	Vsp::VspString sErrorText;
	if (!pInstance->pEngine->Initialize(pInstance->Config, sErrorText))
	{
		LOG_ERROR(kLogTag, "Engine initialization failed: {}", sErrorText.GetData());
		Vsp::Log::Flush();
		fprintf(stderr, "EngineHost: engine initialization failed: %s\n", sErrorText.GetData());
		fflush(stderr);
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
	return pInstance->pEngine->TickFrame();
}

void EngineHost_Shutdown(EngineHostHandle handle)
{
	HostContext* pInstance = reinterpret_cast<HostContext*>(handle);
	if (pInstance == nullptr || pInstance->bShutdown)
	{
		return;
	}
	pInstance->bShutdown = true;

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

	Vsp::DotnetHost::Get().Shutdown();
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