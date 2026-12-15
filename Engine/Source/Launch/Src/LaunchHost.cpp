#include "Launch/LaunchHost.h"

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdio>

#include "Engine.Native/EngineHost.h"

namespace Launch
{
	namespace
	{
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

	}

	int RunLaunchHost(const wchar_t* pCommandLine, const char* pManifestFileName)
	{
		::SetUnhandledExceptionFilter(&LaunchCrashHandler);
		HMODULE library = ::LoadLibraryExW(L"Engine.Native.dll", nullptr,
			LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
		if (!library)
		{
			fprintf(stderr, "Launch: Engine.Native.dll could not be loaded (error %lu).\n", ::GetLastError());
			return 1;
		}

		auto run = reinterpret_cast<decltype(&EngineHost_Run)>(::GetProcAddress(library, "EngineHost_Run"));
		if (!run)
		{
			fprintf(stderr, "Launch: Engine.Native.dll does not export EngineHost_Run.\n");
			::FreeLibrary(library);
			return 1;
		}
		const int result = run(pCommandLine, pManifestFileName);
		::FreeLibrary(library);
		return result;
	}
}
