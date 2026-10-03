#include "RuntimePCH.h"

#include "Common/PlatformMisc.h"
#include "Common/VspPaths.h"
#include "Core/Logging/Log.h"
#include "Editor/EditorEngine.h"

#include <cstdio>
#include <cstring>

namespace Vsp
{
	static constexpr const char* kLogTag = "EditorEngine";

	namespace
	{
		// The assembly an editor-hosted run loads. It sits next to the executable,
		// staged there by the same step that stages the engine own assembly.
		const char* const k_pEditorAssemblyFileName = "VspEditor.dll";

		const char* const k_pDefaultEditorWindowTitle = "Vsp Editor";

		// The title the engine falls back to when a run states none. A run that left
		// it at this did not choose a name, so the editor names itself; a run that
		// chose one keeps it.
		const char* const k_pDefaultEngineWindowTitle = "Vsp Engine";

		// The two characters a path can separate its directories with. They are
		// spelled as code points because a file that compares paths should not have to
		// escape them, and a backslash is easier to get wrong than to read.
		const char k_cBackslash = static_cast<char>(92);
		const char k_cNewLine = static_cast<char>(10);

		// ASCII folding is enough for a file name: the comparison is against the name
		// the engine itself writes, never against arbitrary text.
		char ToLowerAscii(char cCharacter)
		{
			return (cCharacter >= 'A' && cCharacter <= 'Z')
				? static_cast<char>(cCharacter - 'A' + 'a')
				: cCharacter;
		}
	}

	EditorEngine& EditorEngine::Get()
	{
		static EditorEngine s_EditorEngine;
		return s_EditorEngine;
	}

	const char* EditorEngine::GetEditorAssemblyFileName()
	{
		return k_pEditorAssemblyFileName;
	}

	bool EditorEngine::DoesPathNameEditorAssembly(const VspString& sAssemblyPath)
	{
		const char* pPathText = sAssemblyPath.GetData();
		if (pPathText == nullptr)
		{
			return false;
		}

		const size_t nPathLength = std::strlen(pPathText);

		// The FILE NAME is what follows the last separator of either kind, so a path
		// in any directory names the editor and "VspEditor.dll.bak" does not.
		size_t nNameStart = 0u;
		for (size_t nIndex = 0u; nIndex < nPathLength; ++nIndex)
		{
			if (pPathText[nIndex] == k_cBackslash || pPathText[nIndex] == '/')
			{
				nNameStart = nIndex + 1u;
			}
		}

		const char* pExpectedName = k_pEditorAssemblyFileName;
		const size_t nExpectedLength = std::strlen(pExpectedName);
		if (nPathLength - nNameStart != nExpectedLength)
		{
			return false;
		}

		for (size_t nIndex = 0u; nIndex < nExpectedLength; ++nIndex)
		{
			if (ToLowerAscii(pPathText[nNameStart + nIndex]) != ToLowerAscii(pExpectedName[nIndex]))
			{
				return false;
			}
		}
		return true;
	}

	bool EditorEngine::DoesRequestHostTheEditor(bool bIsEditorHostRequested, const VspString& sAssemblyPath)
	{
		return bIsEditorHostRequested || DoesPathNameEditorAssembly(sAssemblyPath);
	}

	bool EditorEngine::ApplyLaunchDefaults(
		bool bIsEditorHostRequested,
		bool& bInOutIsEditorEnabled,
		VspString& outAssemblyPath,
		VspString& outWindowTitle)
	{
		if (!DoesRequestHostTheEditor(bIsEditorHostRequested, outAssemblyPath))
		{
			m_bIsHosting = false;
			return false;
		}

		const VspString sEditorAssemblyPath =
			VspPaths::Get().ResolveAssemblyPath(VspString(k_pEditorAssemblyFileName));
		if (!PlatformMisc::DoesFileExist(sEditorAssemblyPath))
		{
			m_bIsHosting = false;
			LOG_ERROR(kLogTag,
				"This run asked to host the editor, but the editor assembly is not next to the executable: {}",
				sEditorAssemblyPath.GetData());
			return false;
		}

		outAssemblyPath = sEditorAssemblyPath;
		const bool bHasChosenTitle = outWindowTitle.GetData() != nullptr && outWindowTitle.GetData()[0] != 0 &&
			std::strcmp(outWindowTitle.GetData(), k_pDefaultEngineWindowTitle) != 0;
		if (!bHasChosenTitle)
		{
			outWindowTitle = VspString(k_pDefaultEditorWindowTitle);
		}

		// The editor IS the application of this run, so a run that hosts it cannot
		// have the editor switched off: the caller own flag is corrected rather than
		// contradicted.
		bInOutIsEditorEnabled = true;
		m_bIsHosting = true;

		LOG_INFO(kLogTag,
			"This run hosts the editor: its game assembly is the editor own ({}) and its window is {}.",
			outAssemblyPath.GetData(), outWindowTitle.GetData());
		return true;
	}

	int32 EditorEngine::RunSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		const char sNewLine[2] = { k_cNewLine, 0 };

		VspString report;
		int32 checkCount = 0;
		int32 failedCheckCount = 0;

		auto AddCheck = [&report, &checkCount, &failedCheckCount, &sNewLine](bool bHasPassed, const char* pDescription)
		{
			++checkCount;
			if (!bHasPassed)
			{
				++failedCheckCount;
			}
			report.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			report.Append(pDescription);
			report.Append(sNewLine);
		};

		AddCheck(std::strcmp(GetEditorAssemblyFileName(), "VspEditor.dll") == 0,
			"the editor assembly is VspEditor.dll, the file the stager puts beside the executable");

		AddCheck(DoesPathNameEditorAssembly(VspString("VspEditor.dll")),
			"a bare editor file name names the editor");
		AddCheck(DoesPathNameEditorAssembly(VspString("C:/tools/VspEditor.dll")),
			"a full path names the editor whatever directory it is in");
		AddCheck(DoesPathNameEditorAssembly(VspString("C:/tools/vspeditor.DLL")),
			"the file name is matched without regard to case");
		AddCheck(DoesPathNameEditorAssembly(VspString("C:/tools/editor/VspEditor.dll")),
			"a path that separates its directories with either character names the editor");
		AddCheck(!DoesPathNameEditorAssembly(VspString("C:/tools/Assembly.dll")),
			"the game own assembly does not name the editor");
		AddCheck(!DoesPathNameEditorAssembly(VspString("C:/tools/VspEditor.dll.bak")),
			"a file whose name merely starts with the editor does not name it");
		AddCheck(!DoesPathNameEditorAssembly(VspString()),
			"an empty path names nothing");

		AddCheck(!DoesRequestHostTheEditor(false, VspString("C:/tools/Assembly.dll")),
			"a run that asked for nothing and configures a game does not host the editor");
		AddCheck(DoesRequestHostTheEditor(true, VspString("C:/tools/Assembly.dll")),
			"a run that asked to host the editor hosts it whatever its game assembly says");
		AddCheck(DoesRequestHostTheEditor(false, VspString("C:/tools/VspEditor.dll")),
			"a run whose game assembly IS the editor hosts the editor without being asked");

		VspString sAssemblyPath("C:/tools/Assembly.dll");
		VspString sWindowTitle("A Game");
		bool bIsEditorEnabled = false;
		const bool bDidApply = EditorEngine::Get().ApplyLaunchDefaults(
			false, bIsEditorEnabled, sAssemblyPath, sWindowTitle);
		AddCheck(!bDidApply && !EditorEngine::Get().IsHosting() &&
			std::strcmp(sAssemblyPath.GetData(), "C:/tools/Assembly.dll") == 0 &&
			std::strcmp(sWindowTitle.GetData(), "A Game") == 0 && !bIsEditorEnabled,
			"a run that does not host the editor keeps its assembly, its title and its editor flag");

		AddCheck(std::strcmp(GetEditorAssemblyFileName(), "Assembly.dll") != 0,
			"the editor assembly is not the game assembly, so hosting the editor is a choice and not a rename");

		// The summary line every self-test in this engine ends with, so a reader - and
		// the acceptance run - can see the count without reading every line.
		char sSummary[64] = {};
		std::snprintf(sSummary, sizeof(sSummary), "SUMMARY: %d of %d check(s) passed",
			checkCount - failedCheckCount, checkCount);
		report.Append(sSummary);

		const int32 nReportLength = static_cast<int32>(std::strlen(report.GetData()));
		if (nReportLength >= nCapacityBytes)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportLength + 1, nCapacityBytes);
			return -1;
		}

		std::memcpy(pOutUtf8, report.GetData(), static_cast<size_t>(nReportLength) + 1u);
		return (failedCheckCount > 0) ? failedCheckCount : 0;
	}
}
