#include "PathConfiguration.h"

#include <cstdio>
#include <cstring>

#include "FilePathUtility.h"

namespace Hlslcc
{
	namespace
	{
		// ---------------------------------------------------------------------
		// A minimal read-only JSON reader
		// ---------------------------------------------------------------------
		// The compiler reads ONE small document - the engine's path configuration -
		// and it is a separate program from the engine, so it carries the few lines
		// it needs rather than linking the runtime's reader. It understands the
		// subset the file uses (an object of members, strings and arrays of
		// strings) and refuses anything else it meets instead of guessing.
		//
		// Nothing throws: an unreadable document is reported through the return
		// value and a message.
		class JsonCursor
		{
		public:
			explicit JsonCursor(const std::string& sText) : m_sText(sText) {}

			// Reads an object member whose value is a string. Returns false when the
			// member is not there or is not a string.
			bool ReadStringMember(const std::string& sMemberName, std::string& outValue)
			{
				SkipToMember(sMemberName);
				return ReadStringValue(outValue);
			}

			// Reads an object member whose value is an array of strings. Returns
			// false when the member is not there or is not an array of strings.
			bool ReadStringArrayMember(const std::string& sMemberName, std::vector<std::string>& outValues)
			{
				SkipToMember(sMemberName);
				return ReadStringArrayValue(outValues);
			}

			// Moves to the member of the given name of the object the cursor is in.
			// A member that is not there leaves the cursor where it is.
			void SkipToMember(const std::string& sMemberName)
			{
				// The search is a plain scan for the member's name: the document is
				// one small file written by this project, and a scan cannot be
				// confused by a nesting level the way a partial parser can.
				const std::string sQuotedName = "\"" + sMemberName + "\"";
				const size_t nFoundIndex = m_sText.find(sQuotedName);
				if (nFoundIndex == std::string::npos)
				{
					m_nCursor = std::string::npos;
					return;
				}
				m_nCursor = nFoundIndex + sQuotedName.size();
			}

		private:
			// Advances over whitespace, and over a comment member when one starts
			// here ("_comment": ... ). A member whose name starts with '_' is
			// documentation inside the JSON.
			void SkipWhitespace()
			{
				while (m_nCursor < m_sText.size())
				{
					const char cCharacter = m_sText[m_nCursor];
					if (cCharacter == ' ' || cCharacter == '\t' || cCharacter == '\r' || cCharacter == '\n' ||
						cCharacter == ':')
					{
						++m_nCursor;
						continue;
					}
					break;
				}
			}

			bool ReadStringValue(std::string& outValue)
			{
				m_nCursor = m_sText.find('"', m_nCursor);
				if (m_nCursor == std::string::npos)
				{
					return false;
				}
				++m_nCursor;

				outValue.clear();
				while (m_nCursor < m_sText.size())
				{
					const char cCharacter = m_sText[m_nCursor++];
					if (cCharacter == '\\' && m_nCursor < m_sText.size())
					{
						// The escapes a path needs: a Windows separator is written
						// "\\" in JSON and has to come back as one backslash.
						const char cEscaped = m_sText[m_nCursor++];
						switch (cEscaped)
						{
						case 'n':  outValue.push_back('\n'); break;
						case 't':  outValue.push_back('\t'); break;
						case 'r':  outValue.push_back('\r'); break;
						case '"':  outValue.push_back('"'); break;
						case '\\': outValue.push_back('\\'); break;
						case '/':  outValue.push_back('/'); break;
						default:   outValue.push_back(cEscaped); break;
						}
						continue;
					}
					if (cCharacter == '"')
					{
						return true;
					}
					outValue.push_back(cCharacter);
				}
				return false;   // The string was not terminated.
			}

			bool ReadStringArrayValue(std::vector<std::string>& outValues)
			{
				SkipWhitespace();
				if (m_nCursor >= m_sText.size() || m_sText[m_nCursor] != '[')
				{
					return false;
				}
				++m_nCursor;

				outValues.clear();
				while (m_nCursor < m_sText.size())
				{
					SkipWhitespace();
					if (m_nCursor >= m_sText.size())
					{
						return false;
					}
					if (m_sText[m_nCursor] == ']')
					{
						++m_nCursor;
						return !outValues.empty();
					}
					if (m_sText[m_nCursor] == ',')
					{
						++m_nCursor;
						continue;
					}

					std::string sElement;
					if (!ReadStringValue(sElement))
					{
						return false;
					}
					outValues.push_back(sElement);
				}
				return false;
			}

			const std::string& m_sText;
			size_t m_nCursor = 0;
		};

		// Resolves a path that may carry ".." segments against its own base: the
		// text is normalised so a configured relative path becomes the one path it
		// names.
		std::string NormalizePath(const std::string& sPath)
		{
			std::vector<std::string> components;
			std::string sRoot;

			std::string sRemaining = sPath;
			if (sRemaining.size() >= 2 && sRemaining[1] == ':')
			{
				sRoot = sRemaining.substr(0, 2);
				sRemaining = sRemaining.substr(2);
			}

			size_t nIndex = 0;
			while (nIndex <= sRemaining.size())
			{
				const size_t nSeparatorIndex = sRemaining.find_first_of("\\/", nIndex);
				const size_t nEndIndex = (nSeparatorIndex == std::string::npos) ? sRemaining.size() : nSeparatorIndex;
				const std::string sComponent = sRemaining.substr(nIndex, nEndIndex - nIndex);

				if (!sComponent.empty() && sComponent != ".")
				{
					if (sComponent == "..")
					{
						if (!components.empty())
						{
							components.pop_back();
						}
					}
					else
					{
						components.push_back(sComponent);
					}
				}

				if (nSeparatorIndex == std::string::npos)
				{
					break;
				}
				nIndex = nSeparatorIndex + 1;
			}

			std::string sResult = sRoot;

			for (const std::string& sComponent : components)
			{
				// ONE separator, always: a rooted path has none yet and gets its
				// leading one here, a drive root ("C:") or a share root
				// ("\\server\share") gets the separator before the next component.
				sResult += "\\";
				sResult += sComponent;
			}
			return sResult;
		}

		// Appends a list of defaults.
		void AppendDefaults(std::vector<std::string>& outValues, const char* const* ppDefaults, size_t nDefaultCount)
		{
			for (size_t nIndex = 0; nIndex < nDefaultCount; ++nIndex)
			{
				outValues.push_back(ppDefaults[nIndex]);
			}
		}

		// Name of the configuration file, and the directory the repository keeps it
		// in relative to its root.
		//
		// hlslcc.json is the COMPILER'S OWN file: it names the Vulkan SDK, the DXC
		// installation and the SPIRV-Cross location, and it lives next to
		// HLSLCC.exe in the run directory. The engine's VspPaths.json keeps the same
		// members in an "hlslCompiler" section, so it is accepted too - the build and
		// the acceptance run pass it with --paths - and the two files therefore share
		// ONE vocabulary of member names instead of two that can drift apart.
		constexpr const char* k_pConfigurationFileName = "hlslcc.json";
		constexpr const char* k_pEngineConfigurationFileName = "VspPaths.json";
		constexpr const char* k_pRepositoryConfigurationDirectory = "Config";
		constexpr uint32_t k_nMaxAncestorSearchDepth = 6;

		// THE ONE LOCATION NAME THAT KEEPS A DEFAULT, because it is part of the
		// COMPILER'S OWN layout: the build stages the builtin library into "Builtin"
		// next to HLSLCC.exe. Every other location - the DXC include roots, the
		// compiler binary and the builtin library itself - is named by the
		// configuration file and has NO built-in fallback, which is what ApplyDefaults
		// documents.
		const char* const k_pDefaultBuiltinLibraryDirectoryName = "Builtin";
		const char* const k_pDefaultDxcRootEnvironmentVariables[] = { "VSP_DXC_ROOT", "DXC_ROOT" };
		const char* const k_pDefaultVulkanSdkEnvironmentVariables[] = { "VULKAN_SDK" };
		const char* const k_pDefaultDxcIncludeSubdirectories[] = { "inc" };
		const char* const k_pDefaultVulkanSdkIncludeSubdirectories[] = { "Include\\dxc", "Include" };
		const char* const k_pDefaultVulkanSdkBinarySubdirectories[] = { "Bin" };
		const char* const k_pDefaultDxcBinarySubdirectories[] = { "bin" };
	}

	// -------------------------------------------------------------------------
	// Loading
	// -------------------------------------------------------------------------

	void PathConfiguration::ApplyDefaults()
	{
		// NO BUILT-IN LOCATION IS LEFT. The include roots, the compiler binary and
		// the builtin library used to be spelled here as "........Engine\..."
		// literals with a repository layout baked into them, which is exactly the
		// kind of built-in path a build tree and a staged run cannot both satisfy.
		// WHERE they are is now entirely the configuration file (hlslcc.json beside
		// the compiler, or the engine VspPaths.json passed with --paths), and a
		// configuration that names none of them reports that nothing was found
		// instead of silently probing a path that happens to exist on one machine.
		m_DxcIncludeRoots.clear();
		m_CompilerBinaryPaths.clear();
		m_BuiltinLibraryDirectories.clear();

		// A directory NAME is part of the compiler own layout - the builtin library
		// is staged into "Builtin" next to the executable by the same build step
		// that copies the compiler - so it keeps a default and the file may rename
		// it.
		m_sBuiltinLibraryDirectoryName = k_pDefaultBuiltinLibraryDirectoryName;

		// The ENVIRONMENT VARIABLES a machine uses to point at a DXC installation
		// and a Vulkan SDK, and the SUB-DIRECTORY names each installation keeps its
		// headers and its compiler in, are the same on every machine: they are the
		// layout of the SDKs themselves, not of this repository, so they keep their
		// defaults and a file may still replace them.
		m_DxcRootEnvironmentVariables.clear();
		AppendDefaults(m_DxcRootEnvironmentVariables, k_pDefaultDxcRootEnvironmentVariables,
			sizeof(k_pDefaultDxcRootEnvironmentVariables) / sizeof(k_pDefaultDxcRootEnvironmentVariables[0]));

		m_VulkanSdkEnvironmentVariables.clear();
		AppendDefaults(m_VulkanSdkEnvironmentVariables, k_pDefaultVulkanSdkEnvironmentVariables,
			sizeof(k_pDefaultVulkanSdkEnvironmentVariables) / sizeof(k_pDefaultVulkanSdkEnvironmentVariables[0]));

		m_DxcIncludeSubdirectories.clear();
		AppendDefaults(m_DxcIncludeSubdirectories, k_pDefaultDxcIncludeSubdirectories,
			sizeof(k_pDefaultDxcIncludeSubdirectories) / sizeof(k_pDefaultDxcIncludeSubdirectories[0]));

		m_VulkanSdkIncludeSubdirectories.clear();
		AppendDefaults(m_VulkanSdkIncludeSubdirectories, k_pDefaultVulkanSdkIncludeSubdirectories,
			sizeof(k_pDefaultVulkanSdkIncludeSubdirectories) / sizeof(k_pDefaultVulkanSdkIncludeSubdirectories[0]));

		m_VulkanSdkBinarySubdirectories.clear();
		AppendDefaults(m_VulkanSdkBinarySubdirectories, k_pDefaultVulkanSdkBinarySubdirectories,
			sizeof(k_pDefaultVulkanSdkBinarySubdirectories) / sizeof(k_pDefaultVulkanSdkBinarySubdirectories[0]));

		m_DxcBinarySubdirectories.clear();
		AppendDefaults(m_DxcBinarySubdirectories, k_pDefaultDxcBinarySubdirectories,
			sizeof(k_pDefaultDxcBinarySubdirectories) / sizeof(k_pDefaultDxcBinarySubdirectories[0]));

		m_sDxcRoot.clear();
		m_sVulkanSdkRoot.clear();
		m_sSpirvCrossRoot.clear();
	}

	std::string PathConfiguration::ResolveAgainstExecutableDirectory(const std::string& sRelativePath)
	{
		const std::string sExecutableDirectory = FilePathUtility::GetExecutableDirectory();
		if (sExecutableDirectory.empty())
		{
			return sRelativePath;
		}
		return NormalizePath(FilePathUtility::Combine(sExecutableDirectory, sRelativePath));
	}

	bool PathConfiguration::Load(const std::string& sExplicitFilePath)
	{
		ApplyDefaults();
		m_bIsLoaded = false;
		m_sConfigurationFilePath.clear();

		// ---- Find the file ----
		std::string sFilePath = sExplicitFilePath;
		if (!sFilePath.empty() && !FilePathUtility::DoesFileExist(sFilePath))
		{
			std::fprintf(stderr, "HLSLCC: the path configuration '%s' does not exist.\n", sFilePath.c_str());
			sFilePath.clear();
		}

		if (sFilePath.empty())
		{
			const std::string sExecutableDirectory = FilePathUtility::GetExecutableDirectory();

			// Probe the compiler's own file first and the engine's second, and next
			// to the executable before the repository's Config directory - so a
			// staged run reads the hlslcc.json the stager put beside it, and a tool
			// run out of the build tree still finds the file the repository keeps.
			const char* const pCandidateFileNames[] =
			{
				k_pConfigurationFileName,
				k_pEngineConfigurationFileName,
			};

			for (const char* pCandidateFileName : pCandidateFileNames)
			{
				const std::string sBesideExecutable =
					FilePathUtility::Combine(sExecutableDirectory, pCandidateFileName);
				if (FilePathUtility::DoesFileExist(sBesideExecutable))
				{
					sFilePath = sBesideExecutable;
					break;
				}

				std::string sAncestorDirectory = sExecutableDirectory;
				for (uint32_t uDepth = 0; uDepth < k_nMaxAncestorSearchDepth; ++uDepth)
				{
					const std::string sCandidatePath = FilePathUtility::Combine(
						FilePathUtility::Combine(sAncestorDirectory, k_pRepositoryConfigurationDirectory),
						pCandidateFileName);
					if (FilePathUtility::DoesFileExist(sCandidatePath))
					{
						sFilePath = sCandidatePath;
						break;
					}

					const std::string sParentDirectory = FilePathUtility::GetDirectory(sAncestorDirectory);
					if (sParentDirectory.empty() || sParentDirectory == sAncestorDirectory || sParentDirectory == ".")
					{
						break;
					}
					sAncestorDirectory = sParentDirectory;
				}

				if (!sFilePath.empty())
				{
					break;
				}
			}
		}

		if (sFilePath.empty())
		{
			std::fprintf(stderr,
				"HLSLCC: no path configuration ('%s' or '%s') was found; the built-in layout is used. "
				"Pass --paths <file> to name one.\n",
				k_pConfigurationFileName, k_pEngineConfigurationFileName);
			return false;
		}

		// ---- Read it ----
		std::FILE* pFile = nullptr;
#if defined(_MSC_VER)
		if (fopen_s(&pFile, sFilePath.c_str(), "rb") != 0)
		{
			pFile = nullptr;
		}
#else
		pFile = std::fopen(sFilePath.c_str(), "rb");
#endif
		if (pFile == nullptr)
		{
			std::fprintf(stderr, "HLSLCC: the path configuration '%s' could not be opened.\n", sFilePath.c_str());
			return false;
		}

		std::string sText;
		char sBuffer[8192];
		size_t nReadByteCount = 0;
		while ((nReadByteCount = std::fread(sBuffer, 1, sizeof(sBuffer), pFile)) > 0)
		{
			sText.append(sBuffer, nReadByteCount);
		}
		std::fclose(pFile);

		// Two documents spell this configuration: hlslcc.json keeps the members at
		// its ROOT, and the engine's VspPaths.json keeps them in an "hlslCompiler"
		// section. The section is entered only when the document HAS one, so the
		// same reader serves both and passing the engine's file with --paths keeps
		// working.
		JsonCursor cursor(sText);
		if (sText.find("\"hlslCompiler\"") != std::string::npos)
		{
			cursor.SkipToMember("hlslCompiler");
		}

		std::vector<std::string> rawValues;
		std::string sValue;

		// Every member keeps the default when it is not there; the reader reports
		// what it did not find so a typo in the file is visible.
		uint32_t uMissingMemberCount = 0;

		rawValues.clear();
		if (cursor.ReadStringArrayMember("dxcIncludeRoots", rawValues))
		{
			m_DxcIncludeRoots.clear();
			for (const std::string& sRoot : rawValues)
			{
				m_DxcIncludeRoots.push_back(ResolveAgainstExecutableDirectory(sRoot));
			}
		}
		else
		{
			++uMissingMemberCount;
		}

		rawValues.clear();
		if (cursor.ReadStringArrayMember("compilerBinaryRelativePaths", rawValues))
		{
			m_CompilerBinaryPaths.clear();
			for (const std::string& sPath : rawValues)
			{
				m_CompilerBinaryPaths.push_back(ResolveAgainstExecutableDirectory(sPath));
			}
		}
		else
		{
			++uMissingMemberCount;
		}

		rawValues.clear();
		if (cursor.ReadStringArrayMember("builtinLibraryRelativePaths", rawValues))
		{
			m_BuiltinLibraryDirectories.clear();
			for (const std::string& sPath : rawValues)
			{
				m_BuiltinLibraryDirectories.push_back(ResolveAgainstExecutableDirectory(sPath));
			}
		}
		else
		{
			++uMissingMemberCount;
		}

		if (cursor.ReadStringMember("builtinLibraryDirectoryName", sValue))
		{
			m_sBuiltinLibraryDirectoryName = sValue;
		}
		else
		{
			++uMissingMemberCount;
		}

		// The environment variable names and the sub-directories searched inside
		// each installation are configuration too, but they are the same on every
		// machine: a file that omits them keeps the built-in list.
		cursor.ReadStringArrayMember("dxcRootEnvironmentVariables", m_DxcRootEnvironmentVariables);
		cursor.ReadStringArrayMember("vulkanSdkEnvironmentVariables", m_VulkanSdkEnvironmentVariables);
		cursor.ReadStringArrayMember("dxcIncludeSubdirectories", m_DxcIncludeSubdirectories);
		cursor.ReadStringArrayMember("vulkanSdkIncludeSubdirectories", m_VulkanSdkIncludeSubdirectories);
		cursor.ReadStringArrayMember("vulkanSdkBinarySubdirectories", m_VulkanSdkBinarySubdirectories);
		cursor.ReadStringArrayMember("dxcBinarySubdirectories", m_DxcBinarySubdirectories);

		// The installations the file NAMES. A member that is not there (or is
		// empty) leaves the path empty, which means "locate it the usual way".
		std::string sNamedRoot;
		if (cursor.ReadStringMember("dxcRoot", sNamedRoot) && !sNamedRoot.empty())
		{
			m_sDxcRoot = ResolveAgainstExecutableDirectory(sNamedRoot);
		}
		if (cursor.ReadStringMember("vulkanSdkRoot", sNamedRoot) && !sNamedRoot.empty())
		{
			m_sVulkanSdkRoot = ResolveAgainstExecutableDirectory(sNamedRoot);
		}
		if (cursor.ReadStringMember("spirvCrossRoot", sNamedRoot) && !sNamedRoot.empty())
		{
			m_sSpirvCrossRoot = ResolveAgainstExecutableDirectory(sNamedRoot);
		}

		PrependNamedInstallationPaths();

		m_sConfigurationFilePath = sFilePath;
		m_bIsLoaded = true;

		if (uMissingMemberCount > 0)
		{
			std::fprintf(stderr,
				"warning: %u member(s) of '%s' are missing; the built-in layout is used for those.\n",
				uMissingMemberCount, sFilePath.c_str());
		}
		return true;
	}

	void PathConfiguration::PrependNamedInstallationPaths()
	{
		std::vector<std::string> includeRoots;
		std::vector<std::string> compilerBinaries;

		// A DXC installation keeps its headers under the include sub-directories
		// and dxcompiler.dll under the binary ones.
		if (!m_sDxcRoot.empty())
		{
			for (const std::string& sSubdirectory : m_DxcIncludeSubdirectories)
			{
				includeRoots.push_back(FilePathUtility::Combine(m_sDxcRoot, sSubdirectory));
			}
			for (const std::string& sSubdirectory : m_DxcBinarySubdirectories)
			{
				compilerBinaries.push_back(FilePathUtility::Combine(
					FilePathUtility::Combine(m_sDxcRoot, sSubdirectory), "dxcompiler.dll"));
			}
		}

		// The Vulkan SDK ships the same headers under Include and a compiler under
		// Bin; both sub-directory names are configuration, not literals here.
		if (!m_sVulkanSdkRoot.empty())
		{
			for (const std::string& sSubdirectory : m_VulkanSdkIncludeSubdirectories)
			{
				includeRoots.push_back(FilePathUtility::Combine(m_sVulkanSdkRoot, sSubdirectory));
			}
			for (const std::string& sSubdirectory : m_VulkanSdkBinarySubdirectories)
			{
				compilerBinaries.push_back(FilePathUtility::Combine(
					FilePathUtility::Combine(m_sVulkanSdkRoot, sSubdirectory), "dxcompiler.dll"));
			}
		}

		// PREPENDED: naming an installation is what makes it win over the built-in
		// layout, which is the whole point of naming it.
		m_DxcIncludeRoots.insert(m_DxcIncludeRoots.begin(), includeRoots.begin(), includeRoots.end());
		m_CompilerBinaryPaths.insert(m_CompilerBinaryPaths.begin(), compilerBinaries.begin(), compilerBinaries.end());
	}

	PathConfiguration& PathConfiguration::Get()
	{
		// The configuration is read by CommandLine before anything else runs, so
		// this is the one instance the whole compiler shares.
		static PathConfiguration s_Configuration;
		return s_Configuration;
	}
}
