#include "Engine.Native/EngineMain.h"

#include <memory>

#include "Core/Application.h"
#include "Core/String/String.h"
#include "Engine.Native/GameEngine.h"

namespace
{
	struct GameEngineDeleter
	{
		void operator()(Vsp::GameEngine* pEngine) const
		{
			if (pEngine)
				pEngine->Destroy();
		}
	};
}

extern "C" int EngineMain(const char* cmdline)
{
	if (cmdline == nullptr)
		return 1;

	// The launcher passes the arguments after the executable as one UTF-8 command
	// line. ProcessArguments skips argv[0], so prefix a program token to parse every
	// token of the argument text.
	Vsp::String fullCommandLine("EngineMain ");
	fullCommandLine += cmdline;
	const auto wideCommandLine = fullCommandLine.ToWideText();

	Vsp::ApplicationArguments config;
	if (!Vsp::Application::ProcessArguments(wideCommandLine.GetData(), config))
		return 1;

	std::unique_ptr<Vsp::GameEngine, GameEngineDeleter> engine(Vsp::GameEngine::Create(config));
	if (!engine || !engine->Initialize())
		return 1;

#if VSP_ENGINE_DEBUG
	if (config.bFatalExit)
		engine->SimulateFatalError("simulated fatal error from the launch command line");
#endif
	while (engine->Tick()) {}
	return 0;
}
