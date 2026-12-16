#include "Core/RuntimePCH.h"
#include "Engine.Native/GameEngine.h"

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Input/InputManager.h"
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"
#include "Core/Math/Simd.h"
#include "Core/Profiler.h"
#include "Core/Time.h"
#include "Core/Viewport.h"
#include "Physics/PhysicsWorld.h"
#include "Renderer/GraphicsSystem.h"
#include "Resource/Scene/Scene.h"
#include "RHI/GraphicsBackendFactory.h"
#include "RHI/IGraphics.h"
#include "RHI/RenderCore.h"
#include "ScriptBackend/Interop.h"
#include "ScriptBackend/ScriptBackend.h"
#include "ScriptBackend/ScriptHost.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "GameEngine";

	GameEngine::GameEngine(ApplicationArguments& config)
		: m_Config(config), m_Automation(config)
	{
	}

	GameEngine::~GameEngine()
	{
		// Scripts release GPU resources while the backend and window are alive.
		if (m_Scripts)
		{
			Interop::Shutdown();
			m_Scripts->Shutdown();
			ScriptBackend::Get().ReleaseRenderPipeline();
		}
		if (m_Renderer)
		{
			GraphicsSystem::Get().SetActiveBackend(nullptr);
			m_Renderer->Shutdown();
			m_Renderer.reset();
		}

		auto& input = InputManager::Get();
		input.SetCursorMode(CursorMode::Visible);
		input.SetCursorWindowHandle(nullptr);
		PhysicsWorld::Get().Clear();
		Scene::Get().Clear();
		// MainWindow destroys the platform window last.
	}

	bool GameEngine::Initialize(const ArrayList<String>& assemblies, String& error)
	{
		auto& clock = Time::Get();
		clock.ResetFrameClock();
		clock.SetFixedDeltaSeconds(m_Config.fFixedDeltaSeconds);
		LOG_INFO(kLogTag, "Frame clock: {}.",
			clock.IsFixedTimeStep() ? "fixed step, reproducible run" : "wall clock");

		auto& physics = PhysicsWorld::Get();
		LOG_INFO(kLogTag, "Physics world ready (gravity {} down, {} solver pass(es) per step, automatic step {}).",
			physics.GetGravity().fY, physics.GetSolverIterationCount(),
			physics.IsAutoSimulationEnabled() ? "on" : "off");

		return OpenWindow(error) && StartGraphics(error) && StartScripts(assemblies, error);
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
		auto& physics = PhysicsWorld::Get();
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
