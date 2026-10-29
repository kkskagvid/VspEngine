#include "Core/RuntimePCH.h"

#include "Core/PlatformMisc.h"
#include "Resource/VspPaths.h"
#include "Core/EngineServices.h"
#include "Core/Json/JsonReader.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VspPaths";

	namespace
	{
		// Default of every configured value. They describe the layout the
		// repository ships, so a run whose configuration file is missing or
		// half-written still finds what the stager put next to the executable.
		const char* const k_pDefaultDotNetRootCandidates[] =
		{
			// A self-contained run directory carries the runtime itself.
			"Binaries\\dotnet\\runtime10.0.10",
			// A run started out of the build tree uses the repository's copy.
			"..\\..\\..\\..\\Engine\\Binaries\\dotnet\\runtime\\10.0.10",
			".\\Engine\\Binaries\\dotnet\\runtime\\10.0.10",
			"Binaries\\dotnet\\runtime\\10.0.10",
		};
		const char* const k_pDefaultDotNetHostDirectoryName = "host";
		const char* const k_pDefaultDotNetHostLibraryFileName = "nethost.dll";

		const char* const k_pDefaultEngineAssemblyFileName = "Engine.Managed.dll";
		const char* const k_pDefaultGameAssemblyFileName = "GameAssembly.dll";
		const char* const k_pDefaultRuntimeConfigFileName = "Launch.runtimeconfig.json";
		const char* const k_pDefaultAssemblyDirectoryCandidates[] = { "." };

		const char* const k_pDefaultShaderDirectoryName = "Shaders";
		const char* const k_pDefaultShaderContainerFileExtension = ".vsfo";

		const char* const k_pDefaultUiLayoutDirectoryName = "Ui";
		const char* const k_pDefaultLocaleDirectoryName = "Locales";
		const char* const k_pDefaultLocaleFileExtension = ".json";

		const char* const k_pDefaultFontDirectoryName = "Fonts";
		const char* const k_pDefaultFontDirectoryCandidates[] =
		{
			"..\\..\\..\\..\\Engine\\Resources\\Fonts",
			".\\Engine\\Resources\\Fonts",
		};
		const char* const k_pDefaultFontFileExtensions[] = { ".ttf", ".otf" };
		const char* const k_pDefaultSystemFontFileNames[] =
		{
			"msyh.ttc", "msyh.ttf", "simhei.ttf", "simsun.ttc", "meiryo.ttc",
			"malgun.ttf", "segoeui.ttf", "arial.ttf", "seguisym.ttf",
		};

		const char* const k_pDefaultLogDirectoryName = ".";

		// The engine's own configuration directory and the files in it. The
		// directory is an ASSET like the others (resolved against the executable
		// directory, then against the repository root), so a run started out of
		// the build tree reads the repository's own copy.
		const char* const k_pDefaultResourceDirectoryName = "Resource";

		const char* const k_pDefaultVulkanLoaderRelativePaths[] =
		{
			"..\\..\\..\\..\\Engine\\Source\\Thirdparty\\Vulkan\\Bin\\vulkan-1.dll",
			"vulkan-1.dll",
		};

		const char* const k_pDefaultDxcIncludeRoots[] =
		{
			"..\\..\\..\\..\\Engine\\Source\\Thirdparty\\dxc\\inc",
			".\\Engine\\Source\\Thirdparty\\dxc\\inc",
		};
		const char* const k_pDefaultCompilerBinaryRelativePaths[] =
		{
			"..\\..\\..\\..\\Engine\\Source\\Thirdparty\\dxc\\bin\\dxcompiler.dll",
			".\\Engine\\Source\\Thirdparty\\dxc\\bin\\dxcompiler.dll",
			"dxcompiler.dll",
		};
		const char* const k_pDefaultBuiltinLibraryDirectoryName = "Builtin";
		const char* const k_pDefaultBuiltinLibraryRelativePaths[] =
		{
			"..\\..\\..\\..\\Engine\\Shaders\\Builtin",
			"Builtin",
		};
		const char* const k_pDefaultDxcRootEnvironmentVariables[] = { "VSP_DXC_ROOT", "DXC_ROOT" };
		const char* const k_pDefaultVulkanSdkEnvironmentVariables[] = { "VULKAN_SDK" };
		const char* const k_pDefaultDxcIncludeSubdirectories[] = { "inc" };
		const char* const k_pDefaultVulkanSdkIncludeSubdirectories[] = { "Include\\dxc", "Include" };
		const char* const k_pDefaultVulkanSdkBinarySubdirectories[] = { "Bin" };

		// True for a member name the configuration treats as a comment. A member
		// whose name starts with '_' is documentation inside the JSON, so a reader
		// skips it instead of reporting an unknown key - and a section that is
		// nothing but comments counts as no section at all.
		bool IsCommentMemberName(const VspString& sMemberName)
		{
			const char* pText = sMemberName.GetData();
			return pText != nullptr && pText[0] == '_';
		}

		// Appends a null-terminated list of defaults to an array.
		void AppendDefaults(ArrayList<VspString>& outValues, const char* const* ppDefaults, size_t nDefaultCount)
		{
			for (size_t nIndex = 0; nIndex < nDefaultCount; ++nIndex)
			{
				outValues.Add(VspString(ppDefaults[nIndex]));
			}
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
	// Defaults
	// -------------------------------------------------------------------------

	void VspPaths::ApplyDefaults()
	{
		m_sDotNetHostDirectoryName = k_pDefaultDotNetHostDirectoryName;
		m_sDotNetHostLibraryFileName = k_pDefaultDotNetHostLibraryFileName;
		m_sEngineAssemblyFileName = k_pDefaultEngineAssemblyFileName;
		m_sGameAssemblyFileName = k_pDefaultGameAssemblyFileName;
		m_sRuntimeConfigFileName = k_pDefaultRuntimeConfigFileName;
		m_sShaderDirectoryName = k_pDefaultShaderDirectoryName;
		m_sShaderContainerFileExtension = k_pDefaultShaderContainerFileExtension;
		m_sUiLayoutDirectoryName = k_pDefaultUiLayoutDirectoryName;
		m_sLocaleDirectoryName = k_pDefaultLocaleDirectoryName;
		m_sLocaleFileExtension = k_pDefaultLocaleFileExtension;
		m_sFontDirectoryName = k_pDefaultFontDirectoryName;
		m_sLogDirectoryName = k_pDefaultLogDirectoryName;
		m_sResourceDirectoryName = k_pDefaultResourceDirectoryName;
		m_sLaunchConfigurationFileName = k_pLaunchConfigurationFileName;
		m_sEngineConfigurationFileName = k_pEngineConfigurationFileName;

		m_DotNetRootCandidates.Clear();
		AppendDefaults(m_DotNetRootCandidates, k_pDefaultDotNetRootCandidates,
			sizeof(k_pDefaultDotNetRootCandidates) / sizeof(k_pDefaultDotNetRootCandidates[0]));

		m_AssemblyDirectoryCandidates.Clear();
		AppendDefaults(m_AssemblyDirectoryCandidates, k_pDefaultAssemblyDirectoryCandidates,
			sizeof(k_pDefaultAssemblyDirectoryCandidates) / sizeof(k_pDefaultAssemblyDirectoryCandidates[0]));

		m_FontDirectoryCandidates.Clear();
		AppendDefaults(m_FontDirectoryCandidates, k_pDefaultFontDirectoryCandidates,
			sizeof(k_pDefaultFontDirectoryCandidates) / sizeof(k_pDefaultFontDirectoryCandidates[0]));

		m_FontFileExtensions.Clear();
		AppendDefaults(m_FontFileExtensions, k_pDefaultFontFileExtensions,
			sizeof(k_pDefaultFontFileExtensions) / sizeof(k_pDefaultFontFileExtensions[0]));

		m_SystemFontFileNames.Clear();
		AppendDefaults(m_SystemFontFileNames, k_pDefaultSystemFontFileNames,
			sizeof(k_pDefaultSystemFontFileNames) / sizeof(k_pDefaultSystemFontFileNames[0]));

		m_VulkanLoaderRelativePaths.Clear();
		AppendDefaults(m_VulkanLoaderRelativePaths, k_pDefaultVulkanLoaderRelativePaths,
			sizeof(k_pDefaultVulkanLoaderRelativePaths) / sizeof(k_pDefaultVulkanLoaderRelativePaths[0]));

		m_HlslCompilerPaths = HlslCompilerPaths();
		AppendDefaults(m_HlslCompilerPaths.DxcIncludeRoots, k_pDefaultDxcIncludeRoots,
			sizeof(k_pDefaultDxcIncludeRoots) / sizeof(k_pDefaultDxcIncludeRoots[0]));
		AppendDefaults(m_HlslCompilerPaths.CompilerBinaryPaths, k_pDefaultCompilerBinaryRelativePaths,
			sizeof(k_pDefaultCompilerBinaryRelativePaths) / sizeof(k_pDefaultCompilerBinaryRelativePaths[0]));
		AppendDefaults(m_HlslCompilerPaths.BuiltinLibraryDirectories, k_pDefaultBuiltinLibraryRelativePaths,
			sizeof(k_pDefaultBuiltinLibraryRelativePaths) / sizeof(k_pDefaultBuiltinLibraryRelativePaths[0]));
		m_HlslCompilerPaths.BuiltinLibraryDirectoryName = k_pDefaultBuiltinLibraryDirectoryName;
		AppendDefaults(m_HlslCompilerPaths.DxcRootEnvironmentVariables, k_pDefaultDxcRootEnvironmentVariables,
			sizeof(k_pDefaultDxcRootEnvironmentVariables) / sizeof(k_pDefaultDxcRootEnvironmentVariables[0]));
		AppendDefaults(m_HlslCompilerPaths.VulkanSdkEnvironmentVariables, k_pDefaultVulkanSdkEnvironmentVariables,
			sizeof(k_pDefaultVulkanSdkEnvironmentVariables) / sizeof(k_pDefaultVulkanSdkEnvironmentVariables[0]));
		AppendDefaults(m_HlslCompilerPaths.DxcIncludeSubdirectories, k_pDefaultDxcIncludeSubdirectories,
			sizeof(k_pDefaultDxcIncludeSubdirectories) / sizeof(k_pDefaultDxcIncludeSubdirectories[0]));
		AppendDefaults(m_HlslCompilerPaths.VulkanSdkIncludeSubdirectories, k_pDefaultVulkanSdkIncludeSubdirectories,
			sizeof(k_pDefaultVulkanSdkIncludeSubdirectories) / sizeof(k_pDefaultVulkanSdkIncludeSubdirectories[0]));
		AppendDefaults(m_HlslCompilerPaths.VulkanSdkBinarySubdirectories, k_pDefaultVulkanSdkBinarySubdirectories,
			sizeof(k_pDefaultVulkanSdkBinarySubdirectories) / sizeof(k_pDefaultVulkanSdkBinarySubdirectories[0]));
	}

	// -------------------------------------------------------------------------
	// Reading the configuration
	// -------------------------------------------------------------------------

	bool VspPaths::FindConfigurationFile(const VspString& sExplicitFilePath, VspString& outFilePath) const
	{
		outFilePath = VspString();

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
		const VspString sBesideExecutable = VspPathBuilder(m_sExecutableDirectory).ToPathWith(k_pConfigurationFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			outFilePath = sBesideExecutable;
			return true;
		}

		// 3. The copy the REPOSITORY keeps, found by walking up: a run started
		//    straight out of the build tree has no copy of its own.
		VspString sAncestorDirectory = m_sExecutableDirectory;
		for (uint32 uDepth = 0; uDepth < k_nMaxAncestorSearchDepth; ++uDepth)
		{
			VspPathBuilder candidate(sAncestorDirectory);
			candidate.Append(k_pRepositoryConfigurationRelativePath);
			const VspString sCandidatePath = candidate.ToPathWith(k_pConfigurationFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				outFilePath = sCandidatePath;
				return true;
			}

			const VspString sParentDirectory = PlatformMisc::GetParentDirectoryPath(sAncestorDirectory);
			if (sParentDirectory.IsEmpty() || sParentDirectory.Equals(sAncestorDirectory))
			{
				break;   // The walk reached the root.
			}
			sAncestorDirectory = sParentDirectory;
		}

		return false;
	}

	bool VspPaths::Initialize(const VspString& sExplicitFilePath)
	{
		ApplyDefaults();
		m_bIsLoaded = false;
		m_sConfigurationFilePath = VspString();
		m_sExecutableDirectory = PlatformMisc::GetExecutableDirectoryPath();
		ResolveEngineRootDirectory();

		VspString sFilePath;
		if (!FindConfigurationFile(sExplicitFilePath, sFilePath))
		{
			LOG_INFO(kLogTag,
				"No path configuration was found (looked next to the executable {} and under Config/ of its parents); every path keeps its built-in default.",
				m_sExecutableDirectory.GetData());
			return false;
		}

		uint32 uMismatchedMemberCount = 0;
		if (!ReadConfiguration(sFilePath, uMismatchedMemberCount))
		{
			// ReadConfiguration logged the reason; the defaults stay in place.
			return false;
		}

		m_sConfigurationFilePath = sFilePath;
		m_bIsLoaded = true;
		LOG_INFO(kLogTag, "Path configuration '{}' loaded (executable directory {}).",
			sFilePath.GetData(), m_sExecutableDirectory.GetData());

		if (uMismatchedMemberCount > 0)
		{
			LOG_WARNING(kLogTag,
				"{} member(s) of '{}' are missing or are not of the type they should be; those keep their built-in default.",
				uMismatchedMemberCount, sFilePath.GetData());
		}
		return true;
	}

	void VspPaths::ReadStringMember(
		const JsonValue& object,
		const char* pMemberName,
		VspString& outValue,
		uint32& outMismatchedMemberCount) const
	{
		const JsonValue& member = object[pMemberName];
		if (member.GetType() != JsonValue::Type::String)
		{
			++outMismatchedMemberCount;
			return;
		}
		outValue = member.GetString();
	}

	void VspPaths::ReadStringArrayMember(
		const JsonValue& object,
		const char* pMemberName,
		ArrayList<VspString>& outValues,
		uint32& outMismatchedMemberCount) const
	{
		const JsonValue& member = object[pMemberName];
		if (!member.IsArray())
		{
			++outMismatchedMemberCount;
			return;
		}

		ArrayList<VspString> readValues;
		for (uint32 uElementIndex = 0; uElementIndex < member.GetElementCount(); ++uElementIndex)
		{
			const JsonValue& element = member.GetElement(uElementIndex);
			if (element.GetType() != JsonValue::Type::String)
			{
				++outMismatchedMemberCount;
				continue;
			}
			readValues.Add(element.GetString());
		}

		// An empty array is a configuration that means "nothing", which is not a
		// usable layout: it keeps the default instead of disabling the lookup.
		if (readValues.IsEmpty())
		{
			++outMismatchedMemberCount;
			return;
		}
		outValues = readValues;
	}

	void VspPaths::ReadHlslCompilerPaths(const JsonValue& pathsObject, uint32& outMismatchedMemberCount)
	{
		const JsonValue& compilerObject = pathsObject["hlslCompiler"];
		if (!compilerObject.IsObject())
		{
			++outMismatchedMemberCount;
			return;
		}

		// The defaults are already in place; a member that is there replaces them.
		ArrayList<VspString> rawValues;

		rawValues.Clear();
		ReadStringArrayMember(compilerObject, "dxcIncludeRoots", rawValues, outMismatchedMemberCount);
		if (!rawValues.IsEmpty())
		{
			m_HlslCompilerPaths.DxcIncludeRoots.Clear();
			for (size_t nIndex = 0; nIndex < rawValues.GetSize(); ++nIndex)
			{
				m_HlslCompilerPaths.DxcIncludeRoots.Add(Resolve(rawValues[nIndex]));
			}
		}

		rawValues.Clear();
		ReadStringArrayMember(compilerObject, "compilerBinaryRelativePaths", rawValues, outMismatchedMemberCount);
		if (!rawValues.IsEmpty())
		{
			m_HlslCompilerPaths.CompilerBinaryPaths.Clear();
			for (size_t nIndex = 0; nIndex < rawValues.GetSize(); ++nIndex)
			{
				m_HlslCompilerPaths.CompilerBinaryPaths.Add(Resolve(rawValues[nIndex]));
			}
		}

		rawValues.Clear();
		ReadStringArrayMember(compilerObject, "builtinLibraryRelativePaths", rawValues, outMismatchedMemberCount);
		if (!rawValues.IsEmpty())
		{
			m_HlslCompilerPaths.BuiltinLibraryDirectories.Clear();
			for (size_t nIndex = 0; nIndex < rawValues.GetSize(); ++nIndex)
			{
				m_HlslCompilerPaths.BuiltinLibraryDirectories.Add(Resolve(rawValues[nIndex]));
			}
		}

		ReadStringMember(compilerObject, "builtinLibraryDirectoryName",
			m_HlslCompilerPaths.BuiltinLibraryDirectoryName, outMismatchedMemberCount);
		ReadStringArrayMember(compilerObject, "dxcRootEnvironmentVariables",
			m_HlslCompilerPaths.DxcRootEnvironmentVariables, outMismatchedMemberCount);
		ReadStringArrayMember(compilerObject, "vulkanSdkEnvironmentVariables",
			m_HlslCompilerPaths.VulkanSdkEnvironmentVariables, outMismatchedMemberCount);
		ReadStringArrayMember(compilerObject, "dxcIncludeSubdirectories",
			m_HlslCompilerPaths.DxcIncludeSubdirectories, outMismatchedMemberCount);
		ReadStringArrayMember(compilerObject, "vulkanSdkIncludeSubdirectories",
			m_HlslCompilerPaths.VulkanSdkIncludeSubdirectories, outMismatchedMemberCount);
		ReadStringArrayMember(compilerObject, "vulkanSdkBinarySubdirectories",
			m_HlslCompilerPaths.VulkanSdkBinarySubdirectories, outMismatchedMemberCount);
	}

	bool VspPaths::ReadConfiguration(const VspString& sFilePath, uint32& outMismatchedMemberCount)
	{
		outMismatchedMemberCount = 0;

		JsonValue root;
		VspString sErrorText;
		if (!JsonReader::ParseFile(sFilePath, root, sErrorText))
		{
			LOG_ERROR(kLogTag, "The path configuration '{}' could not be read: {}",
				sFilePath.GetData(), sErrorText.GetData());
			return false;
		}

		const JsonValue& pathsObject = root["paths"];
		if (!pathsObject.IsObject())
		{
			LOG_ERROR(kLogTag, "The path configuration '{}' has no 'paths' object; the built-in defaults are used.",
				sFilePath.GetData());
			return false;
		}

		// -------- The C# runtime --------
		ReadStringArrayMember(pathsObject, "dotNetRootCandidates", m_DotNetRootCandidates, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "dotNetHostDirectoryName", m_sDotNetHostDirectoryName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "dotNetHostLibraryFileName", m_sDotNetHostLibraryFileName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "engineAssemblyFileName", m_sEngineAssemblyFileName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "gameAssemblyFileName", m_sGameAssemblyFileName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "runtimeConfigFileName", m_sRuntimeConfigFileName, outMismatchedMemberCount);
		ReadStringArrayMember(pathsObject, "assemblyDirectoryCandidates", m_AssemblyDirectoryCandidates, outMismatchedMemberCount);

		// -------- The engine's assets --------
		ReadStringMember(pathsObject, "shaderDirectoryName", m_sShaderDirectoryName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "shaderContainerFileExtension", m_sShaderContainerFileExtension, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "uiLayoutDirectoryName", m_sUiLayoutDirectoryName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "localeDirectoryName", m_sLocaleDirectoryName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "localeFileExtension", m_sLocaleFileExtension, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "fontDirectoryName", m_sFontDirectoryName, outMismatchedMemberCount);
		ReadStringArrayMember(pathsObject, "fontDirectoryCandidates", m_FontDirectoryCandidates, outMismatchedMemberCount);
		ReadStringArrayMember(pathsObject, "fontFileExtensions", m_FontFileExtensions, outMismatchedMemberCount);
		ReadStringArrayMember(pathsObject, "systemFontFileNames", m_SystemFontFileNames, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "logDirectoryName", m_sLogDirectoryName, outMismatchedMemberCount);

		// -------- The engine's own configuration files --------
		ReadStringMember(pathsObject, "resourceDirectoryName", m_sResourceDirectoryName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "launchConfigurationFileName", m_sLaunchConfigurationFileName, outMismatchedMemberCount);
		ReadStringMember(pathsObject, "engineConfigurationFileName", m_sEngineConfigurationFileName, outMismatchedMemberCount);
		ReadStringArrayMember(pathsObject, "vulkanLoaderRelativePaths", m_VulkanLoaderRelativePaths, outMismatchedMemberCount);

		// -------- The HLSL cross compiler --------
		ReadHlslCompilerPaths(pathsObject, outMismatchedMemberCount);

		// A "paths" object that turned out to hold nothing but comments describes
		// no layout at all, which is worth saying out loud rather than running with
		// defaults that look configured.
		uint32 uRealMemberCount = 0;
		for (uint32 uMemberIndex = 0; uMemberIndex < pathsObject.GetMemberCount(); ++uMemberIndex)
		{
			if (!IsCommentMemberName(pathsObject.GetMemberName(uMemberIndex)))
			{
				++uRealMemberCount;
			}
		}
		if (uRealMemberCount == 0)
		{
			LOG_WARNING(kLogTag, "'{}' declares no path at all; every value keeps its built-in default.",
				sFilePath.GetData());
		}

		return true;
	}

	// -------------------------------------------------------------------------
	// Resolving
	// -------------------------------------------------------------------------

	VspString VspPaths::Resolve(const VspString& sRelativePath) const
	{
		if (sRelativePath.IsEmpty())
		{
			return VspString();
		}
		if (m_sExecutableDirectory.IsEmpty())
		{
			return sRelativePath;
		}

		VspPathBuilder builder(m_sExecutableDirectory);
		builder.Append(sRelativePath);
		return builder.ToPath();
	}

	VspString VspPaths::Resolve(const char* pRelativePath) const
	{
		return Resolve(VspString(pRelativePath));
	}

	VspString VspPaths::ResolveExisting(const VspString& sRelativePath, bool bIsDirectory) const
	{
		if (sRelativePath.IsEmpty())
		{
			return VspString();
		}

		// The form the executable directory gives it: that is where a staged run
		// keeps the asset.
		const VspString sBesideExecutable = Resolve(sRelativePath);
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
			const VspString sUnderEngineRoot = rootBuilder.ToPath();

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
		m_sEngineRootDirectory = VspString();
		if (m_sExecutableDirectory.IsEmpty())
		{
			return;
		}

		// The repository root is the directory that holds the engine's own source
		// tree ("Engine") AND the game's ("Assembly"). A run directory has neither,
		// so the walk simply ends without an answer and every path keeps the
		// executable-relative form.
		VspString sCandidateDirectory = m_sExecutableDirectory;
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

			const VspString sParentDirectory = PlatformMisc::GetParentDirectoryPath(sCandidateDirectory);
			if (sParentDirectory.IsEmpty() || sParentDirectory.Equals(sCandidateDirectory))
			{
				return;
			}
			sCandidateDirectory = sParentDirectory;
		}
	}

	VspString VspPaths::GetNamedPath(const char* pPathName) const
	{
		if (pPathName == nullptr)
		{
			return VspString();
		}

		const VspString sPathName(pPathName);
		if (sPathName.Equals("executableDirectory"))
		{
			return m_sExecutableDirectory;
		}
		if (sPathName.Equals("configurationFile"))
		{
			return m_sConfigurationFilePath;
		}
		if (sPathName.Equals("shaderDirectory"))
		{
			return ResolveShaderDirectory();
		}
		if (sPathName.Equals("uiLayoutDirectory"))
		{
			return ResolveUiLayoutDirectory();
		}
		if (sPathName.Equals("localeDirectory"))
		{
			return ResolveLocaleDirectory();
		}
		if (sPathName.Equals("fontDirectory"))
		{
			return ResolveFontDirectory();
		}
		if (sPathName.Equals("logDirectory"))
		{
			return GetLogDirectory();
		}
		if (sPathName.Equals("resourceDirectory"))
		{
			return ResolveResourceDirectory();
		}
		if (sPathName.Equals("launchConfiguration"))
		{
			return ResolveLaunchConfigurationPath();
		}
		if (sPathName.Equals("engineConfiguration"))
		{
			return ResolveEngineConfigurationPath();
		}
		if (sPathName.Equals("engineAssembly"))
		{
			return ResolveEngineAssemblyPath();
		}
		if (sPathName.Equals("gameAssembly"))
		{
			return ResolveGameAssemblyPath();
		}
		if (sPathName.Equals("runtimeConfig"))
		{
			return ResolveRuntimeConfigPath();
		}
		if (sPathName.Equals("dotNetRoot"))
		{
			return ResolveDotNetRoot();
		}

		LOG_WARNING(kLogTag, "The path configuration has no member called '{}'.", pPathName);
		return VspString();
	}

	VspString VspPaths::GetLogDirectory() const
	{
		return Resolve(m_sLogDirectoryName);
	}

	VspString VspPaths::ResolveDotNetRoot() const
	{
		for (size_t nCandidateIndex = 0; nCandidateIndex < m_DotNetRootCandidates.GetSize(); ++nCandidateIndex)
		{
			const VspString sCandidateRoot = Resolve(m_DotNetRootCandidates[nCandidateIndex]);

			VspPathBuilder hostProbe(sCandidateRoot);
			hostProbe.Append(m_sDotNetHostDirectoryName);
			if (PlatformMisc::DoesDirectoryExist(hostProbe.ToPath()))
			{
				return sCandidateRoot;
			}
		}

		// Nothing matched: name the place the stager would have used, so the
		// caller's error message points at it.
		return m_DotNetRootCandidates.IsEmpty() ? VspString() : Resolve(m_DotNetRootCandidates[0]);
	}

	VspString VspPaths::ResolveDotNetHostDirectory() const
	{
		VspPathBuilder builder(ResolveDotNetRoot());
		builder.Append(m_sDotNetHostDirectoryName);
		return builder.ToPath();
	}

	VspString VspPaths::ResolveEngineAssemblyPath() const
	{
		// The executable directory first: that is where a staged run keeps it.
		const VspString sBesideExecutable =
			VspPathBuilder(m_sExecutableDirectory).ToPathWith(m_sEngineAssemblyFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			return sBesideExecutable;
		}

		for (size_t nDirectoryIndex = 0; nDirectoryIndex < m_AssemblyDirectoryCandidates.GetSize(); ++nDirectoryIndex)
		{
			VspPathBuilder builder(Resolve(m_AssemblyDirectoryCandidates[nDirectoryIndex]));
			const VspString sCandidatePath = builder.ToPathWith(m_sEngineAssemblyFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				return sCandidatePath;
			}
		}

		// Not there: hand back the staged location so the failure names it.
		return sBesideExecutable;
	}

	VspString VspPaths::ResolveGameAssemblyPath() const
	{
		return ResolveAssemblyPath(m_sGameAssemblyFileName);
	}

	VspString VspPaths::ResolveAssemblyPath(const VspString& sAssemblyFileName) const
	{
		const VspString sBesideExecutable =
			VspPathBuilder(m_sExecutableDirectory).ToPathWith(sAssemblyFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			return sBesideExecutable;
		}

		for (size_t nDirectoryIndex = 0; nDirectoryIndex < m_AssemblyDirectoryCandidates.GetSize(); ++nDirectoryIndex)
		{
			VspPathBuilder builder(Resolve(m_AssemblyDirectoryCandidates[nDirectoryIndex]));
			const VspString sCandidatePath = builder.ToPathWith(sAssemblyFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				return sCandidatePath;
			}
		}

		return sBesideExecutable;
	}

	VspString VspPaths::ResolveRuntimeConfigPath() const
	{
		const VspString sBesideExecutable =
			VspPathBuilder(m_sExecutableDirectory).ToPathWith(m_sRuntimeConfigFileName);
		if (PlatformMisc::DoesFileExist(sBesideExecutable))
		{
			return sBesideExecutable;
		}

		for (size_t nDirectoryIndex = 0; nDirectoryIndex < m_AssemblyDirectoryCandidates.GetSize(); ++nDirectoryIndex)
		{
			VspPathBuilder builder(Resolve(m_AssemblyDirectoryCandidates[nDirectoryIndex]));
			const VspString sCandidatePath = builder.ToPathWith(m_sRuntimeConfigFileName);
			if (PlatformMisc::DoesFileExist(sCandidatePath))
			{
				return sCandidatePath;
			}
		}

		return sBesideExecutable;
	}

	VspString VspPaths::ResolveShaderDirectory() const
	{
		return ResolveExisting(m_sShaderDirectoryName, true);
	}

	VspString VspPaths::ResolveUiLayoutDirectory() const
	{
		return ResolveExisting(m_sUiLayoutDirectoryName, true);
	}

	VspString VspPaths::ResolveLocaleDirectory() const
	{
		return ResolveExisting(m_sLocaleDirectoryName, true);
	}

	VspString VspPaths::ResolveFontDirectory() const
	{
		return ResolveExisting(m_sFontDirectoryName, true);
	}

	VspString VspPaths::ResolveResourceDirectory() const
	{
		return ResolveExisting(m_sResourceDirectoryName, true);
	}

	VspString VspPaths::ResolveLaunchConfigurationPath() const
	{
		return VspPathBuilder(ResolveResourceDirectory()).ToPathWith(m_sLaunchConfigurationFileName);
	}

	VspString VspPaths::ResolveEngineConfigurationPath() const
	{
		return VspPathBuilder(ResolveResourceDirectory()).ToPathWith(m_sEngineConfigurationFileName);
	}
}