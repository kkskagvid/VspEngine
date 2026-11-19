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
	// Everything the engine instance needs at startup. It is filled by
	// EngineHost from the EngineHostConfig C ABI and the manifest; no assembly is
	// named here, because the host does not interpret assemblies - it only
	// passes the manifest list through.
	// -------------------------------------------------------------------------
	struct GameEngineConfig
	{
		// NO built-in values: EngineHost fills every member from the C ABI request
		// and Resource/engine.yaml before Initialize is called. A zero/empty
		// member here means "the host did not configure it", which the host
		// refuses to hand to the engine.
		VspString sWindowTitle;
		uint32 uWindowWidth = 0;
		uint32 uWindowHeight = 0;

		// DIAGNOSTIC cap on the bindless sampled-image capacity (0 = measure the
		// device). Set before the RHI backend is initialized.
		uint32 uBindlessTextureCapacity = 0;

		// The managed assemblies the manifest named, in load order. The FIRST
		// entry is the bootstrap assembly (the one that exports the managed
		// bridge); EngineHost does not know any of the names.
		ArrayList<VspString> Assemblies;

		// runtimeconfig.json used by hostfxr (staged next to the execution).
		VspString sRuntimeConfigPath;

		// Directory containing host\ and shared\ (the shipped .NET runtime).
		VspString sDotNetRootPath;

		// 0 = run until the window closes; > 0 = exit after N frames (smoke tests).
		uint32 uMaxFrameCount = 0;

		// Whether a game may hide the pointer and hold it at the centre of the
		// window (InputManager::CursorMode::Locked).
		bool bAllowCursorLock = false;

		// 0 = advance the frame clock with the wall clock. A positive value
		// advances it by exactly this many seconds every frame instead, which
		// makes an automated run independent of how fast the machine renders.
		float fFixedDeltaSeconds = 0.0f;

		// Automated acceptance-test hooks --------------------------------------
		struct KeySimulationStep
		{
			uint32 uVirtualKeyCode = 0;
			uint32 uHoldMilliseconds = 0;
			uint32 uStartMilliseconds = 0;
		};
		ArrayList<KeySimulationStep> KeySimulationSteps;

		struct MouseSimulationStep
		{
			int32 nClientX = 0;
			int32 nClientY = 0;
			uint32 uStartMilliseconds = 0;
			bool bHasExplicitStartTime = false;
		};
		ArrayList<MouseSimulationStep> MouseSimulationSteps;

		struct ResizeSimulationStep
		{
			uint32 uClientWidth = 0;
			uint32 uClientHeight = 0;
			uint32 uStartMilliseconds = 0;
		};
		ArrayList<ResizeSimulationStep> ResizeSimulationSteps;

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
	// The runtime instance owned by EngineHost: one window, the RHI backend
	// selected by the host, the scene and the managed frame driver. EngineHost
	// drives it one frame at a time through TickFrame(); Run() is a convenience
	// loop for a host that does not need to interleave its own work.
	//
	// THE ENGINE OWNS THE FRAME. BeginFrame opens the frame's command list and
	// input window, the host pumps the window, the scripts and physics update,
	// the managed frame driver records and submits, EndFrame closes the input
	// window. Every call happens on the thread that called Initialize.
	//
	// The implementation is hidden behind pImpl so this header never leaks
	// Vulkan / hosting includes into the host executable.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)
	class RUNTIME_API GameEngine
	{
	public:
		GameEngine();
		~GameEngine();

		bool Initialize(const GameEngineConfig& config, VspString& outErrorText);

		// Runs exactly one frame. Returns false when the application asked to
		// exit (window closed, RequestExit, or maxFrameCount reached).
		bool TickFrame();

		// Convenience loop around TickFrame() for a plain host.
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
