#pragma once

#include <memory>

#include "Core/Application.h"
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Window.h"

namespace Vsp
{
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

		bool Initialize(const ApplicationArguments& config, const ArrayList<String>& assemblies, String& outErrorText);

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
