#pragma once

#include <vector>

#include "Core/Core.h"
#include "Core/Json/JsonReader.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Resource
	// -------------------------------------------------------------------------
	// THE ENGINE'S FILES, by RESOURCE NAME rather than by path.
	//
	// Common/FileSystem reads and writes a whole file at a path. This class adds
	// the two things a RESOURCE needs on top of that:
	//
	//   * a ROOT - a relative name is resolved against it, so a project moves its
	//     assets by pointing the root somewhere else instead of by rewriting every
	//     string that names one;
	//   * a DOCUMENT - LoadJson/SaveJson are the read/write pair over the engine's
	//     own tree (JsonReader/JsonWriter), which is what "save an object" means
	//     here: a scene, a material, a configuration file.
	//
	// It holds NO CACHE. Caching is a policy with a lifetime attached - when is a
	// file stale? - and a caller that needs one can put it in front of this.
	//
	// Nothing throws: every failure is logged where it happens and reported as
	// false (or as 0 bytes), and an out value is left EMPTY rather than
	// half-filled.
	// -------------------------------------------------------------------------
	class RUNTIME_API Resource
	{
	public:
		// The directory a relative name resolves against. Empty (the default) means
		// "the name is already a path", which is what a caller that resolved one
		// itself wants.
		static void SetRoot(const VspString& sRootDirectory);
		static const VspString& GetRoot();
		static VspString ResolvePath(const VspString& sResourceName);

		// -------- Queries --------
		static bool Exists(const VspString& sResourceName);
		static uint64 GetByteSize(const VspString& sResourceName);
		static bool Delete(const VspString& sResourceName);

		// Makes sure a directory exists, parents included.
		static bool CreateDirectory(const VspString& sResourceName);

		// -------- Text and bytes --------
		static bool LoadText(const VspString& sResourceName, VspString& outText);
		static bool SaveText(const VspString& sResourceName, const VspString& sText);
		static bool LoadBytes(const VspString& sResourceName, std::vector<uint8>& outBytes);
		static bool SaveBytes(const VspString& sResourceName, const void* pBytes, size_t nByteCount);

		// -------- Documents --------
		// Reads a whole JSON document. False when it cannot be read OR parsed, with
		// the reason logged; outValue is left empty.
		static bool LoadJson(const VspString& sResourceName, JsonValue& outValue);

		// Writes the tree as a JSON document, replacing the file.
		static bool SaveJson(const VspString& sResourceName, const JsonValue& Value, bool bPrettyPrint = true);

		// CREATES a document: writes an empty object when the name is not there yet.
		// False when the file ALREADY EXISTED (nothing was written) or could not be
		// written - so a caller that just wants "a file to edit" can ignore the
		// answer, and one that wants "only when new" reads it.
		static bool CreateJsonDocument(const VspString& sResourceName);

		// -------- Self-test --------
		// Writes a document, reads it back and compares the two texts. Fills
		// pOutUtf8 with one PASS/FAIL line per check plus a summary line, and returns
		// the number of FAILED checks, or -1 when the report did not fit its buffer.
		static int32 RunSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	};
}
