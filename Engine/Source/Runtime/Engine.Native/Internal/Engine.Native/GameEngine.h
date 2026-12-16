#pragma once

#include "Core/PlatformMisc.h"
#include "Engine.Native/FrameAutomation.h"
#include "Engine.Native/MainWindow.h"

namespace Vsp
{
	class IGraphics;
	class ScriptHost;

	// EngineRuntime owns the configuration and drives this object one frame at a time.
	class GameEngine
	{
	public:
		explicit GameEngine(ApplicationArguments& config);
		~GameEngine();

		bool Initialize(const ArrayList<String>& assemblies, String& error);
		bool TickFrame();
		uint32 GetFrameCount() const { return m_FrameCount; }

	private:
		bool OpenWindow(String& error);
		bool StartGraphics(String& error);
		bool StartScripts(const ArrayList<String>& assemblies, String& error);
		void PublishBackbufferSize() const;
		void DrawFrame();

		const ApplicationArguments& m_Config;
		FrameAutomation m_Automation;
		MainWindow m_Window;
		std::unique_ptr<IGraphics> m_Renderer;
		ScriptHost* m_Scripts = nullptr;
		HighResolutionTimer m_Timer;
		uint32 m_FrameCount = 0;
	};
}
