#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Config.h"
#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Core/Yaml/YamlReader.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Config";

	namespace
	{
		// Splits "a.b[2].c" into its parts while walking the YAML tree.
		const YamlValue* WalkPath(const YamlValue& Root, const char* pKey)
		{
			const YamlValue* pCurrent = &Root;
			const char* pCursor = pKey;

			while (pCursor != nullptr && *pCursor != '\0')
			{
				const char* pNameBegin = pCursor;
				while (*pCursor != '\0' && *pCursor != '.' && *pCursor != '[')
				{
					++pCursor;
				}

				// The NAME ends where the index (if any) begins; keep that end
				// pointer before advancing past ']' so the index syntax is not
				// copied into the member name.
				const char* pNameEnd = pCursor;
				const bool bHasName = (pCursor > pNameBegin);
				int32 nIndex = -1;
				if (*pCursor == '[')
				{
					++pCursor;
					const char* pIndexBegin = pCursor;
					while (*pCursor != '\0' && *pCursor != ']')
					{
						++pCursor;
					}
					if (*pCursor != ']')
					{
						return nullptr;
					}
					nIndex = static_cast<int32>(strtol(pIndexBegin, nullptr, 10));
					++pCursor;
				}

				if (bHasName)
				{
					if (!pCurrent->IsObject())
					{
						return nullptr;
					}
					// operator[] takes a NUL-terminated name; copy the segment.
					char sName[256] = {};
					const size_t nNameLength = static_cast<size_t>(pNameEnd - pNameBegin);
					if (nNameLength >= sizeof(sName))
					{
						return nullptr;
					}
					std::memcpy(sName, pNameBegin, nNameLength);
					pCurrent = &(*pCurrent)[sName];
					if (!pCurrent->IsValid())
					{
						return nullptr;
					}
				}

				if (nIndex >= 0)
				{
					if (!pCurrent->IsArray() || static_cast<uint32>(nIndex) >= pCurrent->GetElementCount())
					{
						return nullptr;
					}
					pCurrent = &pCurrent->GetElement(static_cast<uint32>(nIndex));
				}

				if (*pCursor == '.')
				{
					++pCursor;
				}
			}

			return pCurrent;
		}
	}

	Config& Config::Get()
	{
		return EngineServices::GetService<Config>("Config");
	}

	void Config::SetDirectory(const VspString& sDirectory)
	{
		m_sDirectory = sDirectory;
	}

	Config::LoadedFile* Config::FindFile(const VspString& sFileName)
	{
		for (size_t nIndex = 0; nIndex < m_Files.GetSize(); ++nIndex)
		{
			if (m_Files[nIndex].sFileName.Equals(sFileName))
			{
				return &m_Files[nIndex];
			}
		}
		return nullptr;
	}

	const Config::LoadedFile* Config::FindFile(const VspString& sFileName) const
	{
		for (size_t nIndex = 0; nIndex < m_Files.GetSize(); ++nIndex)
		{
			if (m_Files[nIndex].sFileName.Equals(sFileName))
			{
				return &m_Files[nIndex];
			}
		}
		return nullptr;
	}

	bool Config::LoadFile(const VspString& sFileName, VspString& outErrorText)
	{
		VspString sFilePath = sFileName;
		if (!m_sDirectory.IsEmpty())
		{
			sFilePath = m_sDirectory;
			if (!sFilePath.IsEmpty())
			{
				const char cLast = sFilePath.GetData()[sFilePath.GetByteLength() - 1];
				if (cLast != '\\' && cLast != '/')
				{
					sFilePath.Append("\\");
				}
			}
			sFilePath.Append(sFileName);
		}
		return LoadFileAtPath(sFileName, sFilePath, outErrorText);
	}

	bool Config::LoadFileAtPath(const VspString& sFileName, const VspString& sFilePath, VspString& outErrorText)
	{
		YamlValue root;
		if (!YamlReader::ParseFile(sFilePath, root, outErrorText))
		{
			LOG_ERROR(kLogTag, "The configuration file '{}' could not be read: {}",
				sFilePath.GetData(), outErrorText.GetData());
			return false;
		}

		LoadedFile* pExisting = FindFile(sFileName);
		if (pExisting == nullptr)
		{
			LoadedFile entry;
			entry.sFileName = sFileName;
			entry.sSourcePath = sFilePath;
			entry.Root = root;
			m_Files.Add(entry);
		}
		else
		{
			pExisting->sSourcePath = sFilePath;
			pExisting->Root = root;
		}

		LOG_INFO(kLogTag, "Configuration loaded: {} ('{}').", sFileName.GetData(), sFilePath.GetData());
		return true;
	}

	bool Config::IsFileLoaded(const VspString& sFileName) const
	{
		return FindFile(sFileName) != nullptr;
	}

	VspString Config::GetSourcePath(const VspString& sFileName) const
	{
		const LoadedFile* pFile = FindFile(sFileName);
		return (pFile != nullptr) ? pFile->sSourcePath : VspString();
	}

	const YamlValue* Config::FindValue(const VspString& sFileName, const char* pKey) const
	{
		const LoadedFile* pFile = FindFile(sFileName);
		if (pFile == nullptr)
		{
			return nullptr;
		}
		return WalkPath(pFile->Root, pKey);
	}

	void Config::ReportMissing(const VspString& sFileName, const char* pKey) const
	{
		VspString sQualified = sFileName + ":" + VspString(pKey);
		for (size_t nIndex = 0; nIndex < m_ReportedMissingKeys.GetSize(); ++nIndex)
		{
			if (m_ReportedMissingKeys[nIndex].Equals(sQualified))
			{
				return;
			}
		}
		m_ReportedMissingKeys.Add(sQualified);
		LOG_ERROR(kLogTag, "The required configuration key '{}' is missing ({}); the engine cannot run with it.",
			sQualified.GetData(), sFileName.GetData());
	}

	bool Config::Has(const VspString& sFileName, const char* pKey) const
	{
		const YamlValue* pValue = FindValue(sFileName, pKey);
		return pValue != nullptr && pValue->IsValid();
	}

	VspString Config::GetString(const VspString& sFileName, const char* pKey) const
	{
		const YamlValue* pValue = FindValue(sFileName, pKey);
		VspString sValue;
		if (pValue == nullptr || !pValue->TryGetString(sValue))
		{
			ReportMissing(sFileName, pKey);
			return VspString();
		}
		return sValue;
	}

	int32 Config::GetInt(const VspString& sFileName, const char* pKey) const
	{
		const YamlValue* pValue = FindValue(sFileName, pKey);
		int32 nValue = 0;
		if (pValue == nullptr || !pValue->TryGetInt(nValue))
		{
			ReportMissing(sFileName, pKey);
			return 0;
		}
		return nValue;
	}

	uint32 Config::GetUInt32(const VspString& sFileName, const char* pKey) const
	{
		const YamlValue* pValue = FindValue(sFileName, pKey);
		uint32 uValue = 0;
		if (pValue == nullptr || !pValue->TryGetUInt32(uValue))
		{
			ReportMissing(sFileName, pKey);
			return 0;
		}
		return uValue;
	}

	float Config::GetFloat(const VspString& sFileName, const char* pKey) const
	{
		const YamlValue* pValue = FindValue(sFileName, pKey);
		float fValue = 0.0f;
		if (pValue == nullptr || !pValue->TryGetFloat(fValue))
		{
			ReportMissing(sFileName, pKey);
			return 0.0f;
		}
		return fValue;
	}

	bool Config::GetBool(const VspString& sFileName, const char* pKey) const
	{
		const YamlValue* pValue = FindValue(sFileName, pKey);
		bool bValue = false;
		if (pValue == nullptr || !pValue->TryGetBoolean(bValue))
		{
			ReportMissing(sFileName, pKey);
			return false;
		}
		return bValue;
	}

	ArrayList<VspString> Config::GetStringArray(const VspString& sFileName, const char* pKey) const
	{
		ArrayList<VspString> values;
		const YamlValue* pValue = FindValue(sFileName, pKey);
		if (pValue == nullptr || !pValue->IsArray())
		{
			ReportMissing(sFileName, pKey);
			return values;
		}
		for (uint32 uIndex = 0; uIndex < pValue->GetElementCount(); ++uIndex)
		{
			VspString sValue;
			if (pValue->GetElement(uIndex).TryGetString(sValue))
			{
				values.Add(sValue);
			}
		}
		return values;
	}

	ArrayList<int32> Config::GetIntArray(const VspString& sFileName, const char* pKey) const
	{
		ArrayList<int32> values;
		const YamlValue* pValue = FindValue(sFileName, pKey);
		if (pValue == nullptr || !pValue->IsArray())
		{
			ReportMissing(sFileName, pKey);
			return values;
		}
		for (uint32 uIndex = 0; uIndex < pValue->GetElementCount(); ++uIndex)
		{
			int32 nValue = 0;
			if (pValue->GetElement(uIndex).TryGetInt(nValue))
			{
				values.Add(nValue);
			}
		}
		return values;
	}

	ArrayList<float> Config::GetFloatArray(const VspString& sFileName, const char* pKey) const
	{
		ArrayList<float> values;
		const YamlValue* pValue = FindValue(sFileName, pKey);
		if (pValue == nullptr || !pValue->IsArray())
		{
			ReportMissing(sFileName, pKey);
			return values;
		}
		for (uint32 uIndex = 0; uIndex < pValue->GetElementCount(); ++uIndex)
		{
			float fValue = 0.0f;
			if (pValue->GetElement(uIndex).TryGetFloat(fValue))
			{
				values.Add(fValue);
			}
		}
		return values;
	}
}
