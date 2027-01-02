#include "PathConfiguration.h"

#include <cstdint>
#include <cstdio>
#include <cstring>

#include "FilePathUtility.h"

namespace Hlslcc
{
	namespace
	{
		// ---------------------------------------------------------------------
		// A minimal read-only YAML reader
		// ---------------------------------------------------------------------
		// The compiler reads ONE small document - the engine's YAML path
		// configuration (docs/Yaml-Configuration.md) - and it is a separate program
		// from the engine, so it carries the few lines it needs rather than linking
		// the runtime's reader. It understands the subset these documents use: a
		// block mapping of members, plain or quoted scalars, sequences of strings,
		// '#' comments and an optional "---" marker. A document it cannot read is
		// reported with the LINE NUMBER instead of being guessed at.
		//
		// Two documents spell this configuration: hlslcc.yaml keeps its members at
		// the ROOT, and the engine's VspPaths.yaml keeps them in an "hlslCompiler"
		// section. The reader enters that section when the document has one, so the
		// same reader serves both files.
		struct YamlMember
		{
			std::string sName;
			std::string sValue;
			std::vector<std::string> Values;
			bool bIsSequence = false;
		};
		
		class YamlCursor
		{
		public:
			explicit YamlCursor(const std::string& sText)
			{
				m_bIsValid = Load(sText);
			}
		
			bool IsValid() const { return m_bIsValid; }
			const std::string& GetErrorText() const { return m_sErrorText; }
		
			// Reads a member whose value is one scalar. False when the member is not
			// there or is a sequence.
			bool ReadStringMember(const std::string& sMemberName, std::string& outValue) const
			{
				const YamlMember* pMember = FindMember(sMemberName);
				if (pMember == nullptr || pMember->bIsSequence)
				{
					return false;
				}
				outValue = pMember->sValue;
				return true;
			}
		
			// Reads a member whose value is a sequence of scalars. False when the
			// member is not there or is not a sequence.
			bool ReadStringArrayMember(const std::string& sMemberName, std::vector<std::string>& outValues) const
			{
				const YamlMember* pMember = FindMember(sMemberName);
				if (pMember == nullptr || !pMember->bIsSequence)
				{
					return false;
				}
				outValues = pMember->Values;
				return !outValues.empty();
			}
		
		private:
			// One significant line: blank lines and whole-line comments never make it
			// into the list, and the LINE NUMBER travels with the ones that do.
			struct YamlLine
			{
				uint32_t uLineNumber = 0;
				uint32_t uIndent = 0;
				std::string sContent;
			};
		
			bool Fail(uint32_t uLineNumber, const std::string& sMessage)
			{
				m_sErrorText = "line " + std::to_string(uLineNumber) + ": " + sMessage;
				return false;
			}
		
			// Encodes one code point as UTF-8, so a \uXXXX escape comes out as the
			// character it names rather than as its low byte.
			static void AppendUtf8CodePoint(std::string& outText, uint32_t uCodePoint)
			{
				if (uCodePoint <= 0x7Fu)
				{
					outText.push_back(static_cast<char>(uCodePoint));
				}
				else if (uCodePoint <= 0x7FFu)
				{
					outText.push_back(static_cast<char>(0xC0u | (uCodePoint >> 6)));
					outText.push_back(static_cast<char>(0x80u | (uCodePoint & 0x3Fu)));
				}
				else if (uCodePoint <= 0xFFFFu)
				{
					if (uCodePoint >= 0xD800u && uCodePoint <= 0xDFFFu)
					{
						uCodePoint = 0xFFFDu;
					}
					outText.push_back(static_cast<char>(0xE0u | (uCodePoint >> 12)));
					outText.push_back(static_cast<char>(0x80u | ((uCodePoint >> 6) & 0x3Fu)));
					outText.push_back(static_cast<char>(0x80u | (uCodePoint & 0x3Fu)));
				}
				else
				{
					outText.append("\xEF\xBF\xBD");
				}
			}
		
			static int32_t HexDigitValue(char cCharacter)
			{
				if (cCharacter >= '0' && cCharacter <= '9')
				{
					return cCharacter - '0';
				}
				if (cCharacter >= 'a' && cCharacter <= 'f')
				{
					return 10 + (cCharacter - 'a');
				}
				if (cCharacter >= 'A' && cCharacter <= 'F')
				{
					return 10 + (cCharacter - 'A');
				}
				return -1;
			}
		
			// Decodes one scalar: quoted (with the escapes the format defines) or plain.
			// A plain scalar keeps its bytes, which is what makes a Windows path with
			// backslashes in it read back as written.
			bool DecodeScalar(const std::string& sText, uint32_t uLineNumber, std::string& outValue)
			{
				outValue.clear();
				if (sText.empty())
				{
					return true;
				}
		
				if (sText[0] == '[' || sText[0] == '{')
				{
					if (sText != "[]" && sText != "{}")
					{
						return Fail(uLineNumber, "only the empty flow collections are part of the format");
					}
					return true;
				}
		
				if (sText[0] != '"' && sText[0] != '\'')
				{
					outValue = sText;
					return true;
				}
		
				const char cQuote = sText[0];
				if (sText.size() < 2 || sText.back() != cQuote)
				{
					return Fail(uLineNumber, "a quoted value is not closed");
				}
		
				for (size_t nIndex = 1; nIndex + 1 < sText.size(); ++nIndex)
				{
					const char cCharacter = sText[nIndex];
					if (cQuote == '"' && cCharacter == '\\' && nIndex + 2 < sText.size())
					{
						const char cEscape = sText[++nIndex];
						switch (cEscape)
						{
						case 'n': outValue.push_back('\n'); break;
						case 't': outValue.push_back('\t'); break;
						case 'r': outValue.push_back('\r'); break;
						default: outValue.push_back(cEscape); break;
						}
						continue;
					}
					if (cQuote == '\'' && cCharacter == '\'' && nIndex + 2 < sText.size() && sText[nIndex + 1] == '\'')
					{
						outValue.push_back('\'');
						++nIndex;
						continue;
					}
					outValue.push_back(cCharacter);
				}
				return true;
			}
		
			// Turns the document into the significant lines the reader walks.
			bool CollectLines(const std::string& sText, std::vector<YamlLine>& outLines)
			{
				uint32_t uLineNumber = 0;
				size_t nLineStart = 0;
				bool bSawContent = false;
				while (nLineStart <= sText.size())
				{
					++uLineNumber;
					size_t nLineEnd = sText.find('\n', nLineStart);
					const bool bLastLine = (nLineEnd == std::string::npos);
					if (bLastLine)
					{
						nLineEnd = sText.size();
					}
		
					std::string sLine = sText.substr(nLineStart, nLineEnd - nLineStart);
					nLineStart = bLastLine ? (sText.size() + 1) : (nLineEnd + 1);
					if (!sLine.empty() && sLine.back() == '\r')
					{
						sLine.pop_back();
					}
		
					// A UTF-8 BOM is the editor's stamp, not content.
					if (uLineNumber == 1 && sLine.size() >= 3 &&
						static_cast<unsigned char>(sLine[0]) == 0xEF &&
						static_cast<unsigned char>(sLine[1]) == 0xBB &&
						static_cast<unsigned char>(sLine[2]) == 0xBF)
					{
						sLine.erase(0, 3);
					}
		
					if (sLine.find('\t') != std::string::npos)
					{
						return Fail(uLineNumber, "a tab character is not part of the format");
					}
		
					size_t nIndent = 0;
					while (nIndent < sLine.size() && sLine[nIndent] == ' ')
					{
						++nIndent;
					}
		
					// Strip a comment outside a quoted string.
					size_t nCut = sLine.size();
					bool bInDoubleQuote = false;
					bool bInSingleQuote = false;
					for (size_t nIndex = nIndent; nIndex < sLine.size(); ++nIndex)
					{
						const char cCharacter = sLine[nIndex];
						if (bInDoubleQuote)
						{
							if (cCharacter == '\\')
							{
								++nIndex;
								continue;
							}
							if (cCharacter == '"')
							{
								bInDoubleQuote = false;
							}
							continue;
						}
						if (bInSingleQuote)
						{
							if (cCharacter == '\'')
							{
								bInSingleQuote = false;
							}
							continue;
						}
						if (cCharacter == '"')
						{
							bInDoubleQuote = true;
						}
						else if (cCharacter == '\'')
						{
							bInSingleQuote = true;
						}
						else if (cCharacter == '#' && (nIndex == nIndent || sLine[nIndex - 1] == ' '))
						{
							nCut = nIndex;
							break;
						}
					}
		
					std::string sContent = sLine.substr(nIndent, nCut - nIndent);
					while (!sContent.empty() && sContent.back() == ' ')
					{
						sContent.pop_back();
					}
					if (sContent.empty())
					{
						continue;
					}
					if (nIndent % 2 != 0)
					{
						return Fail(uLineNumber, "indentation must be a multiple of two spaces");
					}
					if (sContent == "---")
					{
						if (bSawContent)
						{
							return Fail(uLineNumber, "multi-document files are not part of the format");
						}
						continue;
					}
					bSawContent = true;
		
					YamlLine line;
					line.uLineNumber = uLineNumber;
					line.uIndent = static_cast<uint32_t>(nIndent);
					line.sContent = sContent;
					outLines.push_back(line);
				}
				return true;
			}
		
			bool Load(const std::string& sText)
			{
				m_Members.clear();
		
				std::vector<YamlLine> lines;
				if (!CollectLines(sText, lines))
				{
					return false;
				}
				if (lines.empty())
				{
					return Fail(1, "the document is empty");
				}
		
				// The members live at the ROOT, or in the "hlslCompiler" section when the
				// document (the engine's VspPaths.yaml) has one.
				uint32_t uMemberIndent = 0;
				size_t nIndex = 0;
				for (size_t nLineIndex = 0; nLineIndex < lines.size(); ++nLineIndex)
				{
					if (lines[nLineIndex].uIndent == 0 && lines[nLineIndex].sContent == "hlslCompiler:")
					{
						uMemberIndent = 2;
						nIndex = nLineIndex + 1;
						break;
					}
				}
		
				while (nIndex < lines.size())
				{
					const YamlLine& line = lines[nIndex];
					if (line.uIndent < uMemberIndent)
					{
						break;   // The section ended.
					}
					if (line.uIndent > uMemberIndent)
					{
						return Fail(line.uLineNumber, "a line is indented without a parent key");
					}
		
					const size_t nColon = line.sContent.find(':');
					if (nColon == std::string::npos)
					{
						return Fail(line.uLineNumber, "a mapping entry needs 'key: value'");
					}
		
					std::string sName = line.sContent.substr(0, nColon);
					while (!sName.empty() && sName.back() == ' ')
					{
						sName.pop_back();
					}
					std::string sDecodedName;
					if (!DecodeScalar(sName, line.uLineNumber, sDecodedName))
					{
						return false;
					}
					sName = sDecodedName;
					if (sName.empty())
					{
						return Fail(line.uLineNumber, "a mapping entry has an empty key");
					}
					if (FindMember(sName) != nullptr)
					{
						return Fail(line.uLineNumber, "duplicate key '" + sName + "'");
					}
		
					const uint32_t uEntryLineNumber = line.uLineNumber;
					const std::string sRest = line.sContent.substr(nColon + 1);
					YamlMember member;
					member.sName = sName;
					++nIndex;
		
					if (!sRest.empty())
					{
						if (sRest[0] != ' ')
						{
							return Fail(uEntryLineNumber, "a mapping entry needs exactly one space after ':'");
						}
						const std::string sValueText = sRest.substr(1);
						if (!sValueText.empty() && sValueText[0] == ' ')
						{
							return Fail(uEntryLineNumber, "a mapping entry needs exactly one space after ':'");
						}
						if (!DecodeScalar(sValueText, uEntryLineNumber, member.sValue))
						{
							return false;
						}
						m_Members.push_back(member);
						continue;
					}
		
					// A nested block: the only one this configuration uses is a sequence of
					// scalars, one "- item" line per element.
					member.bIsSequence = true;
					while (nIndex < lines.size() && lines[nIndex].uIndent > uMemberIndent)
					{
						const YamlLine& itemLine = lines[nIndex];
						if (itemLine.uIndent != uMemberIndent + 2)
						{
							return Fail(itemLine.uLineNumber, "a sequence entry must be indented two spaces deeper than its key");
						}
						if (itemLine.sContent.empty() || itemLine.sContent[0] != '-' ||
							(itemLine.sContent.size() > 1 && itemLine.sContent[1] != ' '))
						{
							return Fail(itemLine.uLineNumber, "a nested mapping is not part of the compiler's configuration");
						}
						const std::string sItemText = (itemLine.sContent.size() > 2) ? itemLine.sContent.substr(2) : std::string();
						std::string sItemValue;
						if (!DecodeScalar(sItemText, itemLine.uLineNumber, sItemValue))
						{
							return false;
						}
						member.Values.push_back(sItemValue);
						++nIndex;
					}
					m_Members.push_back(member);
				}
				return true;
			}
		
			// A member by name; a duplicated name was refused while loading.
			const YamlMember* FindMember(const std::string& sMemberName) const
			{
				for (const YamlMember& member : m_Members)
				{
					if (member.sName == sMemberName)
					{
						return &member;
					}
				}
				return nullptr;
			}
		
			std::vector<YamlMember> m_Members;
			std::string m_sErrorText;
			bool m_bIsValid = false;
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
		// hlslcc.yaml is the COMPILER'S OWN file: it names the Vulkan SDK, the DXC
		// installation and the SPIRV-Cross location, and it lives next to
		// HLSLCC.exe in the run directory. The engine's VspPaths.yaml keeps the same
		// members in an "hlslCompiler" section, so it is accepted too - the build and
		// the acceptance run pass it with --paths - and the two files therefore share
		// ONE vocabulary of member names instead of two that can drift apart.
		constexpr const char* k_pConfigurationFileName = "hlslcc.yaml";
		constexpr const char* k_pEngineConfigurationFileName = "VspPaths.yaml";
		constexpr const char* k_pRepositoryConfigurationDirectory = "Config";
		constexpr uint32_t k_nMaxAncestorSearchDepth = 6;

		// THE ONE LOCATION NAME THAT KEEPS A DEFAULT, because it is part of the
		// COMPILER'S OWN layout: the build stages the builtin library into "ShaderLibrary"
		// next to HLSLCC.exe. Every other location - the DXC include roots, the
		// compiler binary and the builtin library itself - is named by the
		// configuration file and has NO built-in fallback, which is what ApplyDefaults
		// documents.
		const char* const k_pDefaultBuiltinLibraryDirectoryName = "ShaderLibrary";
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
		// WHERE they are is now entirely the configuration file (hlslcc.yaml beside
		// the compiler, or the engine VspPaths.yaml passed with --paths), and a
		// configuration that names none of them reports that nothing was found
		// instead of silently probing a path that happens to exist on one machine.
		m_DxcIncludeRoots.clear();
		m_CompilerBinaryPaths.clear();
		m_BuiltinLibraryDirectories.clear();

		// A directory NAME is part of the compiler own layout - the builtin library
		// is staged into "ShaderLibrary" next to the executable by the same build step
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
			// staged run reads the hlslcc.yaml the stager put beside it, and a tool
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

		// Two documents spell this configuration: hlslcc.yaml keeps the members at
		// its ROOT, and the engine's VspPaths.yaml keeps them in an "hlslCompiler"
		// section. The section is entered only when the document HAS one, so the
		// same reader serves both and passing the engine's file with --paths keeps
		// working.
		YamlCursor cursor(sText);
		if (!cursor.IsValid())
		{
			std::fprintf(stderr, "HLSLCC: the path configuration '%s' is not valid YAML: %s\n",
				sFilePath.c_str(), cursor.GetErrorText().c_str());
			return false;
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
