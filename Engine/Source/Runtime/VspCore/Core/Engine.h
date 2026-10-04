#pragma once

#include <memory>

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Window.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// GameEngineConfig
	// -------------------------------------------------------------------------
	// Everything the engine host needs at startup.
	// -------------------------------------------------------------------------
	struct GameEngineConfig
	{
		// What a run uses when neither the engine's own configuration
		// (<resource>/engine.json) nor the host names a value. They are named here
		// because "did the host choose this, or is it the default?" is the question
		// the engine asks when it applies engine.json.
		static constexpr uint32 k_nDefaultWindowWidth = 1280;
		static constexpr uint32 k_nDefaultWindowHeight = 720;
		static constexpr const char* k_pDefaultWindowTitle = "Vsp Engine";

		VspString sWindowTitle = k_pDefaultWindowTitle;
		uint32 uWindowWidth = k_nDefaultWindowWidth;
		uint32 uWindowHeight = k_nDefaultWindowHeight;

		// Sampled-image slots the bindless descriptor sets are allocated with, or
		// 0 to measure them from the device (see
		// EngineConfiguration::k_nDefaultBindlessTextureCapacity). A non-zero value
		// is a DIAGNOSTIC cap that makes a run exercise a smaller bindless array
		// than the device would choose.
		uint32 uBindlessTextureCapacity = 0;

		// Engine's managed runtime assembly (VspEngine.dll): hosts the
		// interop bridge, the script base types and the managed frame driver.
		VspString sEngineAssemblyPath;

		// Game Assembly (Assembly.dll): the assembly holding the user scripts.
		VspString sAssemblyPath;

		// runtimeconfig.json used by hostfxr (Launch.runtimeconfig.json).
		VspString sRuntimeConfigPath;

		// Directory containing host\ and shared\ (the shipped .NET runtime).
		VspString sDotNetRootPath;

		// 0 = run until the window closes; > 0 = exit after N frames (smoke tests).
		uint32 uMaxFrameCount = 0;

		// Whether a game may hide the pointer and hold it at the centre of the
		// window (InputManager::CursorMode::Locked). False makes the run leave the
		// user's pointer alone, which is what an automated run on someone's desktop
		// wants; the game is told why in the log.
	bool bAllowCursorLock = true;

		// 0 = advance the frame clock with the wall clock. A positive value
		// advances it by exactly this many seconds every frame instead, which
		// makes an automated run independent of how fast the machine renders:
		// frame N always happens at N * fFixedDeltaSeconds of engine time, so
		// the scheduled key presses and captures line up on every machine.
		float fFixedDeltaSeconds = 0.0f;

		// Automated acceptance-test hooks --------------------------------------
		// Posts synthetic WM_KEYDOWN/WM_KEYUP messages into the engine's own
		// window, exercising the full input pipeline (Win32 -> events ->
		// InputManager -> C# script).
		struct KeySimulationStep
		{
			uint32 uVirtualKeyCode = 0;      // Win32 VK_* value
			uint32 uHoldMilliseconds = 0;    // 0 = tap (down immediately followed by up)
			uint32 uStartMilliseconds = 0;   // Elapsed-time offset from loop start.
		};
		ArrayList<KeySimulationStep> KeySimulationSteps;

		// Posts synthetic WM_MOUSEMOVE messages that put the pointer at a client
		// coordinate, which is how a camera that reads the mouse delta is
		// exercised without a hand on the mouse. Deltas come from successive
		// positions, so the steps are posted in order.
		struct MouseSimulationStep
		{
			int32 nClientX = 0;
			int32 nClientY = 0;
			uint32 uStartMilliseconds = 0;         // Elapsed-time offset from loop start.
			bool bHasExplicitStartTime = false;    // True when the step pinned its own offset.
		};
		ArrayList<MouseSimulationStep> MouseSimulationSteps;

		// RESIZES the window's client area at a scheduled moment. It is what makes
		// the resize path testable without a hand on the frame: the platform resizes
		// the window, the platform's resize MESSAGE travels the whole path the engine
		// has (window -> event -> the renderer's pending size -> the swapchain rebuilt
		// at the top of the next frame), and the frames after it have to draw into the
		// new swapchain. A run that resizes and keeps rendering is the evidence that a
		// resize does not wedge the engine.
		struct ResizeSimulationStep
		{
			uint32 uClientWidth = 0;
			uint32 uClientHeight = 0;
			uint32 uStartMilliseconds = 0;   // Elapsed-time offset from loop start.
		};
		ArrayList<ResizeSimulationStep> ResizeSimulationSteps;

		// Saves the presented framebuffer (BMP) after the given frame index.
		struct FrameCapture
		{
			uint32 uFrameIndex = UINT32_MAX;
			VspString sFilePath;
		};
		ArrayList<FrameCapture> FrameCaptures;
	};

	// -------------------------------------------------------------------------
	// GameEngine
	// -------------------------------------------------------------------------
	// The small experimental engine: one window, THE Vulkan renderer and the
	// CoreCLR script host. Initialize() wires everything up and reports errors
	// through outErrorText (never throws); Run() drives the main loop.
	//
	// THE ENGINE OWNS THE FRAME, and Run() is where that ownership lives:
	//
	//   BeginFrame  (Impl::BeginFrame) - the frame's command list empties
	//     (RenderCore) and the window in which the frame accumulates input opens
	//     (InputManager::BeginInputFrame); window messages are pumped right after,
	//     so everything they produce belongs to THIS frame;
	//   ... window messages -> scripts -> physics -> the frame driver renders and
	//       submits the frame -> the backend presents it ...
	//   EndFrame    (Impl::EndFrame)   - the input the frame accumulated is put to
	//     bed exactly once (edges, mouse delta, wheel, typed characters) and a
	//     locked cursor is recentred; the recorded command list is NOT closed here
	//     (the managed submit closes it, before this call is reached).
	//
	// The three "frame" pairs the engine used to blur are therefore separated by
	// NAME, not only by comment: GameEngine owns the frame, Graphics/RenderCore
	// owns the frame's command list, Core/Input/InputManager owns the frame's
	// input window. An engine frame is single-threaded: everything above runs on
	// the thread that calls BeginFrame, which is also the thread that owns every
	// engine service (Core/EngineServices.h).
	//
	// The implementation is hidden behind pImpl so engine headers never leak
	// Vulkan / hosting includes into the host executable.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // pImpl unique_ptr: incomplete type lives in the .cpp.
	class RUNTIME_API GameEngine
	{
	public:
		GameEngine();
		~GameEngine();

		bool Initialize(const GameEngineConfig& config, VspString& outErrorText);
		void Run();
		void RequestExit();
		bool IsRunning() const;
		uint32 GetFrameCount() const;

	private:
		struct Impl;
		std::unique_ptr<Impl> m_pImpl;
	};
#pragma warning(pop)
}
