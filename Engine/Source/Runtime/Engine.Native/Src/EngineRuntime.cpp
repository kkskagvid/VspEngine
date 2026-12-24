#include "Engine.Native/EngineRuntime.h"
#include "Engine.Native/EngineRuntimeInternal.h"

#include <cstdio>
#include <cstring>
#include <ctime>
#include <memory>
#include <optional>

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
#include "RHI/RenderCore.h"
#include "ScriptBackend/ScriptBackend.h"
#include "Platforms/Platforms.h"

namespace
{
	constexpr const char* kLogTag = "EngineRuntime";

	Vsp::String CopyString(const char* text)
	{
		return text ? Vsp::String(text) : Vsp::String();
	}

	Vsp::String LogFilePath(const Vsp::String& directory)
	{
		Vsp::String sTimeStampText("unknown-time");
		const time_t nNowTime = time(nullptr);
		if (nNowTime != static_cast<time_t>(-1))
		{
			tm local{};
			if (localtime_s(&local, &nNowTime) == 0)
			{
				sTimeStampText = Vsp::VspFormat::Format("{:04}-{:02}-{:02}-{:02}-{:02}-{:02}",
					local.tm_year + 1900, local.tm_mon + 1, local.tm_mday,
					local.tm_hour, local.tm_min, local.tm_sec);
			}
		}

		const uint64 uProcessId = Vsp::PlatformMisc::GetCurrentProcessId();
		const Vsp::String sLogFileName = uProcessId != 0
			? Vsp::VspFormat::Format("{}-{}.log", sTimeStampText.GetData(), uProcessId)
			: sTimeStampText + ".log";
		return directory + "/" + sLogFileName;
	}

	// The registry borrows the memory device until service shutdown.
	struct RuntimeLog
	{
		Vsp::FileOutputDevice File;
		Vsp::MemoryOutputDevice Memory;
		Vsp::OutputDeviceLogBackend FileBackend{ &File };
		Vsp::OutputDeviceLogBackend MemoryBackend{ &Memory };
		Vsp::OutputDeviceLogBackend Console{ Vsp::OutputDeviceRegistry::Get().FindDeviceByName("Console") };
#if !defined(NDEBUG)
		Vsp::OutputDeviceLogBackend Debug{ Vsp::OutputDeviceRegistry::Get().FindDeviceByName("Debug") };
#endif

		void Start(const Vsp::String& directory)
		{
#if !defined(NDEBUG)
			Vsp::Log::AddBackend(&Debug);
#endif
			Vsp::Log::AddBackend(&Console);
			Vsp::Log::AddBackend(&MemoryBackend);
			Vsp::OutputDeviceRegistry::Get().RegisterDevice(&Memory);

			if (directory.IsEmpty())
				return;
			const auto path = LogFilePath(directory);
			if (File.Open(path))
				Vsp::Log::AddBackend(&FileBackend);
			else
				LOG_WARNING(kLogTag, "Failed to open the log file {}; file logging is disabled.", path.GetData());
		}

		void Stop()
		{
			Vsp::Log::Flush();
			Vsp::Log::RemoveBackend(&FileBackend);
			Vsp::Log::RemoveBackend(&MemoryBackend);
			Vsp::Log::RemoveBackend(&Console);
#if !defined(NDEBUG)
			Vsp::Log::RemoveBackend(&Debug);
#endif
		}
	};

	// Exit codes cross the native and managed boundaries unchanged.
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::Unknown) == ENGINE_EXIT_REASON_UNKNOWN,
		"the runtime and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::WindowClosed) == ENGINE_EXIT_REASON_WINDOW_CLOSED,
		"the runtime and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::ApplicationRequest) == ENGINE_EXIT_REASON_APPLICATION_REQUEST,
		"the runtime and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::FrameBudget) == ENGINE_EXIT_REASON_FRAME_BUDGET,
		"the runtime and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::FatalError) == ENGINE_EXIT_REASON_FATAL_ERROR,
		"the runtime and engine ExitReason values must agree (ABI)");
	static_assert(static_cast<int32>(Vsp::Application::ExitReason::External) == ENGINE_EXIT_REASON_EXTERNAL,
		"the runtime and engine ExitReason values must agree (ABI)");

	const char* GetExitReasonName(int32 nExitReason)
	{
		switch (nExitReason)
		{
		case ENGINE_EXIT_REASON_WINDOW_CLOSED: return "window closed";
		case ENGINE_EXIT_REASON_APPLICATION_REQUEST: return "application requested exit";
		case ENGINE_EXIT_REASON_FRAME_BUDGET: return "frame budget reached";
		case ENGINE_EXIT_REASON_FATAL_ERROR: return "fatal error";
		case ENGINE_EXIT_REASON_EXTERNAL: return "external request";
		default: return "unknown";
		}
	}

	// Only the initialized handle owns the process-wide services.
	EngineHandle activeRuntime = nullptr;
}

struct EngineRuntime
{
	enum class State { Created, Initializing, Running, ExitRequested, ShuttingDown, Stopped };
	State CurrentState = State::Created;
	EngineExitReason ExitReason = ENGINE_EXIT_REASON_UNKNOWN;
	bool Launched = false;

	Vsp::ApplicationArguments Config;
	Vsp::ArrayList<Vsp::String> Assemblies;
	std::optional<RuntimeLog> Logging;
	Vsp::JobSystem* Jobs = nullptr;
	Vsp::Profiler* Profiler = nullptr;
	std::optional<Vsp::GameEngine> Game;

	bool ReadManifest()
	{
		const auto executable = Vsp::PlatformMisc::GetExecutableFileName();
		if (executable.IsEmpty())
			return false;
		const char* fileName = _stricmp(executable.GetData(), "Launch_Editor.exe") == 0
			? "editor.manifest" : "game.manifest";
		auto& config = Vsp::Config::Get();
		const auto path = Vsp::Application::ResolvePath(fileName);
		Vsp::String error;
		if (!config.LoadFileAtPath(fileName, path, error))
		{
			fprintf(stderr, "Cannot start from %s. %s\n", path.GetData(), error.GetData());
			return false;
		}

		Assemblies = config.GetStringArray(fileName, "assemblies");
		if (Assemblies.IsEmpty())
		{
			fprintf(stderr, "No assemblies in %s.\n", path.GetData());
			return false;
		}
		for (size_t i = 0; i < Assemblies.GetSize(); ++i)
		{
			if (Assemblies[i].IsEmpty())
			{
				fprintf(stderr, "Empty assembly path in %s.\n", path.GetData());
				return false;
			}
			Assemblies[i] = Vsp::Application::ResolvePath(Assemblies[i]);
		}
		return true;
	}

	bool Start()
	{
		if (Launched && !ReadManifest())
			return false;
		if (Assemblies.IsEmpty())
		{
			LOG_ERROR(kLogTag, "A managed bootstrap assembly is required.");
			return false;
		}
		if (!Vsp::Application::SetEnvironment(Config, Launched))
		{
			LOG_ERROR(kLogTag, "Could not set the working directory to the executable directory.");
			return false;
		}
		Vsp::Log::SetCrashPromptEnabled(Config.bShowErrorDialog);
		Vsp::Config::Get().SetDirectory(Vsp::Application::GetPath("resourceDirectory"));
		Logging.emplace().Start(Config.sLogDirectory);
		Vsp::SetCrashLogDirectory(Config.sLogDirectory);
		LOG_INFO(kLogTag, "Core initialized.");

		Vsp::Platforms::Register();
		Jobs = &Vsp::JobSystem::Get();
		if (!Jobs->Initialize(0u))
		{
			LOG_ERROR(kLogTag, "The job system could not start.");
			return false;
		}
		LOG_INFO(kLogTag, "Jobs initialized ({} worker thread(s)).", Jobs->GetWorkerCount());
		Profiler = &Vsp::Profiler::Get();
		Profiler->Initialize();

		Vsp::String error;
		if (!Game.emplace(Config).Initialize(Assemblies, error))
		{
			LOG_ERROR(kLogTag, "Engine initialization failed: {}", error.GetData());
			return false;
		}
		LOG_INFO(kLogTag, "EngineRuntime initialized.");
		return true;
	}

	void Stop()
	{
		LOG_INFO(kLogTag, "Ordered shutdown started (reason: {}).", GetExitReasonName(ExitReason));
		if (Game)
		{
			// Notify managed code before destroying scripts or their graphics resources.
			auto& scripts = Vsp::ScriptBackend::Get();
			scripts.NotifyAppExit(static_cast<int32>(ExitReason));
			if (Game->GetFrameCount() > 0)
			{
				const auto& batcher = Vsp::RenderCore::Get();
				LOG_INFO(kLogTag, "Render batcher: {} redundant state change(s) skipped and {} material block(s) reused over {} frame(s).",
					batcher.GetSkippedStateChangeCount(), batcher.GetReusedMaterialBlockCount(), Game->GetFrameCount());
			}

			LOG_INFO(kLogTag, "Shutdown: destroying the engine instance.");
			Game.reset();
			LOG_INFO(kLogTag, "Shutdown: engine instance destroyed.");
			scripts.Shutdown();
			LOG_INFO(kLogTag, "Shutdown: managed runtime closed.");
		}

		if (Profiler) Profiler->Shutdown();
		if (Jobs) Jobs->Shutdown();
		LOG_INFO(kLogTag, "Shutdown: jobs and profiler stopped.");
		if (Logging)
		{
			LOG_INFO(kLogTag, "Shutdown: engine services are next; logging stops here.");
			Logging->Stop();
		}
		Vsp::EngineServices::ShutdownAll();
		Vsp::Platforms::Unregister();
		Logging.reset();
		Vsp::Application::SetExitRequestHandler(nullptr, nullptr);
	}
};

using State = EngineRuntime::State;

namespace
{
	int RunRuntime(const wchar_t* pCommandLine)
	{
		if (!pCommandLine)
			return 1;

		std::unique_ptr<EngineRuntime, decltype(&Engine_Destroy)> runtime(Engine_Create(nullptr), Engine_Destroy);
		if (!runtime || !Vsp::Application::ProcessArguments(pCommandLine, runtime->Config))
			return 1;

		runtime->Launched = true;
		if (!Engine_Initialize(runtime.get()))
			return 1;

#if VSP_ENGINE_DEBUG
		if (runtime->Config.bFatalExit)
			Engine_SimulateFatalError(runtime.get(), "simulated fatal error from the launch command line");
#endif
		while (Engine_Tick(runtime.get())) {}
		return 0;
	}
}

extern "C" {

int EngineMain(const char* cmdline)
{
	if (cmdline == nullptr)
		return 1;

	// The launcher passes the arguments after the executable as one UTF-8 command
	// line. ProcessArguments skips argv[0], so prefix a program token to parse every
	// token of the argument text. An executable token supplied by a caller stays
	// compatible: it is an unrecognized argument and is ignored.
	Vsp::String fullCommandLine("EngineMain ");
	fullCommandLine += cmdline;
	const auto wideCommandLine = fullCommandLine.ToWideText();
	return RunRuntime(wideCommandLine.GetData());
}

EngineHandle Engine_Create(const EngineConfig* config)
{
	if (config && config->structSize < sizeof(EngineConfig))
	{
		LOG_ERROR(kLogTag, "Engine_Create requires {} bytes of configuration, received {}.",
			static_cast<uint32>(sizeof(EngineConfig)), config->structSize);
		return nullptr;
	}

	auto* runtime = new (std::nothrow) EngineRuntime();
	if (!runtime || !config)
		return runtime;

	if (config->structSize > sizeof(EngineConfig))
	{
		LOG_WARNING(kLogTag, "Engine_Create ignores extra configuration bytes (expected {}, received {}).",
			static_cast<uint32>(sizeof(EngineConfig)), config->structSize);
	}

	auto& options = runtime->Config;
	if (config->windowWidth) options.uWindowWidth = config->windowWidth;
	if (config->windowHeight) options.uWindowHeight = config->windowHeight;
	if (config->windowTitleUtf8 && *config->windowTitleUtf8)
		options.sWindowTitle = config->windowTitleUtf8;
	options.uMaxFrameCount = config->maxFrameCount;
	options.bAllowCursorLock = config->allowCursorLock != 0;
	options.bShowErrorDialog = config->showErrorDialog != 0;
	options.fFixedDeltaSeconds = config->fixedDeltaSeconds;
	options.sRuntimeConfigPath = CopyString(config->runtimeConfigPathUtf8);
	options.sDotNetRootPath = CopyString(config->dotNetRootPathUtf8);
	options.sLogDirectory = CopyString(config->logDirectoryUtf8);

	for (uint32 i = 0; config->inputSteps && i < config->inputStepCount; ++i)
	{
		const auto& step = config->inputSteps[i];
		options.AddInputStep(step.type, step.valueA, step.valueB, step.startMilliseconds);
	}
	for (uint32 i = 0; config->frameCaptures && i < config->frameCaptureCount; ++i)
	{
		const auto& capture = config->frameCaptures[i];
		options.FrameCaptures.Add({ capture.frameIndex, CopyString(capture.filePathUtf8) });
	}
	return runtime;
}

bool Engine_LoadAssembly(EngineHandle runtime, const char* path)
{
	if (!runtime || !path || !*path)
	{
		LOG_ERROR(kLogTag, "LoadAssembly requires a runtime and a nonempty path.");
		return false;
	}

	if (runtime->CurrentState == State::Created)
	{
		runtime->Assemblies.Add(Vsp::String(path));
		return true;
	}
	if (runtime->CurrentState != State::Running)
		return false;

	Vsp::String error;
	if (Vsp::ScriptBackend::Get().LoadAssembly(path, error))
		return true;
	LOG_ERROR(kLogTag, "LoadAssembly failed for '{}': {}", path, error.GetData());
	return false;
}

static bool OnExitRequested(void* context, Vsp::Application::ExitReason requested)
{
	auto* runtime = static_cast<EngineHandle>(context);
	const auto reason = static_cast<EngineExitReason>(requested);
	if (runtime->CurrentState >= State::ShuttingDown)
		return false;

	if (runtime->CurrentState != State::ExitRequested)
	{
		runtime->CurrentState = State::ExitRequested;
		runtime->ExitReason = reason;
		LOG_INFO(kLogTag, "Exit requested (reason: {}).", GetExitReasonName(reason));
	}

	// Fatal errors terminate the process as soon as this callback returns.
	if (reason == ENGINE_EXIT_REASON_FATAL_ERROR)
	{
		LOG_INFO(kLogTag, "The ordered shutdown runs synchronously before the process exits (fatal error).");
		Engine_Shutdown(runtime);
	}
	return true;
}

bool Engine_Initialize(EngineHandle runtime)
{
	if (!runtime || runtime->CurrentState != State::Created || activeRuntime || Vsp::EngineServices::HasShutDown())
	{
		LOG_ERROR(kLogTag, "Initialize requires a new runtime and available engine services.");
		return false;
	}

	activeRuntime = runtime;
	runtime->CurrentState = State::Initializing;
	Vsp::Application::SetExitRequestHandler(&OnExitRequested, runtime);
	if (!runtime->Start())
	{
		Engine_Shutdown(runtime);
		return false;
	}

	// OnInit may already have requested a stop.
	if (runtime->CurrentState == State::Initializing)
		runtime->CurrentState = State::Running;
	return true;
}

bool Engine_Tick(EngineHandle runtime)
{
	if (!runtime)
		return false;

	if (runtime->CurrentState == State::Running)
	{
		if (runtime->Game->TickFrame() && runtime->CurrentState == State::Running)
			return true;
		if (runtime->CurrentState == State::Running)
			Engine_RequestExit(runtime, ENGINE_EXIT_REASON_UNKNOWN);
	}
	if (runtime->CurrentState == State::ExitRequested)
		Engine_Shutdown(runtime);
	return false;
}

bool Engine_RequestExit(EngineHandle runtime, EngineExitReason reason)
{
	if (!runtime || runtime->CurrentState >= State::ShuttingDown)
		return false;

	const auto requested = static_cast<Vsp::Application::ExitReason>(reason);
	if (runtime == activeRuntime)
		return Vsp::Application::RequestExit(requested);
	return OnExitRequested(runtime, requested);
}

void Engine_SimulateFatalError(EngineHandle runtime, const char* reason)
{
	if (runtime)
		VSP_FATAL_ERROR(kLogTag, "simulated fatal error: {}", reason ? reason : "no reason given");
}

void Engine_Shutdown(EngineHandle runtime)
{
	if (!runtime || runtime->CurrentState >= State::ShuttingDown)
		return;

	runtime->CurrentState = State::ShuttingDown;
	if (runtime == activeRuntime)
	{
		runtime->Stop();
		activeRuntime = nullptr;
	}
	runtime->CurrentState = State::Stopped;
}

void Engine_Destroy(EngineHandle runtime)
{
	Engine_Shutdown(runtime);
	delete runtime;
}

} // extern "C"
