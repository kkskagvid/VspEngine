#include "Core/RuntimePCH.h"
#include "Engine.Native/GameEngine.h"

#include <cstdio>
#include <cstring>
#include <ctime>
#include <memory>
#include <new>

#include "Core/Application.h"
#include "Core/Config.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Input/InputManager.h"
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"
#include "Core/Logging/LogBackend.h"
#include "Core/Math/Simd.h"
#include "Core/Output/OutputDevice.h"
#include "Core/PlatformMisc.h"
#include "Core/Profiler.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Time.h"
#include "Core/Viewport.h"
#include "Physics/PhysicsSystem.h"
#include "Platforms/Platforms.h"
#include "Renderer/GraphicsSystem.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Resource.h"
#include "RHI/GraphicsBackendFactory.h"
#include "RHI/IGraphics.h"
#include "RHI/RenderCore.h"
#include "ScriptBackend/Interop.h"
#include "ScriptBackend/ScriptBackend.h"
#include "ScriptBackend/ScriptHost.h"

namespace Vsp
{
	namespace
	{
		constexpr const char* kLogTag = "GameEngine";

		// The initialized engine owns the process-wide services.
		GameEngine* g_pActiveEngine = nullptr;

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

		const char* GetExitReasonName(Vsp::Application::ExitReason eReason)
		{
			switch (eReason)
			{
			case Vsp::Application::ExitReason::WindowClosed: return "window closed";
			case Vsp::Application::ExitReason::ApplicationRequest: return "application requested exit";
			case Vsp::Application::ExitReason::FrameBudget: return "frame budget reached";
			case Vsp::Application::ExitReason::FatalError: return "fatal error";
			case Vsp::Application::ExitReason::External: return "external request";
			default: return "unknown";
			}
		}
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

	GameEngine* GameEngine::Create(const ApplicationArguments& config)
	{
		return new (std::nothrow) GameEngine(config);
	}

	GameEngine::GameEngine(const ApplicationArguments& config)
		: m_Config(config), m_Automation(m_Config)
	{
	}

	GameEngine::~GameEngine()
	{
		Shutdown();
	}

	void GameEngine::Destroy()
	{
		Shutdown();
		delete this;
	}

	bool GameEngine::LoadAssembly(const char* pathUtf8)
	{
		if (!pathUtf8 || !*pathUtf8)
		{
			LOG_ERROR(kLogTag, "LoadAssembly requires a nonempty path.");
			return false;
		}

		if (m_State == State::Created)
		{
			m_Assemblies.Add(Vsp::String(pathUtf8));
			return true;
		}
		if (m_State != State::Running)
			return false;

		Vsp::String error;
		if (Vsp::ScriptBackend::Get().LoadAssembly(pathUtf8, error))
			return true;
		LOG_ERROR(kLogTag, "LoadAssembly failed for '{}': {}", pathUtf8, error.GetData());
		return false;
	}

	bool GameEngine::ReadManifest()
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

		m_Assemblies = config.GetStringArray(fileName, "assemblies");
		if (m_Assemblies.IsEmpty())
		{
			fprintf(stderr, "No assemblies in %s.\n", path.GetData());
			return false;
		}
		for (size_t i = 0; i < m_Assemblies.GetSize(); ++i)
		{
			if (m_Assemblies[i].IsEmpty())
			{
				fprintf(stderr, "Empty assembly path in %s.\n", path.GetData());
				return false;
			}
			m_Assemblies[i] = Vsp::Application::ResolvePath(m_Assemblies[i]);
		}
		return true;
	}

	bool GameEngine::Start()
	{
		if (m_Assemblies.IsEmpty() && !ReadManifest())
			return false;
		if (m_Assemblies.IsEmpty())
		{
			LOG_ERROR(kLogTag, "A managed bootstrap assembly is required.");
			return false;
		}
		if (!Vsp::Application::SetEnvironment(m_Config, true))
		{
			LOG_ERROR(kLogTag, "Could not set the working directory to the executable directory.");
			return false;
		}
		Vsp::Log::SetCrashPromptEnabled(m_Config.bShowErrorDialog);
		Vsp::Config::Get().SetDirectory(Vsp::Application::GetPath("resourceDirectory"));
		Vsp::Resource::SetRoot(Vsp::Application::GetPath("resourceDirectory"));
		m_Logging = std::make_unique<RuntimeLog>();
		m_Logging->Start(m_Config.sLogDirectory);
		Vsp::SetCrashLogDirectory(m_Config.sLogDirectory);
		LOG_INFO(kLogTag, "Core initialized.");

		Vsp::Platforms::Register();
		m_Jobs = &Vsp::JobSystem::Get();
		if (!m_Jobs->Initialize(0u))
		{
			LOG_ERROR(kLogTag, "The job system could not start.");
			return false;
		}
		LOG_INFO(kLogTag, "Jobs initialized ({} worker thread(s)).", m_Jobs->GetWorkerCount());
		m_Profiler = &Vsp::Profiler::Get();
		m_Profiler->Initialize();

		auto& clock = Vsp::Time::Get();
		clock.ResetFrameClock();
		clock.SetFixedDeltaSeconds(m_Config.fFixedDeltaSeconds);
		LOG_INFO(kLogTag, "Frame clock: {}.",
			clock.IsFixedTimeStep() ? "fixed step, reproducible run" : "wall clock");

		auto& physics = Vsp::PhysicsSystem::Get();
		LOG_INFO(kLogTag, "Physics world ready (gravity {} down, {} solver pass(es) per step, automatic step {}).",
			physics.GetGravity().fY, physics.GetSolverIterationCount(),
			physics.IsAutoSimulationEnabled() ? "on" : "off");

		m_FrameStarted = true;
		Vsp::String error;
		if (!OpenWindow(error) || !StartGraphics(error) || !StartScripts(m_Assemblies, error))
		{
			LOG_ERROR(kLogTag, "Engine initialization failed: {}", error.GetData());
			return false;
		}
		LOG_INFO(kLogTag, "GameEngine initialized.");
		return true;
	}

	void GameEngine::Stop()
	{
		LOG_INFO(kLogTag, "Ordered shutdown started (reason: {}).", GetExitReasonName(m_ExitReason));
		if (m_FrameStarted)
		{
			// Notify managed code before destroying scripts or their graphics resources.
			auto& scripts = Vsp::ScriptBackend::Get();
			scripts.NotifyAppExit(static_cast<int32>(m_ExitReason));
			if (m_FrameCount > 0)
			{
				const auto& batcher = Vsp::RenderCore::Get();
				LOG_INFO(kLogTag, "Render batcher: {} redundant state change(s) skipped and {} material block(s) reused over {} frame(s).",
					batcher.GetSkippedStateChangeCount(), batcher.GetReusedMaterialBlockCount(), m_FrameCount);
			}

			LOG_INFO(kLogTag, "Shutdown: destroying the engine instance.");
			DestroyFrame();
			LOG_INFO(kLogTag, "Shutdown: engine instance destroyed.");
			scripts.Shutdown();
			LOG_INFO(kLogTag, "Shutdown: managed runtime closed.");
			m_FrameStarted = false;
		}

		if (m_Profiler) m_Profiler->Shutdown();
		if (m_Jobs) m_Jobs->Shutdown();
		LOG_INFO(kLogTag, "Shutdown: jobs and profiler stopped.");
		if (m_Logging)
		{
			LOG_INFO(kLogTag, "Shutdown: engine services are next; logging stops here.");
			m_Logging->Stop();
		}
		Vsp::EngineServices::ShutdownAll();
		Vsp::Platforms::Unregister();
		m_Logging.reset();
		Vsp::Application::SetExitRequestHandler(nullptr, nullptr);
	}

	void GameEngine::DestroyFrame()
	{
		// Scripts release GPU resources while the backend and window are alive.
		if (m_Scripts)
		{
			Vsp::Interop::Shutdown();
			m_Scripts->Shutdown();
			Vsp::ScriptBackend::Get().ReleaseRenderPipeline();
			m_Scripts = nullptr;
		}
		if (m_Renderer)
		{
			Vsp::GraphicsSystem::Get().SetActiveBackend(nullptr);
			m_Renderer->Shutdown();
			m_Renderer.reset();
		}

		auto& input = Vsp::InputManager::Get();
		input.SetCursorMode(CursorMode::Visible);
		input.SetCursorWindowHandle(nullptr);
		Vsp::PhysicsSystem::Get().Clear();
		Vsp::Scene::Get().Clear();
		// MainWindow destroys the platform window last.
		m_Window.Close();
	}

	bool GameEngine::Initialize()
	{
		if (m_State != State::Created || g_pActiveEngine || Vsp::EngineServices::HasShutDown())
		{
			LOG_ERROR(kLogTag, "Initialize requires a new engine and available engine services.");
			return false;
		}

		g_pActiveEngine = this;
		m_State = State::Initializing;
		Vsp::Application::SetExitRequestHandler(&GameEngine::OnExitRequested, this);
		if (!Start())
		{
			Shutdown();
			return false;
		}

		// OnInit may already have requested a stop.
		if (m_State == State::Initializing)
			m_State = State::Running;
		return true;
	}

	bool GameEngine::Tick()
	{
		if (m_State == State::Running)
		{
			if (TickFrame() && m_State == State::Running)
				return true;
			if (m_State == State::Running)
				RequestExit(Application::ExitReason::Unknown);
		}
		if (m_State == State::ExitRequested)
			Shutdown();
		return false;
	}

	bool GameEngine::RequestExit(Application::ExitReason reason)
	{
		if (m_State >= State::ShuttingDown)
			return false;

		if (this == g_pActiveEngine)
			return Vsp::Application::RequestExit(reason);
		return OnExitRequested(this, reason);
	}

	void GameEngine::SimulateFatalError(const char* reasonUtf8)
	{
		VSP_FATAL_ERROR(kLogTag, "simulated fatal error: {}", reasonUtf8 ? reasonUtf8 : "no reason given");
	}

	void GameEngine::Shutdown()
	{
		if (m_State >= State::ShuttingDown)
			return;

		m_State = State::ShuttingDown;
		if (this == g_pActiveEngine)
		{
			Stop();
			g_pActiveEngine = nullptr;
		}
		m_State = State::Stopped;
	}

	bool GameEngine::OnExitRequested(void* pContext, Application::ExitReason requested)
	{
		auto* pEngine = static_cast<GameEngine*>(pContext);
		if (pEngine->m_State >= State::ShuttingDown)
			return false;

		if (pEngine->m_State != State::ExitRequested)
		{
			pEngine->m_State = State::ExitRequested;
			pEngine->m_ExitReason = requested;
			LOG_INFO(kLogTag, "Exit requested (reason: {}).", GetExitReasonName(requested));
		}

		// Fatal errors terminate the process as soon as this callback returns.
		if (requested == Application::ExitReason::FatalError)
		{
			LOG_INFO(kLogTag, "The ordered shutdown runs synchronously before the process exits (fatal error).");
			pEngine->Shutdown();
		}
		return true;
	}

	bool GameEngine::OpenWindow(String& error)
	{
		if (!m_Window.Open({ m_Config.sWindowTitle, m_Config.uWindowWidth, m_Config.uWindowHeight }))
		{
			error = "Failed to create the application window.";
			return false;
		}

		auto& input = InputManager::Get();
		input.SetCursorWindowHandle(m_Window.NativeHandle());
		input.SetCursorLockAllowed(m_Config.bAllowCursorLock);
		input.SetScriptedMouseInputEnabled(!m_Config.MouseSimulationSteps.IsEmpty());
		LOG_INFO(kLogTag, "Raw input: {}.", input.IsRawInputAvailable()
			? "available (Input.SetRawInputEnabled(true) reads the mouse device itself)"
			: "not available on this platform (the cursor-derived mouse delta is used)");
		LOG_INFO(kLogTag, "Math: {}.", IsSimdAvailable()
			? "four-lane SIMD kernels (Math/Simd.h, SSE2)"
			: "the C++ operator fallback (Math/Simd.h, no SIMD on this build)");
		return true;
	}

	bool GameEngine::StartGraphics(String& error)
	{
		m_Renderer.reset(CreateGraphicsBackend());
		if (!m_Renderer)
		{
			error = "Could not create the graphics backend.";
			return false;
		}

		m_Renderer->SetBindlessTextureCapacityOverride(m_Config.uBindlessTextureCapacity);
		if (!m_Renderer->Initialize(m_Window.NativeHandle()))
		{
			error = "Failed to initialize the RHI backend (see the engine log for details).";
			return false;
		}

		GraphicsSystem::Get().SetActiveBackend(m_Renderer.get());
		PublishBackbufferSize();
		LOG_INFO(kLogTag, "Device: {} (feature path: Vulkan 1.3 bindless)", m_Renderer->GetDeviceDescription());
		return true;
	}

	void GameEngine::PublishBackbufferSize() const
	{
		uint32 width = 0, height = 0;
		m_Renderer->GetBackbufferExtent(width, height);
		Viewport::PublishBackbufferExtent(width, height);
	}

	bool GameEngine::StartScripts(const ArrayList<String>& assemblies, String& error)
	{
		auto& backend = ScriptBackend::Get();
		if (!backend.Initialize(m_Config.sRuntimeConfigPath, m_Config.sDotNetRootPath, assemblies[0], error))
			return false;

		Interop::Initialize();
		m_Scripts = &ScriptHost::Get();
		for (size_t i = 1; i < assemblies.GetSize(); ++i)
		{
			if (!backend.LoadAssembly(assemblies[i], error))
				return false;
		}

		// OnInit can access every object. OnStart waits for the first update.
		auto& scripts = *m_Scripts;
		if (!scripts.CreateAllScriptInstances(error))
			return false;

		for (uint32 i = 0; i < scripts.GetScriptInstanceCount(); ++i)
		{
			const auto id = scripts.GetScriptInstanceIdAt(i);
			if (id)
				scripts.CallScriptInit(id);
			else
				VSP_LOG_ERROR(kLogTag, "Script instance {} could not be initialized.", i);
		}
		return true;
	}

	static void UpdatePhysics(Time& clock, ScriptHost& scripts)
	{
		auto& physics = PhysicsSystem::Get();
		if (!physics.IsAutoSimulationEnabled())
			return;

		physics.AccumulateFrameTime(clock.GetDeltaTime());
		const float step = physics.GetFixedTimeStepSeconds();
		while (physics.TryConsumeFixedStep())
		{
			clock.AdvanceFixedStep(step);
			scripts.UpdateAllScriptsPhysics(step > 0 ? step : clock.GetDeltaTime());
		}
	}

	void GameEngine::DrawFrame()
	{
		auto& clock = Time::Get();
		auto& scripts = *m_Scripts;
		clock.AdvanceFrame(m_Timer.Tick());
		scripts.UpdateAllScripts();
		UpdatePhysics(clock, scripts);
		scripts.CallRenderFrame();

		if (m_Automation.HasPendingInput())
			m_Automation.PostInput(m_Window.NativeHandle());

		if (!m_Renderer->RenderFrame())
			LOG_ERROR(kLogTag, "Frame rendering failed.");

		scripts.UpdateAllScriptsLate();
		m_Automation.Capture(m_FrameCount, *m_Renderer);

		if (m_Window.RefreshSize())
		{
			m_Renderer->OnWindowResize(Application::GetWindowWidth(), Application::GetWindowHeight());
			PublishBackbufferSize();
		}
		++m_FrameCount;
	}

	bool GameEngine::TickFrame()
	{
		if (m_Config.uMaxFrameCount && m_FrameCount >= m_Config.uMaxFrameCount)
		{
			LOG_INFO(kLogTag, "Main loop exited after {} frames.", m_FrameCount);
			Application::RequestExit(Application::ExitReason::FrameBudget);
			return false;
		}

		auto& profiler = Profiler::Get();
		profiler.BeginFrame();
		JobSystem::Get().PumpMainThread();
		RenderCore::Get().BeginFrame();
		auto& input = InputManager::Get();
		input.BeginInputFrame();

		const bool windowOpen = m_Window.PumpEvents();
		if (windowOpen)
			DrawFrame();

		// A close event skips drawing but still finishes both open scopes.
		input.EndInputFrame();
		profiler.EndFrame();
		return windowOpen && Application::IsRunning();
	}
}
