#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// YamlScalarDetail
	// -------------------------------------------------------------------------
	// The scalar rules of the engine's YAML subset, in ONE place because the
	// reader (typing a plain token), the writer (deciding whether a string needs
	// quotes) and the typed accessors (reading a quoted number as a number) all
	// have to agree on them. Not a public surface: this header lives in the
	// module's Internal directory, so only Core/Yaml can include it.
	// -------------------------------------------------------------------------
	namespace YamlScalarDetail
	{
		// True when the whole token is a decimal number the subset accepts:
		// optional sign, digits, optional fraction, optional exponent. A token that
		// only STARTS like a number ("1.0.0", "12abc") is a string.
		bool LooksLikeNumber(const char* pText, size_t nByteCount);

		// Parses what LooksLikeNumber accepted. The value is never reported as an
		// error here: the caller only calls it after the check.
		bool ParseNumber(const char* pText, size_t nByteCount, double& outValue);

		// "true" / "false" exactly - the subset has no other boolean spelling.
		bool LooksLikeBoolean(const char* pText, size_t nByteCount, bool& outValue);

		// "null" / "~".
		bool LooksLikeNull(const char* pText, size_t nByteCount);

		// Appends a number the way the writer emits it: a whole number without a
		// decimal point, anything else with enough significant digits to read back
		// as the same double.
		void AppendNumber(VspString& outText, double dValue);
	}
}
