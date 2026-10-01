#pragma once

#include <string>
#include <vector>

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// PathConfiguration
	// -------------------------------------------------------------------------
	// WHERE THE COMPILER LOOKS, read from the same JSON file the engine reads
	// (VspPaths.json) rather than spelled in code.
	//
	// The compiler has to find three things a build puts outside it: the include
	// root that carries "vk/spirv.h", the dxcompiler.dll it loads dynamically, and
	// the HLSL builtin library a shader reaches with "#include <Vsp/...>". Every
	// one of them used to be a literal relative path with a "..\..\.." in it; they
	// are now members of the configuration, and this class is what reads them.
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
	};
}
