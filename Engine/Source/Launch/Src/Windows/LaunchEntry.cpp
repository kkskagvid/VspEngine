
#if defined(_WIN32)

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include "Launch/LaunchHost.h"

extern "C" { __declspec(dllexport) unsigned long NvOptimusEnablement = 0x00000001; }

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

	return Launch::RunLaunchHost(::GetCommandLineW(), VSP_MANIFEST_FILE_NAME);
}

#endif   // _WIN32