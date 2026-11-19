#include "Core/RuntimePCH.h"

#include <cstddef>
#include <string>
#include <vector>

#include "Core/FileSystem.h"
#include "Core/Logging/Log.h"
#include "Core/Yaml/YamlReader.h"
#include "Yaml/YamlScalar.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "YamlReader";

	namespace
	{
		// One significant line of the document. Insignificant lines - blank ones and
		// whole-line comments - never make it into the list, so the parser indexes
		// a vector of exactly the lines it has to reason about; the LINE NUMBER is
		// carried along for the error messages.
		struct YamlLine
		{
			uint32 uLineNumber = 0;
			uint32 uIndent = 0;
			std::string sContent;
		};

		std::string TrimSpaces(const std::string& sText)
		{
			size_t nBegin = 0;
			size_t nEnd = sText.size();
			while (nBegin < nEnd && (sText[nBegin] == ' ' || sText[nBegin] == '\t'))
			{
				++nBegin;
			}
			while (nEnd > nBegin && (sText[nEnd - 1] == ' ' || sText[nEnd - 1] == '\t'))
			{
				--nEnd;
			}
			return sText.substr(nBegin, nEnd - nBegin);
		}

		// Encodes one Unicode code point as UTF-8. The subset's documents are UTF-8,
		// so a \uXXXX escape has to come out as the bytes of that character rather
		// than as its low byte.
		void AppendUtf8CodePoint(std::string& outText, uint32 uCodePoint)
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
				// A lone surrogate cannot be encoded; U+FFFD is what a decoder shows
				// for it, so the document stays valid UTF-8 instead of gaining bytes
				// that are not text.
				if (uCodePoint >= 0xD800u && uCodePoint <= 0xDFFFu)
				{
					uCodePoint = 0xFFFDu;
				}
				outText.push_back(static_cast<char>(0xE0u | (uCodePoint >> 12)));
				outText.push_back(static_cast<char>(0x80u | ((uCodePoint >> 6) & 0x3Fu)));
				outText.push_back(static_cast<char>(0x80u | (uCodePoint & 0x3Fu)));
			}
			else if (uCodePoint <= 0x10FFFFu)
			{
				outText.push_back(static_cast<char>(0xF0u | (uCodePoint >> 18)));
				outText.push_back(static_cast<char>(0x80u | ((uCodePoint >> 12) & 0x3Fu)));
				outText.push_back(static_cast<char>(0x80u | ((uCodePoint >> 6) & 0x3Fu)));
				outText.push_back(static_cast<char>(0x80u | (uCodePoint & 0x3Fu)));
			}
			else
			{
				outText.append("\xEF\xBF\xBD");
			}
		}

		int32 HexDigitValue(char cCharacter)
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

		// The recursive-descent pass over the significant lines.
		class YamlParser
		{
		public:
			YamlParser(std::vector<YamlLine>& Lines, YamlValue& outRoot)
				: m_Lines(Lines)
				, m_Root(outRoot)
			{
			}

			bool Parse(std::string& outError);

		private:
			bool Fail(uint32 uLineNumber, const std::string& sMessage, std::string& outError);
			bool CountNode(uint32 uLineNumber, std::string& outError);
			bool ParseMapping(uint32 uIndent, YamlValue& outValue, uint32 uDepth, std::string& outError);
			bool ParseSequence(uint32 uIndent, YamlValue& outValue, uint32 uDepth, std::string& outError);
			bool ParseInlineValue(const std::string& sText, uint32 uLineNumber, YamlValue& outValue, std::string& outError);
			bool AssignPlainScalar(const std::string& sText, YamlValue& outValue);
			bool SplitMappingEntry(const YamlLine& Line, std::string& outKey, std::string& outValue, bool& outHasValue, std::string& outError);
			bool LooksLikeMappingEntry(const std::string& sText) const;
			bool ParseQuotedText(const std::string& sText, size_t nStart, std::string& outText, size_t& outEnd, uint32 uLineNumber, std::string& outError);
			bool ParseDoubleQuoted(const std::string& sText, size_t nStart, std::string& outText, size_t& outEnd, uint32 uLineNumber, std::string& outError);
			bool ParseSingleQuoted(const std::string& sText, size_t nStart, std::string& outText, size_t& outEnd, uint32 uLineNumber, std::string& outError);

			std::vector<YamlLine>& m_Lines;
			size_t m_nIndex = 0;
			uint32 m_uNodeCount = 0;
			YamlValue& m_Root;
		};

		bool YamlParser::Fail(uint32 uLineNumber, const std::string& sMessage, std::string& outError)
		{
			outError = "line " + std::to_string(uLineNumber) + ": " + sMessage;
			return false;
		}

		bool YamlParser::CountNode(uint32 uLineNumber, std::string& outError)
		{
			++m_uNodeCount;
			if (m_uNodeCount > YamlReader::k_nMaximumNodeCount)
			{
				return Fail(uLineNumber,
					"the document holds more than " + std::to_string(YamlReader::k_nMaximumNodeCount) + " values", outError);
			}
			return true;
		}

		bool YamlParser::Parse(std::string& outError)
		{
			m_nIndex = 0;
			m_uNodeCount = 0;

			if (m_Lines.empty())
			{
				outError = "the document is empty (a configuration document is a block mapping)";
				return false;
			}

			const YamlLine& firstLine = m_Lines[0];
			if (firstLine.uIndent != 0)
			{
				return Fail(firstLine.uLineNumber, "the document must start at column 0", outError);
			}

			// A document that is exactly one empty container is the only non-block
			// root the subset accepts: [] and {} are its only flow forms.
			if (firstLine.sContent == "{}" || firstLine.sContent == "[]")
			{
				if (m_Lines.size() != 1)
				{
					return Fail(firstLine.uLineNumber, "unexpected content after the document", outError);
				}
				if (!ParseInlineValue(firstLine.sContent, firstLine.uLineNumber, m_Root, outError))
				{
					return false;
				}
				return true;
			}

			const bool bRootIsSequence = (firstLine.sContent[0] == '-');
			if (bRootIsSequence)
			{
				if (!ParseSequence(0, m_Root, 0, outError))
				{
					return false;
				}
			}
			else
			{
				if (!ParseMapping(0, m_Root, 0, outError))
				{
					return false;
				}
			}

			if (m_nIndex != m_Lines.size())
			{
				return Fail(m_Lines[m_nIndex].uLineNumber, "unexpected content: a value has no parent key", outError);
			}
			return true;
		}

		bool YamlParser::ParseMapping(uint32 uIndent, YamlValue& outValue, uint32 uDepth, std::string& outError)
		{
			if (uDepth > YamlReader::k_nMaximumDepth)
			{
				return Fail(m_Lines[m_nIndex].uLineNumber,
					"the document is nested deeper than " + std::to_string(YamlReader::k_nMaximumDepth) + " level(s)", outError);
			}

			outValue.SetObject();

			while (m_nIndex < m_Lines.size())
			{
				const YamlLine& line = m_Lines[m_nIndex];
				if (line.uIndent < uIndent)
				{
					break;
				}
				if (line.uIndent > uIndent)
				{
					return Fail(line.uLineNumber, "a line is indented without a parent key", outError);
				}
				if (line.sContent[0] == '-')
				{
					return Fail(line.uLineNumber, "a sequence entry cannot appear where a mapping entry is expected", outError);
				}
				if (!CountNode(line.uLineNumber, outError))
				{
					return false;
				}

				std::string sKey;
				std::string sValue;
				bool bHasValue = false;
				if (!SplitMappingEntry(line, sKey, sValue, bHasValue, outError))
				{
					return false;
				}

				const VspString sKeyString(sKey.c_str());
				for (uint32 uMemberIndex = 0; uMemberIndex < outValue.GetMemberCount(); ++uMemberIndex)
				{
					if (outValue.GetMemberName(uMemberIndex).Equals(sKeyString))
					{
						return Fail(line.uLineNumber, "duplicate key '" + sKey + "'", outError);
					}
				}

				const uint32 uEntryLineNumber = line.uLineNumber;
				++m_nIndex;
				YamlValue& member = outValue.AddMember(sKeyString);

				if (!bHasValue)
				{
					// An empty value is either a nested block or null; which one is
					// decided by the next line's indentation, not by a guess.
					if (m_nIndex < m_Lines.size() && m_Lines[m_nIndex].uIndent > uIndent)
					{
						const YamlLine& childLine = m_Lines[m_nIndex];
						if (childLine.uIndent != uIndent + 2)
						{
							return Fail(childLine.uLineNumber,
								"a nested block must be indented two spaces deeper than its key", outError);
						}

						const bool bChildIsSequence = (childLine.sContent[0] == '-');
						if (bChildIsSequence)
						{
							if (!ParseSequence(uIndent + 2, member, uDepth + 1, outError))
							{
								return false;
							}
						}
						else if (!ParseMapping(uIndent + 2, member, uDepth + 1, outError))
						{
							return false;
						}
					}
					else
					{
						member.SetNull();
					}
					continue;
				}

				if (!ParseInlineValue(sValue, uEntryLineNumber, member, outError))
				{
					return false;
				}
			}

			return true;
		}

		bool YamlParser::ParseSequence(uint32 uIndent, YamlValue& outValue, uint32 uDepth, std::string& outError)
		{
			if (uDepth > YamlReader::k_nMaximumDepth)
			{
				return Fail(m_Lines[m_nIndex].uLineNumber,
					"the document is nested deeper than " + std::to_string(YamlReader::k_nMaximumDepth) + " level(s)", outError);
			}

			outValue.SetArray();

			while (m_nIndex < m_Lines.size())
			{
				const YamlLine& line = m_Lines[m_nIndex];
				if (line.uIndent < uIndent)
				{
					break;
				}
				if (line.uIndent > uIndent)
				{
					return Fail(line.uLineNumber, "a line is indented without a parent entry", outError);
				}
				if (line.sContent[0] != '-')
				{
					return Fail(line.uLineNumber, "a mapping entry cannot appear inside a sequence", outError);
				}
				if (!CountNode(line.uLineNumber, outError))
				{
					return false;
				}

				const uint32 uEntryLineNumber = line.uLineNumber;

				if (line.sContent.size() == 1)
				{
					// A bare dash: the element is the nested block that follows, or
					// null when the next line is not deeper.
					++m_nIndex;
					YamlValue& element = outValue.AddElement();
					if (m_nIndex < m_Lines.size() && m_Lines[m_nIndex].uIndent > uIndent)
					{
						const YamlLine& childLine = m_Lines[m_nIndex];
						if (childLine.uIndent != uIndent + 2)
						{
							return Fail(childLine.uLineNumber,
								"a nested block must be indented two spaces deeper than its dash", outError);
						}

						const bool bChildIsSequence = (childLine.sContent[0] == '-');
						if (bChildIsSequence)
						{
							if (!ParseSequence(uIndent + 2, element, uDepth + 1, outError))
							{
								return false;
							}
						}
						else if (!ParseMapping(uIndent + 2, element, uDepth + 1, outError))
						{
							return false;
						}
					}
					else
					{
						element.SetNull();
					}
					continue;
				}

				if (line.sContent[1] != ' ')
				{
					return Fail(line.uLineNumber, "a sequence entry needs '-' followed by one space", outError);
				}

				const std::string sItemText = line.sContent.substr(2);
				if (sItemText.empty())
				{
					return Fail(line.uLineNumber, "a sequence entry needs a value after the dash", outError);
				}

				if (LooksLikeMappingEntry(sItemText))
				{
					// The element is a mapping that starts on the dash line. It is
					// parsed exactly like any other mapping by inserting its first entry
					// as a line indented two spaces beyond the dash - which is where its
					// remaining entries already are.
					++m_nIndex;
					YamlLine syntheticLine;
					syntheticLine.uLineNumber = uEntryLineNumber;
					syntheticLine.uIndent = uIndent + 2;
					syntheticLine.sContent = sItemText;
					m_Lines.insert(m_Lines.begin() + static_cast<std::ptrdiff_t>(m_nIndex), syntheticLine);

					YamlValue& element = outValue.AddElement();
					if (!ParseMapping(uIndent + 2, element, uDepth + 1, outError))
					{
						return false;
					}
					continue;
				}

				++m_nIndex;
				YamlValue& element = outValue.AddElement();
				if (!ParseInlineValue(sItemText, uEntryLineNumber, element, outError))
				{
					return false;
				}
			}

			return true;
		}

		bool YamlParser::SplitMappingEntry(const YamlLine& Line, std::string& outKey, std::string& outValue, bool& outHasValue, std::string& outError)
		{
			outKey.clear();
			outValue.clear();
			outHasValue = false;

			const std::string& sContent = Line.sContent;
			size_t nColon = std::string::npos;

			if (sContent[0] == '"' || sContent[0] == '\'')
			{
				std::string sKeyText;
				size_t nKeyEnd = 0;
				if (!ParseQuotedText(sContent, 0, sKeyText, nKeyEnd, Line.uLineNumber, outError))
				{
					return false;
				}
				if (nKeyEnd >= sContent.size() || sContent[nKeyEnd] != ':')
				{
					return Fail(Line.uLineNumber, "a quoted key must be followed by ':'", outError);
				}
				outKey = sKeyText;
				nColon = nKeyEnd;
			}
			else
			{
				for (size_t nIndex = 0; nIndex < sContent.size(); ++nIndex)
				{
					if (sContent[nIndex] == ':' &&
						(nIndex + 1 == sContent.size() || sContent[nIndex + 1] == ' '))
					{
						nColon = nIndex;
						break;
					}
				}
				if (nColon == std::string::npos)
				{
					return Fail(Line.uLineNumber, "a mapping entry needs 'key: value'", outError);
				}
				outKey = TrimSpaces(sContent.substr(0, nColon));
				if (outKey.empty())
				{
					return Fail(Line.uLineNumber, "a mapping entry has an empty key", outError);
				}
			}

			const std::string sRest = sContent.substr(nColon + 1);
			if (sRest.empty())
			{
				return true;   // A nested block or null; decided by the next line.
			}
			if (sRest[0] != ' ')
			{
				return Fail(Line.uLineNumber, "a mapping entry needs exactly one space after ':'", outError);
			}

			outValue = sRest.substr(1);
			if (!outValue.empty() && outValue[0] == ' ')
			{
				return Fail(Line.uLineNumber, "a mapping entry needs exactly one space after ':'", outError);
			}
			outHasValue = true;
			return true;
		}

		bool YamlParser::LooksLikeMappingEntry(const std::string& sText) const
		{
			if (sText.empty())
			{
				return false;
			}

			if (sText[0] == '"' || sText[0] == '\'')
			{
				// A quoted key is a mapping entry when the closing quote is followed
				// immediately by ':'. Quote-aware scanning keeps "a: b" as a scalar
				// only when it is quoted, which is the writer's rule too.
				const char cQuote = sText[0];
				size_t nIndex = 1;
				while (nIndex < sText.size())
				{
					if (cQuote == '"' && sText[nIndex] == '\\')
					{
						nIndex += 2;
						continue;
					}
					if (sText[nIndex] == cQuote)
					{
						if (cQuote == '\'' && nIndex + 1 < sText.size() && sText[nIndex + 1] == '\'')
						{
							nIndex += 2;
							continue;
						}
						return (nIndex + 1 < sText.size()) && sText[nIndex + 1] == ':';
					}
					++nIndex;
				}
				return false;
			}

			for (size_t nIndex = 0; nIndex < sText.size(); ++nIndex)
			{
				if (sText[nIndex] == ':' &&
					(nIndex + 1 == sText.size() || sText[nIndex + 1] == ' '))
				{
					return nIndex > 0;
				}
			}
			return false;
		}

		bool YamlParser::ParseInlineValue(const std::string& sText, uint32 uLineNumber, YamlValue& outValue, std::string& outError)
		{
			if (sText.empty())
			{
				outValue.SetNull();
				return true;
			}

			if (sText[0] == '"' || sText[0] == '\'')
			{
				std::string sDecoded;
				size_t nEnd = 0;
				if (!ParseQuotedText(sText, 0, sDecoded, nEnd, uLineNumber, outError))
				{
					return false;
				}
				if (nEnd != sText.size())
				{
					return Fail(uLineNumber, "unexpected text after a quoted value", outError);
				}
				outValue.SetString(VspString(sDecoded.c_str(), sDecoded.size()));
				return true;
			}

			if (sText[0] == '[')
			{
				if (sText != "[]")
				{
					return Fail(uLineNumber, "only the empty flow collection [] is part of the format", outError);
				}
				outValue.SetArray();
				return true;
			}

			if (sText[0] == '{')
			{
				if (sText != "{}")
				{
					return Fail(uLineNumber, "only the empty flow collection {} is part of the format", outError);
				}
				outValue.SetObject();
				return true;
			}

			return AssignPlainScalar(sText, outValue);
		}

		bool YamlParser::AssignPlainScalar(const std::string& sText, YamlValue& outValue)
		{
			bool bBooleanValue = false;
			if (YamlScalarDetail::LooksLikeBoolean(sText.data(), sText.size(), bBooleanValue))
			{
				outValue.SetBoolean(bBooleanValue);
				return true;
			}

			if (YamlScalarDetail::LooksLikeNull(sText.data(), sText.size()))
			{
				outValue.SetNull();
				return true;
			}

			double dNumber = 0.0;
			if (YamlScalarDetail::ParseNumber(sText.data(), sText.size(), dNumber))
			{
				outValue.SetNumber(dNumber);
				return true;
			}

			outValue.SetString(VspString(sText.c_str(), sText.size()));
			return true;
		}

		bool YamlParser::ParseQuotedText(const std::string& sText, size_t nStart, std::string& outText, size_t& outEnd, uint32 uLineNumber, std::string& outError)
		{
			if (nStart >= sText.size())
			{
				return Fail(uLineNumber, "a quoted value is missing", outError);
			}
			if (sText[nStart] == '"')
			{
				return ParseDoubleQuoted(sText, nStart, outText, outEnd, uLineNumber, outError);
			}
			if (sText[nStart] == '\'')
			{
				return ParseSingleQuoted(sText, nStart, outText, outEnd, uLineNumber, outError);
			}
			return Fail(uLineNumber, "a quoted value must start with a quote", outError);
		}

		bool YamlParser::ParseDoubleQuoted(const std::string& sText, size_t nStart, std::string& outText, size_t& outEnd, uint32 uLineNumber, std::string& outError)
		{
			std::string sDecoded;
			size_t nIndex = nStart + 1;
			while (nIndex < sText.size())
			{
				const char cCharacter = sText[nIndex];
				if (cCharacter == '"')
				{
					outText = sDecoded;
					outEnd = nIndex + 1;
					return true;
				}

				if (cCharacter != '\\')
				{
					sDecoded.push_back(cCharacter);
					++nIndex;
					continue;
				}

				if (nIndex + 1 >= sText.size())
				{
					return Fail(uLineNumber, "a quoted value ends with a backslash", outError);
				}

				const char cEscape = sText[nIndex + 1];
				switch (cEscape)
				{
				case '"':  sDecoded.push_back('"');  nIndex += 2; break;
				case '\\': sDecoded.push_back('\\'); nIndex += 2; break;
				case '/':  sDecoded.push_back('/');  nIndex += 2; break;
				case 'n':  sDecoded.push_back('\n'); nIndex += 2; break;
				case 't':  sDecoded.push_back('\t'); nIndex += 2; break;
				case 'r':  sDecoded.push_back('\r'); nIndex += 2; break;
				case 'u':
				{
					if (nIndex + 5 >= sText.size())
					{
						return Fail(uLineNumber, "a \\u escape needs four hexadecimal digits", outError);
					}
					uint32 uCodePoint = 0;
					for (uint32 uDigitIndex = 0; uDigitIndex < 4; ++uDigitIndex)
					{
						const int32 nDigit = HexDigitValue(sText[nIndex + 2 + uDigitIndex]);
						if (nDigit < 0)
						{
							return Fail(uLineNumber, "a \\u escape needs four hexadecimal digits", outError);
						}
						uCodePoint = (uCodePoint << 4) | static_cast<uint32>(nDigit);
					}
					AppendUtf8CodePoint(sDecoded, uCodePoint);
					nIndex += 6;
					break;
				}
				default:
					return Fail(uLineNumber, "a quoted value uses an unknown escape", outError);
				}
			}

			return Fail(uLineNumber, "a quoted value is not closed", outError);
		}

		bool YamlParser::ParseSingleQuoted(const std::string& sText, size_t nStart, std::string& outText, size_t& outEnd, uint32 uLineNumber, std::string& outError)
		{
			std::string sDecoded;
			size_t nIndex = nStart + 1;
			while (nIndex < sText.size())
			{
				const char cCharacter = sText[nIndex];
				if (cCharacter == '\'')
				{
					// Two single quotes are one literal quote; a single one closes.
					if (nIndex + 1 < sText.size() && sText[nIndex + 1] == '\'')
					{
						sDecoded.push_back('\'');
						nIndex += 2;
						continue;
					}
					outText = sDecoded;
					outEnd = nIndex + 1;
					return true;
				}
				sDecoded.push_back(cCharacter);
				++nIndex;
			}

			return Fail(uLineNumber, "a quoted value is not closed", outError);
		}

		// Turns the raw text into the significant lines the parser walks.
		bool BuildLines(const char* pTextUtf8, std::vector<YamlLine>& outLines, std::string& outError)
		{
			std::string sDocument(pTextUtf8);

			// A UTF-8 BOM is not content; it is an editor's stamp.
			if (sDocument.size() >= 3 &&
				static_cast<unsigned char>(sDocument[0]) == 0xEF &&
				static_cast<unsigned char>(sDocument[1]) == 0xBB &&
				static_cast<unsigned char>(sDocument[2]) == 0xBF)
			{
				sDocument.erase(0, 3);
			}

			uint32 uLineNumber = 0;
			size_t nLineStart = 0;
			while (nLineStart <= sDocument.size())
			{
				++uLineNumber;

				size_t nLineEnd = sDocument.find('\n', nLineStart);
				const bool bLastLine = (nLineEnd == std::string::npos);
				if (bLastLine)
				{
					nLineEnd = sDocument.size();
				}

				std::string sLine = sDocument.substr(nLineStart, nLineEnd - nLineStart);
				nLineStart = bLastLine ? (sDocument.size() + 1) : (nLineEnd + 1);

				if (!sLine.empty() && sLine.back() == '\r')
				{
					sLine.pop_back();
				}

				const std::string sLineNumberText = std::to_string(uLineNumber);
				if (sLine.find('\t') != std::string::npos)
				{
					outError = "line " + sLineNumberText + ": a tab character is not part of the format";
					return false;
				}

				size_t nIndent = 0;
				while (nIndent < sLine.size() && sLine[nIndent] == ' ')
				{
					++nIndent;
				}

				// Strip a trailing comment. '#' starts one only outside a quoted
				// string and only at the start of the line or after whitespace, so a
				// '#' inside a value survives.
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
							if (nIndex + 1 < sLine.size() && sLine[nIndex + 1] == '\'')
							{
								++nIndex;
								continue;
							}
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
					outError = "line " + sLineNumberText + ": indentation must be a multiple of two spaces";
					return false;
				}

				if (sContent == "---")
				{
					if (nIndent != 0)
					{
						outError = "line " + sLineNumberText + ": the document marker must be at column 0";
						return false;
					}
					if (!outLines.empty())
					{
						outError = "line " + sLineNumberText + ": multi-document files are not part of the format";
						return false;
					}
					continue;
				}

				YamlLine line;
				line.uLineNumber = uLineNumber;
				line.uIndent = static_cast<uint32>(nIndent);
				line.sContent = sContent;
				outLines.push_back(line);
			}

			if (outLines.empty())
			{
				outError = "the document is empty (a configuration document is a block mapping)";
				return false;
			}
			return true;
		}
	}

	bool YamlReader::Parse(const char* pTextUtf8, YamlValue& outRoot, VspString& outErrorText)
	{
		outErrorText = nullptr;
		if (pTextUtf8 == nullptr)
		{
			outErrorText = "the YAML text is null";
			return false;
		}

		std::vector<YamlLine> lines;
		std::string sErrorText;
		if (!BuildLines(pTextUtf8, lines, sErrorText))
		{
			outErrorText = VspString(sErrorText.c_str());
			return false;
		}

		YamlParser parser(lines, outRoot);
		if (!parser.Parse(sErrorText))
		{
			outErrorText = VspString(sErrorText.c_str());
			return false;
		}
		return true;
	}

	bool YamlReader::ParseFile(const VspString& sFilePath, YamlValue& outRoot, VspString& outErrorText)
	{
		outErrorText = nullptr;

		// The whole-file read (and its "a read error is not the end of the file"
		// rule) belongs to Core/FileSystem; this reader only has to say what it
		// could not do.
		std::string sText;
		if (!FileSystem::ReadFileText(sFilePath, sText))
		{
			outErrorText = "cannot read the YAML file '" + sFilePath + "'";
			return false;
		}

		if (!Parse(sText.c_str(), outRoot, outErrorText))
		{
			LOG_ERROR(kLogTag, "'{}': {}", sFilePath.GetData(), outErrorText.GetData());
			return false;
		}
		return true;
	}
}
