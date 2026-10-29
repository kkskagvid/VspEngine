#pragma once

#include "Core/VspPathBuilder.h"
#include "Core/Core.h"
#include "Core/Json/JsonReader.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VspPaths
	// -------------------------------------------------------------------------
	// WHERE THE ENGINE LOOKS, read from a JSON file rather than spelled in code.
	//
	// Every module that has to find something - the host that bootstraps the C#
	// runtime, the script host that loads the managed assemblies, the shader
	// library that reads a .vsfo container, the text service that looks for a
	// typeface, the localisation service that reads a catalog - asks this service
	// instead of building a path out of its own literals. The one place that
	// knows a directory name is therefore the configuration file, and a project
	// that arranges its run directory differently changes data, not code.
	//
	// HOW THE FILE IS FOUND. The run directory carries a copy NEXT TO THE
	// EXECUTABLE, which is the copy a run loads - so a staged run is
	// self-describing and needs no other rule. A run started straight out of the
	// build tree has no such copy, so the search then walks up the executable's
	// own directory looking for "Config/VspPaths.json", which is where the
	// repository keeps it. An explicit path (the command line, a test script) wins
	// over both.
	//
	// A relative value in the file is resolved against the EXECUTABLE DIRECTORY:
	// the same value therefore describes the build tree and a self-contained run
	// directory, and VspPathBuilder folds the ".." segments away.
	//
	// A member that is missing or is of the wrong type keeps its built-in DEFAULT
	// and is counted: the file is reported as partially unreadable, once, instead
	// of a run failing over a typo. A file that cannot be read at all leaves every
	// default in place and says so.
	//
	// Nothing throws; every failure is logged where it happens.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only template.
	class RUNTIME_API VspPaths
	{
	public:
		// Name of the configuration file, in the executable directory and under a
		// "Config" directory of any ancestor.
		static constexpr const char* k_pConfigurationFileName = "VspPaths.json";

		// Directory the repository keeps it in, relative to the repository root.
		static constexpr const char* k_pRepositoryConfigurationRelativePath = "Config";

		// The ENGINE'S OWN configuration files live in ONE directory next to the
		// executable ("Resource"), and each of them belongs to the module that
		// reads it: launch.json to the host (Launch), engine.json to the engine
		// core (EngineHost). Their names are configuration like every other name
		// here, so a project that rearranges its run directory changes data.
		static constexpr const char* k_pLaunchConfigurationFileName = "launch.json";
		static constexpr const char* k_pEngineConfigurationFileName = "engine.json";

		// Directories the search walks up through before it gives up: the build
		// tree puts the run directory three levels below the repository root, and
		// the walk is bounded so a stray file higher up can never be picked up.
		static constexpr uint32 k_nMaxAncestorSearchDepth = 6;

		// The configuration of this process. Created empty (every value at its
		// built-in default) until Initialize() ran.
		static VspPaths& Get();

		// Reads the configuration. sExplicitFilePath wins when it is not empty;
		// otherwise the search described above runs. Returns false when no file was
		// found - the defaults stay in place, and the caller keeps working.
		bool Initialize(const VspString& sExplicitFilePath);

		// Where the configuration was read from; empty while it was not found.
		const VspString& GetConfigurationFilePath() const { return m_sConfigurationFilePath; }

		// True once a configuration file was read (the defaults are in use either
		// way).
		bool IsLoaded() const { return m_bIsLoaded; }

		// -------- Paths --------
		// The executable directory every relative value is resolved against.
		// Resolved when the configuration is read.
		const VspString& GetExecutableDirectory() const { return m_sExecutableDirectory; }

		// The ENGINE ROOT the second form of a relative value is resolved against:
		// the directory that holds "Engine" and "Assembly". A run started straight
		// out of the build tree has its repository there, while a staged run has no
		// such directory and keeps the path unchanged. Empty when no candidate was
		// found.
		const VspString& GetEngineRootDirectory() const { return m_sEngineRootDirectory; }

		// Resolves one configured relative path against the executable directory.
		VspString Resolve(const VspString& sRelativePath) const;
		VspString Resolve(const char* pRelativePath) const;

		// Resolves it the way an ASSET is looked up: the path as the executable
		// directory sees it first (the staged layout), then as the engine root sees
		// it (the repository's own layout). The first form that EXISTS wins; when
		// neither does, the first one is returned so the caller's error message
		// names the place the build would have staged it.
		VspString ResolveExisting(const VspString& sRelativePath, bool bIsDirectory) const;

		// One configured path by NAME, for a caller that cannot include this header
		// - the managed engine reads its directories through an export that forwards
		// to this (see Scripting/PathsExport.cpp). Returns an empty string for a
		// name this configuration does not have.
		//
		// The names are the members this file documents: "executableDirectory",
		// "shaderDirectory", "uiLayoutDirectory", "localeDirectory",
		// "fontDirectory", "logDirectory", "configurationFile",
		// "resourceDirectory", "launchConfiguration", "engineConfiguration".
		VspString GetNamedPath(const char* pPathName) const;

		// Directory holding the log file of this run.
		VspString GetLogDirectory() const;

		// -------- The engine's own configuration files --------
		// Directory launch.json and engine.json are read from: the staged
		// "Resource" directory next to the executable, or the repository's own
		// copy (Engine/Resources/Resource) for a run started out of the build
		// tree.
		VspString ResolveResourceDirectory() const;

		// <resource directory>/<file name>, the place a reader looks first.
		VspString ResolveLaunchConfigurationPath() const;
		VspString ResolveEngineConfigurationPath() const;

		// -------- The C# runtime --------
		// The .NET root that actually holds a host directory: the first candidate
		// that does, and the first one when none does (so the error message names
		// the place the stager would have used).
		VspString ResolveDotNetRoot() const;

		// <DotNetRoot>/<dotNetHostDirectoryName>, which is where nethost.dll lives.
		VspString ResolveDotNetHostDirectory() const;

		// Name of that directory ("host").
		const VspString& GetDotNetHostDirectoryName() const { return m_sDotNetHostDirectoryName; }

		// Name of the native host library a script host loads out of that
		// directory ("nethost.dll").
		const VspString& GetDotNetHostLibraryFileName() const { return m_sDotNetHostLibraryFileName; }

		// The managed assemblies the host loads, and the runtime configuration it
		// bootstraps CoreCLR with. Each is looked for in the executable directory
		// and then under every configured assembly directory.
		VspString ResolveEngineAssemblyPath() const;
		VspString ResolveGameAssemblyPath() const;
		VspString ResolveRuntimeConfigPath() const;

		// The same lookup for ANY assembly file name: an assembly a run names rather
		// than the configured game one is found the same way, so there is one rule
		// about where an assembly lives.
		VspString ResolveAssemblyPath(const VspString& sAssemblyFileName) const;

		// -------- The engine's assets --------
		// Directory the shader containers are read from.
		VspString ResolveShaderDirectory() const;

		// File name extension a compiled shader container has.
		const VspString& GetShaderContainerFileExtension() const { return m_sShaderContainerFileExtension; }

		// Directory a UI layout document is resolved against.
		VspString ResolveUiLayoutDirectory() const;

		// Directory a localisation catalog is read from, and the extension its
		// files have.
		VspString ResolveLocaleDirectory() const;
		const VspString& GetLocaleFileExtension() const { return m_sLocaleFileExtension; }

		// Directory a shipped typeface is looked for in, and the directories tried
		// when it holds none.
		VspString ResolveFontDirectory() const;
		const ArrayList<VspString>& GetFontDirectoryCandidates() const { return m_FontDirectoryCandidates; }

		// Extensions a font file may have, and the well-known system fonts probed
		// in order when no font was shipped.
		const ArrayList<VspString>& GetFontFileExtensions() const { return m_FontFileExtensions; }
		const ArrayList<VspString>& GetSystemFontFileNames() const { return m_SystemFontFileNames; }

		// The Vulkan loader, tried in order.
		const ArrayList<VspString>& GetVulkanLoaderPaths() const { return m_VulkanLoaderRelativePaths; }

		// -------- The HLSL cross compiler --------
		// What HLSLCC needs to find: the include roots that carry "vk/spirv.h",
		// the dxcompiler.dll it loads, and the builtin library a shader includes
		// as <Vsp/...>. All of them are RESOLVED paths, ready to be probed.
		struct HlslCompilerPaths
		{
			ArrayList<VspString> DxcIncludeRoots;
			ArrayList<VspString> CompilerBinaryPaths;
			ArrayList<VspString> BuiltinLibraryDirectories;
			VspString BuiltinLibraryDirectoryName;
			ArrayList<VspString> DxcRootEnvironmentVariables;
			ArrayList<VspString> VulkanSdkEnvironmentVariables;
			ArrayList<VspString> DxcIncludeSubdirectories;
			ArrayList<VspString> VulkanSdkIncludeSubdirectories;
			ArrayList<VspString> VulkanSdkBinarySubdirectories;
		};

		const HlslCompilerPaths& GetHlslCompilerPaths() const { return m_HlslCompilerPaths; }

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		VspPaths() = default;

		// Applies the built-in defaults, so a run without a configuration file is
		// still a run.
		void ApplyDefaults();

		// Finds the directory that holds "Engine" and "Assembly", by walking up
		// from the executable: the run directory of a build tree sits under the
		// repository, so the walk finds it there and stops at the first candidate
		// that has both.
		void ResolveEngineRootDirectory();

		// Finds the configuration file: the explicit path, the executable
		// directory, then every ancestor up to k_nMaxAncestorSearchDepth.
		bool FindConfigurationFile(const VspString& sExplicitFilePath, VspString& outFilePath) const;

		// Reads the file into this configuration. Missing or mistyped members keep
		// their default and are counted into outMismatchedMemberCount.
		bool ReadConfiguration(const VspString& sFilePath, uint32& outMismatchedMemberCount);

		// One string member of an object, with the default the caller keeps.
		void ReadStringMember(
			const JsonValue& object,
			const char* pMemberName,
			VspString& outValue,
			uint32& outMismatchedMemberCount) const;

		// One array-of-strings member, with the default the caller keeps.
		void ReadStringArrayMember(
			const JsonValue& object,
			const char* pMemberName,
			ArrayList<VspString>& outValues,
			uint32& outMismatchedMemberCount) const;

		// Reads the compiler block into the resolved compiler paths.
		void ReadHlslCompilerPaths(const JsonValue& pathsObject, uint32& outMismatchedMemberCount);

		VspString m_sConfigurationFilePath;
		VspString m_sExecutableDirectory;
		VspString m_sEngineRootDirectory;
		bool m_bIsLoaded = false;

		VspString m_sDotNetHostDirectoryName;
		VspString m_sDotNetHostLibraryFileName;
		VspString m_sEngineAssemblyFileName;
		VspString m_sGameAssemblyFileName;
		VspString m_sRuntimeConfigFileName;
		VspString m_sShaderDirectoryName;
		VspString m_sShaderContainerFileExtension;
		VspString m_sUiLayoutDirectoryName;
		VspString m_sLocaleDirectoryName;
		VspString m_sLocaleFileExtension;
		VspString m_sFontDirectoryName;
		VspString m_sLogDirectoryName;
		VspString m_sResourceDirectoryName;
		VspString m_sLaunchConfigurationFileName;
		VspString m_sEngineConfigurationFileName;

		ArrayList<VspString> m_DotNetRootCandidates;
		ArrayList<VspString> m_AssemblyDirectoryCandidates;
		ArrayList<VspString> m_FontDirectoryCandidates;
		ArrayList<VspString> m_FontFileExtensions;
		ArrayList<VspString> m_SystemFontFileNames;
		ArrayList<VspString> m_VulkanLoaderRelativePaths;

		HlslCompilerPaths m_HlslCompilerPaths;
	};
#pragma warning(pop)
}
