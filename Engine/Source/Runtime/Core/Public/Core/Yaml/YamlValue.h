#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// YamlValue / YamlReader / YamlWriter
	// -------------------------------------------------------------------------
	// The engine's configuration document tree. It mirrors Core/Json's tree on
	// purpose - the same Type enum, the same member/element lookups, the same
	// "asking for what is not there yields a null value" rule - so migrating a
	// reader is a parser swap rather than a rewrite.
	//
	// WHAT IT IS FOR: every authored project/engine configuration document is
	// YAML now (docs/Yaml-Configuration.md is the frozen format). This tree is
	// what Core/Config parses those documents into; the JSON tree remains only
	// for generated shader reflection.
	//
	// THE TYPED READS ARE LENIENT ABOUT SPELLING, STRICT ABOUT KIND. A plain
	// token that looks like a number is parsed as one, and so is a QUOTED number,
	// because the data files quote a value for readability, not to make it text.
	// A plain word is not a number: TryGetInt reports false for it, which is what
	// lets Core/Config keep its rule that a mistyped required key is a reported
	// failure rather than a silent zero.
	//
	// Nothing throws; building methods are the reader's and the writer's way in.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only template.
	class RUNTIME_API YamlValue
	{
	public:
		enum class Type : uint32
		{
			Null = 0,
			Boolean,
			Number,
			String,
			Array,
			Object,
		};

		YamlValue() = default;

		Type GetType() const { return m_eType; }
		bool IsNull() const { return m_eType == Type::Null; }
		bool IsArray() const { return m_eType == Type::Array; }
		bool IsObject() const { return m_eType == Type::Object; }
		bool IsValid() const { return m_eType != Type::Null; }

		// A value that is not a container: the read accessors below can convert it.
		bool IsScalar() const
		{
			return m_eType == Type::Null || m_eType == Type::Boolean ||
				m_eType == Type::Number || m_eType == Type::String;
		}

		// -------- Scalar access (the type the parser gave the value) --------
		bool GetBoolean() const { return m_bBoolean; }
		double GetNumber() const { return m_dNumber; }
		const VspString& GetString() const { return m_sText; }

		// -------- Typed reads (the value as the CALLER needs it) --------
		// True when the scalar can be read as that kind. A quoted number reads as
		// a number; a word does not.
		bool TryGetBoolean(bool& outValue) const;
		bool TryGetNumber(double& outValue) const;
		bool TryGetFloat(float& outValue) const;
		bool TryGetInt(int32& outValue) const;
		bool TryGetUInt32(uint32& outValue) const;
		bool TryGetString(VspString& outValue) const;

		// -------- Array access --------
		uint32 GetElementCount() const { return static_cast<uint32>(m_Elements.GetSize()); }
		const YamlValue& GetElement(uint32 uIndex) const;

		// -------- Object access --------
		uint32 GetMemberCount() const { return static_cast<uint32>(m_MemberNames.GetSize()); }
		const VspString& GetMemberName(uint32 uIndex) const;
		const YamlValue& GetMember(uint32 uIndex) const;

		// Member by name; a missing member yields a null value.
		const YamlValue& operator[](const char* pMemberName) const;
		bool HasMember(const char* pMemberName) const;

		// Typed member access with a fallback - the shape Core/Json offers.
		bool GetMemberBool(const char* pMemberName, bool bFallback) const;
		float GetMemberFloat(const char* pMemberName, float fFallback) const;
		int32 GetMemberInt(const char* pMemberName, int32 nFallback) const;
		uint32 GetMemberUInt32(const char* pMemberName, uint32 uFallback) const;
		VspString GetMemberString(const char* pMemberName, const char* pFallback) const;

		// -------- Building (the reader fills the tree with these) --------
		void SetNull();
		void SetBoolean(bool bValue);
		void SetNumber(double dValue);
		void SetString(const VspString& sValue);
		void SetArray();
		void SetObject();
		YamlValue& AddElement();
		YamlValue& AddMember(const VspString& sMemberName);

	private:
		const YamlValue* FindMember(const char* pMemberName) const;

		Type m_eType = Type::Null;
		bool m_bBoolean = false;
		double m_dNumber = 0.0;
		VspString m_sText;

		ArrayList<YamlValue> m_Elements;
		ArrayList<VspString> m_MemberNames;
		ArrayList<YamlValue> m_Members;
	};
#pragma warning(pop)
}
