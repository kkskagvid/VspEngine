#include "BuildToolPathConfiguration.h"

#include <cstdio>
#include <cstring>

#if defined(_WIN32)
	#define WIN32_LEAN_AND_MEAN
	#include <Windows.h>
#endif

namespace
{
	// ---------------------------------------------------------------------
	// A minimal read-only JSON reader, in wide text
	// ---------------------------------------------------------------------
	// The tool reads ONE small document - the engine's path configuration - and
	// it is a separate program from the engine, so it carries the few lines it
	// needs rather than linking the runtime's reader. It understands the subset
	// the file uses: an object of members, strings and arrays of strings (and
	// arrays of small objects for the staging lists).
	//
	// Nothing throws: a document that cannot be read is reported through the
	// return value and a message.
	class WideJsonCursor
	{
	public:
		explicit WideJsonCursor(const std::wstring& sText) : m_sText(sText) {}

		// Moves the cursor to the member of the given name. A member that is not
		// there leaves the cursor unable to read anything.
		void SkipToMember(const std::wstring& sMemberName)
		{
			// A plain scan for the quoted member name: the document is one small
			// file written by this project, and the names in it are unique.
			const std::wstring sQuotedName = L"\"" + sMemberName + L"\"";
			const size_t nFoundIndex = m_sText.find(sQuotedName);
			if (nFoundIndex == std::wstring::npos)
			{
				m_nCursor = std::wstring::npos;
				return;
			}
			m_nCursor = nFoundIndex + sQuotedName.size();
		}

		// Reads a string value and moves past it.
		bool ReadStringValue(std::wstring& outValue)
		{
			SkipWhitespace();
			m_nCursor = m_sText.find(L'"', m_nCursor);
			if (m_nCursor == std::wstring::npos)
			{
				return false;
			}
			++m_nCursor;

			outValue.clear();
			while (m_nCursor < m_sText.size())
			{
				const wchar_t cCharacter = m_sText[m_nCursor++];
				if (cCharacter == L'\\' && m_nCursor < m_sText.size())
				{
					// A Windows separator is written "\\" in JSON and has to come
					// back as one backslash.
					const wchar_t cEscaped = m_sText[m_nCursor++];
					switch (cEscaped)
					{
					case L'n':  outValue.push_back(L'\n'); break;
					case L't':  outValue.push_back(L'\t'); break;
					case L'r':  outValue.push_back(L'\r'); break;
					case L'"':  outValue.push_back(L'"'); break;
					case L'\\': outValue.push_back(L'\\'); break;
					case L'/':  outValue.push_back(L'/'); break;
					default:    outValue.push_back(cEscaped); break;
					}
					continue;
				}
				if (cCharacter == L'"')
				{
					return true;
				}
				outValue.push_back(cCharacter);
			}
			return false;   // The string was not terminated.
		}

		// Reads an array of strings.
		bool ReadStringArrayValue(std::vector<std::wstring>& outValues)
		{
			SkipWhitespace();
			if (m_nCursor >= m_sText.size() || m_sText[m_nCursor] != L'[')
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
				if (m_sText[m_nCursor] == L']')
				{
					++m_nCursor;
					return !outValues.empty();
				}
				if (m_sText[m_nCursor] == L',')
				{
					++m_nCursor;
					continue;
				}

				std::wstring sElement;
				if (!ReadStringValue(sElement))
				{
					return false;
				}
				outValues.push_back(sElement);
			}
			return false;
		}

		// Reads an array of objects that each carry a "name" and a
		// "sourceRelativePath".
		bool ReadStageEntryArrayValue(std::vector<BuildToolPathConfiguration::StageEntry>& outEntries)
		{
			SkipWhitespace();
			if (m_nCursor >= m_sText.size() || m_sText[m_nCursor] != L'[')
			{
				return false;
			}
			++m_nCursor;

			outEntries.clear();
			while (m_nCursor < m_sText.size())
			{
				SkipWhitespace();
				if (m_nCursor >= m_sText.size())
				{
					return false;
				}
				if (m_sText[m_nCursor] == L']')
				{
					++m_nCursor;
					return !outEntries.empty();
				}
				if (m_sText[m_nCursor] == L',')
				{
					++m_nCursor;
					continue;
				}
				if (m_sText[m_nCursor] != L'{')
				{
					return false;
				}

				// One entry: read its members until its closing brace.
				const size_t nEntryEndIndex = m_sText.find(L'}', m_nCursor);
				if (nEntryEndIndex == std::wstring::npos)
				{
					return false;
				}
				const std::wstring sEntryText = m_sText.substr(m_nCursor, nEntryEndIndex - m_nCursor);
				m_nCursor = nEntryEndIndex + 1;

				BuildToolPathConfiguration::StageEntry entry;
				WideJsonCursor entryCursor(sEntryText);
				entryCursor.SkipToMember(L"name");
				if (!entryCursor.ReadStringValue(entry.Name))
				{
					return false;
				}
				entryCursor.SkipToMember(L"sourceRelativePath");
				if (!entryCursor.ReadStringValue(entry.SourceRelativePath))
				{
					return false;
				}
				outEntries.push_back(entry);
			}
			return false;
		}

		// Reads a member of the object the cursor is in as a string.
		bool ReadStringMember(const std::wstring& sMemberName, std::wstring& outValue)
		{
			SkipToMember(sMemberName);
			return ReadStringValue(outValue);
		}

		// Reads a member of the object the cursor is in as an array of strings.
		bool ReadStringArrayMember(const std::wstring& sMemberName, std::vector<std::wstring>& outValues)
		{
			SkipToMember(sMemberName);
			return ReadStringArrayValue(outValues);
		}

		// Reads a member of the object the cursor is in as an array of stage
		// entries.
		bool ReadStageEntryArrayMember(
			const std::wstring& sMemberName,
			std::vector<BuildToolPathConfiguration::StageEntry>& outEntries)
		{
			SkipToMember(sMemberName);
			return ReadStageEntryArrayValue(outEntries);
		}

	private:
		void SkipWhitespace()
		{
			while (m_nCursor < m_sText.size())
			{
				const wchar_t cCharacter = m_sText[m_nCursor];
				if (cCharacter == L' ' || cCharacter == L'\t' || cCharacter == L'\r' ||
					cCharacter == L'\n' || cCharacter == L':')
				{
					++m_nCursor;
					continue;
				}
				break;
			}
		}

		const std::wstring& m_sText;
		size_t m_nCursor = 0;
	};

	// Resolves a path that may carry ".." segments.
	std::wstring NormalizePath(const std::wstring& sPath)
	{
		std::vector<std::wstring> components;
		std::wstring sRoot;

		std::wstring sRemaining = sPath;
		if (sRemaining.size() >= 2 && sRemaining[1] == L':')
		{
			sRoot = sRemaining.substr(0, 2);
			sRemaining = sRemaining.substr(2);
		}

		size_t nIndex = 0;
		while (nIndex <= sRemaining.size())
		{
			const size_t nSeparatorIndex = sRemaining.find_first_of(L"\\/", nIndex);
			const size_t nEndIndex = (nSeparatorIndex == std::wstring::npos) ? sRemaining.size() : nSeparatorIndex;
			const std::wstring sComponent = sRemaining.substr(nIndex, nEndIndex - nIndex);

			if (!sComponent.empty() && sComponent != L".")
			{
				if (sComponent == L"..")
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

			if (nSeparatorIndex == std::wstring::npos)
			{
				break;
			}
			nIndex = nSeparatorIndex + 1;
		}

		std::wstring sResult = sRoot;
		for (const std::wstring& sComponent : components)
		{
			// ONE separator, always: a rooted path has none yet and gets its
			// leading one here, a drive root ("C:") or a share root
			// ("\\server\share") gets the separator before the next component.
			sResult += L"\\";
			sResult += sComponent;
		}
		return sResult;
	}

	bool WideFileExists(const std::wstring& sFilePath)
	{
#if defined(_WIN32)
		const DWORD nAttributes = ::GetFileAttributesW(sFilePath.c_str());
		return nAttributes != INVALID_FILE_ATTRIBUTES && (nAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
#else
		return false;
#endif
	}

	// Directory the running executable sits in (no trailing separator).
	std::wstring GetExecutableDirectory()
	{
#if defined(_WIN32)
		wchar_t sPathBuffer[2048] = {};
		const DWORD nLength = ::GetModuleFileNameW(nullptr, sPathBuffer, 2048);
		if (nLength == 0)
		{
			return std::wstring();
		}

		std::wstring sPath(sPathBuffer);
		const size_t nSeparatorIndex = sPath.find_last_of(L"\\/");
		return (nSeparatorIndex == std::wstring::npos) ? sPath : sPath.substr(0, nSeparatorIndex);
#else
		return std::wstring();
#endif
	}

	bool ReadWholeFile(const std::wstring& sFilePath, std::wstring& outText)
	{
		std::FILE* pFile = nullptr;
#if defined(_MSC_VER)
		if (_wfopen_s(&pFile, sFilePath.c_str(), L"rb") != 0)
		{
			pFile = nullptr;
		}
#else
		pFile = _wfopen(sFilePath.c_str(), L"rb");
#endif
		if (pFile == nullptr)
		{
			return false;
		}

		outText.clear();
		char sBuffer[8192];
		size_t nReadByteCount = 0;
		while ((nReadByteCount = std::fread(sBuffer, 1, sizeof(sBuffer), pFile)) > 0)
		{
			// The document is ASCII, so a byte is a wide character.
			for (size_t nByteIndex = 0; nByteIndex < nReadByteCount; ++nByteIndex)
			{
				outText.push_back(static_cast<wchar_t>(static_cast<unsigned char>(sBuffer[nByteIndex])));
			}
		}
		std::fclose(pFile);
		return true;
	}

	// Name of the configuration file and the directory the repository keeps it in.
	constexpr const wchar_t* k_pConfigurationFileName = L"VspPaths.json";
	constexpr const wchar_t* k_pRepositoryConfigurationDirectory = L"Config";

	// Built-in defaults: the layout the repository ships.
	const wchar_t* const k_pDefaultSolutionFileName = L"VspEngine.slnx";
	const wchar_t* const k_pDefaultRuntimeSourceRelativePaths[] =
	{
		L"Engine\\Binaries\\dotnet\\runtime\\10.0.10",
		L"Binaries\\dotnet\\runtime10.0.10",
	};
	const wchar_t* const k_pDefaultRuntimeStagedRelativePath =
		L"..\\..\\..\\Binaries\\dotnet\\runtime10.0.10";
	const wchar_t* const k_pDefaultVswhereRelativePath =
		L"Microsoft Visual Studio\\Installer\\vswhere.exe";
	const wchar_t* const k_pDefaultMSBuildRelativePaths[] =
	{
		L"Microsoft Visual Studio\\18\\Community\\MSBuild\\Current\\Bin\\MSBuild.exe",
		L"Microsoft Visual Studio\\18\\Professional\\MSBuild\\Current\\Bin\\MSBuild.exe",
		L"Microsoft Visual Studio\\18\\Enterprise\\MSBuild\\Current\\Bin\\MSBuild.exe",
		L"Microsoft Visual Studio\\2022\\Community\\MSBuild\\Current\\Bin\\MSBuild.exe",
		L"Microsoft Visual Studio\\2022\\Professional\\MSBuild\\Current\\Bin\\MSBuild.exe",
		L"Microsoft Visual Studio\\2022\\Enterprise\\MSBuild\\Current\\Bin\\MSBuild.exe",
	};
	const wchar_t* const k_pDefaultBinariesRelativePath = L"Engine\\Intermediate\\Binaries";

	// The shader step: where a game keeps its .vsf sources, the compiler that
	// turns them into the containers the engine loads, and the name of the folder
	// inside the run directory those containers go to.
	const wchar_t* const k_pDefaultShaderSourceRelativePaths[] =
	{
		L"Assembly\\Assets\\Shaders",
	};
	const wchar_t* const k_pDefaultShaderCompilerFileName = L"HLSLCC.exe";
	const wchar_t* const k_pDefaultShaderOutputDirectoryName = L"Shaders";
}

BuildToolPathConfiguration& BuildToolPathConfiguration::Get()
{
	static BuildToolPathConfiguration s_Configuration;
	return s_Configuration;
}

void BuildToolPathConfiguration::ApplyDefaults()
{
	m_sSolutionFileName = k_pDefaultSolutionFileName;

	m_RuntimeSourceRelativePaths.clear();
	for (const wchar_t* pPath : k_pDefaultRuntimeSourceRelativePaths)
	{
		m_RuntimeSourceRelativePaths.push_back(pPath);
	}

	m_sRuntimeStagedRelativePath = k_pDefaultRuntimeStagedRelativePath;

	m_sVswhereRelativePath = k_pDefaultVswhereRelativePath;

	m_MSBuildRelativePaths.clear();
	for (const wchar_t* pPath : k_pDefaultMSBuildRelativePaths)
	{
		m_MSBuildRelativePaths.push_back(pPath);
	}

	m_sBinariesRelativePath = k_pDefaultBinariesRelativePath;
	m_sBinariesSubdirectory = k_pDefaultBinariesRelativePath;

	// The lists the CONFIGURATION adds. The executables and their companion files
	// are staged by the tool itself and are not part of them.
	m_StagedFiles.clear();
	m_StagedDirectories.clear();

	m_ShaderSourceRelativePaths.clear();
	for (const wchar_t* pPath : k_pDefaultShaderSourceRelativePaths)
	{
		m_ShaderSourceRelativePaths.push_back(pPath);
	}
	m_sShaderCompilerFileName = k_pDefaultShaderCompilerFileName;
	m_sShaderOutputDirectoryName = k_pDefaultShaderOutputDirectoryName;
}

std::wstring BuildToolPathConfiguration::JoinWithRepositoryRoot(
	const std::wstring& sRepositoryRoot,
	const std::wstring& sRelativePath)
{
	if (sRepositoryRoot.empty())
	{
		return NormalizePath(sRelativePath);
	}
	return NormalizePath(sRepositoryRoot + L"\\" + sRelativePath);
}

bool BuildToolPathConfiguration::Load(const std::wstring& sExplicitFilePath, const std::wstring& sRepositoryRoot)
{
	ApplyDefaults();
	m_bIsLoaded = false;
	m_sConfigurationFilePath.clear();

	// ---- Find the file ----
	std::wstring sFilePath = sExplicitFilePath;
	if (!sFilePath.empty() && !WideFileExists(sFilePath))
	{
		std::fwprintf(stderr, L"[VspBuildTool] warning: the path configuration '%ls' does not exist.\n",
			sFilePath.c_str());
		sFilePath.clear();
	}

	if (sFilePath.empty() && !sRepositoryRoot.empty())
	{
		const std::wstring sRepositoryConfiguration =
			sRepositoryRoot + L"\\" + k_pRepositoryConfigurationDirectory + L"\\" + k_pConfigurationFileName;
		if (WideFileExists(sRepositoryConfiguration))
		{
			sFilePath = sRepositoryConfiguration;
		}
	}

	if (sFilePath.empty())
	{
		// Next to the executable: a staged tool directory carries a copy.
		const std::wstring sExecutableDirectory = GetExecutableDirectory();
		if (!sExecutableDirectory.empty())
		{
			const std::wstring sBesideExecutable = sExecutableDirectory + L"\\" + k_pConfigurationFileName;
			if (WideFileExists(sBesideExecutable))
			{
				sFilePath = sBesideExecutable;
			}
		}
	}

	if (sFilePath.empty())
	{
		std::fwprintf(stderr,
			L"[VspBuildTool] warning: no path configuration ('%ls') was found; the built-in layout is used. "
			L"Pass --paths <file> to name one.\n",
			k_pConfigurationFileName);
		return false;
	}

	// ---- Read it ----
	std::wstring sText;
	if (!ReadWholeFile(sFilePath, sText))
	{
		std::fwprintf(stderr, L"[VspBuildTool] error: the path configuration '%ls' could not be opened.\n",
			sFilePath.c_str());
		return false;
	}

	WideJsonCursor cursor(sText);
	cursor.SkipToMember(L"buildTool");

	uint32_t uMissingMemberCount = 0;
	std::wstring sValue;
	std::vector<std::wstring> rawValues;
	std::vector<StageEntry> entries;

	if (cursor.ReadStringMember(L"solutionFileName", sValue))
	{
		m_sSolutionFileName = sValue;
	}
	else
	{
		++uMissingMemberCount;
	}

	rawValues.clear();
	if (cursor.ReadStringArrayMember(L"runtimeSourceRelativePaths", rawValues))
	{
		m_RuntimeSourceRelativePaths.clear();
		for (const std::wstring& sRelativePath : rawValues)
		{
			m_RuntimeSourceRelativePaths.push_back(JoinWithRepositoryRoot(sRepositoryRoot, sRelativePath));
		}
	}
	else
	{
		++uMissingMemberCount;
	}

	if (cursor.ReadStringMember(L"runtimeStagedRelativePath", sValue))
	{
		// Kept RELATIVE: where the runtime is staged is a location inside (or just
		// above) the run directory, so the stager resolves it against that
		// directory - which is also where the engine looks for it.
		m_sRuntimeStagedRelativePath = sValue;
	}
	else
	{
		++uMissingMemberCount;
	}

	if (cursor.ReadStringMember(L"vswhereRelativePath", sValue))
	{
		m_sVswhereRelativePath = sValue;
	}
	else
	{
		++uMissingMemberCount;
	}

	rawValues.clear();
	if (cursor.ReadStringArrayMember(L"msbuildRelativePaths", rawValues))
	{
		m_MSBuildRelativePaths = rawValues;
	}
	else
	{
		++uMissingMemberCount;
	}

	if (cursor.ReadStringMember(L"binariesRelativePath", sValue))
	{
		m_sBinariesSubdirectory = sValue;
		m_sBinariesRelativePath = JoinWithRepositoryRoot(sRepositoryRoot, sValue);
	}
	else
	{
		++uMissingMemberCount;
	}

	entries.clear();
	if (cursor.ReadStageEntryArrayMember(L"stagedFiles", entries))
	{
		m_StagedFiles = entries;
	}
	else
	{
		++uMissingMemberCount;
	}

	entries.clear();
	if (cursor.ReadStageEntryArrayMember(L"stagedDirectories", entries))
	{
		m_StagedDirectories = entries;
	}
	else
	{
		++uMissingMemberCount;
	}

	// The shader members are read the same way, but they are NOT counted as
	// missing: they were added after the first path files were written, and a
	// project that never compiles shaders is not a project with a broken
	// configuration - the built-in defaults above are the same values.
	rawValues.clear();
	if (cursor.ReadStringArrayMember(L"shaderSourceRelativePaths", rawValues))
	{
		m_ShaderSourceRelativePaths.clear();
		for (const std::wstring& sRelativePath : rawValues)
		{
			m_ShaderSourceRelativePaths.push_back(JoinWithRepositoryRoot(sRepositoryRoot, sRelativePath));
		}
	}

	if (cursor.ReadStringMember(L"shaderCompilerFileName", sValue))
	{
		m_sShaderCompilerFileName = sValue;
	}

	if (cursor.ReadStringMember(L"shaderOutputDirectoryName", sValue))
	{
		m_sShaderOutputDirectoryName = sValue;
	}

	m_sConfigurationFilePath = sFilePath;
	m_bIsLoaded = true;

	if (uMissingMemberCount > 0)
	{
		std::fwprintf(stderr,
			L"[VspBuildTool] warning: %u member(s) of '%ls' are missing; the built-in layout is used for those.\n",
			uMissingMemberCount, sFilePath.c_str());
	}
	return true;
}
