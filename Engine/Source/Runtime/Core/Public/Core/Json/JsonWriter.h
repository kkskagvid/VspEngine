#pragma once

#include "Core/Core.h"
#include "Core/Json/JsonReader.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// JsonWriter
	// -------------------------------------------------------------------------
	// WRITES THE TREE JsonReader BUILT, as UTF-8 JSON text.
	//
	// It is deliberately the reader's twin: the same tree, the same member order,
	// the same "nothing throws, report through the return value" rule. What it
	// adds is the half the engine did not have - a document could be READ but
	// never WRITTEN, which is why saving anything meant hand-printing JSON in
	// managed code and writing it with System.IO, past the engine's own file
	// service.
	//
	// MEMBER ORDER IS INSERTION ORDER, the order the reader saw them. A document
	// that is read, edited and written back therefore keeps its shape: the lines
	// do not shuffle, so a diff shows what changed and nothing else.
	//
	// NUMBERS round-trip: a value that is whole is written without a decimal point
	// (2, not 2.0) and anything else with enough significant digits that reading it
	// back gives the same double.
	// -------------------------------------------------------------------------
	class RUNTIME_API JsonWriter
	{
	public:
		// Deepest nesting it will write. A document deeper than this is a document
		// the writer refuses rather than a stack it overflows: the text gets "null"
		// where the value would have been and the reason is logged.
		static constexpr uint32 k_nMaximumDepth = 64;

		// Writes the tree into outText, replacing what it held. One member per line
		// when bPrettyPrint is true, one line compact otherwise.
		static void Write(const JsonValue& Value, VspString& outText, bool bPrettyPrint = true);

		// Writes the tree to a file, replacing it, through Common/FileSystem - so
		// the platform spelling of "write a whole file" stays in one place. False
		// when the file could not be written.
		static bool WriteFile(const VspString& sFilePath, const JsonValue& Value, bool bPrettyPrint = true);
	};
}
