#include "Core/RuntimePCH.h"

#include "Core/FileSystem.h"
#include "Core/Json/JsonWriter.h"
#include "Core/Logging/Log.h"
#include "Core/String/VspStringFormat.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "JsonWriter";

	namespace
	{
		// One level of indentation. A configuration file is read by people, and two
		// spaces per level is the setting nobody has to be told.
		constexpr const char* k_pIndent = "  ";

		void AppendIndent(VspString& outText, uint32 uDepth)
		{
			for (uint32 uLevel = 0; uLevel < uDepth; ++uLevel)
			{
				outText.Append(k_pIndent);
			}
		}

		// A string member: the quotes, the escapes JSON requires, and a control
		// character as \uXXXX - a raw newline inside a string is not JSON.
		void AppendEscapedString(VspString& outText, const VspString& sValue)
		{
			outText.Append("\"");

			const char* pText = sValue.GetData();
			const size_t nByteCount = sValue.GetByteLength();
			for (size_t nIndex = 0; nIndex < nByteCount; ++nIndex)
			{
				const unsigned char cCharacter = static_cast<unsigned char>(pText[nIndex]);
				switch (cCharacter)
				{
				case '"':  outText.Append("\\\""); break;
				case '\\': outText.Append("\\\\"); break;
				case '\n': outText.Append("\\n"); break;
				case '\r': outText.Append("\\r"); break;
				case '\t': outText.Append("\\t"); break;
				case '\b': outText.Append("\\b"); break;
				case '\f': outText.Append("\\f"); break;
				default:
					if (cCharacter < 0x20)
					{
						outText.Append(VspFormat::Format("\\u{:04x}", static_cast<uint32>(cCharacter)));
					}
					else
					{
						// Every other byte - including every byte of a UTF-8 sequence -
						// goes out as it came in, a RAW byte at a time: the document IS
						// UTF-8, and a byte above 0x7F is part of a character. Appending
						// it as a code point would re-encode the byte and corrupt every
						// non-ASCII string in the document.
						outText.Append(pText + nIndex, 1);
					}
					break;
				}
			}

			outText.Append("\"");
		}

		void AppendNumber(VspString& outText, double dValue)
		{
			// A whole number is written WITHOUT a decimal point: a configuration
			// value of 2 should read as 2, and it is also what makes a read-write
			// round trip produce the same text instead of drifting to 2.0.
			if (dValue == static_cast<double>(static_cast<int64>(dValue)))
			{
				outText.Append(VspFormat::Format("{:d}", static_cast<int64>(dValue)));
				return;
			}

			// 17 significant digits round-trip a double exactly, and fmt's 'g' drops
			// the trailing zeros a fixed precision would leave behind.
			outText.Append(VspFormat::Format("{:.17g}", dValue));
		}

		void AppendValue(VspString& outText, const JsonValue& Value, bool bPrettyPrint, uint32 uDepth);

		void AppendArray(VspString& outText, const JsonValue& Value, bool bPrettyPrint, uint32 uDepth)
		{
			const uint32 uElementCount = Value.GetElementCount();
			if (uElementCount == 0u)
			{
				outText.Append("[]");
				return;
			}

			outText.Append("[");
			for (uint32 uIndex = 0u; uIndex < uElementCount; ++uIndex)
			{
				if (bPrettyPrint)
				{
					outText.Append("\n");
					AppendIndent(outText, uDepth + 1u);
				}

				AppendValue(outText, Value.GetElement(uIndex), bPrettyPrint, uDepth + 1u);
				if (uIndex + 1u < uElementCount)
				{
					outText.Append(",");
				}
			}

			if (bPrettyPrint)
			{
				outText.Append("\n");
				AppendIndent(outText, uDepth);
			}
			outText.Append("]");
		}

		void AppendObject(VspString& outText, const JsonValue& Value, bool bPrettyPrint, uint32 uDepth)
		{
			const uint32 uMemberCount = Value.GetMemberCount();
			if (uMemberCount == 0u)
			{
				outText.Append("{}");
				return;
			}

			outText.Append("{");
			for (uint32 uIndex = 0u; uIndex < uMemberCount; ++uIndex)
			{
				if (bPrettyPrint)
				{
					outText.Append("\n");
					AppendIndent(outText, uDepth + 1u);
				}

				AppendEscapedString(outText, Value.GetMemberName(uIndex));
				outText.Append(": ");
				AppendValue(outText, Value.GetMember(uIndex), bPrettyPrint, uDepth + 1u);
				if (uIndex + 1u < uMemberCount)
				{
					outText.Append(",");
				}
			}

			if (bPrettyPrint)
			{
				outText.Append("\n");
				AppendIndent(outText, uDepth);
			}
			outText.Append("}");
		}

		void AppendValue(VspString& outText, const JsonValue& Value, bool bPrettyPrint, uint32 uDepth)
		{
			if (uDepth > JsonWriter::k_nMaximumDepth)
			{
				// Refusing to recurse is the difference between an unreadable document
				// and a crashed process; the placeholder keeps the rest of the
				// document writable and the reason is logged once, here.
				LOG_ERROR(kLogTag, "A value nested deeper than {} level(s) was written as null.", JsonWriter::k_nMaximumDepth);
				outText.Append("null");
				return;
			}

			switch (Value.GetType())
			{
			case JsonValue::Type::Null:    outText.Append("null"); break;
			case JsonValue::Type::Boolean: outText.Append(Value.GetBoolean() ? "true" : "false"); break;
			case JsonValue::Type::Number:  AppendNumber(outText, Value.GetNumber()); break;
			case JsonValue::Type::String:  AppendEscapedString(outText, Value.GetString()); break;
			case JsonValue::Type::Array:   AppendArray(outText, Value, bPrettyPrint, uDepth); break;
			case JsonValue::Type::Object:  AppendObject(outText, Value, bPrettyPrint, uDepth); break;
			default:                       outText.Append("null"); break;
			}
		}
	}

	void JsonWriter::Write(const JsonValue& Value, VspString& outText, bool bPrettyPrint)
	{
		outText.Clear();
		AppendValue(outText, Value, bPrettyPrint, 0u);
	}

	bool JsonWriter::WriteFile(const VspString& sFilePath, const JsonValue& Value, bool bPrettyPrint)
	{
		VspString sText;
		Write(Value, sText, bPrettyPrint);

		// A trailing newline: a text file that ends with one is what every editor
		// and every diff tool expects.
		sText.Append("\n");

		const std::string sUtf8(sText.GetData(), sText.GetByteLength());
		return FileSystem::WriteFileText(sFilePath, sUtf8);
	}
}
