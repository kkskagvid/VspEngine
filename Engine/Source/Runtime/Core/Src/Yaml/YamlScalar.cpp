#include "Core/RuntimePCH.h"

#include <cstdlib>
#include <cstring>
#include <string>

#include "Core/String/VspStringFormat.h"
#include "Yaml/YamlScalar.h"

namespace Vsp
{
	namespace YamlScalarDetail
	{
		namespace
		{
			bool IsDigit(char cCharacter)
			{
				return cCharacter >= '0' && cCharacter <= '9';
			}
		}

		bool LooksLikeNumber(const char* pText, size_t nByteCount)
		{
			if (pText == nullptr || nByteCount == 0)
			{
				return false;
			}

			size_t nIndex = 0;
			if (pText[nIndex] == '+' || pText[nIndex] == '-')
			{
				++nIndex;
			}

			const size_t nIntegerBegin = nIndex;
			while (nIndex < nByteCount && IsDigit(pText[nIndex]))
			{
				++nIndex;
			}
			const bool bHasIntegerDigits = (nIndex > nIntegerBegin);

			bool bHasFractionDigits = false;
			if (nIndex < nByteCount && pText[nIndex] == '.')
			{
				++nIndex;
				const size_t nFractionBegin = nIndex;
				while (nIndex < nByteCount && IsDigit(pText[nIndex]))
				{
					++nIndex;
				}
				bHasFractionDigits = (nIndex > nFractionBegin);
			}

			if (!bHasIntegerDigits && !bHasFractionDigits)
			{
				return false;
			}

			if (nIndex < nByteCount && (pText[nIndex] == 'e' || pText[nIndex] == 'E'))
			{
				++nIndex;
				if (nIndex < nByteCount && (pText[nIndex] == '+' || pText[nIndex] == '-'))
				{
					++nIndex;
				}
				const size_t nExponentBegin = nIndex;
				while (nIndex < nByteCount && IsDigit(pText[nIndex]))
				{
					++nIndex;
				}
				if (nIndex == nExponentBegin)
				{
					return false;   // "1e" is not a number, it is a string.
				}
			}

			return nIndex == nByteCount;
		}

		bool ParseNumber(const char* pText, size_t nByteCount, double& outValue)
		{
			outValue = 0.0;
			if (!LooksLikeNumber(pText, nByteCount))
			{
				return false;
			}

			const std::string sText(pText, nByteCount);
			char* pEnd = nullptr;
			const double dValue = std::strtod(sText.c_str(), &pEnd);
			if (pEnd == nullptr || *pEnd != '\0')
			{
				return false;
			}
			outValue = dValue;
			return true;
		}

		bool LooksLikeBoolean(const char* pText, size_t nByteCount, bool& outValue)
		{
			if (pText == nullptr)
			{
				return false;
			}
			if (nByteCount == 4 && std::strncmp(pText, "true", 4) == 0)
			{
				outValue = true;
				return true;
			}
			if (nByteCount == 5 && std::strncmp(pText, "false", 5) == 0)
			{
				outValue = false;
				return true;
			}
			return false;
		}

		bool LooksLikeNull(const char* pText, size_t nByteCount)
		{
			if (pText == nullptr)
			{
				return false;
			}
			return (nByteCount == 4 && std::strncmp(pText, "null", 4) == 0) ||
				(nByteCount == 1 && pText[0] == '~');
		}

		void AppendNumber(VspString& outText, double dValue)
		{
			// A whole number is written WITHOUT a decimal point: a configuration value
			// of 2 should read as 2, and it is also what makes a read-write round trip
			// produce the same text instead of drifting to 2.0.
			if (dValue == static_cast<double>(static_cast<int64>(dValue)))
			{
				outText.Append(VspFormat::Format("{:d}", static_cast<int64>(dValue)));
				return;
			}

			// 17 significant digits round-trip a double exactly, and fmt's 'g' drops
			// the trailing zeros a fixed precision would leave behind.
			outText.Append(VspFormat::Format("{:.17g}", dValue));
		}
	}
}
