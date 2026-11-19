#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Yaml/YamlValue.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// YamlWriter
	// -------------------------------------------------------------------------
	// WRITES THE TREE YamlReader BUILT, as a document of the same subset - the
	// writer cannot emit anything the reader would refuse.
	//
	// It always writes BLOCK style: the subset's only flow form is the empty
	// container, so there is no "compact" mode to offer. Member order is
	// insertion order, so read -> edit -> write keeps the document's shape and a
	// diff shows what changed instead of the whole file re-shuffled.
	//
	// The generated notice is the first line: docs/Yaml-Configuration.md makes it
	// part of every authored document.
	// -------------------------------------------------------------------------
	class RUNTIME_API YamlWriter
	{
	public:
		// Deepest nesting the writer recurses into. A deeper value is written as
		// null and reported, because an unreadable document beats a crashed
		// process.
		static constexpr uint32 k_nMaximumDepth = 64;

		// First line of every authored configuration document.
		static constexpr const char* k_pGeneratedNotice =
			"# VspEngine configuration (YAML). JSON is deprecated; see docs/Yaml-Configuration.md.";

		// Writes the tree into outText, replacing what it held.
		static void Write(const YamlValue& Value, VspString& outText);

		// Writes the tree to a file, replacing it, through Core/FileSystem - so the
		// platform spelling of "write a whole file" stays in one place.
		static bool WriteFile(const VspString& sFilePath, const YamlValue& Value);
	};
}
