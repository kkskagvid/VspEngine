#include "Core/RuntimePCH.h"

#include <string>

#include "Core/FileSystem.h"
#include "Core/Logging/Log.h"
#include "Core/Yaml/YamlWriter.h"
#include "Yaml/YamlScalar.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "YamlWriter";

	namespace
	{
		// One level of indentation. The subset is 2-space block style, and two is
		// what every document in the repository uses.
		constexpr const char* k_pIndent = "  ";

		void AppendIndent(VspString& outText, uint32 uDepth)
		{
			for (uint32 uLevel = 0; uLevel < uDepth; ++uLevel)
			{
				outText.Append(k_pIndent);
			}
		}

		// True when the scalar cannot be written plain without changing its
		// meaning: it would read back as a bool/null/number, it is empty, it has
		// edge whitespace, it starts with an indicator character, or it holds the
		// two sequences a plain scalar may not contain (": " and " #").
		bool NeedsQuoting(const VspString& sValue)
		{
			const char* pText = sValue.GetData();
			const size_t nByteCount = sValue.GetByteLength();
			if (pText == nullptr || nByteCount == 0)
			{
				return true;
			}

			if (pText[0] == ' ' || pText[nByteCount - 1] == ' ')
			{
				return true;
			}

			for (size_t nIndex = 0; nIndex < nByteCount; ++nIndex)
			{
				const unsigned char cCharacter = static_cast<unsigned char>(pText[nIndex]);
				if (cCharacter < 0x20 || cCharacter == 0x7F)
				{
					return true;
				}
			}

			switch (pText[0])
			{
			case '-': case '?': case ':': case ',': case '[': case ']':
			case '{': case '}': case '#': case '&': case '*': case '!':
			case '|': case '>': case '\'': case '"': case '%': case '@': case '\x60':
				return true;
			default:
				break;
			}

			for (size_t nIndex = 0; nIndex < nByteCount; ++nIndex)
			{
				if (pText[nIndex] == ':' && (nIndex + 1 == nByteCount || pText[nIndex + 1] == ' '))
				{
					return true;
				}
				if (pText[nIndex] == '#' && nIndex > 0 && pText[nIndex - 1] == ' ')
				{
					return true;
				}
			}

			bool bBooleanValue = false;
			if (YamlScalarDetail::LooksLikeBoolean(pText, nByteCount, bBooleanValue))
			{
				return true;
			}
			if (YamlScalarDetail::LooksLikeNull(pText, nByteCount))
			{
				return true;
			}

			double dNumber = 0.0;
			if (YamlScalarDetail::ParseNumber(pText, nByteCount, dNumber))
			{
				return true;
			}

			if (sValue.Equals("[]") || sValue.Equals("{}"))
			{
				return true;
			}
			return false;
		}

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
				default:
					if (cCharacter < 0x20 || cCharacter == 0x7F)
					{
						outText.Append(VspFormat::Format("\\u{:04x}", static_cast<uint32>(cCharacter)));
					}
					else
					{
						// Every other byte - including every byte of a UTF-8 sequence -
						// goes out as it came in, a RAW byte at a time: the document IS
						// UTF-8, and a byte above 0x7F is part of a character.
						outText.Append(pText + nIndex, 1);
					}
					break;
				}
			}

			outText.Append("\"");
		}

		void AppendScalar(VspString& outText, const YamlValue& Value);

		void AppendMapping(VspString& outText, const YamlValue& Value, uint32 uDepth);
		void AppendSequence(VspString& outText, const YamlValue& Value, uint32 uDepth);

		// Appends the ':' and the value of a member whose key is already on the
		// line. uDepth is the member's own depth; a nested block goes one deeper.
		void AppendMappingValue(VspString& outText, const YamlValue& Value, uint32 uDepth)
		{
			if (Value.IsObject())
			{
				if (Value.GetMemberCount() == 0)
				{
					outText.Append(": {}\n");
					return;
				}
				outText.Append(":\n");
				AppendMapping(outText, Value, uDepth + 1);
				return;
			}

			if (Value.IsArray())
			{
				if (Value.GetElementCount() == 0)
				{
					outText.Append(": []\n");
					return;
				}
				outText.Append(":\n");
				AppendSequence(outText, Value, uDepth + 1);
				return;
			}

			outText.Append(": ");
			AppendScalar(outText, Value);
			outText.Append("\n");
		}

		void AppendMember(VspString& outText, const VspString& sName, const YamlValue& Value, uint32 uDepth)
		{
			AppendIndent(outText, uDepth);
			if (NeedsQuoting(sName))
			{
				AppendEscapedString(outText, sName);
			}
			else
			{
				outText.Append(sName);
			}
			AppendMappingValue(outText, Value, uDepth);
		}

		void AppendMapping(VspString& outText, const YamlValue& Value, uint32 uDepth)
		{
			if (uDepth > YamlWriter::k_nMaximumDepth)
			{
				LOG_ERROR(kLogTag, "A value nested deeper than {} level(s) was written as null.", YamlWriter::k_nMaximumDepth);
				AppendIndent(outText, uDepth);
				outText.Append("null\n");
				return;
			}

			for (uint32 uMemberIndex = 0; uMemberIndex < Value.GetMemberCount(); ++uMemberIndex)
			{
				AppendMember(outText, Value.GetMemberName(uMemberIndex), Value.GetMember(uMemberIndex), uDepth);
			}
		}

		void AppendSequence(VspString& outText, const YamlValue& Value, uint32 uDepth)
		{
			if (uDepth > YamlWriter::k_nMaximumDepth)
			{
				LOG_ERROR(kLogTag, "A value nested deeper than {} level(s) was written as null.", YamlWriter::k_nMaximumDepth);
				AppendIndent(outText, uDepth);
				outText.Append("null\n");
				return;
			}

			for (uint32 uElementIndex = 0; uElementIndex < Value.GetElementCount(); ++uElementIndex)
			{
				const YamlValue& element = Value.GetElement(uElementIndex);

				if (element.IsObject() && element.GetMemberCount() > 0)
				{
					// A mapping element starts on the dash line; its remaining members
					// are indented two spaces beyond the dash.
					AppendIndent(outText, uDepth);
					outText.Append("- ");
					const VspString& sFirstName = element.GetMemberName(0);
					if (NeedsQuoting(sFirstName))
					{
						AppendEscapedString(outText, sFirstName);
					}
					else
					{
						outText.Append(sFirstName);
					}
					AppendMappingValue(outText, element.GetMember(0), uDepth + 1);

					for (uint32 uMemberIndex = 1; uMemberIndex < element.GetMemberCount(); ++uMemberIndex)
					{
						AppendMember(outText, element.GetMemberName(uMemberIndex), element.GetMember(uMemberIndex), uDepth + 1);
					}
					continue;
				}

				if (element.IsArray() && element.GetElementCount() > 0)
				{
					// A sequence element that is a sequence uses a bare dash with its
					// children one level deeper.
					AppendIndent(outText, uDepth);
					outText.Append("-\n");
					AppendSequence(outText, element, uDepth + 1);
					continue;
				}

				AppendIndent(outText, uDepth);
				outText.Append("- ");
				AppendScalar(outText, element);
				outText.Append("\n");
			}
		}

		void AppendScalar(VspString& outText, const YamlValue& Value)
		{
			switch (Value.GetType())
			{
			case YamlValue::Type::Null:    outText.Append("null"); break;
			case YamlValue::Type::Boolean: outText.Append(Value.GetBoolean() ? "true" : "false"); break;
			case YamlValue::Type::Number:  YamlScalarDetail::AppendNumber(outText, Value.GetNumber()); break;
			case YamlValue::Type::String:
				if (NeedsQuoting(Value.GetString()))
				{
					AppendEscapedString(outText, Value.GetString());
				}
				else
				{
					outText.Append(Value.GetString());
				}
				break;
			case YamlValue::Type::Array:
				outText.Append("[]");
				break;
			case YamlValue::Type::Object:
				outText.Append("{}");
				break;
			default:
				outText.Append("null");
				break;
			}
		}
	}

	void YamlWriter::Write(const YamlValue& Value, VspString& outText)
	{
		outText.Clear();

		// The generated notice is part of every authored document, so a writer that
		// creates one writes it too.
		outText.Append(k_pGeneratedNotice);
		outText.Append("\n\n");

		switch (Value.GetType())
		{
		case YamlValue::Type::Object:
			if (Value.GetMemberCount() == 0)
			{
				outText.Append("{}\n");
			}
			else
			{
				AppendMapping(outText, Value, 0);
			}
			break;

		case YamlValue::Type::Array:
			if (Value.GetElementCount() == 0)
			{
				outText.Append("[]\n");
			}
			else
			{
				AppendSequence(outText, Value, 0);
			}
			break;

		default:
			AppendScalar(outText, Value);
			outText.Append("\n");
			break;
		}
	}

	bool YamlWriter::WriteFile(const VspString& sFilePath, const YamlValue& Value)
	{
		VspString sText;
		Write(Value, sText);

		const std::string sUtf8(sText.GetData(), sText.GetByteLength());
		return FileSystem::WriteFileText(sFilePath, sUtf8);
	}
}
