#include "Core/RuntimePCH.h"

#include <cstring>

#include "Resource/Resource.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include "Core/VspPathBuilder.h"
#include "Core/Yaml/YamlReader.h"
#include "Core/Yaml/YamlWriter.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Resource";

	// The self-test writes two documents next to whatever the process is working
	// in and removes them again; the names are here so the two calls that use them
	// cannot drift apart.
	static constexpr const char* k_pSelfTestDocumentName = "ResourceSelfTest.yaml";
	static constexpr const char* k_pSelfTestCreatedDocumentName = "ResourceSelfTestCreated.yaml";

	namespace
	{
		// The root a relative name resolves against. A function-local static, so a
		// call made from another translation unit's static initializer cannot see it
		// before it exists.
		VspString& GetRootStorage()
		{
			static VspString s_Root;
			return s_Root;
		}

		// Appends one line to the self-test report and counts it.
		void AppendCheck(VspString& outReport, bool bHasPassed, const char* pDescription, int32& nCheckCount, int32& nFailedCheckCount)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}

			outReport.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			outReport.Append(pDescription);
			outReport.Append("\n");
		}
	}

	void Resource::SetRoot(const VspString& sRootDirectory)
	{
		GetRootStorage() = sRootDirectory;
	}

	const VspString& Resource::GetRoot()
	{
		return GetRootStorage();
	}

	VspString Resource::ResolvePath(const VspString& sResourceName)
	{
		const VspString& sRoot = GetRootStorage();

		// A name that is already ABSOLUTE, or a root nobody set, is used as given:
		// turning "C:\assets\x.yaml" into "<root>\C:\assets\x.yaml" is never what
		// a caller meant.
		const bool bIsAbsolute = !sResourceName.IsEmpty() &&
			(sResourceName.GetData()[0] == '\\' || sResourceName.GetData()[0] == '/' ||
				(sResourceName.GetByteLength() > 1 && sResourceName.GetData()[1] == ':'));

		if (sRoot.IsEmpty() || bIsAbsolute)
		{
			return sResourceName;
		}

		return VspPathBuilder(sRoot).ToPathWith(sResourceName);
	}

	bool Resource::Exists(const VspString& sResourceName)
	{
		return PlatformMisc::DoesFileExist(ResolvePath(sResourceName));
	}

	uint64 Resource::GetByteSize(const VspString& sResourceName)
	{
		return FileSystem::GetFileByteSize(ResolvePath(sResourceName));
	}

	bool Resource::Delete(const VspString& sResourceName)
	{
		return FileSystem::DeleteFile(ResolvePath(sResourceName));
	}

	bool Resource::CreateDirectory(const VspString& sResourceName)
	{
		return FileSystem::CreateDirectory(ResolvePath(sResourceName));
	}

	bool Resource::LoadText(const VspString& sResourceName, VspString& outText)
	{
		outText.Clear();

		std::string sText;
		if (!FileSystem::ReadFileText(ResolvePath(sResourceName), sText))
		{
			return false;
		}

		outText = VspString(sText.c_str());
		return true;
	}

	bool Resource::SaveText(const VspString& sResourceName, const VspString& sText)
	{
		const std::string sUtf8(sText.GetData(), sText.GetByteLength());
		return FileSystem::WriteFileText(ResolvePath(sResourceName), sUtf8);
	}

	bool Resource::LoadBytes(const VspString& sResourceName, std::vector<uint8>& outBytes)
	{
		return FileSystem::ReadFileBytes(ResolvePath(sResourceName), outBytes);
	}

	bool Resource::SaveBytes(const VspString& sResourceName, const void* pBytes, size_t nByteCount)
	{
		return FileSystem::WriteFileBytes(ResolvePath(sResourceName), pBytes, nByteCount);
	}

	bool Resource::LoadYaml(const VspString& sResourceName, YamlValue& outValue)
	{
		outValue = YamlValue();

		const VspString sPath = ResolvePath(sResourceName);
		VspString sErrorText;
		if (!YamlReader::ParseFile(sPath, outValue, sErrorText))
		{
			LOG_ERROR(kLogTag, "The document '{}' could not be parsed: {}", sPath.GetData(), sErrorText.GetData());
			outValue = YamlValue();
			return false;
		}
		return true;
	}

	bool Resource::SaveYaml(const VspString& sResourceName, const YamlValue& Value)
	{
		return YamlWriter::WriteFile(ResolvePath(sResourceName), Value);
	}

	bool Resource::CreateYamlDocument(const VspString& sResourceName)
	{
		const VspString sPath = ResolvePath(sResourceName);
		if (PlatformMisc::DoesFileExist(sPath))
		{
			// "Create" means "make it exist". A document that is already there is not
			// an error, but nothing is written either - overwriting it because
			// someone asked to create it would throw away their work.
			return false;
		}

		YamlValue emptyDocument;
		emptyDocument.SetObject();
		return YamlWriter::WriteFile(sPath, emptyDocument);
	}

	int32 Resource::RunSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		VspString sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		// A document that exercises what the writer has to get right: a string with
		// a QUOTE and a NEWLINE in it, a whole number, a fraction, a boolean, an
		// array and a nested object.
		const VspString sGreeting("hi \"there\"\nbye");

		YamlValue document;
		document.SetObject();
		document.AddMember("greeting").SetString(sGreeting);
		document.AddMember("n").SetNumber(2.0);
		document.AddMember("ratio").SetNumber(0.5);
		document.AddMember("flag").SetBoolean(true);

		YamlValue& tags = document.AddMember("tags");
		tags.SetArray();
		tags.AddElement().SetString(VspString("a"));
		tags.AddElement().SetString(VspString("b"));

		YamlValue& child = document.AddMember("child");
		child.SetObject();
		child.AddMember("id").SetNumber(7.0);

		// 1..6 - the text, and what reading it back gives.
		VspString sDocumentText;
		YamlWriter::Write(document, sDocumentText);
		AppendCheck(sReport, !sDocumentText.IsEmpty(), "the writer produced text", nCheckCount, nFailedCheckCount);

		YamlValue reparsed;
		VspString sParseErrorText;
		const bool bParsed = YamlReader::Parse(sDocumentText.GetData(), reparsed, sParseErrorText);
		AppendCheck(sReport, bParsed, "the text it wrote parses back", nCheckCount, nFailedCheckCount);

		VspString sReparsedText;
		YamlWriter::Write(reparsed, sReparsedText);
		AppendCheck(sReport,
			bParsed && sReparsedText.Equals(sDocumentText),
			"writing the parsed document again is the same text",
			nCheckCount, nFailedCheckCount);

		VspString sGreetingReadBack;
		AppendCheck(sReport,
			bParsed && reparsed["greeting"].TryGetString(sGreetingReadBack) && sGreetingReadBack.Equals(sGreeting),
			"a string with a quote and a newline survives the round trip",
			nCheckCount, nFailedCheckCount);

		double dNumberReadBack = 0.0;
		double dRatioReadBack = 0.0;
		bool bFlagReadBack = false;
		int32 nChildId = 0;
		AppendCheck(sReport,
			bParsed &&
				reparsed["n"].TryGetNumber(dNumberReadBack) && dNumberReadBack == 2.0 &&
				reparsed["ratio"].TryGetNumber(dRatioReadBack) && dRatioReadBack == 0.5 &&
				reparsed["flag"].TryGetBoolean(bFlagReadBack) && bFlagReadBack &&
				reparsed["tags"].GetElementCount() == 2u &&
				reparsed["child"]["id"].TryGetInt(nChildId) && nChildId == 7,
			"the numbers, the boolean, the array and the nested object come back",
			nCheckCount, nFailedCheckCount);

		AppendCheck(sReport,
			bParsed && sReparsedText.Equals(sDocumentText),
			"the round trip is stable (a second write matches the first)",
			nCheckCount, nFailedCheckCount);

		// 7..11 - the same thing through the file system.
		const VspString sDocumentName(k_pSelfTestDocumentName);
		Delete(sDocumentName);

		AppendCheck(sReport, SaveYaml(sDocumentName, document), "the document was saved", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport, Exists(sDocumentName), "the saved document exists", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport, GetByteSize(sDocumentName) > 0u, "the saved document is not empty", nCheckCount, nFailedCheckCount);

		YamlValue loaded;
		const bool bLoaded = LoadYaml(sDocumentName, loaded);
		AppendCheck(sReport, bLoaded, "the document was loaded back", nCheckCount, nFailedCheckCount);
		VspString sLoadedGreeting;
		AppendCheck(sReport,
			bLoaded && loaded["greeting"].TryGetString(sLoadedGreeting) && sLoadedGreeting.Equals(sGreeting),
			"the loaded document holds what was saved",
			nCheckCount, nFailedCheckCount);

		// 12..13 - creating a document, and the difference between "made it" and
		// "it was already there".
		const VspString sCreatedDocumentName(k_pSelfTestCreatedDocumentName);
		Delete(sCreatedDocumentName);

		AppendCheck(sReport,
			CreateYamlDocument(sCreatedDocumentName) && Exists(sCreatedDocumentName),
			"creating a document makes the file",
			nCheckCount, nFailedCheckCount);
		AppendCheck(sReport,
			!CreateYamlDocument(sDocumentName),
			"creating a document that exists writes nothing and says so",
			nCheckCount, nFailedCheckCount);

		// 14 - and the self-test cleans up after itself, so a run leaves no file.
		Delete(sDocumentName);
		Delete(sCreatedDocumentName);
		AppendCheck(sReport,
			!Exists(sDocumentName) && !Exists(sCreatedDocumentName),
			"the self-test removed the files it wrote",
			nCheckCount, nFailedCheckCount);

		sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

		// The report is copied into the caller's buffer, terminated, and the caller
		// is told how many checks FAILED (0 = everything passed).
		const size_t nReportByteCount = sReport.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return nFailedCheckCount;
	}
}
