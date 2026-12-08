#include "Core/RuntimePCH.h"

#include "Core/Config.h"
#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Core/PlatformMisc.h"
#include "Resource/VspPaths.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VspPaths";

	// The key the VspPaths.yaml document is stored under in Core/Config.
	static constexpr const char* k_pConfigFileKey = "VspPaths.yaml";

	namespace
	{
		// Appends one raw (unresolved) value read from the document. A missing
		// member is recorded so Initialize can report the WHOLE list at once instead
		// of one log line per key.
		bool RequireString(
			Config& config,
			const char* pKey,
			String& outValue,
			ArrayList<String>& outMissingKeys)
		{
			if (!config.Has(k_pConfigFileKey, pKey))
			{
				outMissingKeys.Add(String(pKey));
				return false;
			}

			const String sValue = config.GetString(k_pConfigFileKey, pKey);
			if (sValue.IsEmpty())
			{
				outMissingKeys.Add(String(pKey));
				return false;
			}

			outValue = sValue;
			return true;
		}

		bool RequireStringArray(
			Config& config,
			const char* pKey,
			ArrayList<String>& outValues,
			ArrayList<String>& outMissingKeys)
		{
			if (!config.Has(k_pConfigFileKey, pKey))
			{
				outMissingKeys.Add(String(pKey));
				return false;
			}

			const ArrayList<String> values = config.GetStringArray(k_pConfigFileKey, pKey);
			if (values.IsEmpty())
			{
				outMissingKeys.Add(String(pKey));
				return false;
			}

			outValues = values;
			return true;
		}
	}

	VspPaths& VspPaths::Get()
	{
		// The registry owns this service: it is created here on first use,
		// reports a lookup from any thread but the one that created it, and is
		// destroyed explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<VspPaths>("VspPaths");
	}

	// -------------------------------------------------------------------------
	// Reading the configuration
	// -------------------------------------------------------------------------

	bool VspPaths::FindConfigurationFile(const String& sExplicitFilePath, String& outFilePath) const
	{
		outFilePath = String();

		// 1. An explicit path wins: it is what a build tool or a test hands over.
		if (!sExplicitFilePath.IsEmpty())
		{
			if (PlatformMisc::DoesFileExist(sExplicitFilePath))
			{
				outFilePath = sExplicitFilePath;
				return true;
			}
			LOG_WARNING(kLogTag, "The configuration file '{}' does not exist.", sExplicitFilePath.GetData());
		}

		if (m_sExecutableDirectory.IsEmpty())
		{
			return false;
		}

		// 2. The copy next to the executable: what a staged run directory ships.
		const String sBesideExecutable = VspPathBuilder(m_sExecutableDirectory).ToPathWith(k_pConfigurationFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			outFilePath = sBesideExecutable;
			return true;
		}

		// 3. The copy the REPOSITORY keeps, found by walking up: a run started
		//    straight out of the build tree has no copy of its own.
		String sAncestorDirectory = m_sExecutableDirectory;
		for (uint32 uDepth = 0; uDepth < k_nMaxAncestorSearchDepth; ++uDepth)
		{
			VspPathBuilder candidate(sAncestorDirectory);
			candidate.Append(k_pRepositoryConfigurationRelativePath);
			const String sCandidatePath = candidate.ToPathWith(k_pConfigurationFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				outFilePath = sCandidatePath;
				return true;
			}

			const String sParentDirectory = PlatformMisc::GetParentDirectoryPath(sAncestorDirectory);
			if (sParentDirectory.IsEmpty() || sParentDirectory.Equals(sAncestorDirectory))
			{
				break;   // The walk reached the root.
			}
			sAncestorDirectory = sParentDirectory;
		}

		return false;
	}

	bool VspPaths::Initialize(const String& sExplicitFilePath)
	{
		m_bIsLoaded = false;
		m_sConfigurationFilePath = String();
		m_sExecutableDirectory = PlatformMisc::GetExecutableDirectoryPath();
		ResolveEngineRootDirectory();

		String sFilePath;
		if (!FindConfigurationFile(sExplicitFilePath, sFilePath))
		{
			LOG_ERROR(kLogTag,
				"No path configuration '{}' was found (looked next to the executable {} and under Config/ of its parents); "
				"the engine cannot run without it.",
				k_pConfigurationFileName, m_sExecutableDirectory.GetData());
			return false;
		}

		// The document is loaded into Core/Config under its own file name, so every
		// other module reads the SAME parsed copy through Config rather than
		// re-parsing the file (or shipping a second set of defaults).
		Config& config = Config::Get();
		String sErrorText;
		if (!config.LoadFileAtPath(k_pConfigFileKey, sFilePath, sErrorText))
		{
			LOG_ERROR(kLogTag, "The path configuration '{}' could not be read: {}",
				sFilePath.GetData(), sErrorText.GetData());
			return false;
		}

		ArrayList<String> missingKeys;
		if (!ReadConfiguration(sFilePath, missingKeys))
		{
			String sMissingList;
			for (size_t nKeyIndex = 0; nKeyIndex < missingKeys.GetSize(); ++nKeyIndex)
			{
				if (!sMissingList.IsEmpty())
				{
					sMissingList.Append(", ");
				}
				sMissingList.Append(missingKeys[nKeyIndex]);
			}
			LOG_ERROR(kLogTag,
				"The path configuration '{}' is missing {} required member(s): {}; the engine cannot run with it.",
				sFilePath.GetData(), static_cast<uint32>(missingKeys.GetSize()), sMissingList.GetData());
			return false;
		}

		m_sConfigurationFilePath = sFilePath;
		m_bIsLoaded = true;
		LOG_INFO(kLogTag, "Path configuration '{}' loaded (executable directory {}).",
			sFilePath.GetData(), m_sExecutableDirectory.GetData());
		return true;
	}

	bool VspPaths::ReadConfiguration(const String& sFilePath, ArrayList<String>& outMissingKeys)
	{
		outMissingKeys.Clear();
		Config& config = Config::Get();

		// -------- The C# runtime --------
		RequireStringArray(config, "paths.dotNetRootCandidates", m_DotNetRootCandidates, outMissingKeys);
		RequireString(config, "paths.dotNetHostDirectoryName", m_sDotNetHostDirectoryName, outMissingKeys);
		RequireString(config, "paths.dotNetHostLibraryFileName", m_sDotNetHostLibraryFileName, outMissingKeys);
		RequireString(config, "paths.engineAssemblyFileName", m_sEngineAssemblyFileName, outMissingKeys);
		RequireString(config, "paths.gameAssemblyFileName", m_sGameAssemblyFileName, outMissingKeys);
		RequireString(config, "paths.runtimeConfigFileName", m_sRuntimeConfigFileName, outMissingKeys);
		RequireStringArray(config, "paths.assemblyDirectoryCandidates", m_AssemblyDirectoryCandidates, outMissingKeys);

		// -------- The engine's assets --------
		RequireString(config, "paths.shaderDirectoryName", m_sShaderDirectoryName, outMissingKeys);
		RequireString(config, "paths.shaderContainerFileExtension", m_sShaderContainerFileExtension, outMissingKeys);
		RequireString(config, "paths.uiLayoutDirectoryName", m_sUiLayoutDirectoryName, outMissingKeys);
		RequireString(config, "paths.localeDirectoryName", m_sLocaleDirectoryName, outMissingKeys);
		RequireString(config, "paths.localeFileExtension", m_sLocaleFileExtension, outMissingKeys);
		RequireString(config, "paths.fontDirectoryName", m_sFontDirectoryName, outMissingKeys);
		RequireStringArray(config, "paths.fontDirectoryCandidates", m_FontDirectoryCandidates, outMissingKeys);
		RequireStringArray(config, "paths.fontFileExtensions", m_FontFileExtensions, outMissingKeys);
		RequireStringArray(config, "paths.systemFontFileNames", m_SystemFontFileNames, outMissingKeys);
		RequireString(config, "paths.logDirectoryName", m_sLogDirectoryName, outMissingKeys);

		// -------- The engine's own configuration files --------
		// launch.yaml has NO key here: the document is deleted rather than loaded
		// (see the decision note in VspPaths.h), so the path configuration cannot
		// name a file nothing reads.
		RequireString(config, "paths.resourceDirectoryName", m_sResourceDirectoryName, outMissingKeys);
		RequireString(config, "paths.engineConfigurationFileName", m_sEngineConfigurationFileName, outMissingKeys);
		RequireStringArray(config, "paths.vulkanLoaderRelativePaths", m_VulkanLoaderRelativePaths, outMissingKeys);

		// -------- The HLSL cross compiler --------
		// Read RAW here and RESOLVE below: a configured path is relative to the
		// executable directory, and the compiler consumes ready-to-probe paths.
		ArrayList<String> rawDxcIncludeRoots;
		ArrayList<String> rawCompilerBinaryPaths;
		ArrayList<String> rawBuiltinLibraryDirectories;
		RequireStringArray(config, "paths.hlslCompiler.dxcIncludeRoots", rawDxcIncludeRoots, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.compilerBinaryRelativePaths", rawCompilerBinaryPaths, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.builtinLibraryRelativePaths", rawBuiltinLibraryDirectories, outMissingKeys);
		RequireString(config, "paths.hlslCompiler.builtinLibraryDirectoryName",
			m_HlslCompilerPaths.BuiltinLibraryDirectoryName, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.dxcRootEnvironmentVariables",
			m_HlslCompilerPaths.DxcRootEnvironmentVariables, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.vulkanSdkEnvironmentVariables",
			m_HlslCompilerPaths.VulkanSdkEnvironmentVariables, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.dxcIncludeSubdirectories",
			m_HlslCompilerPaths.DxcIncludeSubdirectories, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.vulkanSdkIncludeSubdirectories",
			m_HlslCompilerPaths.VulkanSdkIncludeSubdirectories, outMissingKeys);
		RequireStringArray(config, "paths.hlslCompiler.vulkanSdkBinarySubdirectories",
			m_HlslCompilerPaths.VulkanSdkBinarySubdirectories, outMissingKeys);

		m_HlslCompilerPaths.DxcIncludeRoots.Clear();
		for (size_t nIndex = 0; nIndex < rawDxcIncludeRoots.GetSize(); ++nIndex)
		{
			m_HlslCompilerPaths.DxcIncludeRoots.Add(Resolve(rawDxcIncludeRoots[nIndex]));
		}
		m_HlslCompilerPaths.CompilerBinaryPaths.Clear();
		for (size_t nIndex = 0; nIndex < rawCompilerBinaryPaths.GetSize(); ++nIndex)
		{
			m_HlslCompilerPaths.CompilerBinaryPaths.Add(Resolve(rawCompilerBinaryPaths[nIndex]));
		}
		m_HlslCompilerPaths.BuiltinLibraryDirectories.Clear();
		for (size_t nIndex = 0; nIndex < rawBuiltinLibraryDirectories.GetSize(); ++nIndex)
		{
			m_HlslCompilerPaths.BuiltinLibraryDirectories.Add(Resolve(rawBuiltinLibraryDirectories[nIndex]));
		}

		// A member that is present but a wrong TYPE is reported by Config itself;
		// the list filled above is what makes Initialize fail, so "the file was
		// found but describes no layout" is fatal rather than a silent fallback.
		return outMissingKeys.IsEmpty();
	}

	// -------------------------------------------------------------------------
	// Resolving
	// -------------------------------------------------------------------------

	String VspPaths::Resolve(const String& sRelativePath) const
	{
		if (sRelativePath.IsEmpty())
		{
			return String();
		}
		if (m_sExecutableDirectory.IsEmpty())
		{
			return sRelativePath;
		}

		VspPathBuilder builder(m_sExecutableDirectory);
		builder.Append(sRelativePath);
		return builder.ToPath();
	}

	String VspPaths::Resolve(const char* pRelativePath) const
	{
		return Resolve(String(pRelativePath));
	}

	String VspPaths::ResolveExisting(const String& sRelativePath, bool bIsDirectory) const
	{
		if (sRelativePath.IsEmpty())
		{
			return String();
		}

		// The form the executable directory gives it: that is where a staged run
		// keeps the asset.
		const String sBesideExecutable = Resolve(sRelativePath);
		const bool bExistsBesideExecutable = bIsDirectory
			? PlatformMisc::DoesDirectoryExist(sBesideExecutable)
			: PlatformMisc::DoesFileExist(sBesideExecutable);
		if (bExistsBesideExecutable)
		{
			return sBesideExecutable;
		}

		// Otherwise the form the ENGINE ROOT gives it: a run started out of the
		// build tree finds the repository's own copy there (a font the project
		// keeps in Engine/Resources, for one).
		if (!m_sEngineRootDirectory.IsEmpty())
		{
			VspPathBuilder rootBuilder(m_sEngineRootDirectory);
			rootBuilder.Append(sRelativePath);
			const String sUnderEngineRoot = rootBuilder.ToPath();

			const bool bExistsUnderEngineRoot = bIsDirectory
				? PlatformMisc::DoesDirectoryExist(sUnderEngineRoot)
				: PlatformMisc::DoesFileExist(sUnderEngineRoot);
			if (bExistsUnderEngineRoot)
			{
				return sUnderEngineRoot;
			}
		}

		// Neither exists: the executable-relative form is what a caller's error
		// message should name.
		return sBesideExecutable;
	}

	void VspPaths::ResolveEngineRootDirectory()
	{
		m_sEngineRootDirectory = String();
		if (m_sExecutableDirectory.IsEmpty())
		{
			return;
		}

		// The repository root is the directory that holds the engine's own source
		// tree ("Engine") AND the game's ("Assembly"). A run directory has neither,
		// so the walk simply ends without an answer and every path keeps the
		// executable-relative form.
		String sCandidateDirectory = m_sExecutableDirectory;
		for (uint32 uDepth = 0; uDepth < k_nMaxAncestorSearchDepth; ++uDepth)
		{
			const bool bHasEngineDirectory =
				PlatformMisc::DoesDirectoryExist(VspPathBuilder(sCandidateDirectory).ToPathWith("Engine"));
			const bool bHasAssemblyDirectory =
				PlatformMisc::DoesDirectoryExist(VspPathBuilder(sCandidateDirectory).ToPathWith("Assembly"));
			if (bHasEngineDirectory && bHasAssemblyDirectory)
			{
				m_sEngineRootDirectory = sCandidateDirectory;
				return;
			}

			const String sParentDirectory = PlatformMisc::GetParentDirectoryPath(sCandidateDirectory);
			if (sParentDirectory.IsEmpty() || sParentDirectory.Equals(sCandidateDirectory))
			{
				return;
			}
			sCandidateDirectory = sParentDirectory;
		}
	}

	String VspPaths::GetNamedPath(const char* pPathName) const
	{
		// The ABI/interop wrapper (see the header): the export's contract is an
		// empty string for an unknown name, so the bool is deliberately dropped
		// here. TryGetNamedPath logs the one error; this form adds none.
		String sPath;
		TryGetNamedPath(pPathName, sPath);
		return sPath;
	}

	bool VspPaths::TryGetNamedPath(const char* pPathName, String& outPath) const
	{
		outPath = String();

		if (pPathName == nullptr || pPathName[0] == '\0')
		{
			// One error, like any other unknown name: an empty name cannot match a
			// member either, and the caller learns it from the return value.
			LOG_ERROR(kLogTag, "A named-path lookup was asked for no name; the path configuration has no such member.");
			return false;
		}

		const String sPathName(pPathName);
		if (sPathName.Equals("executableDirectory"))
		{
			outPath = m_sExecutableDirectory;
			return true;
		}
		if (sPathName.Equals("configurationFile"))
		{
			outPath = m_sConfigurationFilePath;
			return true;
		}
		if (sPathName.Equals("shaderDirectory"))
		{
			outPath = ResolveShaderDirectory();
			return true;
		}
		if (sPathName.Equals("uiLayoutDirectory"))
		{
			outPath = ResolveUiLayoutDirectory();
			return true;
		}
		if (sPathName.Equals("localeDirectory"))
		{
			outPath = ResolveLocaleDirectory();
			return true;
		}
		if (sPathName.Equals("fontDirectory"))
		{
			outPath = ResolveFontDirectory();
			return true;
		}
		if (sPathName.Equals("logDirectory"))
		{
			outPath = GetLogDirectory();
			return true;
		}
		if (sPathName.Equals("resourceDirectory"))
		{
			outPath = ResolveResourceDirectory();
			return true;
		}
		if (sPathName.Equals("engineConfiguration"))
		{
			outPath = ResolveEngineConfigurationPath();
			return true;
		}
		if (sPathName.Equals("engineAssembly"))
		{
			outPath = ResolveEngineAssemblyPath();
			return true;
		}
		if (sPathName.Equals("gameAssembly"))
		{
			outPath = ResolveGameAssemblyPath();
			return true;
		}
		if (sPathName.Equals("runtimeConfig"))
		{
			outPath = ResolveRuntimeConfigPath();
			return true;
		}
		if (sPathName.Equals("dotNetRoot"))
		{
			outPath = ResolveDotNetRoot();
			return true;
		}

		LOG_ERROR(kLogTag,
			"The path configuration has no member called '{}'; ask for a name VspPaths.h documents (an added path needs a member here).",
			pPathName);
		return false;
	}

	String VspPaths::GetLogDirectory() const
	{
		return Resolve(m_sLogDirectoryName);
	}

	String VspPaths::ResolveDotNetRoot() const
	{
		for (size_t nCandidateIndex = 0; nCandidateIndex < m_DotNetRootCandidates.GetSize(); ++nCandidateIndex)
		{
			const String sCandidateRoot = Resolve(m_DotNetRootCandidates[nCandidateIndex]);

			VspPathBuilder hostProbe(sCandidateRoot);
			hostProbe.Append(m_sDotNetHostDirectoryName);
			if (PlatformMisc::DoesDirectoryExist(hostProbe.ToPath()))
			{
				return sCandidateRoot;
			}
		}

		// Nothing matched. Every candidate is configuration; returning the first
		// one anyway would hand back a path nothing lives at. The caller reports
		// the empty answer (the run cannot start without a .NET runtime).
		return String();
	}

	String VspPaths::ResolveDotNetHostDirectory() const
	{
		VspPathBuilder builder(ResolveDotNetRoot());
		builder.Append(m_sDotNetHostDirectoryName);
		return builder.ToPath();
	}

	String VspPaths::ResolveEngineAssemblyPath() const
	{
		// The executable directory first: that is where a staged run keeps it.
		const String sBesideExecutable =
			VspPathBuilder(m_sExecutableDirectory).ToPathWith(m_sEngineAssemblyFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			return sBesideExecutable;
		}

		for (size_t nDirectoryIndex = 0; nDirectoryIndex < m_AssemblyDirectoryCandidates.GetSize(); ++nDirectoryIndex)
		{
			VspPathBuilder builder(Resolve(m_AssemblyDirectoryCandidates[nDirectoryIndex]));
			const String sCandidatePath = builder.ToPathWith(m_sEngineAssemblyFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				return sCandidatePath;
			}
		}

		// Not there: hand back the staged location so the failure names it.
		return sBesideExecutable;
	}

	String VspPaths::ResolveGameAssemblyPath() const
	{
		return ResolveAssemblyPath(m_sGameAssemblyFileName);
	}

	String VspPaths::ResolveAssemblyPath(const String& sAssemblyFileName) const
	{
		const String sBesideExecutable =
			VspPathBuilder(m_sExecutableDirectory).ToPathWith(sAssemblyFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			return sBesideExecutable;
		}

		for (size_t nDirectoryIndex = 0; nDirectoryIndex < m_AssemblyDirectoryCandidates.GetSize(); ++nDirectoryIndex)
		{
			VspPathBuilder builder(Resolve(m_AssemblyDirectoryCandidates[nDirectoryIndex]));
			const String sCandidatePath = builder.ToPathWith(sAssemblyFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				return sCandidatePath;
			}
		}

		return sBesideExecutable;
	}

	String VspPaths::ResolveRuntimeConfigPath() const
	{
		const String sBesideExecutable =
			VspPathBuilder(m_sExecutableDirectory).ToPathWith(m_sRuntimeConfigFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			return sBesideExecutable;
		}

		for (size_t nDirectoryIndex = 0; nDirectoryIndex < m_AssemblyDirectoryCandidates.GetSize(); ++nDirectoryIndex)
		{
			VspPathBuilder builder(Resolve(m_AssemblyDirectoryCandidates[nDirectoryIndex]));
			const String sCandidatePath = builder.ToPathWith(m_sRuntimeConfigFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				return sCandidatePath;
			}
		}

		return sBesideExecutable;
	}

	String VspPaths::ResolveShaderDirectory() const
	{
		return ResolveExisting(m_sShaderDirectoryName, true);
	}

	String VspPaths::ResolveUiLayoutDirectory() const
	{
		return ResolveExisting(m_sUiLayoutDirectoryName, true);
	}

	String VspPaths::ResolveLocaleDirectory() const
	{
		return ResolveExisting(m_sLocaleDirectoryName, true);
	}

	String VspPaths::ResolveFontDirectory() const
	{
		return ResolveExisting(m_sFontDirectoryName, true);
	}

	String VspPaths::ResolveResourceDirectory() const
	{
		return ResolveExisting(m_sResourceDirectoryName, true);
	}

	String VspPaths::ResolveEngineConfigurationPath() const
	{
		return VspPathBuilder(ResolveResourceDirectory()).ToPathWith(m_sEngineConfigurationFileName);
	}
}
