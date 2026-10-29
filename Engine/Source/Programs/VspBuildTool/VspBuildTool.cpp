// -------------------------------------------------------------------------
// VspBuildTool
// -------------------------------------------------------------------------
// Lightweight build system / stager for the engine.
//
//   - (optional) invokes the build of the run's projects,
//   - copies the runtime executables (EngineHost.dll = the native runtime,
//     Engine.Managed + Engine.Managed.UI + Engine.Managed.Profiler + Editor +
//     GameAssembly = the managed assemblies, Launch_Game/Launch_Editor = the
//     hosts) together with the necessary companion files into the run directory,
//   - ensures the C# runtime is reachable from the run directory through
//     the same relative layout the engine resolves ("..\..\..\Binaries\dotnet").
//
// The staged run directory is FLAT: everything the host needs at runtime sits in
// one configuration directory, Engine\Binaries\<Configuration>, next to the
// Launch executables.
//
// Windows-only file operations are kept behind #if VSP_PLATFORM_WINDOWS,
// mirroring the engine's Common encapsulation pattern.
//
// Requirements honored here: C++20, MSVC, no exceptions, PascalCase
// function names, Hungarian field notation.
// -------------------------------------------------------------------------

#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <string>
#include <vector>

#if VSP_PLATFORM_WINDOWS
	#define WIN32_LEAN_AND_MEAN
	#include <Windows.h>
#endif

#include "BuildToolPathConfiguration.h"

using int8   = int8_t;
using int32  = int32_t;
using int64  = int64_t;
using uint8  = uint8_t;
using uint32 = uint32_t;
using uint64 = uint64_t;

// -------------------------------------------------------------------------
// Constants
// -------------------------------------------------------------------------

static constexpr uint32 k_nMaxPathLength = 1024;
static constexpr uint32 k_nMaxCommandLineLength = 8192;
static constexpr wchar_t k_cPathSeparator = L'\\';

// WHERE this tool looks comes from the path configuration (VspPaths.json), not
// from literals: the solution name, the C# runtime source, vswhere and MSBuild
// and the staging lists are all members of it (see
// BuildToolPathConfiguration.h). The constants below are the two names the tool
// needs before it can READ that file.
static constexpr const wchar_t* k_sPathConfigurationFileName = L"VspPaths.json";
static constexpr const wchar_t* k_sRepositoryConfigDirectory = L"Config";

// -------------------------------------------------------------------------
// Options
// -------------------------------------------------------------------------

struct BuildToolOptions
{
	wchar_t sRootPath[k_nMaxPathLength] = {};        // Repository root (the path configuration lives here).
	wchar_t sOutputDirectory[k_nMaxPathLength] = {}; // Run directory to stage into.
	wchar_t sConfiguration[32] = L"Debug";
	wchar_t sPlatform[32] = L"x64";
	wchar_t sMSBuildPath[k_nMaxPathLength] = {};     // Explicit MSBuild.exe override.
	wchar_t sRuntimeSource[k_nMaxPathLength] = {};   // Explicit dotnet runtime source dir.
	wchar_t sShaderSourceDirectory[k_nMaxPathLength] = {}; // Explicit shader source directory.
	wchar_t sHlslccPath[k_nMaxPathLength] = {};      // Explicit HLSLCC.exe.
	std::wstring sPathConfigurationFile;             // Explicit VspPaths.json; empty = search for it.
	bool bShadersOnly = false;                       // Compile the shaders and exit.
	bool bBuildFirst = false;                        // Invoke MSBuild before staging.
	bool bCleanRunDirectory = false;                 // Delete the run directory first.
	bool bListOnly = false;                          // Print the plan without writing.
	bool bVerbose = false;
	bool bShowHelp = false;
};

enum class FileCopyResult : uint32
{
	Copied = 0,
	UpToDate = 1,
	Failed = 2,
};

// -------------------------------------------------------------------------
// Logging / utilities
// -------------------------------------------------------------------------

static void PrintLine(const wchar_t* pFormat, ...)
{
	va_list pArguments;
	va_start(pArguments, pFormat);
	vfwprintf(stdout, pFormat, pArguments);
	va_end(pArguments);
	fwprintf(stdout, L"\n");
}

static void PrintError(const wchar_t* pFormat, ...)
{
	va_list pArguments;
	va_start(pArguments, pFormat);
	fwprintf(stderr, L"[VspBuildTool] error: ");
	vfwprintf(stderr, pFormat, pArguments);
	va_end(pArguments);
	fwprintf(stderr, L"\n");
}

// Case-insensitive wide-string equality (option names).
static bool WideTextEqualsIgnoreCase(const wchar_t* pLeft, const wchar_t* pRight)
{
	return _wcsicmp(pLeft, pRight) == 0;
}

// Joins a directory and a name with one separator. Returns false when the
// result does not fit into the buffer.
static bool JoinPath(wchar_t* pOutPath, uint32 uCapacity, const wchar_t* pDirectory, const wchar_t* pName)
{
	if (pOutPath == nullptr || pDirectory == nullptr || pName == nullptr || uCapacity == 0)
	{
		return false;
	}

	const size_t nDirectoryLength = wcslen(pDirectory);
	const size_t nNameLength = wcslen(pName);

	// +2: one separator (if needed) + one null terminator.
	if (nDirectoryLength + nNameLength + 2 > uCapacity)
	{
		return false;
	}

	wcscpy_s(pOutPath, uCapacity, pDirectory);

	if (nDirectoryLength > 0)
	{
		const wchar_t cLastCharacter = pDirectory[nDirectoryLength - 1];
		if (cLastCharacter != k_cPathSeparator && cLastCharacter != L'/')
		{
			wcscat_s(pOutPath, uCapacity, L"\\");
		}
	}

	wcscat_s(pOutPath, uCapacity, pName);
	return true;
}

// Creates every missing directory on the path (one level at a time).
static bool EnsureDirectoryExists(const wchar_t* pDirectoryPath)
{
	if (pDirectoryPath == nullptr || pDirectoryPath[0] == L'\0')
	{
		return false;
	}

#if VSP_PLATFORM_WINDOWS
	wchar_t sCurrentPath[k_nMaxPathLength] = {};
	wcscpy_s(sCurrentPath, k_nMaxPathLength, pDirectoryPath);

	// Normalize forward slashes so the prefix logic below only handles one
	// separator kind.
	for (size_t nIndex = 0; sCurrentPath[nIndex] != L'\0'; ++nIndex)
	{
		if (sCurrentPath[nIndex] == L'/')
		{
			sCurrentPath[nIndex] = k_cPathSeparator;
		}
	}

	// Skip the drive root / UNC prefix ("C:\" or "\\server\share\").
	size_t nStartIndex = 0;
	if (sCurrentPath[0] != L'\0' && sCurrentPath[1] == L':')
	{
		nStartIndex = 3;   // "C:\"
	}
	else if (sCurrentPath[0] == k_cPathSeparator && sCurrentPath[1] == k_cPathSeparator)
	{
		nStartIndex = 2;
	}

	for (size_t nIndex = nStartIndex; sCurrentPath[nIndex] != L'\0'; ++nIndex)
	{
		if (sCurrentPath[nIndex] != k_cPathSeparator)
		{
			continue;
		}

		sCurrentPath[nIndex] = L'\0';
		if (sCurrentPath[0] != L'\0')
		{
			::CreateDirectoryW(sCurrentPath, nullptr);
		}
		sCurrentPath[nIndex] = k_cPathSeparator;
	}

	if (sCurrentPath[0] != L'\0')
	{
		::CreateDirectoryW(sCurrentPath, nullptr);
	}

	const DWORD nAttributes = ::GetFileAttributesW(pDirectoryPath);
	return nAttributes != INVALID_FILE_ATTRIBUTES &&
		(nAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
#else
	return false;
#endif
}

// True when the file at the given path exists.
static bool FileExists(const wchar_t* pFilePath)
{
#if VSP_PLATFORM_WINDOWS
	const DWORD nAttributes = ::GetFileAttributesW(pFilePath);
	return nAttributes != INVALID_FILE_ATTRIBUTES &&
		(nAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
#else
	return false;
#endif
}

// True when the directory at the given path exists.
static bool DirectoryExists(const wchar_t* pDirectoryPath)
{
#if VSP_PLATFORM_WINDOWS
	const DWORD nAttributes = ::GetFileAttributesW(pDirectoryPath);
	return nAttributes != INVALID_FILE_ATTRIBUTES &&
		(nAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
#else
	return false;
#endif
}

// Copies one file when it is missing or newer than the destination.
static FileCopyResult CopyFileIfNewer(
	const wchar_t* pSourcePath,
	const wchar_t* pDestinationPath,
	bool bVerbose)
{
	if (!FileExists(pSourcePath))
	{
		PrintError(L"source file does not exist: %ls", pSourcePath);
		return FileCopyResult::Failed;
	}

#if VSP_PLATFORM_WINDOWS
	// Skip the copy when the destination is already identical.
	if (FileExists(pDestinationPath))
	{
		WIN32_FILE_ATTRIBUTE_DATA sourceData = {};
		WIN32_FILE_ATTRIBUTE_DATA destinationData = {};
		if (::GetFileAttributesExW(pSourcePath, GetFileExInfoStandard, &sourceData) != 0 &&
			::GetFileAttributesExW(pDestinationPath, GetFileExInfoStandard, &destinationData) != 0 &&
			sourceData.nFileSizeHigh == destinationData.nFileSizeHigh &&
			sourceData.nFileSizeLow == destinationData.nFileSizeLow &&
			sourceData.ftLastWriteTime.dwHighDateTime == destinationData.ftLastWriteTime.dwHighDateTime &&
			sourceData.ftLastWriteTime.dwLowDateTime == destinationData.ftLastWriteTime.dwLowDateTime)
		{
			if (bVerbose)
			{
				PrintLine(L"  up to date: %ls", pDestinationPath);
			}
			return FileCopyResult::UpToDate;
		}
	}

	if (!::CopyFileW(pSourcePath, pDestinationPath, FALSE))
	{
		PrintError(L"failed to copy '%ls' -> '%ls' (Win32 error %d).",
			pSourcePath, pDestinationPath, static_cast<int32>(::GetLastError()));
		return FileCopyResult::Failed;
	}
#endif

	if (bVerbose)
	{
		PrintLine(L"  copied: %ls", pDestinationPath);
	}
	return FileCopyResult::Copied;
}

// Recursively copies a whole directory tree; returns the copied file count.
static uint32 CopyDirectoryTree(
	const wchar_t* pSourceDirectory,
	const wchar_t* pDestinationDirectory,
	bool bVerbose,
	bool& outAllSucceeded)
{
	uint32 uCopiedCount = 0;

#if VSP_PLATFORM_WINDOWS
	wchar_t sSearchPattern[k_nMaxPathLength] = {};
	if (!JoinPath(sSearchPattern, k_nMaxPathLength, pSourceDirectory, L"*"))
	{
		outAllSucceeded = false;
		return 0;
	}

	WIN32_FIND_DATAW findData = {};
	const HANDLE hFindHandle = ::FindFirstFileW(sSearchPattern, &findData);
	if (hFindHandle == INVALID_HANDLE_VALUE)
	{
		PrintError(L"FindFirstFileW failed for '%ls' (Win32 error %d).",
			sSearchPattern, static_cast<int32>(::GetLastError()));
		outAllSucceeded = false;
		return 0;
	}

	do
	{
		if (wcscmp(findData.cFileName, L".") == 0 || wcscmp(findData.cFileName, L"..") == 0)
		{
			continue;
		}

		wchar_t sSourceChild[k_nMaxPathLength] = {};
		wchar_t sDestinationChild[k_nMaxPathLength] = {};
		if (!JoinPath(sSourceChild, k_nMaxPathLength, pSourceDirectory, findData.cFileName) ||
			!JoinPath(sDestinationChild, k_nMaxPathLength, pDestinationDirectory, findData.cFileName))
		{
			outAllSucceeded = false;
			continue;
		}

		if ((findData.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
		{
			uCopiedCount += CopyDirectoryTree(
				sSourceChild, sDestinationChild, bVerbose, outAllSucceeded);
		}
		else
		{
			if (!EnsureDirectoryExists(pDestinationDirectory))
			{
				PrintError(L"failed to create directory '%ls'.", pDestinationDirectory);
				outAllSucceeded = false;
				continue;
			}

			const FileCopyResult eResult = CopyFileIfNewer(sSourceChild, sDestinationChild, bVerbose);
			if (eResult == FileCopyResult::Failed)
			{
				outAllSucceeded = false;
			}
			else if (eResult == FileCopyResult::Copied)
			{
				++uCopiedCount;
			}
		}
	} while (::FindNextFileW(hFindHandle, &findData) != 0);

	::FindClose(hFindHandle);
#else
	outAllSucceeded = false;
#endif

	return uCopiedCount;
}

// Recursively deletes a directory tree.
static void RemoveDirectoryTree(const wchar_t* pDirectoryPath)
{
#if VSP_PLATFORM_WINDOWS
	if (!DirectoryExists(pDirectoryPath))
	{
		return;
	}

	wchar_t sSearchPattern[k_nMaxPathLength] = {};
	if (!JoinPath(sSearchPattern, k_nMaxPathLength, pDirectoryPath, L"*"))
	{
		return;
	}

	WIN32_FIND_DATAW findData = {};
	const HANDLE hFindHandle = ::FindFirstFileW(sSearchPattern, &findData);
	if (hFindHandle != INVALID_HANDLE_VALUE)
	{
		do
		{
			if (wcscmp(findData.cFileName, L".") == 0 || wcscmp(findData.cFileName, L"..") == 0)
			{
				continue;
			}

			wchar_t sChildPath[k_nMaxPathLength] = {};
			if (!JoinPath(sChildPath, k_nMaxPathLength, pDirectoryPath, findData.cFileName))
			{
				continue;
			}

			if ((findData.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
			{
				RemoveDirectoryTree(sChildPath);
			}
			else
			{
				::SetFileAttributesW(sChildPath, FILE_ATTRIBUTE_NORMAL);
				::DeleteFileW(sChildPath);
			}
		} while (::FindNextFileW(hFindHandle, &findData) != 0);

		::FindClose(hFindHandle);
	}

	::RemoveDirectoryW(pDirectoryPath);
#endif
}

// Resolves a full path from a possibly relative one (relative to the CWD).
static void ResolveFullPath(wchar_t* pOutPath, uint32 uCapacity, const wchar_t* pInputPath)
{
#if VSP_PLATFORM_WINDOWS
	::GetFullPathNameW(pInputPath, uCapacity, pOutPath, nullptr);
#else
	if (pOutPath != nullptr && pInputPath != nullptr)
	{
		wcscpy_s(pOutPath, uCapacity, pInputPath);
	}
#endif
}

// The directory this tool runs from, which is where its companions sit - the
// HLSL cross compiler above all. False when it cannot be resolved.
static bool GetToolDirectory(wchar_t* pOutPath, uint32 uCapacity)
{
	if (pOutPath == nullptr || uCapacity == 0)
	{
		return false;
	}

#if VSP_PLATFORM_WINDOWS
	wchar_t sExecutablePath[k_nMaxPathLength] = {};
	if (::GetModuleFileNameW(nullptr, sExecutablePath, k_nMaxPathLength) == 0)
	{
		return false;
	}

	wchar_t sResolvedPath[k_nMaxPathLength] = {};
	ResolveFullPath(sResolvedPath, k_nMaxPathLength, sExecutablePath);

	// Strip the file name: everything after the last separator is the tool.
	const size_t nPathLength = wcslen(sResolvedPath);
	for (size_t nIndex = nPathLength; nIndex > 0; --nIndex)
	{
		if (sResolvedPath[nIndex - 1] == k_cPathSeparator || sResolvedPath[nIndex - 1] == L'/')
		{
			sResolvedPath[nIndex - 1] = L'\0';
			break;
		}
	}

	return wcscpy_s(pOutPath, uCapacity, sResolvedPath) == 0;
#else
	return false;
#endif
}

// -------------------------------------------------------------------------
// Staging plan
// -------------------------------------------------------------------------

// One file the stager copies into the run directory.
struct StageFileEntry
{
	const wchar_t* pFileName;
	const wchar_t* pAlternateSourcePath;   // Used when the bin dir does not hold the file.
};

// Every file a host needs next to the Launch executables. The list is FLAT -
// Engine\Binaries\<Configuration> is the one run directory - and it names the
// managed modules the manifests load: the engine and its UI wrapper, the
// optional profiler plugin, the editor and the game. There are no .deps.json
// files any more: the managed projects are staged without one and the host
// supplies the runtimeconfig.
static const StageFileEntry k_sStageFiles[] =
{
	{ L"Launch_Game.exe",         nullptr },
	{ L"Launch_Game.pdb",         nullptr },
	{ L"Launch_Editor.exe",       nullptr },
	{ L"Launch_Editor.pdb",       nullptr },
	{ L"Launch.runtimeconfig.json", L"Engine\\Source\\Runtime\\Launch\\Config\\Launch.runtimeconfig.json" },
	{ L"game.manifest",           nullptr },
	{ L"editor.manifest",         nullptr },
	{ L"EngineHost.dll",          nullptr },
	{ L"EngineHost.pdb",          nullptr },
	{ L"Engine.Managed.dll",      nullptr },
	{ L"Engine.Managed.pdb",      nullptr },
	{ L"Engine.Managed.UI.dll",   nullptr },
	{ L"Engine.Managed.UI.pdb",   nullptr },
	{ L"Engine.Managed.Profiler.dll", nullptr },
	{ L"Engine.Managed.Profiler.pdb", nullptr },
	{ L"Editor.dll",              nullptr },
	{ L"Editor.pdb",              nullptr },
	{ L"GameAssembly.dll",        nullptr },
	{ L"GameAssembly.pdb",        nullptr },
	{ L"vulkan-1.dll",            nullptr },
	// The HLSL cross compiler travels with the run directory: the shader step
	// below runs it, and it doubles as the offline tool.
	{ L"HLSLCC.exe",              nullptr },
	{ L"HLSLCC.pdb",              nullptr },
	// The build tool itself travels too: an editor in a self-contained run
	// directory recompiles its project's shaders by running it again.
	{ L"VspBuildTool.exe",        nullptr },
};
static constexpr uint32 k_nStageFileCount =
	static_cast<uint32>(sizeof(k_sStageFiles) / sizeof(k_sStageFiles[0]));

// -------------------------------------------------------------------------
// MSBuild
// -------------------------------------------------------------------------

// Runs a process and captures its standard output into the given buffer.
// Returns the process exit code, or -1 when the process could not start.
static int32 RunProcessCapturingOutput(
	const wchar_t* pExecutablePath,
	const wchar_t* pCommandLine,
	const wchar_t* pWorkingDirectory,
	wchar_t* pOutText,
	uint32 uOutCapacity)
{
#if VSP_PLATFORM_WINDOWS
	if (pOutText != nullptr && uOutCapacity > 0)
	{
		pOutText[0] = L'\0';
	}

	// Capture the child's output through a plain FILE (named pipes are not
	// used, so this works in confined environments too).
	wchar_t sOutputFile[k_nMaxPathLength] = {};
	if (::GetTempPathW(k_nMaxPathLength, sOutputFile) == 0)
	{
		wcscpy_s(sOutputFile, k_nMaxPathLength, L".");
	}
	JoinPath(sOutputFile, k_nMaxPathLength, sOutputFile, L"vspbuildtool_output.txt");

	SECURITY_ATTRIBUTES securityAttributes = {};
	securityAttributes.nLength = sizeof(SECURITY_ATTRIBUTES);
	securityAttributes.bInheritHandle = TRUE;

	const HANDLE hOutputFile = ::CreateFileW(
		sOutputFile, GENERIC_WRITE, FILE_SHARE_READ, &securityAttributes,
		CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);

	wchar_t sMutableCommandLine[k_nMaxCommandLineLength] = {};
	wcscpy_s(sMutableCommandLine, k_nMaxCommandLineLength, pCommandLine);

	STARTUPINFOW startupInfo = {};
	startupInfo.cb = sizeof(STARTUPINFOW);
	startupInfo.hStdOutput = hOutputFile;
	startupInfo.hStdError = hOutputFile;
	startupInfo.dwFlags = STARTF_USESTDHANDLES;

	PROCESS_INFORMATION processInformation = {};
	const BOOL bCreated = ::CreateProcessW(
		pExecutablePath,
		sMutableCommandLine,
		nullptr,
		nullptr,
		TRUE,                 // Inherit the output handles.
		0,
		nullptr,
		pWorkingDirectory,
		&startupInfo,
		&processInformation);
	if (!bCreated)
	{
		PrintError(L"failed to start '%ls' (Win32 error %d).",
			pExecutablePath, static_cast<int32>(::GetLastError()));
		if (hOutputFile != INVALID_HANDLE_VALUE)
		{
			::CloseHandle(hOutputFile);
		}
		return -1;
	}

	::WaitForSingleObject(processInformation.hProcess, INFINITE);

	DWORD nExitCode = 0;
	::GetExitCodeProcess(processInformation.hProcess, &nExitCode);
	::CloseHandle(processInformation.hThread);
	::CloseHandle(processInformation.hProcess);
	if (hOutputFile != INVALID_HANDLE_VALUE)
	{
		::CloseHandle(hOutputFile);
	}

	// Read the captured output back. The child writes bytes in the ANSI
	// code page, so convert them to wide text instead of reinterpreting.
	if (pOutText != nullptr && uOutCapacity > 0)
	{
		pOutText[0] = L'\0';
		const HANDLE hReadFile = ::CreateFileW(
			sOutputFile, GENERIC_READ, FILE_SHARE_READ, nullptr,
			OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
		if (hReadFile != INVALID_HANDLE_VALUE)
		{
			const DWORD nByteCapacity = (uOutCapacity - 1) * sizeof(wchar_t);
			char* pAnsiBytes = static_cast<char*>(::LocalAlloc(LPTR, nByteCapacity));
			if (pAnsiBytes != nullptr)
			{
				DWORD nBytesRead = 0;
				if (::ReadFile(hReadFile, pAnsiBytes, nByteCapacity, &nBytesRead, nullptr) && nBytesRead > 0)
				{
					const int nConvertedLength = ::MultiByteToWideChar(
						CP_ACP, 0, pAnsiBytes, static_cast<int>(nBytesRead),
						pOutText, static_cast<int>(uOutCapacity - 1));
					pOutText[nConvertedLength >= 0 ? nConvertedLength : 0] = L'\0';
				}
				::LocalFree(pAnsiBytes);
			}
			::CloseHandle(hReadFile);
		}
	}

	::DeleteFileW(sOutputFile);
	return static_cast<int32>(nExitCode);
#else
	return -1;
#endif
}

// Locates MSBuild.exe: explicit option -> MSBUILD env -> vswhere -> known
// installation paths. Returns true and fills pOutPath on success.
static bool FindMSBuildExecutable(wchar_t* pOutPath, uint32 uCapacity, const BuildToolOptions& options)
{
	if (pOutPath == nullptr || uCapacity == 0)
	{
		return false;
	}

	// 1. Explicit override.
	if (options.sMSBuildPath[0] != L'\0')
	{
		wcscpy_s(pOutPath, uCapacity, options.sMSBuildPath);
		return FileExists(pOutPath);
	}

	// 2. MSBUILD environment variable (fall through when it does not exist).
#if VSP_PLATFORM_WINDOWS
	{
		wchar_t sEnvironmentPath[k_nMaxPathLength] = {};
		if (::GetEnvironmentVariableW(L"MSBUILD", sEnvironmentPath, k_nMaxPathLength) > 0 &&
			FileExists(sEnvironmentPath))
		{
			wcscpy_s(pOutPath, uCapacity, sEnvironmentPath);
			return true;
		}
	}
#endif

	// 3. vswhere (Visual Studio installer location service). WHERE it lives is
	//    configuration ("Program Files (x86)" + the configured relative path).
#if VSP_PLATFORM_WINDOWS
	{
		const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

		wchar_t sProgramFilesX86[k_nMaxPathLength] = {};
		if (::GetEnvironmentVariableW(L"ProgramFiles(x86)", sProgramFilesX86, k_nMaxPathLength) > 0)
		{
			wchar_t sVswherePath[k_nMaxPathLength] = {};
			if (JoinPath(sVswherePath, k_nMaxPathLength, sProgramFilesX86,
					paths.GetVswhereRelativePath().c_str()) &&
				FileExists(sVswherePath))
			{
				const wchar_t* kVswhereArguments =
					L"-latest -products * -requires Microsoft.Component.MSBuild -property installationPath";
				wchar_t sInstallationRoot[k_nMaxPathLength] = {};
				const int32 nExitCode = RunProcessCapturingOutput(
					sVswherePath, kVswhereArguments, nullptr, sInstallationRoot, k_nMaxPathLength);
				if (nExitCode == 0 && sInstallationRoot[0] != L'\0')
				{
					// Strip the trailing newline vswhere appends.
					size_t nLength = wcslen(sInstallationRoot);
					while (nLength > 0 &&
						(sInstallationRoot[nLength - 1] == L'\n' || sInstallationRoot[nLength - 1] == L'\r'))
					{
						sInstallationRoot[--nLength] = L'\0';
					}

					// The MSBuild location INSIDE an installation is configured too:
					// the tail of the first configured candidate.
					const std::vector<std::wstring>& msbuildRelativePaths = paths.GetMSBuildRelativePaths();
					if (!msbuildRelativePaths.empty())
					{
						// "…\18\Community\MSBuild\Current\Bin\MSBuild.exe" -> the four
						// components below the installation root.
						const std::wstring& sRelativePath = msbuildRelativePaths.front();
						const size_t nInstallationOffset = sRelativePath.find(L"MSBuild");
						const std::wstring sTail = (nInstallationOffset == std::wstring::npos)
							? std::wstring(L"MSBuild\\Current\\Bin\\MSBuild.exe")
							: sRelativePath.substr(nInstallationOffset);

						// Fall through to the known paths when the joined path does
						// not exist: a stale vswhere result must not hide a working
						// installation.
						if (JoinPath(pOutPath, uCapacity, sInstallationRoot, sTail.c_str()) &&
							FileExists(pOutPath))
						{
							return true;
						}
					}
				}
			}
		}
	}
#endif

	// 4. The installations the configuration names, under "Program Files".
#if VSP_PLATFORM_WINDOWS
	{
		const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

		wchar_t sProgramFiles[k_nMaxPathLength] = {};
		if (::GetEnvironmentVariableW(L"ProgramFiles", sProgramFiles, k_nMaxPathLength) > 0)
		{
			for (const std::wstring& sRelativePath : paths.GetMSBuildRelativePaths())
			{
				if (JoinPath(pOutPath, uCapacity, sProgramFiles, sRelativePath.c_str()) &&
					FileExists(pOutPath))
				{
					return true;
				}
			}
		}
	}
#endif

	return false;
}

// Invokes MSBuild on the solution. Returns true when the build succeeded.
static bool InvokeMSBuild(const wchar_t* pMSBuildPath, const BuildToolOptions& options)
{
	// Which solution is built is configuration (VspPaths.json), not a literal.
	const std::wstring& sSolutionFileName = BuildToolPathConfiguration::Get().GetSolutionFileName();

	wchar_t sCommandLine[k_nMaxCommandLineLength] = {};
	swprintf_s(sCommandLine, k_nMaxCommandLineLength,
		L"\"%ls\" %ls /restore /p:Configuration=%ls /p:Platform=%ls /v:m /nologo",
		pMSBuildPath,
		sSolutionFileName.c_str(),
		options.sConfiguration,
		options.sPlatform);

	PrintLine(L"Running: %ls", sCommandLine);

	wchar_t sBuildOutput[65536] = {};
	const int32 nExitCode = RunProcessCapturingOutput(
		pMSBuildPath, sCommandLine, options.sRootPath, sBuildOutput, 65536);
	if (sBuildOutput[0] != L'\0')
	{
		fwprintf(stdout, L"%ls", sBuildOutput);
	}

	if (nExitCode != 0)
	{
		PrintError(L"MSBuild failed with exit code %d.", nExitCode);
		return false;
	}
	return true;
}

// -------------------------------------------------------------------------
// Staging
// -------------------------------------------------------------------------

// Resolves the source path for one stage file: the binaries directory
// first, then the per-file alternate path, then the Vulkan SDK locations
// for the loader. Returns true when a source file was found.
static bool ResolveStageFileSource(
	const BuildToolOptions& options,
	const wchar_t* pBinariesDirectory,
	const StageFileEntry& entry,
	wchar_t* pOutSourcePath,
	uint32 uCapacity)
{
	if (pOutSourcePath == nullptr || uCapacity == 0)
	{
		return false;
	}

	JoinPath(pOutSourcePath, uCapacity, pBinariesDirectory, entry.pFileName);

	if (!FileExists(pOutSourcePath) && entry.pAlternateSourcePath != nullptr)
	{
		wchar_t sAlternatePath[k_nMaxPathLength] = {};
		swprintf_s(sAlternatePath, k_nMaxPathLength, L"%ls\\%ls",
			options.sRootPath, entry.pAlternateSourcePath);
		wcscpy_s(pOutSourcePath, uCapacity, sAlternatePath);
	}

	// The Vulkan loader is not built by the solution: pick it up from the
	// Vulkan SDK installation (same order as the Launch post-build step).
	if (!FileExists(pOutSourcePath) && wcscmp(entry.pFileName, L"vulkan-1.dll") == 0)
	{
		wchar_t sVulkanSdkRoot[k_nMaxPathLength] = {};
#if VSP_PLATFORM_WINDOWS
		::GetEnvironmentVariableW(L"VULKAN_SDK", sVulkanSdkRoot, k_nMaxPathLength);
#endif
		if (sVulkanSdkRoot[0] != L'\0')
		{
			JoinPath(pOutSourcePath, uCapacity, sVulkanSdkRoot, L"Bin\\vulkan-1.dll");
		}

		if (!FileExists(pOutSourcePath))
		{
			swprintf_s(pOutSourcePath, uCapacity,
				L"%ls\\Engine\\Source\\Thirdparty\\Vulkan\\Bin\\vulkan-1.dll",
				options.sRootPath);
		}
	}

	return FileExists(pOutSourcePath);
}

// Stages every runtime file into the run directory. Returns true when every
// required file was copied (missing optional files are warnings).
static bool StageRuntimeFiles(const BuildToolOptions& options)
{
	const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

	wchar_t sBinariesDirectory[k_nMaxPathLength] = {};
	swprintf_s(sBinariesDirectory, k_nMaxPathLength, L"%ls\\%ls_%ls",
		paths.GetBinariesRelativePath().c_str(), options.sConfiguration, options.sPlatform);

	// The files the tool always stages, plus the ones the CONFIGURATION adds
	// (the runtime configuration and the path configuration itself among them).
	std::vector<StageFileEntry> stageFiles;
	std::vector<std::wstring> configuredNames;   // Owns the names the entries point at.
	configuredNames.reserve(paths.GetStagedFiles().size());
	for (uint32 uIndex = 0; uIndex < k_nStageFileCount; ++uIndex)
	{
		stageFiles.push_back(k_sStageFiles[uIndex]);
	}
	for (const BuildToolPathConfiguration::StageEntry& entry : paths.GetStagedFiles())
	{
		configuredNames.push_back(entry.Name);
		stageFiles.push_back(StageFileEntry{ configuredNames.back().c_str(), entry.SourceRelativePath.c_str() });
	}

	uint32 uCopiedCount = 0;
	uint32 uUpToDateCount = 0;
	uint32 uFailedCount = 0;
	uint32 uSkippedOptionalCount = 0;

	PrintLine(L"Staging runtime files:");
	PrintLine(L"  run directory : %ls", options.sOutputDirectory);
	PrintLine(L"  source        : %ls", sBinariesDirectory);

	for (const StageFileEntry& entry : stageFiles)
	{
		wchar_t sSourcePath[k_nMaxPathLength] = {};
		const bool bHasSource = ResolveStageFileSource(
			options, sBinariesDirectory, entry, sSourcePath, k_nMaxPathLength);

		wchar_t sDestinationPath[k_nMaxPathLength] = {};
		JoinPath(sDestinationPath, k_nMaxPathLength, options.sOutputDirectory, entry.pFileName);

		if (!bHasSource)
		{
			// vulkan-1.dll is optional: the loader may find it through the
			// system search path when neither source location provides it.
			if (wcscmp(entry.pFileName, L"vulkan-1.dll") == 0)
			{
				PrintLine(L"  warning: %ls not found (looked in '%ls'); skipped.",
					entry.pFileName, sBinariesDirectory);
				++uSkippedOptionalCount;
				continue;
			}

			PrintError(L"source file missing for '%ls' (looked in '%ls').",
				entry.pFileName, sBinariesDirectory);
			++uFailedCount;
			continue;
		}

		if (!EnsureDirectoryExists(options.sOutputDirectory))
		{
			PrintError(L"failed to create the run directory '%ls'.", options.sOutputDirectory);
			return false;
		}

		const FileCopyResult eResult = CopyFileIfNewer(sSourcePath, sDestinationPath, options.bVerbose);
		if (eResult == FileCopyResult::Copied)
		{
			++uCopiedCount;
		}
		else if (eResult == FileCopyResult::UpToDate)
		{
			++uUpToDateCount;
		}
		else
		{
			++uFailedCount;
		}
	}

	PrintLine(L"staged: %d copied, %d up to date, %d skipped (optional), %d failed.",
		uCopiedCount, uUpToDateCount, uSkippedOptionalCount, uFailedCount);
	return uFailedCount == 0;
}

// Resolves the directory the engine will look the C# runtime up in and makes
// sure the runtime tree is present there (copying it when missing). Returns
// false on failure.
static bool EnsureDotNetRuntime(const BuildToolOptions& options, bool bListOnly)
{
	const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

	// WHERE the engine looks for the runtime is configured as a path relative to
	// the RUN DIRECTORY (the engine resolves it from the executable directory), so
	// that is what the stager resolves it against too. The default points three
	// levels above a run directory inside the build tree; for a self-contained run
	// directory the configuration names a location inside it instead.
	wchar_t sJoinedPath[k_nMaxPathLength] = {};
	if (!JoinPath(sJoinedPath, k_nMaxPathLength, options.sOutputDirectory,
		paths.GetRuntimeStagedRelativePath().c_str()))
	{
		PrintError(L"runtime path does not fit into the path buffer.");
		return false;
	}

	wchar_t sResolvedDirectory[k_nMaxPathLength] = {};
	ResolveFullPath(sResolvedDirectory, k_nMaxPathLength, sJoinedPath);

	// The runtime is considered present when its host/nethost.dll exists.
	wchar_t sHostDirectory[k_nMaxPathLength] = {};
	JoinPath(sHostDirectory, k_nMaxPathLength, sResolvedDirectory, L"host");
	wchar_t sMarkerPath[k_nMaxPathLength] = {};
	JoinPath(sMarkerPath, k_nMaxPathLength, sHostDirectory, L"nethost.dll");

	if (FileExists(sMarkerPath))
	{
		PrintLine(L"  C# runtime verified at %ls", sResolvedDirectory);
		return true;
	}

	// Resolve the runtime source: the configured candidates were resolved against
	// the repository root when the configuration was read, so they are absolute
	// here and the first one that exists wins.
	wchar_t sRuntimeSource[k_nMaxPathLength] = {};
	if (options.sRuntimeSource[0] != L'\0')
	{
		wcscpy_s(sRuntimeSource, k_nMaxPathLength, options.sRuntimeSource);
	}
	else
	{
		for (const std::wstring& sCandidatePath : paths.GetRuntimeSourceRelativePaths())
		{
			if (DirectoryExists(sCandidatePath.c_str()))
			{
				wcscpy_s(sRuntimeSource, k_nMaxPathLength, sCandidatePath.c_str());
				break;
			}
		}

		if (sRuntimeSource[0] == L'\0' && !paths.GetRuntimeSourceRelativePaths().empty())
		{
			// Nothing matched: name the place the configuration would have used.
			wcscpy_s(sRuntimeSource, k_nMaxPathLength, paths.GetRuntimeSourceRelativePaths().front().c_str());
		}
	}

	if (!DirectoryExists(sRuntimeSource))
	{
		PrintError(L"C# runtime missing at '%ls' and the source directory '%ls' does not exist.",
			sResolvedDirectory, sRuntimeSource);
		PrintError(L"pass --runtime-source <dir> pointing at a runtime10.0.10 directory.");
		return false;
	}

	if (bListOnly)
	{
		PrintLine(L"  C# runtime will be copied: %ls -> %ls", sRuntimeSource, sResolvedDirectory);
		return true;
	}

	PrintLine(L"  copying C# runtime: %ls -> %ls", sRuntimeSource, sResolvedDirectory);

	bool bAllSucceeded = true;
	const uint32 uCopiedCount = CopyDirectoryTree(
		sRuntimeSource, sResolvedDirectory, options.bVerbose, bAllSucceeded);
	PrintLine(L"  C# runtime copied (%d files).", uCopiedCount);
	return bAllSucceeded;
}

// Copies the compiled shaders into the run directory. The game Assembly's build
// runs HLSLCC over its .vsf files and writes the SPIR-V modules and the shader
// manifest into the binaries directory; this stages that folder next to the
// executable the engine loads it from.
static bool StageShaderAssets(const BuildToolOptions& options)
{
	const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

	wchar_t sShaderSourceDirectory[k_nMaxPathLength] = {};
	swprintf_s(sShaderSourceDirectory, k_nMaxPathLength,
		L"%ls\\%ls_%ls\\Shaders",
		paths.GetBinariesRelativePath().c_str(), options.sConfiguration, options.sPlatform);

	wchar_t sShaderOutputDirectory[k_nMaxPathLength] = {};
	if (!JoinPath(sShaderOutputDirectory, k_nMaxPathLength, options.sOutputDirectory, L"Shaders"))
	{
		PrintError(L"the shader output path does not fit into the path buffer.");
		return false;
	}

	if (!DirectoryExists(sShaderSourceDirectory))
	{
		PrintLine(L"  no compiled shaders at %ls; the build compiles them.", sShaderSourceDirectory);
		return true;
	}

	// Staging into the directory the shaders already live in is a no-op.
	wchar_t sResolvedSource[k_nMaxPathLength] = {};
	wchar_t sResolvedOutput[k_nMaxPathLength] = {};
	ResolveFullPath(sResolvedSource, k_nMaxPathLength, sShaderSourceDirectory);
	ResolveFullPath(sResolvedOutput, k_nMaxPathLength, sShaderOutputDirectory);
	if (_wcsicmp(sResolvedSource, sResolvedOutput) == 0)
	{
		PrintLine(L"  compiled shaders already in place: %ls", sResolvedOutput);
		return true;
	}

	if (!EnsureDirectoryExists(sShaderOutputDirectory))
	{
		PrintError(L"failed to create the shader directory '%ls'.", sShaderOutputDirectory);
		return false;
	}

	PrintLine(L"Staging compiled shaders:");
	bool bAllSucceeded = true;
	const uint32 uCopiedCount =
		CopyDirectoryTree(sShaderSourceDirectory, sShaderOutputDirectory, options.bVerbose, bAllSucceeded);
	PrintLine(L"  %d shader file(s) copied.", uCopiedCount);
	return bAllSucceeded;
}

// -------------------------------------------------------------------------
// Shader compilation
// -------------------------------------------------------------------------

// Collects every .vsf under a directory, recursively. A directory that cannot
// be walked is reported and makes the whole step fail.
static void CollectShaderFiles(
	const wchar_t* pDirectory,
	std::vector<std::wstring>& outShaderFiles,
	bool& outAllSucceeded)
{
#if VSP_PLATFORM_WINDOWS
	wchar_t sSearchPattern[k_nMaxPathLength] = {};
	if (!JoinPath(sSearchPattern, k_nMaxPathLength, pDirectory, L"*"))
	{
		PrintError(L"the shader search path does not fit into the path buffer.");
		outAllSucceeded = false;
		return;
	}

	WIN32_FIND_DATAW findData = {};
	const HANDLE hFindHandle = ::FindFirstFileW(sSearchPattern, &findData);
	if (hFindHandle == INVALID_HANDLE_VALUE)
	{
		PrintError(L"FindFirstFileW failed for '%ls' (Win32 error %d).",
			sSearchPattern, static_cast<int32>(::GetLastError()));
		outAllSucceeded = false;
		return;
	}

	do
	{
		if (wcscmp(findData.cFileName, L".") == 0 || wcscmp(findData.cFileName, L"..") == 0)
		{
			continue;
		}

		wchar_t sChildPath[k_nMaxPathLength] = {};
		if (!JoinPath(sChildPath, k_nMaxPathLength, pDirectory, findData.cFileName))
		{
			outAllSucceeded = false;
			continue;
		}

		if ((findData.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
		{
			CollectShaderFiles(sChildPath, outShaderFiles, outAllSucceeded);
			continue;
		}

		const size_t nNameLength = wcslen(findData.cFileName);
		if (nNameLength > 4 && _wcsicmp(findData.cFileName + (nNameLength - 4), L".vsf") == 0)
		{
			outShaderFiles.push_back(sChildPath);
		}
	} while (::FindNextFileW(hFindHandle, &findData) != 0);

	::FindClose(hFindHandle);
#else
	outAllSucceeded = false;
#endif
}

// Compiles ONE .vsf into the output directory, exactly the way the build's own
// shader step does: "HLSLCC.exe <shader.vsf> --output-directory <dir> --quiet".
// Returns the compiler's exit code, or -1 when it could not be started; the
// compiler's own output is printed when it failed, because "HLSLCC failed"
// without its message is a mystery.
static int32 CompileOneShader(
	const wchar_t* pHlslccPath,
	const wchar_t* pShaderPath,
	const wchar_t* pOutputDirectory)
{
	wchar_t sCommandLine[k_nMaxCommandLineLength] = {};
	swprintf_s(sCommandLine, k_nMaxCommandLineLength,
		L"\"%ls\" \"%ls\" --output-directory \"%ls\" --quiet",
		pHlslccPath, pShaderPath, pOutputDirectory);

	wchar_t sCompilerOutput[8192] = {};
	const int32 nExitCode = RunProcessCapturingOutput(
		pHlslccPath, sCommandLine, nullptr, sCompilerOutput, 8192);

	if (nExitCode != 0 && sCompilerOutput[0] != L'\0')
	{
		fwprintf(stdout, L"%ls", sCompilerOutput);
	}
	return nExitCode;
}

// Copies the shader SOURCES next to the compiled output: HLSLCC resolves the
// .hlsl a .vsf includes while it compiles, and keeping the two together makes
// the run directory self-describing (the build's shader step does the same).
static bool CopyShaderSources(
	const wchar_t* pSourceDirectory,
	const wchar_t* pOutputDirectory,
	bool bVerbose)
{
	bool bAllSucceeded = true;

#if VSP_PLATFORM_WINDOWS
	for (const wchar_t* pPattern : { L"*.hlsl", L"*.vsf" })
	{
		wchar_t sSearchPattern[k_nMaxPathLength] = {};
		if (!JoinPath(sSearchPattern, k_nMaxPathLength, pSourceDirectory, pPattern))
		{
			PrintError(L"the shader source search path does not fit into the path buffer.");
			bAllSucceeded = false;
			continue;
		}

		WIN32_FIND_DATAW findData = {};
		const HANDLE hFindHandle = ::FindFirstFileW(sSearchPattern, &findData);
		if (hFindHandle == INVALID_HANDLE_VALUE)
		{
			continue;
		}

		do
		{
			if ((findData.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
			{
				continue;
			}

			wchar_t sSourcePath[k_nMaxPathLength] = {};
			wchar_t sDestinationPath[k_nMaxPathLength] = {};
			if (!JoinPath(sSourcePath, k_nMaxPathLength, pSourceDirectory, findData.cFileName) ||
				!JoinPath(sDestinationPath, k_nMaxPathLength, pOutputDirectory, findData.cFileName))
			{
				bAllSucceeded = false;
				continue;
			}

			if (CopyFileIfNewer(sSourcePath, sDestinationPath, bVerbose) == FileCopyResult::Failed)
			{
				bAllSucceeded = false;
			}
		} while (::FindNextFileW(hFindHandle, &findData) != 0);

		::FindClose(hFindHandle);
	}
#else
	bAllSucceeded = false;
#endif

	return bAllSucceeded;
}

// Compiles every .vsf of the shader source directory into the run directory's
// shader folder, then stages the sources beside the results. Returns true when
// every shader compiled.
//
// WHICH sources, WHICH compiler and WHERE the results go are the three
// questions this answers: --shader-source / --hlslcc / the configured
// shaderOutputDirectoryName, each with a built-in answer (the repository's game
// shader folder, HLSLCC.exe next to the tool, and "Shaders"). A staging run
// whose repository holds no shader source directory is a note rather than a
// failure - the build may run in any order - but a caller that NAMED a
// directory gets an error when it is not there.
static bool CompileShaderAssets(const BuildToolOptions& options)
{
	const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

	// ---- The shader source directory ----
	wchar_t sShaderSourceDirectory[k_nMaxPathLength] = {};
	if (options.sShaderSourceDirectory[0] != L'\0')
	{
		wcscpy_s(sShaderSourceDirectory, k_nMaxPathLength, options.sShaderSourceDirectory);
	}
	else
	{
		for (const std::wstring& sCandidate : paths.GetShaderSourceRelativePaths())
		{
			if (DirectoryExists(sCandidate.c_str()))
			{
				wcscpy_s(sShaderSourceDirectory, k_nMaxPathLength, sCandidate.c_str());
				break;
			}
		}
	}

	if (sShaderSourceDirectory[0] == L'\0' || !DirectoryExists(sShaderSourceDirectory))
	{
		if (options.sShaderSourceDirectory[0] != L'\0')
		{
			PrintError(L"the shader source directory '%ls' does not exist.", options.sShaderSourceDirectory);
			return false;
		}
		PrintLine(L"  no shader source directory is present; nothing to compile.");
		return true;
	}

	// ---- The compiler ----
	wchar_t sHlslccPath[k_nMaxPathLength] = {};
	if (options.sHlslccPath[0] != L'\0')
	{
		wcscpy_s(sHlslccPath, k_nMaxPathLength, options.sHlslccPath);
	}
	else
	{
		wchar_t sToolDirectory[k_nMaxPathLength] = {};
		if (!GetToolDirectory(sToolDirectory, k_nMaxPathLength))
		{
			PrintError(L"the directory this tool runs from could not be resolved, so '%ls' could not be found.",
				paths.GetShaderCompilerFileName().c_str());
			return false;
		}
		JoinPath(sHlslccPath, k_nMaxPathLength, sToolDirectory, paths.GetShaderCompilerFileName().c_str());
	}

	if (!FileExists(sHlslccPath))
	{
		PrintError(L"the HLSL compiler '%ls' does not exist; pass --hlslcc <path>.", sHlslccPath);
		return false;
	}

	// ---- The output directory ----
	wchar_t sOutputDirectory[k_nMaxPathLength] = {};
	if (!JoinPath(sOutputDirectory, k_nMaxPathLength, options.sOutputDirectory,
		paths.GetShaderOutputDirectoryName().c_str()))
	{
		PrintError(L"the shader output path does not fit into the path buffer.");
		return false;
	}
	if (!EnsureDirectoryExists(sOutputDirectory))
	{
		PrintError(L"failed to create the shader directory '%ls'.", sOutputDirectory);
		return false;
	}

	// ---- Every .vsf, compiled ----
	std::vector<std::wstring> shaderFiles;
	bool bAllSucceeded = true;
	CollectShaderFiles(sShaderSourceDirectory, shaderFiles, bAllSucceeded);
	if (!bAllSucceeded)
	{
		return false;
	}

	PrintLine(L"Compiling shaders:");
	PrintLine(L"  sources  : %ls", sShaderSourceDirectory);
	PrintLine(L"  compiler : %ls", sHlslccPath);
	PrintLine(L"  output   : %ls", sOutputDirectory);

	uint32 uCompiledCount = 0;
	for (const std::wstring& sShaderFile : shaderFiles)
	{
		if (options.bVerbose)
		{
			PrintLine(L"  compiling: %ls", sShaderFile.c_str());
		}

		const int32 nExitCode = CompileOneShader(sHlslccPath, sShaderFile.c_str(), sOutputDirectory);
		if (nExitCode != 0)
		{
			PrintError(L"HLSLCC failed for '%ls' (exit code %d).", sShaderFile.c_str(), nExitCode);
			bAllSucceeded = false;
			continue;
		}
		++uCompiledCount;
	}

	if (!CopyShaderSources(sShaderSourceDirectory, sOutputDirectory, options.bVerbose))
	{
		bAllSucceeded = false;
	}

	PrintLine(L"VspBuildTool shader build finished: %u shader(s) compiled into '%ls'.",
		uCompiledCount, sOutputDirectory);
	return bAllSucceeded;
}

// Stages the asset directories the configuration names into the run directory,
// each under the name it is given there: a game's parameters, its UI layouts and
// its translation catalogs are staged by this step, so the list of them is data
// rather than a target in every project file.
static bool StageConfiguredDirectories(const BuildToolOptions& options)
{
	const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();
	if (paths.GetStagedDirectories().empty())
	{
		return true;
	}

	PrintLine(L"Staging asset directories:");
	bool bAllSucceeded = true;

	for (const BuildToolPathConfiguration::StageEntry& entry : paths.GetStagedDirectories())
	{
		const std::wstring sSourceDirectory =
			BuildToolPathConfiguration::JoinWithRepositoryRoot(options.sRootPath, entry.SourceRelativePath);

		wchar_t sOutputDirectory[k_nMaxPathLength] = {};
		if (!JoinPath(sOutputDirectory, k_nMaxPathLength, options.sOutputDirectory, entry.Name.c_str()))
		{
			PrintError(L"the output path of '%ls' does not fit into the path buffer.", entry.Name.c_str());
			bAllSucceeded = false;
			continue;
		}

		if (!DirectoryExists(sSourceDirectory.c_str()))
		{
			// A project that ships no layouts has none to stage; it is not a
			// failure, and the engine reports a missing file when one is asked for.
			PrintLine(L"  %ls: no source directory at %ls; skipped.", entry.Name.c_str(), sSourceDirectory.c_str());
			continue;
		}

		if (!EnsureDirectoryExists(sOutputDirectory))
		{
			PrintError(L"failed to create '%ls'.", sOutputDirectory);
			bAllSucceeded = false;
			continue;
		}

		const uint32 uCopiedCount =
			CopyDirectoryTree(sSourceDirectory.c_str(), sOutputDirectory, options.bVerbose, bAllSucceeded);
		PrintLine(L"  %ls: %d file(s) copied.", entry.Name.c_str(), uCopiedCount);
	}

	return bAllSucceeded;
}

// Prints the whole staging plan without writing anything.
static void PrintStagingPlan(const BuildToolOptions& options)
{
	const BuildToolPathConfiguration& paths = BuildToolPathConfiguration::Get();

	wchar_t sBinariesDirectory[k_nMaxPathLength] = {};
	swprintf_s(sBinariesDirectory, k_nMaxPathLength,
		L"%ls\\%ls_%ls",
		paths.GetBinariesRelativePath().c_str(), options.sConfiguration, options.sPlatform);

	PrintLine(L"VspBuildTool staging plan (no files written):");
	PrintLine(L"  repository    : %ls", options.sRootPath);
	PrintLine(L"  configuration : %ls", options.sConfiguration);
	PrintLine(L"  platform      : %ls", options.sPlatform);
	PrintLine(L"  run directory : %ls", options.sOutputDirectory);
	PrintLine(L"  binaries      : %ls", sBinariesDirectory);

	for (uint32 uIndex = 0; uIndex < k_nStageFileCount; ++uIndex)
	{
		const StageFileEntry& entry = k_sStageFiles[uIndex];
		wchar_t sSourcePath[k_nMaxPathLength] = {};
		const bool bHasSource = ResolveStageFileSource(
			options, sBinariesDirectory, entry, sSourcePath, k_nMaxPathLength);
		PrintLine(L"  [%ls] %ls", bHasSource ? L"stage" : L"skip ", entry.pFileName);
	}

	// The files and directories the configuration adds.
	for (const BuildToolPathConfiguration::StageEntry& entry : paths.GetStagedFiles())
	{
		PrintLine(L"  [stage] %ls", entry.Name.c_str());
	}
	for (const BuildToolPathConfiguration::StageEntry& entry : paths.GetStagedDirectories())
	{
		PrintLine(L"  [stage] %ls\\ -> %ls\\", entry.SourceRelativePath.c_str(), entry.Name.c_str());
	}

	PrintLine(L"  [stage] %ls\\<config>_<platform>\\Shaders -> Shaders\\", paths.GetBinariesRelativePath().c_str());
	for (const std::wstring& sShaderSource : paths.GetShaderSourceRelativePaths())
	{
		PrintLine(L"  [shaders] %ls -> %ls\\%ls", sShaderSource.c_str(),
			options.sOutputDirectory, paths.GetShaderOutputDirectoryName().c_str());
	}
	EnsureDotNetRuntime(options, true);
}

// -------------------------------------------------------------------------
// Command line
// -------------------------------------------------------------------------

static void PrintUsage()
{
	fwprintf(stdout,
		L"VspBuildTool - lightweight build system / stager for VspEngine\n"
		L"\n"
		L"Usage: VspBuildTool.exe [options]\n"
		L"\n"
		L"Options:\n"
		L"  --config <Debug|Release>   Configuration to stage (default: Debug).\n"
		L"  --platform <x64>           Platform to stage (default: x64).\n"
		L"  --build                    Invoke MSBuild on the configured solution first.\n"
		L"  --msbuild <path>           Explicit MSBuild.exe path (with --build).\n"
		L"  --root <dir>               Repository root (default: derived from the exe).\n"
		L"  --output <dir>             Run directory to stage into.\n"
		L"                             (default: the configured binaries directory)\n"
		L"  --runtime-source <dir>     Source directory of the C# runtime.\n"
		L"  --shaders                  Compile the project's shaders and exit (no staging).\n"
		L"  --shader-source <dir>      Shader source directory (default: the configured one).\n"
		L"  --hlslcc <path>            HLSLCC.exe to run (default: the one next to this tool).\n"
		L"  --paths <file>             The path configuration this run reads (VspPaths.json).\n"
		L"  --clean                    Delete the run directory before staging.\n"
		L"  --list                     Print the staging plan only (no writes).\n"
		L"  --verbose                  Log every copied file.\n"
		L"  --help                     Show this help.\n");
}

// Parses the command line into the options. Returns false when the arguments
// are invalid (the caller reports the error and shows the usage).
static bool ParseCommandLineOptions(int32 nArgumentCount, wchar_t** pArguments, BuildToolOptions& outOptions)
{
	auto ReadValueAfter = [](const wchar_t* pArgument, const wchar_t* pOptionName) -> const wchar_t*
	{
		const wchar_t* pMatch = wcsstr(pArgument, pOptionName);
		if (pMatch != pArgument)
		{
			return nullptr;
		}
		return pArgument + wcslen(pOptionName);
	};

	for (int32 nIndex = 1; nIndex < nArgumentCount; ++nIndex)
	{
		const wchar_t* pArgument = pArguments[nIndex];
		const wchar_t* pValue = nullptr;

		if (WideTextEqualsIgnoreCase(pArgument, L"--help") ||
			WideTextEqualsIgnoreCase(pArgument, L"-h"))
		{
			outOptions.bShowHelp = true;
			return true;
		}
		else if (WideTextEqualsIgnoreCase(pArgument, L"--build"))
		{
			outOptions.bBuildFirst = true;
		}
		else if (WideTextEqualsIgnoreCase(pArgument, L"--clean"))
		{
			outOptions.bCleanRunDirectory = true;
		}
		else if (WideTextEqualsIgnoreCase(pArgument, L"--shaders"))
		{
			outOptions.bShadersOnly = true;
		}
		else if (WideTextEqualsIgnoreCase(pArgument, L"--list"))
		{
			outOptions.bListOnly = true;
		}
		else if (WideTextEqualsIgnoreCase(pArgument, L"--verbose"))
		{
			outOptions.bVerbose = true;
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--config=")) != nullptr)
		{
			wcscpy_s(outOptions.sConfiguration, 32, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--platform=")) != nullptr)
		{
			wcscpy_s(outOptions.sPlatform, 32, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--msbuild=")) != nullptr)
		{
			wcscpy_s(outOptions.sMSBuildPath, k_nMaxPathLength, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--root=")) != nullptr)
		{
			wcscpy_s(outOptions.sRootPath, k_nMaxPathLength, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--output=")) != nullptr)
		{
			wcscpy_s(outOptions.sOutputDirectory, k_nMaxPathLength, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--runtime-source=")) != nullptr)
		{
			wcscpy_s(outOptions.sRuntimeSource, k_nMaxPathLength, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--shader-source=")) != nullptr)
		{
			wcscpy_s(outOptions.sShaderSourceDirectory, k_nMaxPathLength, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--hlslcc=")) != nullptr)
		{
			wcscpy_s(outOptions.sHlslccPath, k_nMaxPathLength, pValue);
		}
		else if ((pValue = ReadValueAfter(pArgument, L"--paths=")) != nullptr)
		{
			outOptions.sPathConfigurationFile = pValue;
		}
		else if (WideTextEqualsIgnoreCase(pArgument, L"--config") ||
			WideTextEqualsIgnoreCase(pArgument, L"--platform") ||
			WideTextEqualsIgnoreCase(pArgument, L"--msbuild") ||
			WideTextEqualsIgnoreCase(pArgument, L"--root") ||
			WideTextEqualsIgnoreCase(pArgument, L"--output") ||
			WideTextEqualsIgnoreCase(pArgument, L"--runtime-source") ||
			WideTextEqualsIgnoreCase(pArgument, L"--shader-source") ||
			WideTextEqualsIgnoreCase(pArgument, L"--hlslcc") ||
			WideTextEqualsIgnoreCase(pArgument, L"--paths"))
		{
			if (nIndex + 1 >= nArgumentCount)
			{
				PrintError(L"option '%ls' expects a value.", pArgument);
				return false;
			}

			const wchar_t* pSpaceValue = pArguments[++nIndex];
			if (WideTextEqualsIgnoreCase(pArgument, L"--config"))
			{
				wcscpy_s(outOptions.sConfiguration, 32, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--platform"))
			{
				wcscpy_s(outOptions.sPlatform, 32, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--msbuild"))
			{
				wcscpy_s(outOptions.sMSBuildPath, k_nMaxPathLength, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--root"))
			{
				wcscpy_s(outOptions.sRootPath, k_nMaxPathLength, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--output"))
			{
				wcscpy_s(outOptions.sOutputDirectory, k_nMaxPathLength, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--runtime-source"))
			{
				wcscpy_s(outOptions.sRuntimeSource, k_nMaxPathLength, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--shader-source"))
			{
				wcscpy_s(outOptions.sShaderSourceDirectory, k_nMaxPathLength, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--hlslcc"))
			{
				wcscpy_s(outOptions.sHlslccPath, k_nMaxPathLength, pSpaceValue);
			}
			else if (WideTextEqualsIgnoreCase(pArgument, L"--paths"))
			{
				outOptions.sPathConfigurationFile = pSpaceValue;
			}
		}
		else
		{
			PrintError(L"unknown option: %ls", pArgument);
			return false;
		}
	}

	if (WideTextEqualsIgnoreCase(outOptions.sConfiguration, L"Debug") == false &&
		WideTextEqualsIgnoreCase(outOptions.sConfiguration, L"Release") == false)
	{
		PrintError(L"--config must be Debug or Release (got '%ls').", outOptions.sConfiguration);
		return false;
	}

	if (WideTextEqualsIgnoreCase(outOptions.sPlatform, L"x64") == false)
	{
		PrintError(L"--platform must be x64 (got '%ls').", outOptions.sPlatform);
		return false;
	}

	return true;
}

// Determines the repository root. The marker is the repository LAYOUT: the path
// configuration ([Config]\VspPaths.json) with both source trees ("Engine" and
// "Assembly") next to it. Requiring all three is what tells the repository root
// apart from a directory that merely carries a configuration file of its own.
// The explicit --root option wins, then the executable's own location (walked
// up), then the current working directory.
static bool DetermineRepositoryRoot(BuildToolOptions& outOptions)
{
	// The configuration directory and file name are the two names the tool needs
	// before it can read the configuration.
	const wchar_t* pConfigRelativePath = k_sRepositoryConfigDirectory;
	const wchar_t* pConfigFileName = k_sPathConfigurationFileName;

	// The repository root is the directory that holds the path configuration AND
	// both source trees next to it. Requiring all three is what tells it apart from
	// a directory that merely carries a configuration file of its own.
	auto HoldsRepositoryLayout = [pConfigRelativePath, pConfigFileName](const wchar_t* pDirectory) -> bool
	{
		if (pDirectory == nullptr || pDirectory[0] == L'\0')
		{
			return false;
		}

		wchar_t sConfigPath[k_nMaxPathLength] = {};
		wchar_t sConfigFilePath[k_nMaxPathLength] = {};
		bool bHasConfigurationFile =
			JoinPath(sConfigPath, k_nMaxPathLength, pDirectory, pConfigRelativePath) &&
			JoinPath(sConfigFilePath, k_nMaxPathLength, sConfigPath, pConfigFileName) &&
			FileExists(sConfigFilePath);
		if (!bHasConfigurationFile)
		{
			return false;
		}

		wchar_t sEngineDirectory[k_nMaxPathLength] = {};
		wchar_t sAssemblyDirectory[k_nMaxPathLength] = {};
		const bool bHasEngineDirectory =
			JoinPath(sEngineDirectory, k_nMaxPathLength, pDirectory, L"Engine") && DirectoryExists(sEngineDirectory);
		const bool bHasAssemblyDirectory =
			JoinPath(sAssemblyDirectory, k_nMaxPathLength, pDirectory, L"Assembly") && DirectoryExists(sAssemblyDirectory);
		return bHasEngineDirectory && bHasAssemblyDirectory;
	};

	if (outOptions.sRootPath[0] != L'\0')
	{
		if (HoldsRepositoryLayout(outOptions.sRootPath))
		{
			return true;
		}
		PrintError(L"--root '%ls' does not hold %ls\\%ls next to the Engine and Assembly source trees.",
			outOptions.sRootPath, pConfigRelativePath, pConfigFileName);
		return false;
	}

	// Derive from the executable: <root>\Engine\Binaries\<Configuration>\VspBuildTool.exe
	wchar_t sExecutablePath[k_nMaxPathLength] = {};
#if VSP_PLATFORM_WINDOWS
	::GetModuleFileNameW(nullptr, sExecutablePath, k_nMaxPathLength);
#endif
	wchar_t sCandidateRoot[k_nMaxPathLength] = {};
	ResolveFullPath(sCandidateRoot, k_nMaxPathLength, sExecutablePath);

	for (uint32 uLevel = 0; uLevel < 6; ++uLevel)
	{
		// Strip the file name first, then walk parents.
		for (size_t nIndex = wcslen(sCandidateRoot); nIndex > 0; --nIndex)
		{
			if (sCandidateRoot[nIndex - 1] == k_cPathSeparator || sCandidateRoot[nIndex - 1] == L'/')
			{
				sCandidateRoot[nIndex - 1] = L'\0';
				break;
			}
		}

		if (HoldsRepositoryLayout(sCandidateRoot))
		{
			wcscpy_s(outOptions.sRootPath, k_nMaxPathLength, sCandidateRoot);
			return true;
		}

		if (sCandidateRoot[0] == L'\0' || wcslen(sCandidateRoot) <= 3)
		{
			break;
		}
	}

	// Fall back to the current working directory.
	wchar_t sWorkingDirectory[k_nMaxPathLength] = {};
#if VSP_PLATFORM_WINDOWS
	::GetCurrentDirectoryW(k_nMaxPathLength, sWorkingDirectory);
#endif
	if (HoldsRepositoryLayout(sWorkingDirectory))
	{
		wcscpy_s(outOptions.sRootPath, k_nMaxPathLength, sWorkingDirectory);
		return true;
	}

	PrintError(L"could not locate the repository root (no %ls\\%ls found); pass --root <dir>.",
		pConfigRelativePath, pConfigFileName);
	return false;
}

// -------------------------------------------------------------------------
// Entry point
// -------------------------------------------------------------------------

int wmain(int nArgumentCount, wchar_t** pArguments)
{
	BuildToolOptions options;
	if (!ParseCommandLineOptions(nArgumentCount, pArguments, options))
	{
		PrintUsage();
		return 1;
	}
	if (options.bShowHelp)
	{
		PrintUsage();
		return 0;
	}

	if (!DetermineRepositoryRoot(options))
	{
		return 1;
	}

	// WHERE the tool looks is configuration, not code, so the path file is read
	// before anything else is resolved: the solution, the runtime source, the
	// staging lists and the run directory all come out of it.
	BuildToolPathConfiguration::Get().Load(options.sPathConfigurationFile, options.sRootPath);

	// Resolve the output directory (default: the configured binaries directory).
	// It is made ABSOLUTE before anything else uses it: the runtime location is
	// expressed relative to the run directory, and folding a relative run directory
	// into a path that climbs out of it would resolve against the working
	// directory instead.
	if (options.sOutputDirectory[0] == L'\0')
	{
		wchar_t sDefaultOutput[k_nMaxPathLength] = {};
		swprintf_s(sDefaultOutput, k_nMaxPathLength,
			L"%ls\\%ls\\%ls_%ls",
			options.sRootPath,
			BuildToolPathConfiguration::Get().GetBinariesSubdirectory().c_str(),
			options.sConfiguration, options.sPlatform);
		wcscpy_s(options.sOutputDirectory, k_nMaxPathLength, sDefaultOutput);
	}

	wchar_t sResolvedOutput[k_nMaxPathLength] = {};
	ResolveFullPath(sResolvedOutput, k_nMaxPathLength, options.sOutputDirectory);
	wcscpy_s(options.sOutputDirectory, k_nMaxPathLength, sResolvedOutput);

	// A SHADER-ONLY RUN: compile the shaders and exit. It never stages anything,
	// which is what lets an editor recompile while a run of its own is alive.
	if (options.bShadersOnly)
	{
		return CompileShaderAssets(options) ? 0 : 1;
	}

	if (options.bListOnly)
	{
		PrintStagingPlan(options);
		return 0;
	}

	// 1. Optional build step.
	if (options.bBuildFirst)
	{
		wchar_t sMSBuildPath[k_nMaxPathLength] = {};
		if (!FindMSBuildExecutable(sMSBuildPath, k_nMaxPathLength, options))
		{
			PrintError(L"MSBuild.exe not found; pass --msbuild <path> or install Visual Studio.");
			return 1;
		}
		if (!InvokeMSBuild(sMSBuildPath, options))
		{
			return 1;
		}
	}

	// 2. Optional clean step.
	if (options.bCleanRunDirectory)
	{
		PrintLine(L"Cleaning run directory %ls", options.sOutputDirectory);
		RemoveDirectoryTree(options.sOutputDirectory);
	}

	// 3. Stage the runtime files.
	if (!EnsureDirectoryExists(options.sOutputDirectory))
	{
		PrintError(L"failed to create the run directory '%ls'.", options.sOutputDirectory);
		return 1;
	}
	if (!StageRuntimeFiles(options))
	{
		PrintError(L"staging failed.");
		return 1;
	}

	// 4. Stage the compiled HLSL shader containers a build wrote, for a run
	//    directory the build itself does not write into.
	if (!StageShaderAssets(options))
	{
		PrintError(L"shader asset staging failed.");
		return 1;
	}

	// 4b. Compile the shader SOURCES over them, so what a run loads is what the
	//     sources currently say. A repository without a shader source directory
	//     is a note rather than a failure: the build may run in any order.
	if (!CompileShaderAssets(options))
	{
		PrintError(L"shader compilation failed.");
		return 1;
	}

	// 4c. Stage the asset directories the configuration names (the game's
	//     parameters, layouts and translation catalogs among them).
	if (!StageConfiguredDirectories(options))
	{
		PrintError(L"asset directory staging failed.");
		return 1;
	}

	// 5. Make sure the C# runtime is reachable from the run directory.
	if (!EnsureDotNetRuntime(options, false))
	{
		PrintError(L"C# runtime staging failed.");
		return 1;
	}

	PrintLine(L"VspBuildTool finished. Run directory: %ls", options.sOutputDirectory);
	return 0;
}