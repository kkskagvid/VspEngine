#pragma once

// ---------------------------------------------------------------------------
// Launch host shell
// ---------------------------------------------------------------------------
// The application shell shared by Launch_Game.exe and Launch_Editor.exe. The
// two executables are ISOMORPHIC: the only difference is the manifest file name
// they read, which is compiled in as VSP_MANIFEST_FILE_NAME.
//
// The shell owns the process (and therefore the main loop); Engine.Native.dll is a
// pure runtime library it loads dynamically. It reads the manifest - a YAML
// string array of managed assembly paths - and passes the names to
// EngineHost_LoadAssembly one by one, without interpreting them.
//
// NOTHING here links the runtime: the only dependency is Engine.Native.dll, loaded
// with LoadLibrary, and the six C ABI entry points resolved from it.
// ---------------------------------------------------------------------------
namespace Launch
{
	// Runs the whole application. argv/argc are the wide command line the
	// platform entry parsed. Returns the process exit code.
	int RunLaunchHost(int nArgumentCount, wchar_t** pArguments, const char* pManifestFileName);
}
