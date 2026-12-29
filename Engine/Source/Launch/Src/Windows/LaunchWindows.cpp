
#if defined(_WIN32)

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>

#include <cstdio>

#include <Core/String/String.h>

#include "Engine.Native/EngineMain.h"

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

	::SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
	return LaunchEngine(::GetCommandLineW());
}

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

    // Quote one argument so CommandLineToArgvW turns it back into the same text.
    // The argument is already UTF-8; non-ASCII bytes are copied unchanged.
    void AppendArgument(Vsp::String& commandLine, const Vsp::String& argument)
    {
        const char* pArgument = argument.GetData();
        const Vsp::String::SizeType length = argument.GetByteLength();

        bool needsQuotes = length == 0;
        for (Vsp::String::SizeType index = 0; !needsQuotes && index < length; ++index)
        {
            const char character = pArgument[index];
            needsQuotes = character == ' ' || character == '\t' || character == '\n'
                || character == '\v' || character == '"';
        }
        if (!needsQuotes)
        {
            commandLine.Append(pArgument, length);
            return;
        }

        commandLine += '"';
        Vsp::String::SizeType index = 0;
        while (index < length)
        {
            Vsp::String::SizeType backslashCount = 0;
            while (index < length && pArgument[index] == '\\')
            {
                ++index;
                ++backslashCount;
            }
            if (index == length)
            {
                commandLine.Append("\\", backslashCount * 2);
                break;
            }
            if (pArgument[index] == '"')
            {
                commandLine.Append("\\", backslashCount * 2 + 1);
                commandLine += '"';
            }
            else
            {
                commandLine.Append("\\", backslashCount);
                commandLine.Append(pArgument + index, 1);
            }
            ++index;
        }
        commandLine += '"';
    }

    // Parses the Windows command line into the UTF-8 arguments EngineMain takes.
    // The executable token (argv[0]) is the launcher's and is not passed on.
    bool BuildArgumentText(const wchar_t* pCommandLine, Vsp::String& argumentText)
    {
        if (pCommandLine == nullptr)
            return false;

        int argumentCount = 0;
        LPWSTR* arguments = ::CommandLineToArgvW(pCommandLine, &argumentCount);
        if (arguments == nullptr)
            return false;

        for (int index = 1; index < argumentCount; ++index)
        {
            if (index > 1)
                argumentText += ' ';
            AppendArgument(argumentText, Vsp::String(arguments[index]));
        }
        ::LocalFree(arguments);
        return true;
    }
}

int LaunchEngine(const wchar_t* pCommandLine)
{
    ::SetUnhandledExceptionFilter(&LaunchCrashHandler);
    HMODULE library = ::LoadLibraryExW(L"Engine.Native.dll", nullptr,
        LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!library)
    {
        fprintf(stderr, "Launch: Engine.Native.dll could not be loaded (error %lu).\n", ::GetLastError());
        return 1;
    }

    typedef int (*EngineMainFunction)(const char* cmdline);
    EngineMainFunction engineMain = (EngineMainFunction)(::GetProcAddress(library, "EngineMain"));
    if (!engineMain)
    {
        fprintf(stderr, "Launch: Engine.Native.dll does not export EngineMain.\n");
        ::FreeLibrary(library);
        return 1;
    }

    Vsp::String argumentText;
    if (!BuildArgumentText(pCommandLine, argumentText))
    {
        fprintf(stderr, "Launch: command line could not be parsed.\n");
        ::FreeLibrary(library);
        return 1;
    }

    const int result = engineMain(argumentText.GetData());
    ::FreeLibrary(library);
    return result;
}

#endif   // _WIN32
