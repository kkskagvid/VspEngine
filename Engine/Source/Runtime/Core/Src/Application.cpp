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
		// The published state. Function-local statics, so a read made from another
		// translation unit's static initializer cannot see a value that was never
		// written - it sees the default instead.
		uint32& GetWindowWidthStorage()
		{
			static uint32 s_uWindowWidth = 0u;
			return s_uWindowWidth;
		}

		uint32& GetWindowHeightStorage()
		{
			static uint32 s_uWindowHeight = 0u;
			return s_uWindowHeight;
		}

		String& GetWindowTitleStorage()
		{
			static String s_sWindowTitle;
			return s_sWindowTitle;
		}

		int32& GetWindowPositionXStorage()
		{
			static int32 s_nWindowPositionX = 0;
			return s_nWindowPositionX;
		}

		int32& GetWindowPositionYStorage()
		{
			static int32 s_nWindowPositionY = 0;
			return s_nWindowPositionY;
		}

		// A window that has said nothing about focus is the one the user is looking
		// at: a run reports itself focused rather than unfocused until the platform
		// window says otherwise.
		bool& GetWindowFocusStorage()
		{
			static bool s_bIsWindowFocused = true;
			return s_bIsWindowFocused;
		}

		// A run starts running: the flag says "the engine has not been asked to
		// stop", and an engine that was never started answers the same way.
		bool& GetIsRunningStorage()
		{
			static bool s_bIsRunning = true;
			return s_bIsRunning;
		}

		// The host's ordered-shutdown handler and its user data (the host
		// instance). A null handler is legal: a unit test or an embedding that only
		// polls IsRunning still ends its run, it just has nothing to tear down.
		Application::ExitRequestHandler& GetExitRequestHandlerStorage()
		{
			static Application::ExitRequestHandler s_pExitRequestHandler = nullptr;
			return s_pExitRequestHandler;
		}

		void*& GetExitRequestHandlerUserDataStorage()
		{
			static void* s_pExitRequestHandlerUserData = nullptr;
			return s_pExitRequestHandlerUserData;
		}

		// WHY the run is ending, recorded once: the first reason wins, so a window
		// close that lands while a fatal error is tearing the process down cannot
		// rewrite the reason the log reports.
		Application::ExitReason& GetExitReasonStorage()
		{
			static Application::ExitReason s_eExitReason = Application::ExitReason::Unknown;
			return s_eExitReason;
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
		return GetWindowWidthStorage();
	}

	uint32 Application::GetWindowHeight()
	{
		return GetWindowHeightStorage();
	}

	float Application::GetAspectRatio()
	{
		const uint32 uHeight = GetWindowHeightStorage();
		if (uHeight == 0u)
		{
			return 0.0f;
		}

		return static_cast<float>(GetWindowWidthStorage()) / static_cast<float>(uHeight);
	}

	const String& Application::GetWindowTitle()
	{
		return GetWindowTitleStorage();
	}

	int32 Application::GetWindowPositionX()
	{
		return GetWindowPositionXStorage();
	}

	int32 Application::GetWindowPositionY()
	{
		return GetWindowPositionYStorage();
	}

	bool Application::IsWindowFocused()
	{
		return GetWindowFocusStorage();
	}

	bool Application::IsRunning()
	{
		return GetIsRunningStorage();
	}

	void Application::SetExitRequestHandler(ExitRequestHandler pHandler, void* pHandlerUserData)
	{
		GetExitRequestHandlerStorage() = pHandler;
		GetExitRequestHandlerUserDataStorage() = pHandlerUserData;
	}

	bool Application::RequestExit(ExitReason eReason)
	{
		// Record WHY first: the reason is what the shutdown log line and the
		// managed AppExit notification carry, and the FIRST request wins.
		if (GetExitReasonStorage() == ExitReason::Unknown)
		{
			GetExitReasonStorage() = eReason;
		}

		// The flag is what IsRunning() answers, whether or not a host is
		// installed: a run with no host still stops.
		GetIsRunningStorage() = false;

		// The HOST is the one that tears down. For a fatal error its handler runs
		// the ordered teardown before returning; every other reason only records
		// the request, so the frame in flight finishes first.
		ExitRequestHandler pHandler = GetExitRequestHandlerStorage();
		if (pHandler == nullptr)
		{
			return false;
		}
		return pHandler(GetExitRequestHandlerUserDataStorage(), eReason);
	}

	void Application::RequestExit()
	{
		RequestExit(ExitReason::ApplicationRequest);
	}

	Application::ExitReason Application::GetExitReason()
	{
		return GetExitReasonStorage();
	}

	void Application::PublishWindowSize(uint32 uWidth, uint32 uHeight)
	{
		GetWindowWidthStorage() = uWidth;
		GetWindowHeightStorage() = uHeight;
	}

	void Application::PublishWindowTitle(const String& sTitle)
	{
		GetWindowTitleStorage() = sTitle;
	}

	void Application::PublishWindowPosition(int32 nPositionX, int32 nPositionY)
	{
		GetWindowPositionXStorage() = nPositionX;
		GetWindowPositionYStorage() = nPositionY;
	}

	void Application::PublishWindowFocus(bool bIsFocused)
	{
		GetWindowFocusStorage() = bIsFocused;
	}
}
