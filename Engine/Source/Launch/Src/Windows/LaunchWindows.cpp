
#if defined(_WIN32)

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

extern "C" { __declspec(dllexport) unsigned long NvOptimusEnablement = 0x00000001; }

extern "C" { __declspec(dllexport) int AmdPowerXpressRequestHighPerformance = 1; }

extern int LaunchEngine(const wchar_t* pCommandLine);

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

	return LaunchEngine(::GetCommandLineW());
}

#endif   // _WIN32
