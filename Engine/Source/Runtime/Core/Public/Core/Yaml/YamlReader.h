#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Yaml/YamlValue.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// YamlReader
	// -------------------------------------------------------------------------
	// Parses one document of the engine's YAML subset (docs/Yaml-Configuration.md):
	// UTF-8 text, 2-space block style, one document per file, a block mapping at
	// the root, "key: value" entries, "- item" sequences, plain and
	// single/double-quoted scalars, '#' comments, empty [] and {}, one optional
	// "---" marker. Multi-document files, anchors, aliases, tags and non-empty
	// flow collections are NOT part of the subset and are refused.
	//
	// A malformed document is reported with its LINE NUMBER - "line 12: a
	// mapping entry needs exactly one space after ':'" - and nothing throws. The
	// line number is the one piece of information a person editing the file needs
	// and the one thing a hand-written parser usually loses.
	// -------------------------------------------------------------------------
	class RUNTIME_API YamlReader
	{
	public:
		// Deepest block nesting the reader accepts. A configuration document is a
		// handful of levels deep; the guard turns a pathological file into an
		// error instead of a stack overflow.
		static constexpr uint32 k_nMaximumDepth = 32;

		// Largest number of values (members + elements) one document may hold.
		static constexpr uint32 k_nMaximumNodeCount = 65536;

		static bool Parse(const char* pTextUtf8, YamlValue& outRoot, VspString& outErrorText);

		// Reads a whole file and parses it. The file is read through
		// Core/FileSystem, so the platform spelling of "read a text file" stays in
		// one place; a read failure and a parse failure are reported differently.
		static bool ParseFile(const VspString& sFilePath, YamlValue& outRoot, VspString& outErrorText);
	};
}
