#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Yaml/YamlValue.h"
#include "Yaml/YamlScalar.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// YamlValue
	// -------------------------------------------------------------------------

	void YamlValue::SetNull()
	{
		m_eType = Type::Null;
		m_bBoolean = false;
		m_dNumber = 0.0;
		m_sText = nullptr;
	}

	void YamlValue::SetBoolean(bool bValue)
	{
		SetNull();
		m_eType = Type::Boolean;
		m_bBoolean = bValue;
	}

	void YamlValue::SetNumber(double dValue)
	{
		SetNull();
		m_eType = Type::Number;
		m_dNumber = dValue;
	}

	void YamlValue::SetString(const VspString& sValue)
	{
		SetNull();
		m_eType = Type::String;
		m_sText = sValue;
	}

	void YamlValue::SetArray()
	{
		SetNull();
		m_eType = Type::Array;
		m_Elements.Clear();
	}

	void YamlValue::SetObject()
	{
		SetNull();
		m_eType = Type::Object;
		m_MemberNames.Clear();
		m_Members.Clear();
	}

	YamlValue& YamlValue::AddElement()
	{
		m_eType = Type::Array;
		return m_Elements.Add(YamlValue());
	}

	YamlValue& YamlValue::AddMember(const VspString& sMemberName)
	{
		m_eType = Type::Object;
		m_MemberNames.Add(sMemberName);
		return m_Members.Add(YamlValue());
	}

	const YamlValue& YamlValue::GetElement(uint32 uIndex) const
	{
		static const YamlValue s_NullValue;
		return (uIndex < m_Elements.GetSize()) ? m_Elements[uIndex] : s_NullValue;
	}

	const VspString& YamlValue::GetMemberName(uint32 uIndex) const
	{
		static const VspString s_EmptyName;
		return (uIndex < m_MemberNames.GetSize()) ? m_MemberNames[uIndex] : s_EmptyName;
	}

	const YamlValue& YamlValue::GetMember(uint32 uIndex) const
	{
		static const YamlValue s_NullValue;
		return (uIndex < m_Members.GetSize()) ? m_Members[uIndex] : s_NullValue;
	}

	const YamlValue* YamlValue::FindMember(const char* pMemberName) const
	{
		if (pMemberName == nullptr)
		{
			return nullptr;
		}

		for (size_t nMemberIndex = 0; nMemberIndex < m_MemberNames.GetSize(); ++nMemberIndex)
		{
			if (m_MemberNames[nMemberIndex].Equals(pMemberName))
			{
				return &m_Members[nMemberIndex];
			}
		}
		return nullptr;
	}

	const YamlValue& YamlValue::operator[](const char* pMemberName) const
	{
		static const YamlValue s_NullValue;
		const YamlValue* pMember = FindMember(pMemberName);
		return (pMember != nullptr) ? *pMember : s_NullValue;
	}

	bool YamlValue::HasMember(const char* pMemberName) const
	{
		return FindMember(pMemberName) != nullptr;
	}

	// -------------------------------------------------------------------------
	// Typed reads
	// -------------------------------------------------------------------------

	bool YamlValue::TryGetBoolean(bool& outValue) const
	{
		if (m_eType == Type::Boolean)
		{
			outValue = m_bBoolean;
			return true;
		}
		if (m_eType == Type::String)
		{
			return YamlScalarDetail::LooksLikeBoolean(m_sText.GetData(), m_sText.GetByteLength(), outValue);
		}
		return false;
	}

	bool YamlValue::TryGetNumber(double& outValue) const
	{
		if (m_eType == Type::Number)
		{
			outValue = m_dNumber;
			return true;
		}
		if (m_eType == Type::String)
		{
			return YamlScalarDetail::ParseNumber(m_sText.GetData(), m_sText.GetByteLength(), outValue);
		}
		return false;
	}

	bool YamlValue::TryGetFloat(float& outValue) const
	{
		double dValue = 0.0;
		if (!TryGetNumber(dValue))
		{
			return false;
		}
		outValue = static_cast<float>(dValue);
		return true;
	}

	bool YamlValue::TryGetInt(int32& outValue) const
	{
		double dValue = 0.0;
		if (!TryGetNumber(dValue))
		{
			return false;
		}
		if (dValue < static_cast<double>(INT32_MIN) || dValue > static_cast<double>(INT32_MAX))
		{
			return false;
		}
		outValue = static_cast<int32>(dValue);
		return true;
	}

	bool YamlValue::TryGetUInt32(uint32& outValue) const
	{
		double dValue = 0.0;
		if (!TryGetNumber(dValue) || dValue < 0.0 || dValue > static_cast<double>(UINT32_MAX))
		{
			return false;
		}
		outValue = static_cast<uint32>(dValue);
		return true;
	}

	bool YamlValue::TryGetString(VspString& outValue) const
	{
		switch (m_eType)
		{
		case Type::String:
			outValue = m_sText;
			return true;

		case Type::Number:
		{
			// A scalar the parser called a number is still text to a caller that
			// wants text; the spelling it gets is the subset's own number spelling.
			VspString sText;
			YamlScalarDetail::AppendNumber(sText, m_dNumber);
			outValue = sText;
			return true;
		}

		case Type::Boolean:
			outValue = m_bBoolean ? VspString("true") : VspString("false");
			return true;

		default:
			return false;
		}
	}

	bool YamlValue::GetMemberBool(const char* pMemberName, bool bFallback) const
	{
		const YamlValue* pMember = FindMember(pMemberName);
		bool bValue = bFallback;
		if (pMember == nullptr || !pMember->TryGetBoolean(bValue))
		{
			return bFallback;
		}
		return bValue;
	}

	float YamlValue::GetMemberFloat(const char* pMemberName, float fFallback) const
	{
		const YamlValue* pMember = FindMember(pMemberName);
		float fValue = fFallback;
		if (pMember == nullptr || !pMember->TryGetFloat(fValue))
		{
			return fFallback;
		}
		return fValue;
	}

	int32 YamlValue::GetMemberInt(const char* pMemberName, int32 nFallback) const
	{
		const YamlValue* pMember = FindMember(pMemberName);
		int32 nValue = nFallback;
		if (pMember == nullptr || !pMember->TryGetInt(nValue))
		{
			return nFallback;
		}
		return nValue;
	}

	uint32 YamlValue::GetMemberUInt32(const char* pMemberName, uint32 uFallback) const
	{
		const YamlValue* pMember = FindMember(pMemberName);
		uint32 uValue = uFallback;
		if (pMember == nullptr || !pMember->TryGetUInt32(uValue))
		{
			return uFallback;
		}
		return uValue;
	}

	VspString YamlValue::GetMemberString(const char* pMemberName, const char* pFallback) const
	{
		const YamlValue* pMember = FindMember(pMemberName);
		VspString sValue;
		if (pMember == nullptr || !pMember->TryGetString(sValue))
		{
			return VspString(pFallback);
		}
		return sValue;
	}
}
