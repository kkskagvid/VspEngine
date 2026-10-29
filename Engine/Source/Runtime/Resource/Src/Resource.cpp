#include "Core/RuntimePCH.h"

#include <cstring>

#include "Resource/Resource.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include "Core/VspPathBuilder.h"
#include "Core/Json/JsonWriter.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Resource";

	// The self-test writes two documents next to whatever the process is working
	// in and removes them again; the names are here so the two calls that use them
	// cannot drift apart.
	static constexpr const char* k_pSelfTestDocumentName = "ResourceSelfTest.json";
	static constexpr const char* k_pSelfTestCreatedDocumentName = "ResourceSelfTestCreated.json";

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
		// turning "C:\assets\x.json" into "<root>\C:\assets\x.json" is never what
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

	bool Resource::LoadJson(const VspString& sResourceName, JsonValue& outValue)
	{
		outValue = JsonValue();

		const VspString sPath = ResolvePath(sResourceName);
		std::string sText;
		if (!FileSystem::ReadFileText(sPath, sText))
		{
			return false;
		}

		VspString sErrorText;
		if (!JsonReader::Parse(sText.c_str(), outValue, sErrorText))
		{
			LOG_ERROR(kLogTag, "The document '{}' could not be parsed: {}", sPath.GetData(), sErrorText.GetData());
			outValue = JsonValue();
			return false;
		}
		return true;
	}

	bool Resource::SaveJson(const VspString& sResourceName, const JsonValue& Value, bool bPrettyPrint)
	{
		return JsonWriter::WriteFile(ResolvePath(sResourceName), Value, bPrettyPrint);
	}

	bool Resource::CreateJsonDocument(const VspString& sResourceName)
	{
		const VspString sPath = ResolvePath(sResourceName);
		if (PlatformMisc::DoesFileExist(sPath))
		{
			// "Create" means "make it exist". A document that is already there is not
			// an error, but nothing is written either - overwriting it because
			// someone asked to create it would throw away their work.
			return false;
		}

		JsonValue emptyDocument;
		emptyDocument.SetObject();
		return JsonWriter::WriteFile(sPath, emptyDocument, true);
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

		JsonValue document;
		document.SetObject();
		document.AddMember("greeting").SetString(sGreeting);
		document.AddMember("n").SetNumber(2.0);
		document.AddMember("ratio").SetNumber(0.5);
		document.AddMember("flag").SetBoolean(true);

		JsonValue& tags = document.AddMember("tags");
		tags.SetArray();
		tags.AddElement().SetString(VspString("a"));
		tags.AddElement().SetString(VspString("b"));

		JsonValue& child = document.AddMember("child");
		child.SetObject();
		child.AddMember("id").SetNumber(7.0);

		// 1..6 - the text, and what reading it back gives.
		VspString sCompactText;
		JsonWriter::Write(document, sCompactText, false);
		AppendCheck(sReport, !sCompactText.IsEmpty(), "the writer produced text", nCheckCount, nFailedCheckCount);

		JsonValue reparsed;
		VspString sParseErrorText;
		const bool bParsed = JsonReader::Parse(sCompactText.GetData(), reparsed, sParseErrorText);
		AppendCheck(sReport, bParsed, "the text it wrote parses back", nCheckCount, nFailedCheckCount);

		VspString sReparsedText;
		JsonWriter::Write(reparsed, sReparsedText, false);
		AppendCheck(sReport,
			bParsed && sReparsedText.Equals(sCompactText),
			"writing the parsed document again is the same text",
			nCheckCount, nFailedCheckCount);

		AppendCheck(sReport,
			bParsed && std::strcmp(reparsed["greeting"].GetString().GetData(), sGreeting.GetData()) == 0,
			"a string with a quote and a newline survives the round trip",
			nCheckCount, nFailedCheckCount);

		AppendCheck(sReport,
			bParsed && reparsed["n"].GetNumber() == 2.0 && reparsed["ratio"].GetNumber() == 0.5 &&
				reparsed["flag"].GetBoolean() && reparsed["tags"].GetElementCount() == 2u &&
				reparsed["child"]["id"].GetNumber() == 7.0,
			"the numbers, the boolean, the array and the nested object come back",
			nCheckCount, nFailedCheckCount);

		AppendCheck(sReport,
			bParsed && std::strcmp(sReparsedText.GetData(), sCompactText.GetData()) == 0,
			"the round trip is stable (a second write matches the first)",
			nCheckCount, nFailedCheckCount);

		// 7..11 - the same thing through the file system.
		const VspString sDocumentName(k_pSelfTestDocumentName);
		Delete(sDocumentName);

		AppendCheck(sReport, SaveJson(sDocumentName, document), "the document was saved", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport, Exists(sDocumentName), "the saved document exists", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport, GetByteSize(sDocumentName) > 0u, "the saved document is not empty", nCheckCount, nFailedCheckCount);

		JsonValue loaded;
		const bool bLoaded = LoadJson(sDocumentName, loaded);
		AppendCheck(sReport, bLoaded, "the document was loaded back", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport,
			bLoaded && std::strcmp(loaded["greeting"].GetString().GetData(), sGreeting.GetData()) == 0,
			"the loaded document holds what was saved",
			nCheckCount, nFailedCheckCount);

		// 12..13 - creating a document, and the difference between "made it" and
		// "it was already there".
		const VspString sCreatedDocumentName(k_pSelfTestCreatedDocumentName);
		Delete(sCreatedDocumentName);

		AppendCheck(sReport,
			CreateJsonDocument(sCreatedDocumentName) && Exists(sCreatedDocumentName),
			"creating a document makes the file",
			nCheckCount, nFailedCheckCount);
		AppendCheck(sReport,
			!CreateJsonDocument(sDocumentName),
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
