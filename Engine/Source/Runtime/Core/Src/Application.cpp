#include "Core/RuntimePCH.h"

#include "Core/Application.h"
#include "Core/PlatformMisc.h"

#include <cwchar>
#include <filesystem>
#if VSP_PLATFORM_WINDOWS
	#define WIN32_LEAN_AND_MEAN
	#include <Windows.h>
	#include <shellapi.h>
#endif

namespace Vsp
{
	namespace
	{
		struct ApplicationState
		{
			String Title;
			uint32 Width = 0;
			uint32 Height = 0;
			int32 X = 0;
			int32 Y = 0;
			bool Focused = true;
			bool Running = true;
			Application::ExitReason Reason = Application::ExitReason::Unknown;
			Application::ExitRequestHandler ExitHandler = nullptr;
			void* ExitContext = nullptr;
		};

		ApplicationState& State()
		{
			static ApplicationState state;
			return state;
		}
	}

	void ApplicationArguments::AddInputStep(uint32 type, uint32 valueA, uint32 valueB, uint32 startMilliseconds)
	{
		switch (type)
		{
		case 0u:
		{
			const uint32 uStart = (startMilliseconds != UINT32_MAX) ? startMilliseconds : uKeyCursor;
			KeySimulationStep keyStep;
			keyStep.uVirtualKeyCode = valueA;
			keyStep.uHoldMilliseconds = valueB;
			keyStep.uStartMilliseconds = uStart;
			KeySimulationSteps.Add(keyStep);
			uKeyCursor = uStart + valueB + 300u;
			break;
		}
		case 1u:
		{
			const uint32 uStart = (startMilliseconds != UINT32_MAX) ? startMilliseconds : uMouseCursor;
			MouseSimulationStep mouseStep;
			mouseStep.nClientX = static_cast<int32>(valueA);
			mouseStep.nClientY = static_cast<int32>(valueB);
			mouseStep.uStartMilliseconds = uStart;
			mouseStep.bHasExplicitStartTime = true;
			MouseSimulationSteps.Add(mouseStep);
			uMouseCursor = uStart + 100u;
			break;
		}
		case 2u:
		{
			const uint32 uStart = (startMilliseconds != UINT32_MAX) ? startMilliseconds : uResizeCursor;
			ResizeSimulationStep resizeStep;
			resizeStep.uClientWidth = valueA;
			resizeStep.uClientHeight = valueB;
			resizeStep.uStartMilliseconds = uStart;
			ResizeSimulationSteps.Add(resizeStep);
			uResizeCursor = uStart + 500u;
			break;
		}
		default:
			break;
		}
	}

	bool Application::ProcessArguments(const wchar_t* pCommandLine, ApplicationArguments& options)
	{
#if VSP_PLATFORM_WINDOWS
		if (!pCommandLine) return false;
		int argc = 0;
		wchar_t** argv = ::CommandLineToArgvW(pCommandLine, &argc);
		if (!argv) return false;
		for (int index = 1; index < argc; ++index)
		{
			const wchar_t* arg = argv[index];
			auto takeValue = [&](const wchar_t* name) -> const wchar_t*
			{
				const size_t length = wcslen(name);
				if (wcsncmp(arg, name, length) != 0) return nullptr;
				if (arg[length] == L'=') return arg + length + 1;
				if (!arg[length] && index + 1 < argc) return argv[++index];
				return nullptr;
			};

			const wchar_t* value = nullptr;
			if ((value = takeValue(L"--width")))
			{
				const uint32 width = wcstoul(value, nullptr, 10);
				if (width) options.uWindowWidth = width;
			}
			else if ((value = takeValue(L"--height")))
			{
				const uint32 height = wcstoul(value, nullptr, 10);
				if (height) options.uWindowHeight = height;
			}
			else if ((value = takeValue(L"--title")))
			{
				if (*value) options.sWindowTitle = String(value);
			}
			else if ((value = takeValue(L"--dotnet-root"))) options.sDotNetRootPath = String(value);
			else if ((value = takeValue(L"--runtime-config"))) options.sRuntimeConfigPath = String(value);
			else if ((value = takeValue(L"--log-directory"))) options.sLogDirectory = String(value);
#if VSP_ENGINE_DEBUG
			// Launch automation is available only in Debug. Embedded hosts supply their own settings.
			else if (wcscmp(arg, L"--silent") == 0) options.bShowErrorDialog = false;
			else if (wcscmp(arg, L"--no-cursor-lock") == 0) options.bAllowCursorLock = false;
			else if (wcscmp(arg, L"--fatal-exit") == 0) options.bFatalExit = true;
			else if ((value = takeValue(L"--frames"))) options.uMaxFrameCount = wcstoul(value, nullptr, 10);
			else if ((value = takeValue(L"--fixed-delta-time")))
				options.fFixedDeltaSeconds = static_cast<float>(wcstod(value, nullptr) / 1000.0);
			else if ((value = takeValue(L"--capture")))
			{
				const wchar_t* separator = wcschr(value, L':');
				if (separator && separator[1])
					options.FrameCaptures.Add({ wcstoul(value, nullptr, 10), String(separator + 1) });
			}
			else
			{
				uint32 type;
				if ((value = takeValue(L"--key"))) type = 0;
				else if ((value = takeValue(L"--mouse"))) type = 1;
				else if ((value = takeValue(L"--resize"))) type = 2;
				else continue;

				const wchar_t* separator = wcspbrk(value, type == 2 ? L"xX" : L":");
				if (!separator) continue;
				const wchar_t* start = wcschr(separator + 1, L':');
				options.AddInputStep(type, wcstoul(value, nullptr, type == 0 ? 0 : 10),
					wcstoul(separator + 1, nullptr, 10), start ? wcstoul(start + 1, nullptr, 10) : UINT32_MAX);
			}
#endif
		}
		::LocalFree(argv);
		return true;
#else
		return false;
#endif
	}

	namespace
	{
		struct Environment
		{
			String executable = PlatformMisc::GetExecutableDirectoryPath();
			String logDirectory;
			String runtimeConfig;
			String dotNetRoot;
		};

		Environment& GetEnvironment()
		{
			static Environment environment;
			return environment;
		}
	}

	String Application::ResolvePath(const String& sRelativePath)
	{
		const auto root = std::filesystem::path(GetEnvironment().executable.ToWideText().GetData());
		const auto path = root / sRelativePath.ToWideText().GetData();
		return String(path.lexically_normal().c_str());
	}

	bool Application::SetEnvironment(ApplicationArguments& options, bool bLaunched)
	{
		auto& env = GetEnvironment();
#if VSP_PLATFORM_WINDOWS
		// Game assets may use relative paths. Embedders keep their own working directory.
		if (bLaunched && !::SetCurrentDirectoryW(env.executable.ToWideText().GetData()))
			return false;
#endif
		options.sLogDirectory = options.sLogDirectory.IsEmpty() ? env.executable : ResolvePath(options.sLogDirectory);
		options.sRuntimeConfigPath = ResolvePath(options.sRuntimeConfigPath.IsEmpty()
			? String("Launch.runtimeconfig.json") : options.sRuntimeConfigPath);
		if (options.sDotNetRootPath.IsEmpty())
		{
			options.sDotNetRootPath = ResolvePath("dotnet/runtime10.0.10");
			if (!PlatformMisc::DoesFileExist(options.sDotNetRootPath + "/host/nethost.dll"))
				options.sDotNetRootPath = ResolvePath("../dotnet/runtime/10.0.10");
		}
		else
		{
			options.sDotNetRootPath = ResolvePath(options.sDotNetRootPath);
		}
		env.dotNetRoot = options.sDotNetRootPath;
		env.runtimeConfig = options.sRuntimeConfigPath;
		env.logDirectory = options.sLogDirectory;
		PlatformMisc::SetEnvironmentVariableValue("DOTNET_ROOT", env.dotNetRoot);
		for (size_t i = 0; i < options.FrameCaptures.GetSize(); ++i)
			options.FrameCaptures[i].sFilePath = ResolvePath(options.FrameCaptures[i].sFilePath);
		return true;
	}

	String Application::GetPath(const String& sName)
	{
		const auto& env = GetEnvironment();
		if (sName.Equals("executableDirectory")) return env.executable;
		if (sName.Equals("logDirectory")) return env.logDirectory;
		if (sName.Equals("runtimeConfig")) return env.runtimeConfig;
		if (sName.Equals("dotNetRoot")) return env.dotNetRoot;
		if (sName.Equals("resourceDirectory")) return ResolvePath("Resource");
		if (sName.Equals("shaderDirectory")) return ResolvePath("Shaders");
		if (sName.Equals("fontDirectory")) return ResolvePath("Fonts");
		if (sName.Equals("localeDirectory")) return ResolvePath("Locales");
		if (sName.Equals("uiLayoutDirectory")) return ResolvePath("Ui");
		if (sName.Equals("engineAssembly")) return ResolvePath("Engine.Managed.dll");
		if (sName.Equals("gameAssembly")) return ResolvePath("GameAssembly.dll");
		return String();
	}

	uint32 Application::GetWindowWidth()
	{
		return State().Width;
	}

	uint32 Application::GetWindowHeight()
	{
		return State().Height;
	}

	float Application::GetAspectRatio()
	{
		const uint32 uHeight = State().Height;
		if (uHeight == 0u)
		{
			return 0.0f;
		}

		return static_cast<float>(State().Width) / static_cast<float>(uHeight);
	}

	const String& Application::GetWindowTitle()
	{
		return State().Title;
	}

	int32 Application::GetWindowPositionX()
	{
		return State().X;
	}

	int32 Application::GetWindowPositionY()
	{
		return State().Y;
	}

	bool Application::IsWindowFocused()
	{
		return State().Focused;
	}

	bool Application::IsRunning()
	{
		return State().Running;
	}

	void Application::SetExitRequestHandler(ExitRequestHandler pHandler, void* pHandlerUserData)
	{
		State().ExitHandler = pHandler;
		State().ExitContext = pHandlerUserData;
	}

	bool Application::RequestExit(ExitReason eReason)
	{
		auto& state = State();
		if (state.Running)
		{
			state.Reason = eReason;
			state.Running = false;
		}
		// A subsequent fatal request must still trigger immediate shutdown.
		return state.ExitHandler && state.ExitHandler(state.ExitContext, eReason);
	}

	void Application::RequestExit()
	{
		RequestExit(ExitReason::ApplicationRequest);
	}

	Application::ExitReason Application::GetExitReason()
	{
		return State().Reason;
	}

	void Application::PublishWindowSize(uint32 uWidth, uint32 uHeight)
	{
		State().Width = uWidth;
		State().Height = uHeight;
	}

	void Application::PublishWindowTitle(const String& sTitle)
	{
		State().Title = sTitle;
	}

	void Application::PublishWindowPosition(int32 nPositionX, int32 nPositionY)
	{
		State().X = nPositionX;
		State().Y = nPositionY;
	}

	void Application::PublishWindowFocus(bool bIsFocused)
	{
		State().Focused = bIsFocused;
	}
}
