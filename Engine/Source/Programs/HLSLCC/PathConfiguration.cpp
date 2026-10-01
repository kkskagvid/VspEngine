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
		constexpr const char* k_pConfigurationFileName = "VspPaths.json";
		constexpr const char* k_pRepositoryConfigurationDirectory = "Config";
		constexpr uint32_t k_nMaxAncestorSearchDepth = 6;

		// Defaults: the layout the repository ships, relative to the executable
		// directory (which is where a run - and the compiler next to it - lives).
		// The first form is the one that resolves a run directory four levels under
		// the repository root (a staged build tree); the second is a compiler that
		// runs with the repository root as its working directory.
		const char* const k_pDefaultDxcIncludeRoots[] =
		{
			"..\\..\\..\\..\\Engine\\Source\\Thirdparty\\dxc\\inc",
			".\\Engine\\Source\\Thirdparty\\dxc\\inc",
		};
		const char* const k_pDefaultCompilerBinaryPaths[] =
		{
			"..\\..\\..\\..\\Engine\\Source\\Thirdparty\\dxc\\bin\\dxcompiler.dll",
			".\\Engine\\Source\\Thirdparty\\dxc\\bin\\dxcompiler.dll",
			"dxcompiler.dll",
		};
		const char* const k_pDefaultBuiltinLibraryDirectories[] =
		{
			"..\\..\\..\\..\\Engine\\Shaders\\Builtin",
			"Builtin",
		};
		const char* const k_pDefaultBuiltinLibraryDirectoryName = "Builtin";
		const char* const k_pDefaultDxcRootEnvironmentVariables[] = { "VSP_DXC_ROOT", "DXC_ROOT" };
		const char* const k_pDefaultVulkanSdkEnvironmentVariables[] = { "VULKAN_SDK" };
		const char* const k_pDefaultDxcIncludeSubdirectories[] = { "inc" };
		const char* const k_pDefaultVulkanSdkIncludeSubdirectories[] = { "Include\\dxc", "Include" };
		const char* const k_pDefaultVulkanSdkBinarySubdirectories[] = { "Bin" };
	}

	// -------------------------------------------------------------------------
	// Loading
	// -------------------------------------------------------------------------

	void PathConfiguration::ApplyDefaults()
	{
		m_DxcIncludeRoots.clear();
		AppendDefaults(m_DxcIncludeRoots, k_pDefaultDxcIncludeRoots,
			sizeof(k_pDefaultDxcIncludeRoots) / sizeof(k_pDefaultDxcIncludeRoots[0]));

		m_CompilerBinaryPaths.clear();
		AppendDefaults(m_CompilerBinaryPaths, k_pDefaultCompilerBinaryPaths,
			sizeof(k_pDefaultCompilerBinaryPaths) / sizeof(k_pDefaultCompilerBinaryPaths[0]));

		m_BuiltinLibraryDirectories.clear();
		AppendDefaults(m_BuiltinLibraryDirectories, k_pDefaultBuiltinLibraryDirectories,
			sizeof(k_pDefaultBuiltinLibraryDirectories) / sizeof(k_pDefaultBuiltinLibraryDirectories[0]));

		m_sBuiltinLibraryDirectoryName = k_pDefaultBuiltinLibraryDirectoryName;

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

			// 1. Next to the executable: what a staged run directory ships.
			const std::string sBesideExecutable =
				FilePathUtility::Combine(sExecutableDirectory, k_pConfigurationFileName);
			if (FilePathUtility::DoesFileExist(sBesideExecutable))
			{
				sFilePath = sBesideExecutable;
			}
			else
			{
				// 2. The copy the repository keeps, found by walking up.
				std::string sAncestorDirectory = sExecutableDirectory;
				for (uint32_t uDepth = 0; uDepth < k_nMaxAncestorSearchDepth && sFilePath.empty(); ++uDepth)
				{
					const std::string sCandidatePath = FilePathUtility::Combine(
						FilePathUtility::Combine(sAncestorDirectory, k_pRepositoryConfigurationDirectory),
						k_pConfigurationFileName);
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
			}
		}

		if (sFilePath.empty())
		{
			std::fprintf(stderr,
				"HLSLCC: no path configuration ('%s') was found; the built-in layout is used. "
				"Pass --paths <file> to name one.\n",
				k_pConfigurationFileName);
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

		// The section this class reads, then the members inside it.
		JsonCursor cursor(sText);
		cursor.SkipToMember("hlslCompiler");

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

	PathConfiguration& PathConfiguration::Get()
	{
		// The configuration is read by CommandLine before anything else runs, so
		// this is the one instance the whole compiler shares.
		static PathConfiguration s_Configuration;
		return s_Configuration;
	}
}
