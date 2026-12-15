#include "Core/RuntimePCH.h"

#include "Resource/Scene/DirectionalLight.h"
#include "Resource/Scene/Scene.h"
#include "Core/Time.h"
#include "Core/PlatformMisc.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Application.h"
#include "Engine.Native/WindowHost.h"
#include "Engine.Native/GameEngine.h"
#include "Core/Input/InputManager.h"
#include "Core/Jobs.h"
#include "Core/Logging/Log.h"
#include "Core/Profiler.h"

#include "Renderer/GraphicsSystem.h"
#include "RHI/RenderCore.h"
#include "RHI/ShaderBindings.h"
#include "Core/Math/Simd.h"
#include "RHI/GraphicsBackendFactory.h"
#include "Physics/PhysicsWorld.h"
#include "Core/Viewport.h"
#include "ScriptBackend/ScriptBackend.h"
#include "ScriptBackend/ScriptTypes.h"
#include "ScriptBackend/Interop.h"
#include "ScriptBackend/ScriptHost.h"
#include "RHI/IGraphics.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "GameEngine";

	// -------------------------------------------------------------------------
	// Implementation
	// -------------------------------------------------------------------------

	struct GameEngine::Impl
	{
		enum class State { Created, Initializing, Running, Stopped };

		ApplicationArguments Config;
		std::unique_ptr<WindowHost> pApplication;
		std::unique_ptr<IGraphics> pRenderer;

		State CurrentState = State::Created;
		uint32 uFrameCount = 0;
		uint32 uPrimaryScriptInstanceId = 0;
		int32 nWindowWidth = 0;
		int32 nWindowHeight = 0;

		// Key- and mouse-simulation bookkeeping (acceptance tests).
		size_t nNextKeyStepIndex = 0;
		size_t nNextMouseStepIndex = 0;
		size_t nNextResizeStepIndex = 0;
		uint32 uPendingKeyUpCode = 0;
		uint32 uKeyUpDueMilliseconds = 0;

		// High-resolution frame timer (all platform-specific timing code is
		// encapsulated in Common/PlatformMisc behind #if VSP_PLATFORM_WINDOWS).
		HighResolutionTimer FrameTimer;

		// True between BeginFrame() and EndFrame() (diagnostics for the loop).
		bool bIsFrameOpen = false;

		// ---------------------------------------------------------------------
		// Frame lifetime
		// ---------------------------------------------------------------------
		// The engine owns the frame, and these two calls are what a frame is.
		// They stand for the two subsystems whose own "begin"/"end" they drive:
		// the frame's COMMAND LIST (RenderCore) and the frame's INPUT WINDOW
		// (InputManager::BeginInputFrame / EndInputFrame). The graphics system
		// owns neither: it owns the backend that plays the recorded list back.
		// ---------------------------------------------------------------------

		// Opens the frame: the frame's command list starts empty and the window in
		// which this frame accumulates input opens with it. The host pumps window
		// messages right after this call, so everything they produce belongs to
		// this frame.
		void BeginFrame()
		{
			if (bIsFrameOpen)
			{
				// Opening a frame that is already open would throw away the commands
				// recorded so far and restart the input window mid-frame.
				LOG_WARNING(kLogTag, "BeginFrame was called while a frame is still open; the call is ignored. "
					"Every frame is BeginFrame ... EndFrame, once.");
				return;
			}

			bIsFrameOpen = true;
			RenderCore::Get().BeginFrame();
			InputManager::Get().BeginInputFrame();
		}

		// Closes the frame: the input it accumulated is cleared once - the pressed
		// and released edges, the mouse delta, the wheel and the typed characters -
		// and a locked cursor is put back at the centre of the window after
		// everyone who reads the mouse this frame has read it.
		void EndFrame()
		{
			if (!bIsFrameOpen)
			{
				LOG_WARNING(kLogTag, "EndFrame was called without BeginFrame; the call is ignored.");
				return;
			}

			bIsFrameOpen = false;
			InputManager::Get().EndInputFrame();
		}

		float TickFrameTimer()
		{
			return FrameTimer.Tick();
		}

		bool PollWindowSizeChanged() const
		{
			if (pApplication == nullptr || pApplication->GetWindow() == nullptr)
			{
				return false;
			}

			int nClientWidth = 0;
			int nClientHeight = 0;
			pApplication->GetWindow()->GetClientSize(nClientWidth, nClientHeight);
			return nClientWidth != nWindowWidth || nClientHeight != nWindowHeight;
		}

		void RefreshWindowSize()
		{
			int nClientWidth = 0;
			int nClientHeight = 0;
			pApplication->GetWindow()->GetClientSize(nClientWidth, nClientHeight);
			nWindowWidth = nClientWidth;
			nWindowHeight = nClientHeight;
		}

		void UpdateScripts()
		{
			// The clock is advanced FIRST, so everything that runs this frame -
			// the scripts below, the render pipeline and the frame-rate readout -
			// reads the same delta and the same elapsed time.
			//
			// The host measures; Classes/Time decides what the measurement means:
			// a fixed step replaces it in an acceptance run (which is what makes
			// the run reproducible), the stall guard clamps it, and the time
			// scale turns it into engine time.
			Time::Get().AdvanceFrame(TickFrameTimer());

			// Drive every managed script instance (Unity-style OnUpdate).
			ScriptHost::Get().UpdateAllScripts();
		}

		// Advances the physics simulation for this frame, in FIXED steps.
		//
		// The order inside a frame is what makes this a simulation rather than a
		// replay: the scripts run FIRST, so a velocity or a force they set belongs
		// to this frame's step, and the frame driver runs LAST, so the frame draws
		// where the bodies ended up.
		//
		// A frame is not a step: the world accumulates the frame's time and runs
		// whole fixed steps out of it, and every step is what the scripts see as
		// OnPhysicsUpdate - so a script that integrates motion there integrates at
		// exactly the fixed rate however long the frame took, and a long frame
		// runs the hook several times instead of once with a huge delta.
		//
		// A game can take the step over (Physics.AutoSimulation = false) and call
		// Physics.Step / Physics.FixedTimeStep itself; it then also owns the
		// OnPhysicsUpdate dispatch, because the engine only dispatches the steps it
		// ran.
		void UpdatePhysics()
		{
			PhysicsWorld& physicsWorld = PhysicsWorld::Get();
			if (!physicsWorld.IsAutoSimulationEnabled())
			{
				return;
			}

			physicsWorld.AccumulateFrameTime(Time::Get().GetDeltaTime());

			const float fFixedDeltaSeconds = physicsWorld.GetFixedTimeStepSeconds();
			while (physicsWorld.TryConsumeFixedStep())
			{
				// The FIXED clock advances with the step the simulation is about to
				// run, so Classes/Time answers "how much time has the simulation
				// simulated" - which is not the frame clock's elapsed time as soon as
				// a frame runs more than one step.
				Time::Get().AdvanceFixedStep(fFixedDeltaSeconds);

				// The hook runs BETWEEN the steps, with the length of the step that
				// just happened: a script that integrates here sees the same delta the
				// solver did, once per step.
				ScriptHost::Get().UpdateAllScriptsPhysics(
					(fFixedDeltaSeconds > 0.0f) ? fFixedDeltaSeconds : Time::Get().GetDeltaTime());
			}
		}

		// Renders the frame through the managed frame driver: the engine opens
		// the frame (its render pass, its clear, its sky, its interface), the
		// active render pipeline records its own passes inside it, and the
		// Vulkan backend plays the recorded command list back when the frame is
		// rendered.
		void RunRenderFrame()
		{
			ScriptHost::Get().CallRenderFrame();
		}

		// The end of the frame, as the scripts see it: OnLateUpdate runs after the
		// frame was recorded AND presented, so everything it reads is the frame the
		// player actually saw (a camera that follows what was drawn, a HUD value
		// that has to agree with the picture).
		void UpdateScriptsLate()
		{
			ScriptHost::Get().UpdateAllScriptsLate();
		}
	};

	// -------------------------------------------------------------------------
	// GameEngine
	// -------------------------------------------------------------------------

	GameEngine::GameEngine()
		: m_pImpl(std::make_unique<Impl>())
	{
	}

	GameEngine::~GameEngine()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}
		m_pImpl->CurrentState = Impl::State::Stopped;

		// Destroy managed instances (and the scene objects they address)
		// before the runtime context goes away; the managed render pipeline
		// releases its graphics resources as part of that shutdown, which is
		// why the backend must still be alive here.
		Interop::Shutdown();
		ScriptHost::Get().Shutdown();
		ScriptBackend::Get().ReleaseRenderPipeline();

		// Nothing can address the backend past this point.
		GraphicsSystem::Get().SetActiveBackend(nullptr);

		if (m_pImpl->pRenderer != nullptr)
		{
			m_pImpl->pRenderer->Shutdown();
			m_pImpl->pRenderer.reset();
		}

		// The pointer is given back before anything else goes: a cursor left hidden
		// or confined would follow the user out of the engine.
		InputManager& inputManager = InputManager::Get();
		inputManager.SetCursorMode(CursorMode::Visible);
		inputManager.SetCursorWindowHandle(nullptr);

		// The physics world is a view over the scene, so it forgets what it
		// gathered before the scene goes.
		PhysicsWorld::Get().Clear();

		// The scene owns every native object the managed handles addressed; the
		// scripts are gone, so its tables go with them.
		Scene::Get().Clear();

		if (m_pImpl->pApplication != nullptr)
		{
			m_pImpl->pApplication->GetWindow()->Destroy();
			m_pImpl->pApplication.reset();
		}
	}

	bool GameEngine::Initialize(const ApplicationArguments& config, const ArrayList<String>& assemblies, String& outErrorText)
	{
		outErrorText = nullptr;

		if (m_pImpl->CurrentState != Impl::State::Created)
		{
			outErrorText = "GameEngine can only be initialized once.";
			return false;
		}
		m_pImpl->CurrentState = Impl::State::Initializing;

		m_pImpl->Config = config;

		// The frame clock is configured before the first frame runs: a fixed step
		// is what makes an automated run reproducible, 0 keeps the wall clock.
		Time& frameClock = Time::Get();
		frameClock.ResetFrameClock();
		frameClock.SetFixedDeltaSeconds(config.fFixedDeltaSeconds);
		LOG_INFO(kLogTag, "Frame clock: {}.",
			frameClock.IsFixedTimeStep() ? "fixed step, reproducible run" : "wall clock");

		LOG_INFO(kLogTag, "Physics world ready (gravity {} down, {} solver pass(es) per step, automatic step {}).",
			PhysicsWorld::Get().GetGravity().fY,
			PhysicsWorld::Get().GetSolverIterationCount(),
			PhysicsWorld::Get().IsAutoSimulationEnabled() ? "on" : "off");

		// The process environment the CoreCLR host needs (DOTNET_ROOT) is NOT set
		// here: it is the HOST's platform entry that owns it
		// (Launch/Windows/LaunchPlatformWindows.cpp, called by RunLaunchLoop),
		// so the engine core stays free of platform-specific environment setup.

		// 1. Window + message pump.
		WindowProperties windowProperties(m_pImpl->Config.sWindowTitle, m_pImpl->Config.uWindowWidth, m_pImpl->Config.uWindowHeight);
		m_pImpl->pApplication = std::make_unique<WindowHost>(WindowHostArguments(), windowProperties);
		if (m_pImpl->pApplication == nullptr ||
			m_pImpl->pApplication->GetWindow() == nullptr ||
			!m_pImpl->pApplication->GetWindow()->IsValid())
		{
			outErrorText = "Failed to create the application window.";
			return false;
		}
		m_pImpl->RefreshWindowSize();

		// The window the engine just opened is what a game sees through
		// Classes/Application; publishing it here is what makes the facade answer
		// with the real window instead of with nothing.
		Application::PublishWindowTitle(m_pImpl->Config.sWindowTitle);
		Application::PublishWindowSize(
			static_cast<uint32>(m_pImpl->nWindowWidth),
			static_cast<uint32>(m_pImpl->nWindowHeight));
		Viewport::PublishWindowExtent(
			static_cast<uint32>(m_pImpl->nWindowWidth),
			static_cast<uint32>(m_pImpl->nWindowHeight));

		// The input layer owns the pointer from here on: it is what hides it and
		// puts it back at the centre of the window while a script has the cursor
		// locked (see InputManager::CursorMode). Setting the window is also what
		// asks the platform whether it can report RAW input for it.
		InputManager& cursorInput = InputManager::Get();
		cursorInput.SetCursorWindowHandle(m_pImpl->pApplication->GetWindow()->GetNativeWindowHandle());
		cursorInput.SetCursorLockAllowed(config.bAllowCursorLock);

		// A run whose pointer positions are SCHEDULED is driven by that schedule:
		// what a physical mouse reports during it is not this run's input, so the
		// schedule alone decides where the camera looks. Without this the same
		// automated run would draw a different picture on every machine.
		cursorInput.SetScriptedMouseInputEnabled(m_pImpl->Config.MouseSimulationSteps.GetSize() > 0);

		// The capability is reported once, because what a mouse look gets depends on
		// it: raw input gives the device's own movement, and without it the engine
		// reads the cursor's - a different quantity a caller has to know about.
		LOG_INFO(kLogTag, "Raw input: {}.",
			cursorInput.IsRawInputAvailable()
				? "available (Input.SetRawInputEnabled(true) reads the mouse device itself)"
				: "not available on this platform (the cursor-derived mouse delta is used)");

		// Which math path this build runs on. It is worth a line for the same reason
		// the raw-input capability is: it changes what the numbers cost, and a bug
		// report that says which one was active is worth more than one that does not.
		LOG_INFO(kLogTag, "Math: {}.",
			IsSimdAvailable()
				? "four-lane SIMD kernels (Math/Simd.h, SSE2)"
				: "the C++ operator fallback (Math/Simd.h, no SIMD on this build)");

		// 2. Vulkan renderer (logs its own errors, including unsupported devices).
		//    A capacity the run FORCED is handed over before the renderer
		//    initializes: it decides the size of the bindless descriptor sets, and
		//    those are created while that call runs.
		// RHI: the backend the host selected. The only public Vulkan surface is
		// the factory - no Vulkan type appears in EngineHost.
		m_pImpl->pRenderer.reset(CreateGraphicsBackend());
		if (m_pImpl->pRenderer == nullptr)
		{
			outErrorText = "The RHI backend named by the graphics setting could not be created.";
			return false;
		}
		m_pImpl->pRenderer->SetBindlessTextureCapacityOverride(m_pImpl->Config.uBindlessTextureCapacity);
		if (!m_pImpl->pRenderer->Initialize(
			m_pImpl->pApplication->GetWindow()->GetNativeWindowHandle()))
		{
			outErrorText = "Failed to initialize the RHI backend (see the engine log for details).";
			return false;
		}

		// Render: the backend is now the target of every wrapped-graphics-API
		// call the managed render pipeline makes.
		GraphicsSystem::Get().SetActiveBackend(m_pImpl->pRenderer.get());

		// World's Camera reads the render target's shape from Core, never from
		// the Render or RHI module.
		uint32 uBackbufferWidth = 0;
		uint32 uBackbufferHeight = 0;
		m_pImpl->pRenderer->GetBackbufferExtent(uBackbufferWidth, uBackbufferHeight);
		Viewport::PublishBackbufferExtent(uBackbufferWidth, uBackbufferHeight);
		Viewport::PublishWindowExtent(
			static_cast<uint32>(m_pImpl->nWindowWidth),
			static_cast<uint32>(m_pImpl->nWindowHeight));

		// 3. ScriptBackend: the managed runtime, reached ONLY through the
		//    intermediate layer. The FIRST manifest assembly is the bootstrap that
		//    exports the bridge; every further assembly is loaded in manifest
		//    order into the same load context. The engine never names an
		//    assembly, and never sees a hosting type.
		if (assemblies.IsEmpty())
		{
			outErrorText = "The manifest names no managed assembly; nothing to bootstrap the runtime with.";
			return false;
		}

		ScriptBackend& scriptBackend = ScriptBackend::Get();
		if (!scriptBackend.Initialize(
			config.sRuntimeConfigPath,
			config.sDotNetRootPath,
			assemblies[0],
			outErrorText))
		{
			return false;
		}

		// 4. Interop: the C ABI surface is registered before any further manifest
		//    assembly is loaded, so a module that P/Invokes a native export finds
		//    it already present.
		Interop::Initialize();

		for (size_t nAssemblyIndex = 1; nAssemblyIndex < assemblies.GetSize(); ++nAssemblyIndex)
		{
			if (!scriptBackend.LoadAssembly(assemblies[nAssemblyIndex], outErrorText))
			{
				return false;
			}
		}

		// 4b. Interop/ScriptHost: the bridge between the scene and the script
		//    backend instances. OnStart is not called here; it belongs before the
		//    first OnUpdate, which the update loop runs.
		ScriptHost& scriptHost = ScriptHost::Get();
		if (!scriptHost.CreateAllScriptInstances(outErrorText))
		{
			return false;
		}

		// EVERY object of the scene exists by now, so OnInit runs here - once per
		// instance, after the whole scene was created, which is what lets a script
		// look at the other objects in OnInit. OnStart is deliberately NOT called
		// here: it belongs immediately before the instance's first OnUpdate, and
		// the update loop runs it there (VspEngine/ScriptBehaviour.cs documents the
		// whole order).
		m_pImpl->uPrimaryScriptInstanceId = scriptHost.GetPrimaryScriptInstanceId();
		for (uint32 uIndex = 0; uIndex < scriptHost.GetScriptInstanceCount(); ++uIndex)
		{
			const ScriptInstanceId uInstanceId = scriptHost.GetScriptInstanceIdAt(uIndex);
			if (uInstanceId == 0)
			{
				// A script that failed to be created is already reported; the
				// engine keeps starting the others rather than dropping them.
				VSP_LOG_ERROR(kLogTag, "Script instance {} could not be initialized.", uIndex);
				continue;
			}

			scriptHost.CallScriptInit(uInstanceId);
		}

		// 5. Report what the renderer negotiated.
		LOG_INFO(kLogTag, "Device: {} (feature path: Vulkan 1.3 bindless)",
			m_pImpl->pRenderer->GetDeviceDescription());

		m_pImpl->CurrentState = Impl::State::Running;
		return true;
	}

	bool GameEngine::TickFrame()
	{
		if (m_pImpl->CurrentState != Impl::State::Running)
		{
			return false;
		}

		// The profiler's frame and the job system's main-thread queue are both
		// frame-scoped: open the profile before any work and drain queued
		// main-thread jobs after the scripts ran, so a system that queued a
		// scene mutation sees it applied before the frame is recorded.
		Profiler::Get().BeginFrame();
		JobSystem::Get().PumpMainThread();

		if (m_pImpl->Config.uMaxFrameCount > 0 &&
			m_pImpl->uFrameCount >= m_pImpl->Config.uMaxFrameCount)
		{
			// THE FRAME BUDGET IS AN EXIT PATH TOO, so it goes through the one
			// shutdown entry: the reason is recorded on the host (and reaches the
			// managed AppExit notification) before the frame loop ends.
			LOG_INFO(kLogTag, "Main loop exited after {} frames.", m_pImpl->uFrameCount);
			Application::RequestExit(Application::ExitReason::FrameBudget);
			return false;
		}

			// 1. The frame opens: the frame's command list starts empty and the
			//    window in which this frame accumulates input opens with it. Window
			//    messages then flow into that state (see GameEngine's own docs).
			m_pImpl->BeginFrame();
			m_pImpl->pApplication->Update();

			if (!m_pImpl->pApplication->IsRunning())
			{
				// A close event can arrive while the message pump is running. The
				// frame was already opened above, so close its input and profiler
				// scopes before handing control to EngineHost's ordered shutdown.
				m_pImpl->EndFrame();
				Profiler::Get().EndFrame();
				return false;
			}

			// 2. Scripts (C#) update and the physics world runs its fixed steps,
			//    then the engine's frame driver renders the frame. The order is the
			//    simulation's: what a script sets belongs to this frame's steps, and
			//    the frame draws where the bodies ended up.
			m_pImpl->UpdateScripts();
			m_pImpl->UpdatePhysics();
			m_pImpl->RunRenderFrame();

			// 2b. Synthetic key simulation (acceptance tests): post real window
			// messages into the engine's own queue, so the whole input pipeline
			// runs exactly as it does for physical keys.
			{
				void* pWindowHandle =
					m_pImpl->pApplication->GetWindow()->GetNativeWindowHandle();
				// The scheduled steps are placed on the ENGINE clock, which is
				// the same clock the scripts read, so a reproducible run keeps
				// its schedule on any machine.
				const uint32 uElapsedMilliseconds =
					static_cast<uint32>(Time::Get().GetElapsedTime() * 1000.0f);

				ArrayList<ApplicationArguments::KeySimulationStep>& steps =
					m_pImpl->Config.KeySimulationSteps;
				while (m_pImpl->nNextKeyStepIndex < steps.GetSize() &&
					steps[m_pImpl->nNextKeyStepIndex].uStartMilliseconds <= uElapsedMilliseconds)
				{
					const ApplicationArguments::KeySimulationStep& step =
						steps[m_pImpl->nNextKeyStepIndex];
					LOG_INFO(kLogTag, "Simulating key down 0x{:X} at {} ms.", step.uVirtualKeyCode, uElapsedMilliseconds);
					PlatformMisc::PostWindowKeyMessage(pWindowHandle, step.uVirtualKeyCode, true);
					if (step.uHoldMilliseconds == 0)
					{
						PlatformMisc::PostWindowKeyMessage(pWindowHandle, step.uVirtualKeyCode, false);
					}
					else
					{
						m_pImpl->uPendingKeyUpCode = step.uVirtualKeyCode;
						m_pImpl->uKeyUpDueMilliseconds = uElapsedMilliseconds + step.uHoldMilliseconds;
					}
					++m_pImpl->nNextKeyStepIndex;
				}

				if (m_pImpl->uPendingKeyUpCode != 0 &&
					uElapsedMilliseconds >= m_pImpl->uKeyUpDueMilliseconds)
				{
					LOG_INFO(kLogTag, "Simulating key up 0x{:X} at {} ms.", m_pImpl->uPendingKeyUpCode, uElapsedMilliseconds);
					PlatformMisc::PostWindowKeyMessage(pWindowHandle, m_pImpl->uPendingKeyUpCode, false);
					m_pImpl->uPendingKeyUpCode = 0;
				}

				// Synthetic mouse movement: a pointer position per scheduled
				// step, posted through the same window message a physical mouse
				// produces, so the whole input path runs unchanged.
				ArrayList<ApplicationArguments::MouseSimulationStep>& mouseSteps =
					m_pImpl->Config.MouseSimulationSteps;
				if (m_pImpl->nNextMouseStepIndex == 0 && mouseSteps.GetSize() > 0 &&
					mouseSteps[0].uStartMilliseconds <= uElapsedMilliseconds)
				{
					// The schedule begins here: the first step PLACES the pointer, so
					// it must not be measured against wherever the user's pointer
					// happened to be when the run started.
					InputManager::Get().ForgetMousePosition();
				}

				while (m_pImpl->nNextMouseStepIndex < mouseSteps.GetSize() &&
					mouseSteps[m_pImpl->nNextMouseStepIndex].uStartMilliseconds <= uElapsedMilliseconds)
				{
					const ApplicationArguments::MouseSimulationStep& mouseStep =
						mouseSteps[m_pImpl->nNextMouseStepIndex];
					LOG_INFO(kLogTag, "Simulating mouse move to ({}, {}) at {} ms.",
						mouseStep.nClientX, mouseStep.nClientY, uElapsedMilliseconds);

					// The message below is the SCHEDULE's, so the input layer is told
					// which position to expect: everything else the pointer reports
					// during a scheduled run is the user's hand, not this run's input.
					InputManager::Get().ExpectScriptedMousePosition(mouseStep.nClientX, mouseStep.nClientY);
					PlatformMisc::PostWindowMouseMoveMessage(pWindowHandle, mouseStep.nClientX, mouseStep.nClientY);
					++m_pImpl->nNextMouseStepIndex;
				}

				// Synthetic WINDOW RESIZES. The window is resized through the
				// platform, so the platform reports it exactly as it reports a user
				// dragging the frame: the engine has to rebuild its swapchain and
				// keep drawing, which is what a run that resizes proves.
				ArrayList<ApplicationArguments::ResizeSimulationStep>& resizeSteps =
					m_pImpl->Config.ResizeSimulationSteps;
				while (m_pImpl->nNextResizeStepIndex < resizeSteps.GetSize() &&
					resizeSteps[m_pImpl->nNextResizeStepIndex].uStartMilliseconds <= uElapsedMilliseconds)
				{
					const ApplicationArguments::ResizeSimulationStep& resizeStep =
						resizeSteps[m_pImpl->nNextResizeStepIndex];
					LOG_INFO(kLogTag, "Resizing the window to {}x{} at {} ms.",
						resizeStep.uClientWidth, resizeStep.uClientHeight, uElapsedMilliseconds);

					PlatformMisc::ResizeWindow(
						pWindowHandle, resizeStep.uClientWidth, resizeStep.uClientHeight);
					++m_pImpl->nNextResizeStepIndex;
				}
			}

			// 3. Render (the renderer logs its own errors).
			if (!m_pImpl->pRenderer->RenderFrame())
			{
				LOG_ERROR(kLogTag, "Frame rendering failed.");
			}

			// 3a. The END of the frame, as the scripts see it: OnLateUpdate runs
			//     after the frame was presented, so what it reads is what the player
			//     saw - the place for a camera that follows what was drawn, or a HUD
			//     value that has to agree with the picture.
			m_pImpl->UpdateScriptsLate();

			// 3b. Framebuffer captures (acceptance tests).
			for (size_t nCaptureIndex = 0;
				nCaptureIndex < m_pImpl->Config.FrameCaptures.GetSize();
				++nCaptureIndex)
			{
				const ApplicationArguments::FrameCapture& capture =
					m_pImpl->Config.FrameCaptures[nCaptureIndex];
				if (m_pImpl->uFrameCount == capture.uFrameIndex)
				{
					float fPositionX = 0.0f;
					float fPositionY = 0.0f;
					float fPositionZ = 0.0f;
					const Transform* pPrimaryTransform = Scene::Get().FindTransform(
						Scene::Get().FindGameObjectTransformHandle(
							ScriptHost::Get().GetPrimaryScriptGameObjectHandle()));
					if (pPrimaryTransform != nullptr)
					{
						pPrimaryTransform->GetLocalPosition(fPositionX, fPositionY, fPositionZ);
					}

					LOG_INFO(kLogTag, "Capture at frame {}: script position={:p}, deltaTime={}, elapsed={} ms.",
						m_pImpl->uFrameCount, Position2D{ fPositionX, fPositionY },
						Time::Get().GetDeltaTime(),
						static_cast<uint32>(Time::Get().GetElapsedTime() * 1000.0f));

					if (!m_pImpl->pRenderer->CaptureFramebuffer(capture.sFilePath))
					{
						// The capture failure was already logged inside the renderer.
						LOG_ERROR(kLogTag, "Framebuffer capture failed.");
					}
					else
					{
						LOG_INFO(kLogTag, "Framebuffer captured to {}", capture.sFilePath.GetData());
					}
				}
			}

			// 4. Resize handling (polled - covers minimize and maximize too).
			if (m_pImpl->PollWindowSizeChanged())
			{
				m_pImpl->RefreshWindowSize();

				// The facade follows the window it describes: a game that asked the
				// size before the resize must not keep reading the old one.
				Application::PublishWindowSize(
					static_cast<uint32>(m_pImpl->nWindowWidth),
					static_cast<uint32>(m_pImpl->nWindowHeight));

				m_pImpl->pRenderer->OnWindowResize(
					static_cast<uint32>(m_pImpl->nWindowWidth),
					static_cast<uint32>(m_pImpl->nWindowHeight));

				uint32 uBackbufferWidth = 0;
				uint32 uBackbufferHeight = 0;
				m_pImpl->pRenderer->GetBackbufferExtent(uBackbufferWidth, uBackbufferHeight);
				Viewport::PublishBackbufferExtent(uBackbufferWidth, uBackbufferHeight);
				Viewport::PublishWindowExtent(
					static_cast<uint32>(m_pImpl->nWindowWidth),
					static_cast<uint32>(m_pImpl->nWindowHeight));
			}

			// 5. Frame bookkeeping: the frame closes, which is what clears the
			//    input edges and the mouse movement this frame accumulated - once,
			//    for every frame, so no game can forget it.
			m_pImpl->EndFrame();
			++m_pImpl->uFrameCount;
			Profiler::Get().EndFrame();

		return IsRunning();
	}

	void GameEngine::Run()
	{
		LOG_INFO(kLogTag, "Entering main loop.");
		while (TickFrame())
		{
		}

		// The render batcher measures itself here, in the one place a run reports
		// what it did: how many state changes it did not have to record (the same
		// pipeline or buffer bound twice in a row) and how many material blocks it
		// did not have to upload again (two draws sharing one material read the one
		// slot that already holds it).
		const RenderCore& renderBatcher = RenderCore::Get();
		LOG_INFO(kLogTag, "Render batcher: {} redundant state change(s) skipped and {} material block(s) reused over {} frame(s).",
			renderBatcher.GetSkippedStateChangeCount(),
			renderBatcher.GetReusedMaterialBlockCount(),
			m_pImpl->uFrameCount);
	}

	void GameEngine::RequestExit()
	{
		// THE ONE SHUTDOWN ENTRY, the same one a script reaches through
		// Application::RequestExit and the window reaches from WM_CLOSE: there is
		// no second exit flag for the two ways of asking to disagree about.
		Application::RequestExit(Application::ExitReason::ApplicationRequest);
	}

	bool GameEngine::IsRunning() const
	{
		return m_pImpl->CurrentState == Impl::State::Running &&
			Application::IsRunning() &&
			m_pImpl->pApplication->IsRunning();
	}

	uint32 GameEngine::GetFrameCount() const
	{
		return m_pImpl->uFrameCount;
	}
}
