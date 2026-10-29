#include "Launch/LaunchHost.h"

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

// The C ABI of the one dynamic library. Including the header is allowed here
// (it is POD + C only) and gives the shell the exact signatures it resolves.
#include "EngineHost/EngineHost.h"

namespace Launch
{
	namespace
	{
		// Crash diagnostics for the shell: an unhandled exception prints its code
		// and the faulting address before the process goes away, so a teardown
		// bug is visible even in a Windows-subsystem executable.
		LONG WINAPI LaunchCrashHandler(EXCEPTION_POINTERS* pExceptionPointers)
		{
			if (pExceptionPointers != nullptr && pExceptionPointers->ExceptionRecord != nullptr)
			{
				fprintf(stderr, "Launch: unhandled exception 0x%08lX at %p\n",
					static_cast<unsigned long>(pExceptionPointers->ExceptionRecord->ExceptionCode),
					pExceptionPointers->ExceptionRecord->ExceptionAddress);
				fflush(stderr);
			}
			return EXCEPTION_EXECUTE_HANDLER;
		}

		// -------- A tiny manifest reader --------------------------------------
		// The manifest is a JSON object with one string array:
		//   { "assemblies": [ "Engine.Managed.dll", ... ] }
		// The shell only needs the ORDERED list of strings, so it scans for the
		// "assemblies" member and then reads every JSON string inside the array
		// that follows. It deliberately does not interpret the names: EngineHost
		// and the managed layer decide what an assembly means.
		bool ReadTextFile(const std::wstring& path, std::string& outText)
		{
			HANDLE file = ::CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr,
				OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
			if (file == INVALID_HANDLE_VALUE)
			{
				return false;
			}

			LARGE_INTEGER size = {};
			if (!::GetFileSizeEx(file, &size) || size.QuadPart < 0 || size.QuadPart > (16 * 1024 * 1024))
			{
				::CloseHandle(file);
				return false;
			}

			outText.resize(static_cast<size_t>(size.QuadPart));
			DWORD bytesRead = 0;
			const BOOL ok = outText.empty() || ::ReadFile(file, outText.data(), static_cast<DWORD>(outText.size()), &bytesRead, nullptr);
			::CloseHandle(file);
			if (!ok)
			{
				outText.clear();
				return false;
			}
			outText.resize(bytesRead);
			return true;
		}

		// Skips whitespace and (if present) a UTF-8 BOM at the start.
		size_t SkipSpace(const std::string& text, size_t pos)
		{
			if (pos == 0 && text.size() >= 3 &&
				static_cast<unsigned char>(text[0]) == 0xEF &&
				static_cast<unsigned char>(text[1]) == 0xBB &&
				static_cast<unsigned char>(text[2]) == 0xBF)
			{
				pos = 3;
			}
			while (pos < text.size() && (text[pos] == ' ' || text[pos] == '\t' || text[pos] == '\r' || text[pos] == '\n'))
			{
				++pos;
			}
			return pos;
		}

		bool ReadJsonString(const std::string& text, size_t& pos, std::string& outValue)
		{
			pos = SkipSpace(text, pos);
			if (pos >= text.size() || text[pos] != '"')
			{
				return false;
			}
			++pos;
			outValue.clear();
			while (pos < text.size())
			{
				const char c = text[pos++];
				if (c == '"')
				{
					return true;
				}
				if (c == '\\' && pos < text.size())
				{
					// The manifest names files; a JSON escape can only be a
					// separator or a quote. A backslash is kept literally so a
					// Windows path still means what it says.
					const char escaped = text[pos++];
					outValue.push_back(escaped == 'n' ? '\n' : escaped);
					continue;
				}
				outValue.push_back(c);
			}
			return false;
		}

		bool ParseManifest(const std::string& text, std::vector<std::string>& outAssemblies)
		{
			const size_t memberPosition = text.find("\"assemblies\"");
			if (memberPosition == std::string::npos)
			{
				return false;
			}

			size_t pos = text.find('[', memberPosition);
			if (pos == std::string::npos)
			{
				return false;
			}
			++pos;

			for (;;)
			{
				pos = SkipSpace(text, pos);
				if (pos >= text.size())
				{
					return false;
				}
				if (text[pos] == ']')
				{
					return true;
				}
				if (text[pos] == ',')
				{
					++pos;
					continue;
				}

				std::string value;
				if (!ReadJsonString(text, pos, value))
				{
					return false;
				}
				if (!value.empty())
				{
					outAssemblies.push_back(value);
				}

				pos = SkipSpace(text, pos);
				if (pos < text.size() && text[pos] == ',')
				{
					++pos;
				}
			}
		}

		// -------- Paths ------------------------------------------------------
		std::wstring GetExecutableDirectory()
		{
			wchar_t buffer[MAX_PATH * 4] = {};
			const DWORD length = ::GetModuleFileNameW(nullptr, buffer, static_cast<DWORD>(sizeof(buffer) / sizeof(buffer[0])));
			if (length == 0 || length >= sizeof(buffer) / sizeof(buffer[0]))
			{
				return std::wstring();
			}
			std::wstring path(buffer, length);
			const size_t separator = path.find_last_of(L"\\/");
			return (separator == std::wstring::npos) ? std::wstring() : path.substr(0, separator);
		}

		bool IsAbsolutePath(const std::string& path)
		{
			return path.size() >= 2 && (path[1] == ':' || (path[0] == '\\' && path[1] == '\\'));
		}

		std::wstring Utf8ToWide(const std::string& text)
		{
			if (text.empty())
			{
				return std::wstring();
			}
			const int length = ::MultiByteToWideChar(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0);
			if (length <= 0)
			{
				return std::wstring();
			}
			std::wstring wide(static_cast<size_t>(length), L'\0');
			::MultiByteToWideChar(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), wide.data(), length);
			return wide;
		}

		std::string WideToUtf8(const std::wstring& text)
		{
			if (text.empty())
			{
				return std::string();
			}
			const int length = ::WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
			if (length <= 0)
			{
				return std::string();
			}
			std::string utf8(static_cast<size_t>(length), '\0');
			::WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), utf8.data(), length, nullptr, nullptr);
			return utf8;
		}

		std::wstring JoinPath(const std::wstring& directory, const std::wstring& fileName)
		{
			if (directory.empty())
			{
				return fileName;
			}
			if (!directory.empty() && (directory.back() == L'\\' || directory.back() == L'/'))
			{
				return directory + fileName;
			}
			return directory + L"\\" + fileName;
		}

		bool FileExists(const std::wstring& path)
		{
			const DWORD attributes = ::GetFileAttributesW(path.c_str());
			return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
		}

		bool DirectoryExists(const std::wstring& path)
		{
			const DWORD attributes = ::GetFileAttributesW(path.c_str());
			return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
		}

		// -------- Command line ----------------------------------------------
		struct LaunchOptions
		{
			uint32_t uWidth = 0;
			uint32_t uHeight = 0;
			uint32_t uMaxFrameCount = 0;
			float fFixedDeltaSeconds = 0.0f;
			bool bShowErrorDialog = true;
			bool bAllowCursorLock = true;
			std::string sTitle;
			std::string sPaths;
			std::string sDotNetRoot;
			std::string sRuntimeConfig;

			// Automation schedule (acceptance runs). The steps are POD and the
			// host hands the array to EngineHost_Create, which copies it.
			std::vector<EngineHostInputStep> inputSteps;
			std::vector<uint32_t> captureFrames;
			std::vector<std::string> capturePaths;
			uint32_t uKeyCursorMilliseconds = 800;
			uint32_t uMouseCursorMilliseconds = 800;
			uint32_t uResizeCursorMilliseconds = 1500;
		};

		const wchar_t* ValueOf(const wchar_t* pArgument, const wchar_t* pOption)
		{
			const size_t nOptionLength = wcslen(pOption);
			if (wcsncmp(pArgument, pOption, nOptionLength) != 0)
			{
				return nullptr;
			}
			if (pArgument[nOptionLength] == L'=')
			{
				return pArgument + nOptionLength + 1;
			}
			return nullptr;
		}

		// Splits "A:B[:C]" into up to three numeric fields.
		std::vector<std::wstring> SplitFields(const wchar_t* pValue)
		{
			std::vector<std::wstring> fields;
			std::wstring current;
			for (const wchar_t* pCharacter = pValue; *pCharacter != L'\0'; ++pCharacter)
			{
				if (*pCharacter == L':')
				{
					fields.push_back(current);
					current.clear();
				}
				else
				{
					current.push_back(*pCharacter);
				}
			}
			fields.push_back(current);
			return fields;
		}

		void AddInputStep(LaunchOptions& options, uint32_t type, uint32_t valueA, uint32_t valueB, uint32_t startMilliseconds)
		{
			EngineHostInputStep step = {};
			step.type = type;
			step.valueA = valueA;
			step.valueB = valueB;
			step.startMilliseconds = startMilliseconds;
			options.inputSteps.push_back(step);
		}

		void ParseCommandLine(int argc, wchar_t** argv, LaunchOptions& options)
		{
			for (int index = 1; index < argc; ++index)
			{
				const wchar_t* pArgument = argv[index];
				const wchar_t* pValue = nullptr;

				auto takeValue = [&](const wchar_t* pOption) -> const wchar_t*
				{
					if (pValue != nullptr)
					{
						return pValue;
					}
					if (wcsncmp(pArgument, pOption, wcslen(pOption)) == 0)
					{
						if (pArgument[wcslen(pOption)] == L'=')
						{
							return pArgument + wcslen(pOption) + 1;
						}
						if (pArgument[wcslen(pOption)] == L'\0' && index + 1 < argc)
						{
							return argv[++index];
						}
					}
					return nullptr;
				};

				if (wcscmp(pArgument, L"--silent") == 0)
				{
					options.bShowErrorDialog = false;
					continue;
				}
				if (wcscmp(pArgument, L"--no-cursor-lock") == 0)
				{
					options.bAllowCursorLock = false;
					continue;
				}

				if ((pValue = takeValue(L"--frames")) != nullptr)
				{
					options.uMaxFrameCount = static_cast<uint32_t>(wcstoul(pValue, nullptr, 10));
				}
				else if ((pValue = takeValue(L"--width")) != nullptr)
				{
					options.uWidth = static_cast<uint32_t>(wcstoul(pValue, nullptr, 10));
				}
				else if ((pValue = takeValue(L"--height")) != nullptr)
				{
					options.uHeight = static_cast<uint32_t>(wcstoul(pValue, nullptr, 10));
				}
				else if ((pValue = takeValue(L"--fixed-delta-time")) != nullptr)
				{
					options.fFixedDeltaSeconds = static_cast<float>(wcstod(pValue, nullptr) / 1000.0);
				}
				else if ((pValue = takeValue(L"--title")) != nullptr)
				{
					options.sTitle = WideToUtf8(pValue);
				}
				else if ((pValue = takeValue(L"--paths")) != nullptr)
				{
					options.sPaths = WideToUtf8(pValue);
				}
				else if ((pValue = takeValue(L"--dotnet-root")) != nullptr)
				{
					options.sDotNetRoot = WideToUtf8(pValue);
				}
				else if ((pValue = takeValue(L"--runtime-config")) != nullptr)
				{
					options.sRuntimeConfig = WideToUtf8(pValue);
				}
				else if ((pValue = takeValue(L"--key")) != nullptr)
				{
					// VK:HOLD_MS[:START_MS]
					std::vector<std::wstring> fields = SplitFields(pValue);
					if (fields.size() >= 2)
					{
						const uint32_t uVirtualKey = static_cast<uint32_t>(wcstoul(fields[0].c_str(), nullptr, 0));
						const uint32_t uHold = static_cast<uint32_t>(wcstoul(fields[1].c_str(), nullptr, 10));
						uint32_t uStart = options.uKeyCursorMilliseconds;
						if (fields.size() >= 3)
						{
							uStart = static_cast<uint32_t>(wcstoul(fields[2].c_str(), nullptr, 10));
						}
						options.uKeyCursorMilliseconds = uStart + uHold + 300u;
						AddInputStep(options, 0u, uVirtualKey, uHold, uStart);
					}
				}
				else if ((pValue = takeValue(L"--mouse")) != nullptr)
				{
					// X:Y[:START_MS]
					std::vector<std::wstring> fields = SplitFields(pValue);
					if (fields.size() >= 2)
					{
						const int32_t nX = static_cast<int32_t>(wcstol(fields[0].c_str(), nullptr, 10));
						const int32_t nY = static_cast<int32_t>(wcstol(fields[1].c_str(), nullptr, 10));
						uint32_t uStart = options.uMouseCursorMilliseconds;
						if (fields.size() >= 3)
						{
							uStart = static_cast<uint32_t>(wcstoul(fields[2].c_str(), nullptr, 10));
						}
						options.uMouseCursorMilliseconds = uStart + 100u;
						AddInputStep(options, 1u, static_cast<uint32_t>(nX), static_cast<uint32_t>(nY), uStart);
					}
				}
				else if ((pValue = takeValue(L"--resize")) != nullptr)
				{
					// WIDTHxHEIGHT[:START_MS]
					std::wstring sizeText(pValue);
					const size_t nStartIndex = sizeText.find(L':');
					const std::wstring sizePart = (nStartIndex == std::wstring::npos) ? sizeText : sizeText.substr(0, nStartIndex);
					const size_t nSeparator = sizePart.find_first_of(L"xX");
					if (nSeparator != std::wstring::npos)
					{
						const uint32_t uWidth = static_cast<uint32_t>(wcstoul(sizePart.substr(0, nSeparator).c_str(), nullptr, 10));
						const uint32_t uHeight = static_cast<uint32_t>(wcstoul(sizePart.substr(nSeparator + 1).c_str(), nullptr, 10));
						uint32_t uStart = options.uResizeCursorMilliseconds;
						if (nStartIndex != std::wstring::npos)
						{
							uStart = static_cast<uint32_t>(wcstoul(sizeText.substr(nStartIndex + 1).c_str(), nullptr, 10));
						}
						options.uResizeCursorMilliseconds = uStart + 500u;
						AddInputStep(options, 2u, uWidth, uHeight, uStart);
					}
				}
				else if ((pValue = takeValue(L"--capture")) != nullptr)
				{
					// FRAME:PATH
					std::wstring captureText(pValue);
					const size_t nSeparator = captureText.find(L':');
					if (nSeparator != std::wstring::npos)
					{
						options.captureFrames.push_back(static_cast<uint32_t>(wcstoul(captureText.substr(0, nSeparator).c_str(), nullptr, 10)));
						options.capturePaths.push_back(WideToUtf8(captureText.substr(nSeparator + 1)));
					}
				}
			}
		}

		using CreateFn = EngineHostHandle (*)(const EngineHostConfig*);
		using LoadAssemblyFn = bool (*)(EngineHostHandle, const char*);
		using InitializeFn = bool (*)(EngineHostHandle);
		using TickFn = bool (*)(EngineHostHandle);
		using ShutdownFn = void (*)(EngineHostHandle);
		using DestroyFn = void (*)(EngineHostHandle);

		struct EngineHostApi
		{
			HMODULE hLibrary = nullptr;
			CreateFn Create = nullptr;
			LoadAssemblyFn LoadAssembly = nullptr;
			InitializeFn Initialize = nullptr;
			TickFn Tick = nullptr;
			ShutdownFn Shutdown = nullptr;
			DestroyFn Destroy = nullptr;

			bool IsComplete() const
			{
				return hLibrary != nullptr && Create != nullptr && LoadAssembly != nullptr &&
					Initialize != nullptr && Tick != nullptr && Shutdown != nullptr && Destroy != nullptr;
			}
		};

		bool LoadEngineHost(const std::wstring& executableDirectory, EngineHostApi& outApi)
		{
			const std::wstring sLibraryPath = JoinPath(executableDirectory, L"EngineHost.dll");
			HMODULE hLibrary = ::LoadLibraryW(sLibraryPath.c_str());
			if (hLibrary == nullptr)
			{
				// A deployment can keep EngineHost.dll on the search path.
				hLibrary = ::LoadLibraryW(L"EngineHost.dll");
			}
			if (hLibrary == nullptr)
			{
				fwprintf(stderr, L"Launch: EngineHost.dll could not be loaded from '%ls' (error %lu).\n",
					sLibraryPath.c_str(), ::GetLastError());
				return false;
			}

			outApi.hLibrary = hLibrary;
			outApi.Create = reinterpret_cast<CreateFn>(::GetProcAddress(hLibrary, "EngineHost_Create"));
			outApi.LoadAssembly = reinterpret_cast<LoadAssemblyFn>(::GetProcAddress(hLibrary, "EngineHost_LoadAssembly"));
			outApi.Initialize = reinterpret_cast<InitializeFn>(::GetProcAddress(hLibrary, "EngineHost_Initialize"));
			outApi.Tick = reinterpret_cast<TickFn>(::GetProcAddress(hLibrary, "EngineHost_Tick"));
			outApi.Shutdown = reinterpret_cast<ShutdownFn>(::GetProcAddress(hLibrary, "EngineHost_Shutdown"));
			outApi.Destroy = reinterpret_cast<DestroyFn>(::GetProcAddress(hLibrary, "EngineHost_Destroy"));
			if (!outApi.IsComplete())
			{
				fwprintf(stderr, L"Launch: EngineHost.dll does not export the complete EngineHost_* C ABI.\n");
				::FreeLibrary(hLibrary);
				outApi = EngineHostApi();
				return false;
			}
			return true;
		}
	}

	int RunLaunchHost(int nArgumentCount, wchar_t** pArguments, const char* pManifestFileName)
	{
		::SetUnhandledExceptionFilter(&LaunchCrashHandler);
		const std::wstring sExecutableDirectory = GetExecutableDirectory();
		if (sExecutableDirectory.empty())
		{
			fwprintf(stderr, L"Launch: the executable directory could not be determined.\n");
			return 1;
		}

		// The run directory is the process's working directory. Relative content
		// paths (Config\..., Assets\..., Shaders\...) are authored relative to
		// the executable - the same rule the engine's VspPaths applies - so a
		// launcher that started us from anywhere still sees the same content.
		::SetCurrentDirectoryW(sExecutableDirectory.c_str());

		// 1. Read the manifest. The shell does not know any assembly name: the
		//    file defines the list and its order.
		std::wstring sManifestPath = JoinPath(sExecutableDirectory, Utf8ToWide(pManifestFileName));
		std::string sManifestText;
		if (!ReadTextFile(sManifestPath, sManifestText))
		{
			fwprintf(stderr, L"Launch: the manifest '%ls' could not be read.\n", sManifestPath.c_str());
			return 1;
		}

		std::vector<std::string> assemblies;
		if (!ParseManifest(sManifestText, assemblies))
		{
			fwprintf(stderr, L"Launch: the manifest '%ls' does not carry an \"assemblies\" array.\n", sManifestPath.c_str());
			return 1;
		}

		// 2. Load EngineHost.dll and resolve the C ABI.
		EngineHostApi api;
		if (!LoadEngineHost(sExecutableDirectory, api))
		{
			return 1;
		}

		// 3. Configuration. Everything the runtime can resolve itself is left
		//    empty; the shell only fills what it knows (the files next to it).
		LaunchOptions options;
		ParseCommandLine(nArgumentCount, pArguments, options);

		std::string sRuntimeConfig = options.sRuntimeConfig;
		if (sRuntimeConfig.empty())
		{
			const std::wstring candidate = JoinPath(sExecutableDirectory, L"Launch.runtimeconfig.json");
			if (FileExists(candidate))
			{
				sRuntimeConfig = WideToUtf8(candidate);
			}
		}

		std::string sDotNetRoot = options.sDotNetRoot;
		if (sDotNetRoot.empty())
		{
			const std::wstring candidates[] = {
				JoinPath(sExecutableDirectory, L"dotnet\\runtime\\10.0.10"),
				JoinPath(sExecutableDirectory, L"..\\..\\..\\Engine\\Binaries\\dotnet\\runtime\\10.0.10"),
				JoinPath(sExecutableDirectory, L"..\\..\\..\\..\\Engine\\Binaries\\dotnet\\runtime\\10.0.10"),
			};
			for (const std::wstring& candidate : candidates)
			{
				if (DirectoryExists(JoinPath(candidate, L"host")))
				{
					sDotNetRoot = WideToUtf8(candidate);
					break;
				}
			}
		}

		EngineHostConfig config = {};
		config.structSize = sizeof(EngineHostConfig);
		config.windowWidth = options.uWidth;
		config.windowHeight = options.uHeight;
		config.maxFrameCount = options.uMaxFrameCount;
		config.allowCursorLock = options.bAllowCursorLock ? 1u : 0u;
		config.showErrorDialog = options.bShowErrorDialog ? 1u : 0u;
		config.fixedDeltaSeconds = options.fFixedDeltaSeconds;
		config.windowTitleUtf8 = options.sTitle.empty() ? nullptr : options.sTitle.c_str();
		config.runtimeConfigPathUtf8 = sRuntimeConfig.empty() ? nullptr : sRuntimeConfig.c_str();
		config.dotNetRootPathUtf8 = sDotNetRoot.empty() ? nullptr : sDotNetRoot.c_str();
		config.pathConfigurationPathUtf8 = options.sPaths.empty() ? nullptr : options.sPaths.c_str();

		// The automation schedule. The arrays live in this stack frame for the
		// whole Create call, which copies them into the engine instance.
		std::vector<EngineHostFrameCapture> captures;
		captures.reserve(options.captureFrames.size());
		for (size_t index = 0; index < options.captureFrames.size(); ++index)
		{
			EngineHostFrameCapture capture = {};
			capture.frameIndex = options.captureFrames[index];
			capture.filePathUtf8 = options.capturePaths[index].c_str();
			captures.push_back(capture);
		}
		config.inputSteps = options.inputSteps.empty() ? nullptr : options.inputSteps.data();
		config.inputStepCount = static_cast<uint32_t>(options.inputSteps.size());
		config.frameCaptures = captures.empty() ? nullptr : captures.data();
		config.frameCaptureCount = static_cast<uint32_t>(captures.size());

		// 4. Create -> LoadAssembly (manifest order) -> Initialize -> Tick loop
		//    -> Shutdown -> Destroy. This is the whole application lifecycle; the
		//    shell owns the loop and EngineHost is a pure runtime library.
		EngineHostHandle host = api.Create(&config);
		if (host == nullptr)
		{
			fwprintf(stderr, L"Launch: EngineHost_Create failed.\n");
			::FreeLibrary(api.hLibrary);
			return 1;
		}

		int nExitCode = 0;
		for (const std::string& assemblyName : assemblies)
		{
			const std::wstring sAssemblyWide = Utf8ToWide(assemblyName);
			const std::wstring sAssemblyPath = IsAbsolutePath(assemblyName)
				? sAssemblyWide
				: JoinPath(sExecutableDirectory, sAssemblyWide);
			const std::string sAssemblyUtf8 = WideToUtf8(sAssemblyPath);
			if (!api.LoadAssembly(host, sAssemblyUtf8.c_str()))
			{
				fwprintf(stderr, L"Launch: the assembly '%ls' could not be loaded.\n", sAssemblyPath.c_str());
				nExitCode = 1;
				break;
			}
		}

		if (nExitCode == 0 && !api.Initialize(host))
		{
			fwprintf(stderr, L"Launch: EngineHost_Initialize failed.\n");
			nExitCode = 1;
		}

		if (nExitCode == 0)
		{
			while (api.Tick(host))
			{
			}
		}

		api.Shutdown(host);
		api.Destroy(host);
		::FreeLibrary(api.hLibrary);
		return nExitCode;
	}
}