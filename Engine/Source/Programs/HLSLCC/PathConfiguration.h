#pragma once

#include <string>
#include <vector>

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// PathConfiguration
	// -------------------------------------------------------------------------
	// WHERE THE COMPILER LOOKS, read from the same YAML configuration the engine
	// reads (VspPaths.yaml / hlslcc.yaml) rather than spelled in code.
	//
	// The compiler has to find three things a build puts outside it: the include
	// root that carries "vk/spirv.h", the dxcompiler.dll it loads dynamically, and
	// the HLSL builtin library a shader reaches with "#include <Vsp/...>". Every
	// one of them used to be a literal relative path with a "..\..\.." in it; they
	// are now members of the configuration, this class is what reads them, and
	// there is NO built-in fallback left - a configuration that names none of them
	// reports that nothing was found rather than probing a path that happens to
	// exist on one developer's machine.
	//
	// The ONE name that keeps a default is the builtin library DIRECTORY name
	// ("ShaderLibrary"), because that is where the compiler's own build stages the
	// library, next to the compiler itself.
	//
	// An environment variable (VSP_DXC_ROOT, DXC_ROOT, VULKAN_SDK) and the
	// --paths / --builtin-directory options still override the file, because a
	// developer's machine and a CI image do not have to match the repository.
	//
	// Every candidate is resolved against the DIRECTORY OF THE EXECUTABLE, so the
	// same file describes a compiler running out of the build tree and one staged
	// next to the assets it compiles. Nothing throws: a file that cannot be read
	// leaves the built-in defaults in place and is reported on stderr.
	// -------------------------------------------------------------------------
	class PathConfiguration
	{
	public:
		// Reads the configuration from the given file. An empty path means "look
		// for it": the executable directory first, then the repository layout the
		// search in Defaults() describes. Returns false when no file was read - the
		// defaults are in use either way.
		bool Load(const std::string& sExplicitFilePath);

		// True once a configuration file was read.
		bool IsLoaded() const { return m_bIsLoaded; }

		// Where the configuration was read from; empty while it was not found.
		const std::string& GetConfigurationFilePath() const { return m_sConfigurationFilePath; }

		// -------- What the compiler looks for --------
		// Include roots that may carry "hlsl/vk/spirv.h", in the order they are
		// probed. Empty when the configuration names none.
		const std::vector<std::string>& GetDxcIncludeRoots() const { return m_DxcIncludeRoots; }

		// dxcompiler.dll candidates, in the order they are probed.
		const std::vector<std::string>& GetCompilerBinaryPaths() const { return m_CompilerBinaryPaths; }

		// Directories the HLSL builtin library may live in, in the order probed.
		const std::vector<std::string>& GetBuiltinLibraryDirectories() const { return m_BuiltinLibraryDirectories; }

		// Name of the builtin library directory staged next to the compiler.
		const std::string& GetBuiltinLibraryDirectoryName() const { return m_sBuiltinLibraryDirectoryName; }

		// The installations the configuration names EXPLICITLY, resolved against
		// the executable directory. Empty when the file names none, in which case
		// only the environment variables and the built-in layout locate them.
		//
		// Naming one is what a machine that keeps its SDK somewhere unusual needs:
		// the include roots and the compiler binary of that installation are then
		// probed BEFORE the built-in layout instead of after it.
		const std::string& GetDxcRoot() const { return m_sDxcRoot; }
		const std::string& GetVulkanSdkRoot() const { return m_sVulkanSdkRoot; }

		// Where SPIRV-Cross is. It is INFORMATIONAL in this build: HLSLCCLib links
		// SPIRV-Cross in, so nothing is loaded from this directory. The member is
		// read (and reported) so a build that switches to a dynamically loaded
		// SPIRV-Cross finds its path in the same file as the other two.
		const std::string& GetSpirvCrossRoot() const { return m_sSpirvCrossRoot; }

		// Sub-directories searched inside an installation for dxcompiler.dll.
		const std::vector<std::string>& GetDxcBinarySubdirectories() const { return m_DxcBinarySubdirectories; }

		// Environment variables that point at a DXC installation and at a Vulkan
		// SDK, and the members of each that are searched.
		const std::vector<std::string>& GetDxcRootEnvironmentVariables() const { return m_DxcRootEnvironmentVariables; }
		const std::vector<std::string>& GetVulkanSdkEnvironmentVariables() const { return m_VulkanSdkEnvironmentVariables; }
		const std::vector<std::string>& GetDxcIncludeSubdirectories() const { return m_DxcIncludeSubdirectories; }
		const std::vector<std::string>& GetVulkanSdkIncludeSubdirectories() const { return m_VulkanSdkIncludeSubdirectories; }
		const std::vector<std::string>& GetVulkanSdkBinarySubdirectories() const { return m_VulkanSdkBinarySubdirectories; }

		// The configuration of this compiler run. Created with the defaults, so a
		// caller may use it before Load() ran; CommandLine loads the file into it
		// before anything else happens.
		static PathConfiguration& Get();

	private:
		// Applies the built-in defaults: the layout the repository ships.
		void ApplyDefaults();

		// Folds a named installation's sub-directories into the include roots and
		// the compiler binary candidates, ahead of everything else.
		void PrependNamedInstallationPaths();

		// Resolves a configured relative path against the executable directory,
		// folding its ".." segments away.
		static std::string ResolveAgainstExecutableDirectory(const std::string& sRelativePath);

		bool m_bIsLoaded = false;
		std::string m_sConfigurationFilePath;

		std::vector<std::string> m_DxcIncludeRoots;
		std::vector<std::string> m_CompilerBinaryPaths;
		std::vector<std::string> m_BuiltinLibraryDirectories;
		std::string m_sBuiltinLibraryDirectoryName;

		std::vector<std::string> m_DxcRootEnvironmentVariables;
		std::vector<std::string> m_VulkanSdkEnvironmentVariables;
		std::vector<std::string> m_DxcIncludeSubdirectories;
		std::vector<std::string> m_VulkanSdkIncludeSubdirectories;
		std::vector<std::string> m_VulkanSdkBinarySubdirectories;
		std::vector<std::string> m_DxcBinarySubdirectories;

		std::string m_sDxcRoot;
		std::string m_sVulkanSdkRoot;
		std::string m_sSpirvCrossRoot;
	};
}
