// Moved from Engine/Source/Runtime/Resource/Src/Resource.cpp so test code lives under Engine/Source/Tests.
#include <cstring>

#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "Core/Yaml/YamlReader.h"
#include "Core/Yaml/YamlWriter.h"
#include "Resource/Resource.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ResourceTests";

	// The two documents the test writes and removes again.
	static constexpr const char* k_pSelfTestDocumentName = "ResourceSelfTest.yaml";
	static constexpr const char* k_pSelfTestCreatedDocumentName = "ResourceSelfTestCreated.yaml";

	namespace
	{
		void AppendCheck(String& outReport, bool bHasPassed, const char* pDescription, int32& nCheckCount, int32& nFailedCheckCount)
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

	int32 RunResourceSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		String sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		// A document that exercises what the writer has to get right: a string with
		// a QUOTE and a NEWLINE in it, a whole number, a fraction, a boolean, an
		// array and a nested object.
		const String sGreeting("hi \"there\"\nbye");

		YamlValue document;
		document.SetObject();
		document.AddMember("greeting").SetString(sGreeting);
		document.AddMember("n").SetNumber(2.0);
		document.AddMember("ratio").SetNumber(0.5);
		document.AddMember("flag").SetBoolean(true);

		YamlValue& tags = document.AddMember("tags");
		tags.SetArray();
		tags.AddElement().SetString(String("a"));
		tags.AddElement().SetString(String("b"));

		YamlValue& child = document.AddMember("child");
		child.SetObject();
		child.AddMember("id").SetNumber(7.0);

		// 1..6 - the text, and what reading it back gives.
		String sDocumentText;
		YamlWriter::Write(document, sDocumentText);
		AppendCheck(sReport, !sDocumentText.IsEmpty(), "the writer produced text", nCheckCount, nFailedCheckCount);

		YamlValue reparsed;
		String sParseErrorText;
		const bool bParsed = YamlReader::Parse(sDocumentText.GetData(), reparsed, sParseErrorText);
		AppendCheck(sReport, bParsed, "the text it wrote parses back", nCheckCount, nFailedCheckCount);

		String sReparsedText;
		YamlWriter::Write(reparsed, sReparsedText);
		AppendCheck(sReport,
			bParsed && sReparsedText.Equals(sDocumentText),
			"writing the parsed document again is the same text",
			nCheckCount, nFailedCheckCount);

		String sGreetingReadBack;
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
		const String sDocumentName(k_pSelfTestDocumentName);
		Resource::Delete(sDocumentName);

		AppendCheck(sReport, Resource::SaveYaml(sDocumentName, document), "the document was saved", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport, Resource::Exists(sDocumentName), "the saved document exists", nCheckCount, nFailedCheckCount);
		AppendCheck(sReport, Resource::GetByteSize(sDocumentName) > 0u, "the saved document is not empty", nCheckCount, nFailedCheckCount);

		YamlValue loaded;
		const bool bLoaded = Resource::LoadYaml(sDocumentName, loaded);
		AppendCheck(sReport, bLoaded, "the document was loaded back", nCheckCount, nFailedCheckCount);
		String sLoadedGreeting;
		AppendCheck(sReport,
			bLoaded && loaded["greeting"].TryGetString(sLoadedGreeting) && sLoadedGreeting.Equals(sGreeting),
			"the loaded document holds what was saved",
			nCheckCount, nFailedCheckCount);

		// 12..13 - creating a document, and the difference between "made it" and
		// "it was already there".
		const String sCreatedDocumentName(k_pSelfTestCreatedDocumentName);
		Resource::Delete(sCreatedDocumentName);

		AppendCheck(sReport,
			Resource::CreateYamlDocument(sCreatedDocumentName) && Resource::Exists(sCreatedDocumentName),
			"creating a document makes the file",
			nCheckCount, nFailedCheckCount);
		AppendCheck(sReport,
			!Resource::CreateYamlDocument(sDocumentName),
			"creating a document that exists writes nothing and says so",
			nCheckCount, nFailedCheckCount);

		// 14 - and the self-test cleans up after itself, so a run leaves no file.
		Resource::Delete(sDocumentName);
		Resource::Delete(sCreatedDocumentName);
		AppendCheck(sReport,
			!Resource::Exists(sDocumentName) && !Resource::Exists(sCreatedDocumentName),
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
