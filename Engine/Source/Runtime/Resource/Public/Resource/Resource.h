#pragma once

#include <vector>

#include "Core/Core.h"
#include "Core/String/String.h"
#include "Yaml/YamlValue.h"
#include "Resource/UAssetsFormat.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Resource
	// -------------------------------------------------------------------------
	// THE ENGINE'S FILES, by RESOURCE NAME rather than by path.
	//
	// Core/FileSystem reads and writes a whole file at a path. This class adds
	// the two things a RESOURCE needs on top of that:
	//
	//   * a ROOT - a relative name is resolved against it, so a project moves its
	//     assets by pointing the root somewhere else instead of by rewriting every
	//     string that names one;
	//   * a DOCUMENT - LoadYaml/SaveYaml are the read/write pair over the engine's
	//     own configuration tree (Core/Yaml/YamlReader + YamlWriter), which is
	//     what "save an object" means here: a scene, a material, a configuration
	//     file.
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
		struct UAsset
		{
			String Name;
			UAssetsFileType Type = UAssetsFileType::Unknown;
			YamlValue Metadata;
		};
		// The directory a relative name resolves against. Empty (the default) means
		// "the name is already a path", which is what a caller that resolved one
		// itself wants.
		static void SetRoot(const String& sRootDirectory);
		static const String& GetRoot();
		static String ResolvePath(const String& sResourceName);

		// -------- Queries --------
		static bool Exists(const String& sResourceName);
		static uint64 GetByteSize(const String& sResourceName);
		static bool Delete(const String& sResourceName);

		// Makes sure a directory exists, parents included.
		static bool CreateDirectory(const String& sResourceName);

		// -------- Text and bytes --------
		static bool LoadText(const String& sResourceName, String& outText);
		static bool SaveText(const String& sResourceName, const String& sText);
		static bool LoadBytes(const String& sResourceName, std::vector<uint8>& outBytes);
		static bool SaveBytes(const String& sResourceName, const void* pBytes, size_t nByteCount);

		// -------- Documents --------
		// Reads a whole YAML configuration document. False when it cannot be read
		// OR parsed (the parser reports the LINE NUMBER), with the reason logged;
		// outValue is left empty.
		static bool LoadYaml(const String& sResourceName, YamlValue& outValue);

		// Writes the tree as a YAML document of the engine's configuration subset,
		// replacing the file.
		static bool SaveYaml(const String& sResourceName, const YamlValue& Value);

		// CREATES a document: writes an empty mapping when the name is not there
		// yet. False when the file ALREADY EXISTED (nothing was written) or could
		// not be written - so a caller that just wants "a file to edit" can ignore
		// the answer, and one that wants "only when new" reads it.
		static bool CreateYamlDocument(const String& sResourceName);

		// UAssets containers are the native resource format. SetRoot refreshes this
		// collection so a run automatically sees every *.uassets below its root.
		static bool LoadUAsset(const String& sResourceName, UAsset& outAsset);
		static bool SaveUAsset(const String& sResourceName, UAssetsFileType Type, const YamlValue& Metadata);
		static void RefreshUAssets();
		static const std::vector<UAsset>& GetUAssets();
	};
}
