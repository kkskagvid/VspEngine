#pragma once

#include <cstdint>
#include <string>
#include <vector>

// -------------------------------------------------------------------------
// BuildToolPathConfiguration
// -------------------------------------------------------------------------
// WHERE THE BUILD TOOL LOOKS, read from the same JSON file the engine reads
// (VspPaths.json) rather than spelled in code.
//
// Everything the stager used to know as a literal - the solution file, the
// directory the C# runtime is staged from, where vswhere and MSBuild live, and
// which files and directories are staged into a run directory - is a member of
// that file now. A project that builds somewhere else, or with another Visual
// Studio, changes data instead of code.
//
// Every relative path is read relative to the REPOSITORY ROOT (or, for the
// runtime source, relative to the root as well), because that is what the
// stager works from. Nothing throws: a member that is not there keeps the
// built-in default, and the file is reported on stderr.
// -------------------------------------------------------------------------
class BuildToolPathConfiguration
{
public:
	// One entry of the "stagedFiles" / "stagedDirectories" lists.
	struct StageEntry
	{
		std::wstring Name;                 // The name it has inside the run directory.
		std::wstring SourceRelativePath;   // Where it comes from, relative to the repository root.
	};

	// Reads the configuration from the given file. An empty path means "search
	// for it": the repository root the tool was given, then next to the
	// executable. Returns false when no file was read - the defaults are in use
	// either way.
	bool Load(const std::wstring& sExplicitFilePath, const std::wstring& sRepositoryRoot);

	bool IsLoaded() const { return m_bIsLoaded; }
	const std::wstring& GetConfigurationFilePath() const { return m_sConfigurationFilePath; }

	// Name of the solution the tool builds.
	const std::wstring& GetSolutionFileName() const { return m_sSolutionFileName; }

	// Directories the C# runtime is staged from, relative to the repository root,
	// in the order they are probed.
	const std::vector<std::wstring>& GetRuntimeSourceRelativePaths() const { return m_RuntimeSourceRelativePaths; }

	// Where the runtime is STAGED, relative to the repository root. The engine
	// looks for it there through its own configuration, so the two have to name
	// the same place: this is the stager's half of that contract.
	const std::wstring& GetRuntimeStagedRelativePath() const { return m_sRuntimeStagedRelativePath; }

	// vswhere, relative to the "Program Files (x86)" directory.
	const std::wstring& GetVswhereRelativePath() const { return m_sVswhereRelativePath; }

	// MSBuild, relative to the "Program Files" directory, in the order probed.
	const std::vector<std::wstring>& GetMSBuildRelativePaths() const { return m_MSBuildRelativePaths; }

	// The directory builds write into, relative to the repository root, and its
	// name inside the repository: the run directory is
	// "<repository root>\<binaries subdirectory>\<config>_<platform>".
	const std::wstring& GetBinariesRelativePath() const { return m_sBinariesRelativePath; }
	const std::wstring& GetBinariesSubdirectory() const { return m_sBinariesSubdirectory; }

	// Files and directories the configuration adds to the staging plan, on top of
	// the executables and companion files the tool always stages.
	const std::vector<StageEntry>& GetStagedFiles() const { return m_StagedFiles; }
	const std::vector<StageEntry>& GetStagedDirectories() const { return m_StagedDirectories; }

	// Directories the SHADER SOURCES are read from, relative to the repository
	// root, in the order they are probed. The shader step compiles every .vsf of
	// the first one that exists.
	const std::vector<std::wstring>& GetShaderSourceRelativePaths() const { return m_ShaderSourceRelativePaths; }

	// Name of the HLSL cross compiler the shader step runs. It is looked up next
	// to the tool (and the run directory stages it there), so a name is enough.
	const std::wstring& GetShaderCompilerFileName() const { return m_sShaderCompilerFileName; }

	// Name of the directory inside the run directory the compiled shaders are
	// written to. The engine reads its shaders from exactly this name.
	const std::wstring& GetShaderOutputDirectoryName() const { return m_sShaderOutputDirectoryName; }

	// The configuration of this run. Created with the defaults.
	static BuildToolPathConfiguration& Get();

	// Turns a path relative to the repository root into an absolute one.
	static std::wstring JoinWithRepositoryRoot(const std::wstring& sRepositoryRoot, const std::wstring& sRelativePath);

private:
	// Applies the built-in defaults: the layout the repository ships.
	void ApplyDefaults();

	bool m_bIsLoaded = false;
	std::wstring m_sConfigurationFilePath;

	std::wstring m_sSolutionFileName;
	std::vector<std::wstring> m_RuntimeSourceRelativePaths;
	std::wstring m_sRuntimeStagedRelativePath;
	std::wstring m_sVswhereRelativePath;
	std::vector<std::wstring> m_MSBuildRelativePaths;
	std::wstring m_sBinariesRelativePath;
	std::wstring m_sBinariesSubdirectory;
	std::vector<StageEntry> m_StagedFiles;
	std::vector<StageEntry> m_StagedDirectories;

	std::vector<std::wstring> m_ShaderSourceRelativePaths;
	std::wstring m_sShaderCompilerFileName;
	std::wstring m_sShaderOutputDirectoryName;
};
