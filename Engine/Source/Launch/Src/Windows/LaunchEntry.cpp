// -------------------------------------------------------------------------
// Launch entry point (Windows).
//
// The whole translation unit is Windows-only: Windows requires wWinMain to live
// in the executable, and the GPU-selection exports below only work from the
// .exe module. Everything else is platform-independent and lives in
// LaunchHost.cpp; both Launch_Game and Launch_Editor compile this same file and
// differ only in VSP_MANIFEST_FILE_NAME.
// -------------------------------------------------------------------------

#if defined(_WIN32)

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>

#include "Launch/LaunchHost.h"

// http://developer.download.nvidia.com/devzone/devcenter/gamegraphics/files/OptimuxRenderingPolicies.pdf
// Favor the high performance NVIDIA GPU if there are multiple GPUs. Has to be
// exported from the .exe module to be detected.
extern "C" { __declspec(dllexport) unsigned long NvOptimusEnablement = 0x00000001; }

// And the AMD equivalent.
extern "C" { __declspec(dllexport) int AmdPowerXpressRequestHighPerformance = 1; }

#ifndef VSP_MANIFEST_FILE_NAME
#error "VSP_MANIFEST_FILE_NAME must name the manifest this Launch executable reads (game.manifest / editor.manifest)."
#endif

int WINAPI wWinMain(
	_In_ HINSTANCE hInstance,
	_In_opt_ HINSTANCE hPrevInstance,
	_In_ LPWSTR lpCmdLine,
	_In_ int nShowCmd)
{
	(void)hInstance;
	(void)hPrevInstance;
	(void)lpCmdLine;
	(void)nShowCmd;

	int nArgumentCount = 0;
	LPWSTR* pArguments = ::CommandLineToArgvW(::GetCommandLineW(), &nArgumentCount);
	if (pArguments == nullptr)
	{
		return 1;
	}

	const int nExitCode = Launch::RunLaunchHost(nArgumentCount, pArguments, VSP_MANIFEST_FILE_NAME);

	::LocalFree(pArguments);
	return nExitCode;
}

#endif   // _WIN32