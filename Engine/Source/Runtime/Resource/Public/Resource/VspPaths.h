#pragma once

#include "Core/VspPathBuilder.h"
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VspPaths
	// -------------------------------------------------------------------------
	// WHERE THE ENGINE LOOKS, read from VspPaths.yaml rather than spelled in
	// code.
	//
	// Every module that has to find something - the host that bootstraps the C#
	// runtime, the script host that loads the managed assemblies, the shader
	// library that reads a .vsfo container, the text service that looks for a
	// typeface, the localisation service that reads a catalog - asks this service
	// instead of building a path out of its own literals. THIS FILE HAS NO
	// BUILT-IN DEFAULTS: every name and probe list is a member of
	// Engine/Resources/Config/VspPaths.yaml, and a missing member is a startup
	// failure rather than a value silently invented here.
	//
	// HOW THE FILE IS FOUND. The run directory carries the stager's copy NEXT TO
	// THE EXECUTABLE. A run started straight out of the build tree has no such
	// copy, so the search walks up the executable's own directory looking for
	// "Config/VspPaths.yaml", which is where the repository keeps the file (under
	// Engine/Resources). An explicit path (the command line, a test script) wins
	// over both. Only those bootstrap STRINGS - the file name, the Config
	// directory name and the bounded walk depth - remain in code: they are needed
	// to FIND the file the rest of the values come from.
	//
	// A relative value in the file is resolved against the EXECUTABLE DIRECTORY:
	// the same value therefore describes the build tree and a self-contained run
	// directory, and VspPathBuilder folds the ".." segments away.
	//
	// Initialize() returns FALSE when the file cannot be found, cannot be read,
	// or lacks any required member; the members the file did provide are in
	// place, the missing ones are empty, and the reason (with the missing key
	// list) is in the log. EngineHost refuses to run in that case.
	//
	// Nothing throws; every failure is logged where it happens.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only template.
	class RUNTIME_API VspPaths
	{
	public:
		// Name of the configuration file, in the executable directory and under a
		// "Config" directory of any ancestor. THE ONE BOOTSTRAP STRING in code:
		// the file that names every other path has to be findable before any
		// configuration has been read.
		static constexpr const char* k_pConfigurationFileName = "VspPaths.yaml";

		// Directory the repository keeps it in, relative to the repository root
		// (Engine/Resources is staged next to the executable). Part of the same
		// bootstrap search.
		static constexpr const char* k_pRepositoryConfigurationRelativePath = "Config";

		// Directories the search walks up through before it gives up: the build
		// tree puts the run directory three levels below the repository root, and
		// the walk is bounded so a stray file higher up can never be picked up.
		static constexpr uint32 k_nMaxAncestorSearchDepth = 6;

		// The configuration of this process. Created empty (no load ran yet) until
		// Initialize() succeeds.
		static VspPaths& Get();

		// Reads the configuration. sExplicitFilePath wins when it is not empty;
		// otherwise the search described above runs. Returns false when no file was
		// found, when it could not be read, or when a required member is missing -
		// the caller (EngineHost) refuses to run.
		bool Initialize(const String& sExplicitFilePath);

		// Where the configuration was read from; empty while it was not found.
		const String& GetConfigurationFilePath() const { return m_sConfigurationFilePath; }

		// True once a complete configuration file was read and validated.
		bool IsLoaded() const { return m_bIsLoaded; }

		// -------- Paths --------
		// The executable directory every relative value is resolved against.
		// Resolved when the configuration is read.
		const String& GetExecutableDirectory() const { return m_sExecutableDirectory; }

		// The ENGINE ROOT the second form of a relative value is resolved against:
		// the directory that holds "Engine" and "Assembly". A run started straight
		// out of the build tree has its repository there, while a staged run has no
		// such directory and keeps the path unchanged. Empty when no candidate was
		// found.
		const String& GetEngineRootDirectory() const { return m_sEngineRootDirectory; }

		// Resolves one configured relative path against the executable directory.
		String Resolve(const String& sRelativePath) const;
		String Resolve(const char* pRelativePath) const;

		// Resolves it the way an ASSET is looked up: the path as the executable
		// directory sees it first (the staged layout), then as the engine root sees
		// it (the repository's own layout). The first form that EXISTS wins; when
		// neither does, the first one is returned so the caller's error message
		// names the place the build would have staged it.
		String ResolveExisting(const String& sRelativePath, bool bIsDirectory) const;

		// One configured path by NAME. A caller that CAN include this header uses
		// this form: it returns FALSE for a name this configuration does not have
		// (a typo, a member that was renamed) and logs exactly one error saying so.
		// An empty string is a legitimate answer for some members, so the return
		// value is what distinguishes "no such name" from "an empty path".
		//
		// The names are the members this file documents: "executableDirectory",
		// "shaderDirectory", "uiLayoutDirectory", "localeDirectory",
		// "fontDirectory", "logDirectory", "configurationFile",
		// "resourceDirectory", "engineConfiguration", "engineAssembly",
		// "gameAssembly", "runtimeConfig", "dotNetRoot".
		//
		// outPath is cleared before the lookup, so a failed lookup never leaves the
		// caller's previous path in place.
		bool TryGetNamedPath(const char* pPathName, String& outPath) const;

		// The ABI/interop-compatible wrapper around TryGetNamedPath: the managed
		// engine reaches named paths through Interop/Src/PathsExport.cpp, whose
		// contract is "empty string when the name is unknown" rather than a bool.
		// This form is DOCUMENTED AS LOSSY and exists for that boundary only;
		// native code calls TryGetNamedPath instead. Keep the two in sync.
		String GetNamedPath(const char* pPathName) const;

		// Directory holding the log file of this run.
		String GetLogDirectory() const;

		// -------- The engine's own configuration files --------
		// Directory engine.yaml (and the subsystem documents render.yaml, ui.yaml
		// and ui-native.yaml) are read from: the staged "Resource" directory next
		// to the executable, or the repository's own copy
		// (Engine/Resources/Resource) for a run started out of the build tree.
		//
		// launch.yaml USED TO LIVE HERE and is DELETED (M-13). The decision is
		// deletion rather than loading: it was a dead document - staged and
		// required as a path, but read by no native or managed code - and loading
		// it would have created a SECOND source of truth for window, frame-budget
		// and automation values that the Launch command line and engine.yaml
		// already own. Its file, its required key, the path member and
		// ResolveLaunchConfigurationPath() are all gone with it, so a deployment
		// cannot edit a document that describes nothing. Run-level overrides stay
		// on the launcher command line plus engine.yaml.
		String ResolveResourceDirectory() const;

		// <resource directory>/<file name>, the place a reader looks first.
		String ResolveEngineConfigurationPath() const;

		// -------- The C# runtime --------
		// The .NET root that actually holds a host directory: the first candidate
		// that does, and the first one when none does (so the error message names
		// the place the stager would have used).
		String ResolveDotNetRoot() const;

		// <DotNetRoot>/<dotNetHostDirectoryName>, which is where nethost.dll lives.
		String ResolveDotNetHostDirectory() const;

		// Name of that directory ("host").
		const String& GetDotNetHostDirectoryName() const { return m_sDotNetHostDirectoryName; }

		// Name of the native host library a script host loads out of that
		// directory ("nethost.dll").
		const String& GetDotNetHostLibraryFileName() const { return m_sDotNetHostLibraryFileName; }

		// The managed assemblies the host loads, and the runtime configuration it
		// bootstraps CoreCLR with. Each is looked for in the executable directory
		// and then under every configured assembly directory.
		String ResolveEngineAssemblyPath() const;
		String ResolveGameAssemblyPath() const;
		String ResolveRuntimeConfigPath() const;

		// The same lookup for ANY assembly file name: an assembly a run names rather
		// than the configured game one is found the same way, so there is one rule
		// about where an assembly lives.
		String ResolveAssemblyPath(const String& sAssemblyFileName) const;

		// -------- The engine's assets --------
		// Directory the shader containers are read from.
		String ResolveShaderDirectory() const;

		// File name extension a compiled shader container has.
		const String& GetShaderContainerFileExtension() const { return m_sShaderContainerFileExtension; }

		// Directory a UI layout document is resolved against.
		String ResolveUiLayoutDirectory() const;

		// Directory a localisation catalog is read from, and the extension its
		// files have.
		String ResolveLocaleDirectory() const;
		const String& GetLocaleFileExtension() const { return m_sLocaleFileExtension; }

		// Directory a shipped typeface is looked for in, and the directories tried
		// when it holds none.
		String ResolveFontDirectory() const;
		const ArrayList<String>& GetFontDirectoryCandidates() const { return m_FontDirectoryCandidates; }

		// Extensions a font file may have, and the well-known system fonts probed
		// in order when no font was shipped.
		const ArrayList<String>& GetFontFileExtensions() const { return m_FontFileExtensions; }
		const ArrayList<String>& GetSystemFontFileNames() const { return m_SystemFontFileNames; }

		// The Vulkan loader, tried in order.
		const ArrayList<String>& GetVulkanLoaderPaths() const { return m_VulkanLoaderRelativePaths; }

		// -------- The HLSL cross compiler --------
		// What HLSLCC needs to find: the include roots that carry "vk/spirv.h",
		// the dxcompiler.dll it loads, and the builtin library a shader includes
		// as <Vsp/...>. All of them are RESOLVED paths, ready to be probed.
		struct HlslCompilerPaths
		{
			ArrayList<String> DxcIncludeRoots;
			ArrayList<String> CompilerBinaryPaths;
			ArrayList<String> BuiltinLibraryDirectories;
			String BuiltinLibraryDirectoryName;
			ArrayList<String> DxcRootEnvironmentVariables;
			ArrayList<String> VulkanSdkEnvironmentVariables;
			ArrayList<String> DxcIncludeSubdirectories;
			ArrayList<String> VulkanSdkIncludeSubdirectories;
			ArrayList<String> VulkanSdkBinarySubdirectories;
		};

		const HlslCompilerPaths& GetHlslCompilerPaths() const { return m_HlslCompilerPaths; }

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		VspPaths() = default;

		// Finds the directory that holds "Engine" and "Assembly", by walking up
		// from the executable: the run directory of a build tree sits under the
		// repository, so the walk finds it there and stops at the first candidate
		// that has both.
		void ResolveEngineRootDirectory();

		// Finds the configuration file: the explicit path, the executable
		// directory, then every ancestor up to k_nMaxAncestorSearchDepth.
		bool FindConfigurationFile(const String& sExplicitFilePath, String& outFilePath) const;

		// Reads the file into this configuration through Core/Config.h (dotted
		// keys under the Config file name "VspPaths.yaml"). Returns false and fills
		// outMissingKeys when a required member is absent or empty.
		bool ReadConfiguration(const String& sFilePath, ArrayList<String>& outMissingKeys);

		String m_sConfigurationFilePath;
		String m_sExecutableDirectory;
		String m_sEngineRootDirectory;
		bool m_bIsLoaded = false;

		String m_sDotNetHostDirectoryName;
		String m_sDotNetHostLibraryFileName;
		String m_sEngineAssemblyFileName;
		String m_sGameAssemblyFileName;
		String m_sRuntimeConfigFileName;
		String m_sShaderDirectoryName;
		String m_sShaderContainerFileExtension;
		String m_sUiLayoutDirectoryName;
		String m_sLocaleDirectoryName;
		String m_sLocaleFileExtension;
		String m_sFontDirectoryName;
		String m_sLogDirectoryName;
		String m_sResourceDirectoryName;
		String m_sEngineConfigurationFileName;

		ArrayList<String> m_DotNetRootCandidates;
		ArrayList<String> m_AssemblyDirectoryCandidates;
		ArrayList<String> m_FontDirectoryCandidates;
		ArrayList<String> m_FontFileExtensions;
		ArrayList<String> m_SystemFontFileNames;
		ArrayList<String> m_VulkanLoaderRelativePaths;

		HlslCompilerPaths m_HlslCompilerPaths;
	};
#pragma warning(pop)
}
