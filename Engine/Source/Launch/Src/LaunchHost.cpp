#include "Launch/LaunchHost.h"

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

// The C ABI of the one dynamic library. Including the header is allowed here
// (it is POD + C only) and gives the shell the exact signatures it resolves.
#include "Engine.Native/EngineHost.h"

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
		// The manifest is a YAML document of the engine's configuration subset
		// (docs/Yaml-Configuration.md), and the one member this shell reads is the
		// ORDERED list of assemblies:
		//
		//     assemblies:
		//       - Engine.Managed.dll
		//       - GameAssembly.dll
		//
		// The shell links no engine module, so it walks the lines itself rather than
		// pulling Core/Yaml into the loader: 2-space block style, "- item" entries,
		// '#' comments, plain or quoted scalars, an optional "---" marker. It
		// deliberately does not interpret the names - EngineHost and the managed
		// layer decide what an assembly means - and a line that does not fit is
		// reported with its LINE NUMBER.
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

		// A quoted manifest value is decoded, a plain one is kept as written.
		bool ReadManifestScalar(const std::string& text, std::string& outValue)
		{
			outValue.clear();
			if (text.empty())
			{
				return false;
			}
		
			if (text[0] == '"' || text[0] == '\'')
			{
				const char quote = text[0];
				if (text.size() < 2 || text.back() != quote)
				{
					return false;
				}
		
				for (size_t index = 1; index + 1 < text.size(); ++index)
				{
					const char character = text[index];
					if (quote == '"' && character == '\\' && index + 2 < text.size())
					{
						const char escaped = text[++index];
						if (escaped == 'n') { outValue.push_back('\n'); }
						else if (escaped == 't') { outValue.push_back('\t'); }
						else { outValue.push_back(escaped); }
						continue;
					}
					if (quote == '\'' && character == '\'' && index + 2 < text.size() && text[index + 1] == '\'')
					{
						outValue.push_back('\'');
						++index;
						continue;
					}
					outValue.push_back(character);
				}
				return true;
			}
		
			outValue = text;
			return true;
		}
		
		// Reads the "assemblies:" sequence out of the manifest. Every failure names the
		// line number, because that is what the person editing the file needs.
		bool ParseManifest(const std::string& text, std::vector<std::string>& outAssemblies, std::string& outError)
		{
			outError.clear();
		
			size_t lineStart = 0;
			uint32_t lineNumber = 0;
			bool bInAssemblies = false;
			bool bSawAssemblies = false;
			bool bSawContent = false;
		
			while (lineStart <= text.size())
			{
				++lineNumber;
				size_t lineEnd = text.find('\n', lineStart);
				const bool bLastLine = (lineEnd == std::string::npos);
				if (bLastLine) { lineEnd = text.size(); }
		
				std::string line = text.substr(lineStart, lineEnd - lineStart);
				lineStart = bLastLine ? (text.size() + 1) : (lineEnd + 1);
		
				// A UTF-8 BOM is the editor's stamp, not content.
				if (lineNumber == 1 && line.size() >= 3 &&
					static_cast<unsigned char>(line[0]) == 0xEF &&
					static_cast<unsigned char>(line[1]) == 0xBB &&
					static_cast<unsigned char>(line[2]) == 0xBF)
				{
					line.erase(0, 3);
				}
		
				// Comments: '#' at the start of the line or after whitespace, outside quotes.
				bool bInDoubleQuote = false;
				bool bInSingleQuote = false;
				size_t commentStart = std::string::npos;
				for (size_t index = 0; index < line.size(); ++index)
				{
					const char character = line[index];
					if (bInDoubleQuote)
					{
						if (character == '\\') { ++index; continue; }
						if (character == '"') { bInDoubleQuote = false; }
						continue;
					}
					if (bInSingleQuote)
					{
						if (character == '\'') { bInSingleQuote = false; }
						continue;
					}
					if (character == '"') { bInDoubleQuote = true; }
					else if (character == '\'') { bInSingleQuote = true; }
					else if (character == '#' && (index == 0 || line[index - 1] == ' '))
					{
						commentStart = index;
						break;
					}
				}
				if (commentStart != std::string::npos)
				{
					line.erase(commentStart);
				}
		
				// Trim both ends; a trailing CR belongs to the line ending, not the text.
				size_t contentBegin = 0;
				size_t contentEnd = line.size();
				while (contentBegin < contentEnd && (line[contentBegin] == ' ' || line[contentBegin] == '\t')) { ++contentBegin; }
				while (contentEnd > contentBegin &&
					(line[contentEnd - 1] == ' ' || line[contentEnd - 1] == '\t' || line[contentEnd - 1] == '\r'))
				{
					--contentEnd;
				}
				const std::string content = line.substr(contentBegin, contentEnd - contentBegin);
				if (content.empty())
				{
					continue;
				}
		
				if (content == "---")
				{
					if (bSawContent)
					{
						outError = "line " + std::to_string(lineNumber) + ": multi-document files are not part of the format";
						return false;
					}
					continue;
				}
				bSawContent = true;
		
				if (bInAssemblies)
				{
					if (content.size() >= 2 && content[0] == '-' && content[1] == ' ')
					{
						std::string value;
						if (!ReadManifestScalar(content.substr(2), value) || value.empty())
						{
							outError = "line " + std::to_string(lineNumber) + ": an assembly name is not a valid scalar";
							return false;
						}
						outAssemblies.push_back(value);
						continue;
					}
					bInAssemblies = false;
				}
		
				if (content == "assemblies:")
				{
					bInAssemblies = true;
					bSawAssemblies = true;
					continue;
				}
		
				// Any other member of the manifest is not this shell's business, but it must
				// not silently swallow the list: the scan simply continues.
			}
		
			if (!bSawAssemblies)
			{
				outError = "the document has no 'assemblies:' sequence";
				return false;
			}
			return true;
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
			std::string sLogDirectory;

			// DIAGNOSTIC: take the engine's real fatal-error path right after
			// initialization, so the ordered teardown of the fatal path can be
			// tested end to end (the process exits with code 1).
			bool bFatalExit = false;

			// Automation schedule (acceptance runs). The steps are POD and the
			// host hands the array to EngineHost_Create, which copies it.
			std::vector<EngineHostInputStep> inputSteps;
			std::vector<uint32_t> captureFrames;
			std::vector<std::string> capturePaths;
		};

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
				if (wcscmp(pArgument, L"--fatal-exit") == 0)
				{
					options.bFatalExit = true;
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
				else if ((pValue = takeValue(L"--log-directory")) != nullptr)
				{
					// The host's optional log-directory override. Empty keeps the
					// configured Resource/VspPaths.yaml log directory; a value here
					// wins for THIS run.
					options.sLogDirectory = WideToUtf8(pValue);
				}
				else if ((pValue = takeValue(L"--key")) != nullptr)
				{
					// VK:HOLD_MS[:START_MS]
					std::vector<std::wstring> fields = SplitFields(pValue);
					if (fields.size() >= 2)
					{
						const uint32_t uVirtualKey = static_cast<uint32_t>(wcstoul(fields[0].c_str(), nullptr, 0));
						const uint32_t uHold = static_cast<uint32_t>(wcstoul(fields[1].c_str(), nullptr, 10));
						uint32_t uStart = UINT32_MAX;
						if (fields.size() >= 3)
						{
							uStart = static_cast<uint32_t>(wcstoul(fields[2].c_str(), nullptr, 10));
						}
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
						uint32_t uStart = UINT32_MAX;
						if (fields.size() >= 3)
						{
							uStart = static_cast<uint32_t>(wcstoul(fields[2].c_str(), nullptr, 10));
						}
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
						uint32_t uStart = UINT32_MAX;
						if (nStartIndex != std::wstring::npos)
						{
							uStart = static_cast<uint32_t>(wcstoul(sizeText.substr(nStartIndex + 1).c_str(), nullptr, 10));
						}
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
		using RequestExitFn = bool (*)(EngineHostHandle, EngineHostExitReason);
		using SimulateFatalErrorFn = void (*)(EngineHostHandle, const char*);
		using ShutdownFn = void (*)(EngineHostHandle);
		using DestroyFn = void (*)(EngineHostHandle);

		struct EngineHostApi
		{
			HMODULE hLibrary = nullptr;
			CreateFn Create = nullptr;
			LoadAssemblyFn LoadAssembly = nullptr;
			InitializeFn Initialize = nullptr;
			TickFn Tick = nullptr;
			RequestExitFn RequestExit = nullptr;
			SimulateFatalErrorFn SimulateFatalError = nullptr;
			ShutdownFn Shutdown = nullptr;
			DestroyFn Destroy = nullptr;

			bool IsComplete() const
			{
				return hLibrary != nullptr && Create != nullptr && LoadAssembly != nullptr &&
					Initialize != nullptr && Tick != nullptr && RequestExit != nullptr &&
					SimulateFatalError != nullptr && Shutdown != nullptr && Destroy != nullptr;
			}
		};

		bool LoadEngineHost(const std::wstring& executableDirectory, EngineHostApi& outApi)
		{
			const std::wstring sLibraryPath = JoinPath(executableDirectory, L"Engine.Native.dll");
			HMODULE hLibrary = ::LoadLibraryW(sLibraryPath.c_str());
			if (hLibrary == nullptr)
			{
				// A deployment can keep Engine.Native.dll on the search path.
				hLibrary = ::LoadLibraryW(L"Engine.Native.dll");
			}
			if (hLibrary == nullptr)
			{
				fwprintf(stderr, L"Launch: Engine.Native.dll could not be loaded from '%ls' (error %lu).\n",
					sLibraryPath.c_str(), ::GetLastError());
				return false;
			}

			outApi.hLibrary = hLibrary;
			outApi.Create = reinterpret_cast<CreateFn>(::GetProcAddress(hLibrary, "EngineHost_Create"));
			outApi.LoadAssembly = reinterpret_cast<LoadAssemblyFn>(::GetProcAddress(hLibrary, "EngineHost_LoadAssembly"));
			outApi.Initialize = reinterpret_cast<InitializeFn>(::GetProcAddress(hLibrary, "EngineHost_Initialize"));
			outApi.Tick = reinterpret_cast<TickFn>(::GetProcAddress(hLibrary, "EngineHost_Tick"));
			outApi.RequestExit = reinterpret_cast<RequestExitFn>(::GetProcAddress(hLibrary, "EngineHost_RequestExit"));
			outApi.SimulateFatalError = reinterpret_cast<SimulateFatalErrorFn>(::GetProcAddress(hLibrary, "EngineHost_SimulateFatalError"));
			outApi.Shutdown = reinterpret_cast<ShutdownFn>(::GetProcAddress(hLibrary, "EngineHost_Shutdown"));
			outApi.Destroy = reinterpret_cast<DestroyFn>(::GetProcAddress(hLibrary, "EngineHost_Destroy"));
			if (!outApi.IsComplete())
			{
				fwprintf(stderr, L"Launch: Engine.Native.dll does not export the complete EngineHost_* C ABI.\n");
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
		std::string sManifestError;
		if (!ParseManifest(sManifestText, assemblies, sManifestError))
		{
			fwprintf(stderr, L"Launch: the manifest '%ls' could not be read: %hs\n",
				sManifestPath.c_str(), sManifestError.c_str());
			return 1;
		}

		// 2. Load Engine.Native.dll and resolve the C ABI.
		EngineHostApi api;
		if (!LoadEngineHost(sExecutableDirectory, api))
		{
			return 1;
		}

		// 3. Configuration. Everything the runtime can resolve itself is left
		//    empty; the shell only fills what it knows (the files next to it).
		LaunchOptions options;
		ParseCommandLine(nArgumentCount, pArguments, options);

		// The .NET root and the runtimeconfig are PATH CONFIGURATION: the
		// engine resolves them from Resource/VspPaths.yaml (dotNetRootCandidates,
		// runtimeConfigFileName). Launch only forwards an explicit command-line
		// override; it has no built-in file name of its own.
		const std::string& sRuntimeConfig = options.sRuntimeConfig;
		const std::string& sDotNetRoot = options.sDotNetRoot;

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
		// The log directory override is the ONLY way this shell sets
		// logDirectoryUtf8; empty means "the engine resolves it from VspPaths.yaml",
		// which is the ordinary run.
		config.logDirectoryUtf8 = options.sLogDirectory.empty() ? nullptr : options.sLogDirectory.c_str();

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

		if (nExitCode == 0 && options.bFatalExit)
		{
			fwprintf(stderr, L"Launch: --fatal-exit - taking the engine's fatal path to test the ordered teardown.\n");
			fflush(stderr);

			// Never returns: reports the reason, runs the ordered teardown and
			// exits the process with code 1. This is the M-12 fatal-path test hook.
			api.SimulateFatalError(host, "simulated fatal error from the launch command line");
		}

		if (nExitCode == 0)
		{
			// EngineHost_Tick runs the ordered teardown on the frame that ends the
			// run, so the first false answer already means "torn down"; the loop
			// does not need to inspect why.
			while (api.Tick(host))
			{
			}
		}

		// THE SHUTDOWN TAIL RUNS ON EVERY PATH, EXACTLY ONCE: an initialize
		// failure or a Tick that answered false must not skip teardown. Shutdown
		// is idempotent (Tick ran it when the run ended normally) and Destroy
		// releases the host object; neither call is conditional.
		api.Shutdown(host);
		api.Destroy(host);
		::FreeLibrary(api.hLibrary);
		return nExitCode;
	}
}