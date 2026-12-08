#pragma once

#include <cstring>
#include <functional>
#include <string>
#include <type_traits>
#include <utility>

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// Forward declaration: StringWrapper stores code units only, while its
	// transcoding members need a complete String, so those are defined
	// after the String class at the bottom of this header.
	class String;

	// =========================================================================
	// StringWrapper
	// =========================================================================

	// Internal trait: the code unit types a StringWrapper can store.
	namespace StringDetail
	{
		template <typename TCodeUnitType>
		inline constexpr bool bIsSupportedCodeUnitType =
			std::is_same_v<TCodeUnitType, char> ||
			std::is_same_v<TCodeUnitType, char8_t> ||
			std::is_same_v<TCodeUnitType, char16_t> ||
			std::is_same_v<TCodeUnitType, char32_t> ||
			std::is_same_v<TCodeUnitType, wchar_t>;
	}

	// -------------------------------------------------------------------------
	// StringWrapper<TCodeUnitType>
	// -------------------------------------------------------------------------
	// Code-unit-typed Unicode string. Instantiating it over different code unit
	// types is how the engine produces its concrete Unicode string types:
	//     StringWrapper<char>      -> UTF-8  code units
	//     StringWrapper<char8_t>   -> UTF-8  code units (u8 literals)
	//     StringWrapper<char16_t>  -> UTF-16 code units
	//     StringWrapper<char32_t>  -> UTF-32 code points
	//     StringWrapper<wchar_t>   -> UTF-16 on Windows, UTF-32 elsewhere
	//
	// The stored units live in an ArrayList and are always followed by a null
	// terminator, so GetData() can be handed to any C-style API directly.
	// Conversions to and from the UTF-8 based String transcode the content,
	// which is why they are named operations (ToString/FromString) rather
	// than implicit conversions. Like the rest of the runtime, this class never
	// throws: misuse is reported with DEBUG_BREAK().
	//
	// Members that need a complete String (the transcoding ones) are only
	// declared here and defined after the String class further down.
	// -------------------------------------------------------------------------
	template <typename TCodeUnitType>
	class StringWrapper
	{
	public:
		using SizeType = size_t;
		using CodePointType = char32_t;

		static_assert(StringDetail::bIsSupportedCodeUnitType<TCodeUnitType>,
			"StringWrapper requires char, char8_t, char16_t, char32_t or wchar_t as its code unit type.");

		// Sentinel returned by Find() when nothing matched.
		static constexpr SizeType InvalidIndex = static_cast<SizeType>(-1);

		// -------- Construction --------
		StringWrapper()
		{
			m_Data.Add(TCodeUnitType(0));
		}

		StringWrapper(std::nullptr_t)
			: StringWrapper()
		{
		}

		// Transcodes the UTF-8 based text into this wrapper's code units.
		explicit StringWrapper(const String& Utf8Text);

		// Copies the null-terminated text.
		StringWrapper(const TCodeUnitType* pText)
			: StringWrapper()
		{
			if (pText != nullptr)
			{
				SizeType nUnitCount = 0;
				while (pText[nUnitCount] != TCodeUnitType(0))
				{
					++nUnitCount;
				}
				AppendUnits(pText, nUnitCount);
			}
		}

		// Copies exactly nUnitCount units, even when they contain embedded nulls.
		StringWrapper(const TCodeUnitType* pUnits, SizeType nUnitCount)
			: StringWrapper()
		{
			AppendUnits(pUnits, nUnitCount);
		}

		// Constructs a string holding a single code unit (not a code point).
		explicit StringWrapper(TCodeUnitType SingleUnit)
			: StringWrapper()
		{
			AppendUnits(&SingleUnit, 1);
		}

		StringWrapper(const StringWrapper& Other)
			: m_Data(Other.m_Data)
		{
		}

		StringWrapper(StringWrapper&& Other)
			: m_Data(std::move(Other.m_Data))
		{
			// Restore the moved-from object's terminator invariant.
			Other.m_Data.Add(TCodeUnitType(0));
		}

		~StringWrapper() {}

		// -------- Assignment --------
		StringWrapper& operator=(const StringWrapper& Other)
		{
			if (this != &Other)
			{
				m_Data = Other.m_Data;
			}
			return *this;
		}

		StringWrapper& operator=(StringWrapper&& Other)
		{
			if (this != &Other)
			{
				m_Data = std::move(Other.m_Data);
				Other.m_Data.Add(TCodeUnitType(0));
			}
			return *this;
		}

		// Empties the string and releases the stored units.
		StringWrapper& operator=(std::nullptr_t)
		{
			return Clear();
		}

		// Replaces the content with the transcoded UTF-8 text.
		StringWrapper& operator=(const String& Utf8Text);

		StringWrapper& operator=(const TCodeUnitType* pText)
		{
			Clear();
			if (pText != nullptr)
			{
				SizeType nUnitCount = 0;
				while (pText[nUnitCount] != TCodeUnitType(0))
				{
					++nUnitCount;
				}
				AppendUnits(pText, nUnitCount);
			}
			return *this;
		}

		// -------- Conversion to/from String --------
		static StringWrapper FromString(const String& Utf8Text);

		// Transcodes the stored units into a UTF-8 based String.
		String ToString() const;

		// -------- Observers --------
		// Number of code units, excluding the null terminator.
		SizeType GetLength() const
		{
			return m_Data.GetSize() - 1;
		}

		bool IsEmpty() const
		{
			return m_Data.GetSize() <= 1;
		}

		// Null-terminated code unit buffer.
		const TCodeUnitType* GetData() const
		{
			return m_Data.GetData();
		}

		// Number of Unicode code points. UTF-32 units are counted directly;
		// other encodings are decoded through String.
		SizeType GetCodePointCount() const;

		// -------- Modification --------
		StringWrapper& Append(const StringWrapper& Other)
		{
			AppendUnits(Other.m_Data.GetData(), Other.GetLength());
			return *this;
		}

		// Appends the UTF-8 text after transcoding it into this wrapper's units.
		StringWrapper& Append(const String& Utf8Text);

		StringWrapper& Append(const TCodeUnitType* pText)
		{
			if (pText != nullptr)
			{
				SizeType nUnitCount = 0;
				while (pText[nUnitCount] != TCodeUnitType(0))
				{
					++nUnitCount;
				}
				AppendUnits(pText, nUnitCount);
			}
			return *this;
		}

		StringWrapper& Append(const TCodeUnitType* pUnits, SizeType nUnitCount)
		{
			AppendUnits(pUnits, nUnitCount);
			return *this;
		}

		// Appends a single code unit (not a code point).
		StringWrapper& Append(TCodeUnitType SingleUnit)
		{
			return Append(&SingleUnit, 1);
		}

		// Appends a single code point, encoded into this wrapper's units.
		// Invalid code points (surrogates, > U+10FFFF) become U+FFFD.
		StringWrapper& AppendCodePoint(CodePointType uCodePoint);

		StringWrapper& Clear()
		{
			m_Data.Clear();
			m_Data.Add(TCodeUnitType(0));
			return *this;
		}

		// Ensures capacity for at least nUnitCapacity code units (plus terminator).
		StringWrapper& Reserve(SizeType nUnitCapacity)
		{
			m_Data.Reserve(nUnitCapacity + 1);
			return *this;
		}

		StringWrapper& operator+=(const StringWrapper& Other)
		{
			return Append(Other);
		}

		StringWrapper& operator+=(const String& Utf8Text)
		{
			return Append(Utf8Text);
		}

		StringWrapper& operator+=(const TCodeUnitType* pText)
		{
			return Append(pText);
		}

		StringWrapper& operator+=(TCodeUnitType SingleUnit)
		{
			return Append(&SingleUnit, 1);
		}

		// -------- Comparison --------
		bool Equals(const StringWrapper& Other) const
		{
			SizeType nUnitCount = GetLength();
			if (nUnitCount != Other.GetLength())
			{
				return false;
			}
			return nUnitCount == 0 || memcmp(m_Data.GetData(), Other.m_Data.GetData(), nUnitCount * sizeof(TCodeUnitType)) == 0;
		}

		bool Equals(const TCodeUnitType* pText) const
		{
			if (pText == nullptr)
			{
				return false;
			}

			SizeType nOtherUnitCount = 0;
			while (pText[nOtherUnitCount] != TCodeUnitType(0))
			{
				++nOtherUnitCount;
			}

			if (GetLength() != nOtherUnitCount)
			{
				return false;
			}
			return nOtherUnitCount == 0 || memcmp(m_Data.GetData(), pText, nOtherUnitCount * sizeof(TCodeUnitType)) == 0;
		}

		// Compares code point sequences; transcodes this wrapper to UTF-8 first.
		bool Equals(const String& Utf8Text) const;

		// -------- Search --------
		// Returns the index of the first matching code unit, or InvalidIndex.
		SizeType Find(TCodeUnitType Unit, SizeType nStartUnitIndex = 0) const
		{
			SizeType nUnitCount = GetLength();
			if (nStartUnitIndex > nUnitCount)
			{
				DEBUG_BREAK();
				nStartUnitIndex = nUnitCount;
			}

			for (SizeType nUnitIndex = nStartUnitIndex; nUnitIndex < nUnitCount; ++nUnitIndex)
			{
				if (m_Data[nUnitIndex] == Unit)
				{
					return nUnitIndex;
				}
			}
			return InvalidIndex;
		}

		bool Contains(TCodeUnitType Unit) const
		{
			return Find(Unit) != InvalidIndex;
		}

		bool StartsWith(const TCodeUnitType* pPrefixText) const
		{
			if (pPrefixText == nullptr)
			{
				return false;
			}

			SizeType nPrefixUnitCount = 0;
			while (pPrefixText[nPrefixUnitCount] != TCodeUnitType(0))
			{
				++nPrefixUnitCount;
			}

			if (nPrefixUnitCount > GetLength())
			{
				return false;
			}
			return nPrefixUnitCount == 0 || memcmp(m_Data.GetData(), pPrefixText, nPrefixUnitCount * sizeof(TCodeUnitType)) == 0;
		}

		bool EndsWith(const TCodeUnitType* pSuffixText) const
		{
			if (pSuffixText == nullptr)
			{
				return false;
			}

			SizeType nSuffixUnitCount = 0;
			while (pSuffixText[nSuffixUnitCount] != TCodeUnitType(0))
			{
				++nSuffixUnitCount;
			}

			SizeType nUnitCount = GetLength();
			if (nSuffixUnitCount > nUnitCount)
			{
				return false;
			}
			return nSuffixUnitCount == 0 ||
				memcmp(m_Data.GetData() + nUnitCount - nSuffixUnitCount, pSuffixText, nSuffixUnitCount * sizeof(TCodeUnitType)) == 0;
		}

		// -------- Iteration --------
		// Invokes Callback for every code point, in string order. The content is
		// decoded through String, so malformed units appear as U+FFFD.
		void ForEachCodePoint(const std::function<void(CodePointType)>& Callback) const;

	private:
		// Appends raw units in front of the terminator and re-adds it.
		void AppendUnits(const TCodeUnitType* pUnits, SizeType nUnitCount)
		{
			if (pUnits == nullptr || nUnitCount == 0)
			{
				return;
			}

			m_Data.Reserve(m_Data.GetSize() + nUnitCount);
			m_Data.PopBack();   // Drop the terminator.
			for (SizeType nUnitIndex = 0; nUnitIndex < nUnitCount; ++nUnitIndex)
			{
				m_Data.Add(pUnits[nUnitIndex]);
			}
			m_Data.Add(TCodeUnitType(0));
		}

		// Encodes a single code point into this wrapper's code units.
		void AppendEncodedCodePoint(CodePointType uCodePoint);

	private:
		// The stored code units; the last element is always the null terminator.
		ArrayList<TCodeUnitType> m_Data;
	};

	// -------------------------------------------------------------------------
	// Ready-made Unicode string types built on StringWrapper.
	// -------------------------------------------------------------------------
	using Utf8String = StringWrapper<char>;
	using Utf16String = StringWrapper<char16_t>;
	using Utf32String = StringWrapper<char32_t>;
	using WideString = StringWrapper<wchar_t>;

	// =========================================================================
	// String
	// =========================================================================

	// -------------------------------------------------------------------------
	// String
	// -------------------------------------------------------------------------
	// Unicode string whose content is always stored as UTF-8 bytes. The byte
	// buffer itself is owned and managed by StringWrapper<char> (alias
	// Utf8String), which keeps it permanently null-terminated, so this class
	// focuses on Unicode semantics: code point access, UTF-16/UTF-32
	// transcoding and text queries.
	//
	// Text is addressed in two ways:
	//   - Byte offsets / byte counts refer to raw UTF-8 bytes.
	//   - Code point indices / code point counts refer to Unicode code points.
	//
	// Conversions to and from UTF-16 and UTF-32 are provided both as object
	// conversions (FromUtf16/FromUtf32/ToUtf16/ToUtf32) and as raw buffer
	// transcoding helpers (ConvertXxxToYyy). Malformed input is replaced with
	// U+FFFD instead of failing, so every conversion always makes progress.
	//
	// This class never uses C++ exceptions: misuse is reported with
	// DEBUG_BREAK() and results are clamped, mirroring ArrayList.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // StringWrapper<char> member: its members are inline and header-only.
	class RUNTIME_API String
	{
	public:
		using SizeType = size_t;
		using CodePointType = char32_t;
		using Utf16UnitType = char16_t;
		using Utf32UnitType = char32_t;
		using WideUnitType = wchar_t;

		// Sentinel returned by the search functions when nothing matched.
		static constexpr SizeType InvalidIndex = static_cast<SizeType>(-1);

		// -------- Construction --------
		String();
		String(std::nullptr_t);

		// Copies the null-terminated UTF-8 text.
		String(const char* pUtf8Text);
		String(const char8_t* pUtf8Text);

		// Copies exactly nByteCount bytes, even when they contain embedded nulls.
		// The bytes are not validated; use IsValidUtf8() to check them.
		String(const char* pUtf8Bytes, SizeType nByteCount);

		// Copies the null-terminated UTF-16 / UTF-32 / wide text, transcoding
		// it into the UTF-8 storage (wide = UTF-16 on Windows, UTF-32 elsewhere).
		String(const char16_t* pUtf16Text);
		String(const char32_t* pUtf32Text);
		String(const wchar_t* pWideText);

		String(const std::string& Utf8String);

		// Constructs a string holding a single code point.
		explicit String(CodePointType uCodePoint);

		String(const String& Other);
		String(String&& Other);
		~String();

		// -------- Static factories for UTF-16 / UTF-32 input --------
		static String FromUtf16(const char16_t* pUtf16Text);                      // Null-terminated input.
		static String FromUtf16(const char16_t* pUtf16Units, SizeType nUnitCount);
		static String FromUtf32(const char32_t* pUtf32Text);                      // Null-terminated input.
		static String FromUtf32(const char32_t* pUtf32Units, SizeType nUnitCount);
		static String FromWideText(const wchar_t* pWideText);                     // Null-terminated input.
		static String FromWideText(const wchar_t* pWideUnits, SizeType nWideUnitCount);

		// -------- Assignment --------
		String& operator=(const String& Other);
		String& operator=(String&& Other);

		// Empties the string, releasing the stored UTF-8 bytes.
		String& operator=(std::nullptr_t);

		String& operator=(const char* pUtf8Text);
		String& operator=(const std::string& Utf8String);

		// -------- Conversion to other encodings --------
		ArrayList<char16_t> ToUtf16() const;    // Null-terminated UTF-16 code units.
		ArrayList<char32_t> ToUtf32() const;    // Null-terminated UTF-32 code points.
		ArrayList<wchar_t> ToWideText() const;  // UTF-16 on Windows, UTF-32 elsewhere; null-terminated.
		std::string ToStdString() const;        // Raw UTF-8 bytes in a std::string.

		// -------- Raw transcoding between encodings --------
		// Each helper transcodes nXxxCount source units and returns the total
		// number of output units required for the whole input. When pOutUnits is
		// not null, up to nOutCapacity units are written and no terminator is
		// appended. A null source pointer returns 0. Malformed sequences are
		// replaced with U+FFFD, so the result is always well-formed text.
		static SizeType ConvertUtf8ToUtf16(const char* pUtf8Bytes, SizeType nUtf8ByteCount, char16_t* pOutUtf16Units, SizeType nOutCapacity);
		static SizeType ConvertUtf8ToUtf32(const char* pUtf8Bytes, SizeType nUtf8ByteCount, char32_t* pOutUtf32Units, SizeType nOutCapacity);
		static SizeType ConvertUtf16ToUtf8(const char16_t* pUtf16Units, SizeType nUtf16UnitCount, char* pOutUtf8Bytes, SizeType nOutCapacity);
		static SizeType ConvertUtf32ToUtf8(const char32_t* pUtf32Units, SizeType nUtf32UnitCount, char* pOutUtf8Bytes, SizeType nOutCapacity);
		static SizeType ConvertUtf16ToUtf32(const char16_t* pUtf16Units, SizeType nUtf16UnitCount, char32_t* pOutUtf32Units, SizeType nOutCapacity);
		static SizeType ConvertUtf32ToUtf16(const char32_t* pUtf32Units, SizeType nUtf32UnitCount, char16_t* pOutUtf16Units, SizeType nOutCapacity);

		// -------- Validation --------
		bool IsValidUtf8() const;
		static bool IsValidUtf8(const char* pUtf8Bytes, SizeType nUtf8ByteCount);

		// -------- Observers --------
		SizeType GetByteLength() const;        // Number of UTF-8 bytes, excluding the terminator.
		SizeType GetCodePointCount() const;    // Number of Unicode code points.
		bool IsEmpty() const;
		const char* GetData() const;           // Null-terminated UTF-8 byte buffer.

		// -------- Code point access (indices count code points, not bytes) --------
		CodePointType GetCodePointAt(SizeType nCodePointIndex) const;   // Out-of-range: DEBUG_BREAK, then clamped to the last code point.
		CodePointType GetFirstCodePoint() const;
		CodePointType GetLastCodePoint() const;

		// Byte offset of the code point at nCodePointIndex. An index at or past
		// the end returns the byte length, which is the valid append position.
		SizeType GetCodePointByteOffset(SizeType nCodePointIndex) const;

		// -------- Modification --------
		String& Append(const String& Other);
		String& Append(const std::string& Utf8String);
		String& Append(const char* pUtf8Text);
		String& Append(const char8_t* pUtf8Text);
		String& Append(const char* pUtf8Bytes, SizeType nByteCount);
		String& AppendCodePoint(CodePointType uCodePoint);

		// Inserts before the given code point index; an index of GetCodePointCount()
		// appends at the end. Invalid code points (surrogates, > U+10FFFF) are
		// replaced with U+FFFD.
		String& InsertCodePoint(SizeType nCodePointIndex, CodePointType uCodePoint);

		String& RemoveCodePointAt(SizeType nCodePointIndex);
		String& RemoveCodePointRange(SizeType nFirstCodePointIndex, SizeType nCodePointCount);

		// Empties the string but keeps the allocated buffer for reuse.
		String& Clear();
		String& Reserve(SizeType nByteCapacity);
		String& ShrinkToFit();

		// Byte-based range: [nStartByteOffset, nStartByteOffset + nByteCount),
		// clamped to the string bounds.
		String GetSubString(SizeType nStartByteOffset, SizeType nByteCount) const;

		String& operator+=(const String& Other);
		String& operator+=(const std::string& Utf8String);
		String& operator+=(const char* pUtf8Text);
		String& operator+=(CodePointType uCodePoint);

		// -------- Comparison --------
		bool Equals(const String& Other) const;
		bool Equals(const char* pUtf8Text) const;
		bool Equals(const std::string& Utf8String) const;

		// Ordinal comparison by code point. Returns -1, 0 or 1.
		int CompareTo(const String& Other) const;

		// -------- Search --------
		SizeType Find(const std::string& NeedleUtf8, SizeType nStartByteOffset = 0) const;           // Byte offset, or InvalidIndex.
		SizeType FindCodePoint(CodePointType uCodePoint, SizeType nStartCodePointIndex = 0) const; // Code point index, or InvalidIndex.
		bool Contains(const std::string& NeedleUtf8) const;
		bool Contains(CodePointType uCodePoint) const;
		bool StartsWith(const std::string& PrefixUtf8) const;
		bool EndsWith(const std::string& SuffixUtf8) const;

		// -------- Iteration / utilities --------
		// Invokes Callback for every code point, in string order.
		void ForEachCodePoint(const std::function<void(CodePointType)>& Callback) const;

		// FNV-1a 64-bit hash over the raw UTF-8 bytes.
		uint64_t GetHashCode() const;

	private:
		// -------- Code point <-> code unit helpers --------
		// Decoders advance pCursor and report malformed input by returning false
		// (uOutCodePoint is then U+FFFD). Encoders sanitize invalid code points
		// to U+FFFD and return the number of units they wrote.
		static CodePointType SanitizeCodePoint(CodePointType uCodePoint);
		static bool DecodeUtf8CodePoint(const char*& pCursor, const char* pEnd, CodePointType& uOutCodePoint);
		static bool DecodeUtf16CodePoint(const char16_t*& pCursor, const char16_t* pEnd, CodePointType& uOutCodePoint);
		static SizeType EncodeCodePointToUtf8(CodePointType uCodePoint, char* pOutBytes);
		static SizeType EncodeCodePointToUtf16(CodePointType uCodePoint, char16_t* pOutUnits);
		static SizeType EncodeCodePointToUtf32(CodePointType uCodePoint, char32_t* pOutUnits);

	private:
		// The UTF-8 code units. Allocation, growth and null termination are all
		// managed by StringWrapper<char>.
		Utf8String m_Text;
	};
#pragma warning(pop)

	// -------- Comparison operators --------
	inline bool operator==(const String& Left, const String& Right) { return Left.Equals(Right); }
	inline bool operator!=(const String& Left, const String& Right) { return !Left.Equals(Right); }
	inline bool operator==(const String& Left, const char* pRightUtf8Text) { return Left.Equals(pRightUtf8Text); }
	inline bool operator==(const char* pLeftUtf8Text, const String& Right) { return Right.Equals(pLeftUtf8Text); }
	inline bool operator!=(const String& Left, const char* pRightUtf8Text) { return !Left.Equals(pRightUtf8Text); }
	inline bool operator!=(const char* pLeftUtf8Text, const String& Right) { return !Right.Equals(pLeftUtf8Text); }
	inline bool operator==(const String& Left, const std::string& RightUtf8) { return Left.Equals(RightUtf8); }
	inline bool operator==(const std::string& LeftUtf8, const String& Right) { return Right.Equals(LeftUtf8); }
	inline bool operator!=(const String& Left, const std::string& RightUtf8) { return !Left.Equals(RightUtf8); }
	inline bool operator!=(const std::string& LeftUtf8, const String& Right) { return !Right.Equals(LeftUtf8); }

	// -------- Concatenation operators --------
	inline String operator+(const String& Left, const String& Right)
	{
		String Result(Left);
		Result.Append(Right);
		return Result;
	}

	inline String operator+(const String& Left, const std::string& RightUtf8)
	{
		String Result(Left);
		Result.Append(RightUtf8);
		return Result;
	}

	inline String operator+(const std::string& LeftUtf8, const String& Right)
	{
		String Result(LeftUtf8);
		Result.Append(Right);
		return Result;
	}

	inline String operator+(const String& Left, const char* pRightUtf8Text)
	{
		String Result(Left);
		Result.Append(pRightUtf8Text);
		return Result;
	}

	inline String operator+(const char* pLeftUtf8Text, const String& Right)
	{
		String Result(pLeftUtf8Text);
		Result.Append(Right);
		return Result;
	}

	inline String operator+(const String& Left, char32_t uRightCodePoint)
	{
		String Result(Left);
		Result.AppendCodePoint(uRightCodePoint);
		return Result;
	}

	inline String operator+(char32_t uLeftCodePoint, const String& Right)
	{
		String Result(uLeftCodePoint);
		Result.Append(Right);
		return Result;
	}

	// =========================================================================
	// StringWrapper — deferred member definitions
	// =========================================================================
	// These members need a complete String (they transcode to or from it),
	// so they are defined here, after the String class.

	template <typename TCodeUnitType>
	StringWrapper<TCodeUnitType>::StringWrapper(const String& Utf8Text)
		: StringWrapper()
	{
		Append(Utf8Text);
	}

	template <typename TCodeUnitType>
	StringWrapper<TCodeUnitType>& StringWrapper<TCodeUnitType>::operator=(const String& Utf8Text)
	{
		Clear();
		Append(Utf8Text);
		return *this;
	}

	template <typename TCodeUnitType>
	StringWrapper<TCodeUnitType> StringWrapper<TCodeUnitType>::FromString(const String& Utf8Text)
	{
		return StringWrapper(Utf8Text);
	}

	template <typename TCodeUnitType>
	String StringWrapper<TCodeUnitType>::ToString() const
	{
		if constexpr (std::is_same_v<TCodeUnitType, char> || std::is_same_v<TCodeUnitType, char8_t>)
		{
			// UTF-8 units are already String's storage format.
			return String(reinterpret_cast<const char*>(m_Data.GetData()), GetLength());
		}
		else if constexpr (std::is_same_v<TCodeUnitType, char16_t>)
		{
			return String::FromUtf16(m_Data.GetData(), GetLength());
		}
		else if constexpr (std::is_same_v<TCodeUnitType, char32_t>)
		{
			return String::FromUtf32(m_Data.GetData(), GetLength());
		}
		else
		{
			return String::FromWideText(m_Data.GetData(), GetLength());
		}
	}

	template <typename TCodeUnitType>
	StringWrapper<TCodeUnitType>& StringWrapper<TCodeUnitType>::Append(const String& Utf8Text)
	{
		if constexpr (std::is_same_v<TCodeUnitType, char>)
		{
			AppendUnits(reinterpret_cast<const char*>(Utf8Text.GetData()), Utf8Text.GetByteLength());
		}
		else if constexpr (std::is_same_v<TCodeUnitType, char8_t>)
		{
			AppendUnits(reinterpret_cast<const char8_t*>(Utf8Text.GetData()), Utf8Text.GetByteLength());
		}
		else if constexpr (std::is_same_v<TCodeUnitType, char16_t>)
		{
			ArrayList<char16_t> Utf16Units = Utf8Text.ToUtf16();
			AppendUnits(Utf16Units.GetData(), Utf16Units.GetSize() - 1);
		}
		else if constexpr (std::is_same_v<TCodeUnitType, char32_t>)
		{
			ArrayList<char32_t> Utf32Units = Utf8Text.ToUtf32();
			AppendUnits(Utf32Units.GetData(), Utf32Units.GetSize() - 1);
		}
		else
		{
			ArrayList<wchar_t> WideUnits = Utf8Text.ToWideText();
			AppendUnits(WideUnits.GetData(), WideUnits.GetSize() - 1);
		}
		return *this;
	}

	template <typename TCodeUnitType>
	StringWrapper<TCodeUnitType>& StringWrapper<TCodeUnitType>::AppendCodePoint(CodePointType uCodePoint)
	{
		AppendEncodedCodePoint(uCodePoint);
		return *this;
	}

	template <typename TCodeUnitType>
	bool StringWrapper<TCodeUnitType>::Equals(const String& Utf8Text) const
	{
		return ToString().Equals(Utf8Text);
	}

	template <typename TCodeUnitType>
	StringWrapper<TCodeUnitType>::SizeType StringWrapper<TCodeUnitType>::GetCodePointCount() const
	{
		if constexpr (std::is_same_v<TCodeUnitType, char32_t>)
		{
			return GetLength();
		}
		else
		{
			return ToString().GetCodePointCount();
		}
	}

	template <typename TCodeUnitType>
	void StringWrapper<TCodeUnitType>::ForEachCodePoint(const std::function<void(CodePointType)>& Callback) const
	{
		ToString().ForEachCodePoint(Callback);
	}

	template <typename TCodeUnitType>
	void StringWrapper<TCodeUnitType>::AppendEncodedCodePoint(CodePointType uCodePoint)
	{
		// Surrogate halves and values above U+10FFFF are not valid code points.
		if (uCodePoint > 0x10FFFF || (uCodePoint >= 0xD800 && uCodePoint <= 0xDFFF))
		{
			uCodePoint = 0xFFFD;
		}

		if constexpr (std::is_same_v<TCodeUnitType, char> || std::is_same_v<TCodeUnitType, char8_t>)
		{
			// Delegate UTF-8 encoding to String, which owns the encoder.
			Append(String(uCodePoint));
		}
		else if constexpr (std::is_same_v<TCodeUnitType, char32_t>)
		{
			TCodeUnitType uSingleUnit = static_cast<TCodeUnitType>(uCodePoint);
			AppendUnits(&uSingleUnit, 1);
		}
		else
		{
			// char16_t, or wchar_t when it is 16 bits wide (Windows).
			if constexpr (sizeof(TCodeUnitType) == sizeof(char16_t))
			{
				TCodeUnitType szEncodedUnits[2];
				SizeType nEncodedUnitCount = 1;
				if (uCodePoint <= 0xFFFF)
				{
					szEncodedUnits[0] = static_cast<TCodeUnitType>(uCodePoint);
				}
				else
				{
					CodePointType uAdjustedCodePoint = uCodePoint - 0x10000;
					szEncodedUnits[0] = static_cast<TCodeUnitType>(0xD800 + (uAdjustedCodePoint >> 10));
					szEncodedUnits[1] = static_cast<TCodeUnitType>(0xDC00 + (uAdjustedCodePoint & 0x3FF));
					nEncodedUnitCount = 2;
				}
				AppendUnits(szEncodedUnits, nEncodedUnitCount);
			}
			else
			{
				// wchar_t is 32 bits wide (Linux/macOS).
				TCodeUnitType uSingleUnit = static_cast<TCodeUnitType>(uCodePoint);
				AppendUnits(&uSingleUnit, 1);
			}
		}
	}

	// -------- StringWrapper comparison operators --------
	template <typename TCodeUnitType>
	inline bool operator==(const StringWrapper<TCodeUnitType>& Left, const StringWrapper<TCodeUnitType>& Right) { return Left.Equals(Right); }
	template <typename TCodeUnitType>
	inline bool operator!=(const StringWrapper<TCodeUnitType>& Left, const StringWrapper<TCodeUnitType>& Right) { return !Left.Equals(Right); }
	template <typename TCodeUnitType>
	inline bool operator==(const StringWrapper<TCodeUnitType>& Left, const TCodeUnitType* pRightText) { return Left.Equals(pRightText); }
	template <typename TCodeUnitType>
	inline bool operator==(const TCodeUnitType* pLeftText, const StringWrapper<TCodeUnitType>& Right) { return Right.Equals(pLeftText); }
	template <typename TCodeUnitType>
	inline bool operator!=(const StringWrapper<TCodeUnitType>& Left, const TCodeUnitType* pRightText) { return !Left.Equals(pRightText); }
	template <typename TCodeUnitType>
	inline bool operator!=(const TCodeUnitType* pLeftText, const StringWrapper<TCodeUnitType>& Right) { return !Right.Equals(pLeftText); }
	template <typename TCodeUnitType>
	inline bool operator==(const StringWrapper<TCodeUnitType>& Left, const String& RightUtf8) { return Left.Equals(RightUtf8); }
	template <typename TCodeUnitType>
	inline bool operator==(const String& LeftUtf8, const StringWrapper<TCodeUnitType>& Right) { return Right.Equals(LeftUtf8); }
	template <typename TCodeUnitType>
	inline bool operator!=(const StringWrapper<TCodeUnitType>& Left, const String& RightUtf8) { return !Left.Equals(RightUtf8); }
	template <typename TCodeUnitType>
	inline bool operator!=(const String& LeftUtf8, const StringWrapper<TCodeUnitType>& Right) { return !Right.Equals(LeftUtf8); }

	// -------- StringWrapper concatenation operators --------
	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(const StringWrapper<TCodeUnitType>& Left, const StringWrapper<TCodeUnitType>& Right)
	{
		StringWrapper<TCodeUnitType> Result(Left);
		Result.Append(Right);
		return Result;
	}

	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(const StringWrapper<TCodeUnitType>& Left, const TCodeUnitType* pRightText)
	{
		StringWrapper<TCodeUnitType> Result(Left);
		Result.Append(pRightText);
		return Result;
	}

	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(const TCodeUnitType* pLeftText, const StringWrapper<TCodeUnitType>& Right)
	{
		StringWrapper<TCodeUnitType> Result(pLeftText);
		Result.Append(Right);
		return Result;
	}

	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(const StringWrapper<TCodeUnitType>& Left, const String& RightUtf8)
	{
		StringWrapper<TCodeUnitType> Result(Left);
		Result.Append(RightUtf8);
		return Result;
	}

	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(const String& LeftUtf8, const StringWrapper<TCodeUnitType>& Right)
	{
		StringWrapper<TCodeUnitType> Result(LeftUtf8);
		Result.Append(Right);
		return Result;
	}

	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(const StringWrapper<TCodeUnitType>& Left, TCodeUnitType RightUnit)
	{
		StringWrapper<TCodeUnitType> Result(Left);
		Result.Append(&RightUnit, 1);
		return Result;
	}

	template <typename TCodeUnitType>
	inline StringWrapper<TCodeUnitType> operator+(TCodeUnitType LeftUnit, const StringWrapper<TCodeUnitType>& Right)
	{
		StringWrapper<TCodeUnitType> Result(LeftUnit);
		Result.Append(Right);
		return Result;
	}
}
