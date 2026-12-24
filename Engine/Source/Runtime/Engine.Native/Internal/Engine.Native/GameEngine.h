#pragma once

#include <memory>

#include "Core/Application.h"
#include "Core/PlatformMisc.h"
#include "Engine.Native/FrameAutomation.h"
#include "Engine.Native/MainWindow.h"

namespace Vsp
{
	class IGraphics;
	class JobSystem;
	class Profiler;
	class ScriptHost;
	struct RuntimeLog;

	// Owns one engine run: configuration, services, window, graphics, scripts and
	// the frame loop. EngineMain drives these lifecycle methods on the frame thread.
	class GameEngine
	{
	public:
		// Lifecycle. Create allocates the object; Initialize starts the services and
		// the frame loop; every successful Create is paired with exactly one Destroy.
		static GameEngine* Create(const ApplicationArguments& config);
		bool LoadAssembly(const char* pathUtf8);
		bool Initialize();
		bool Tick();
		bool RequestExit(Application::ExitReason reason);
		void SimulateFatalError(const char* reasonUtf8);
		void Shutdown();
		void Destroy();

		uint32 GetFrameCount() const { return m_FrameCount; }

	private:
		enum class State { Created, Initializing, Running, ExitRequested, ShuttingDown, Stopped };

		explicit GameEngine(const ApplicationArguments& config);
		~GameEngine();

		bool ReadManifest();
		bool Start();
		void Stop();
		void DestroyFrame();
		static bool OnExitRequested(void* pContext, Application::ExitReason requested);

		bool OpenWindow(String& error);
		bool StartGraphics(String& error);
		bool StartScripts(const ArrayList<String>& assemblies, String& error);
		void PublishBackbufferSize() const;
		void DrawFrame();
		bool TickFrame();

		State m_State = State::Created;
		Application::ExitReason m_ExitReason = Application::ExitReason::Unknown;
		bool m_FrameStarted = false;
		ApplicationArguments m_Config;
		ArrayList<String> m_Assemblies;
		std::unique_ptr<RuntimeLog> m_Logging;
		JobSystem* m_Jobs = nullptr;
		Profiler* m_Profiler = nullptr;

		FrameAutomation m_Automation;
		MainWindow m_Window;
		std::unique_ptr<IGraphics> m_Renderer;
		ScriptHost* m_Scripts = nullptr;
		HighResolutionTimer m_Timer;
		uint32 m_FrameCount = 0;
	};
}
