#pragma once

#include <cstdint>
#include <string>
#include <vector>

#include "Core/Core.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// FileSystem
	// -------------------------------------------------------------------------
	// READING AND WRITING WHOLE FILES, in one place.
	//
	// Two readers needed the same thing - open a file, read it completely, close
	// it - and each had written the loop itself (Core/Json, Graphics/ShaderContainer).
	// This is that loop, once. A THIRD reader, Core/Text's typeface loader, cannot
	// use it: it hands the open stream to FreeType, which reads it itself, and that
	// reader therefore keeps PlatformMisc::OpenFileForReading. The platform part
	// (opening, deleting, creating a directory, asking for a size) stays in
	// Common/PlatformMisc, so no caller here names a platform API.
	//
	// WHOLE FILES, NOT STREAMS. Everything the engine reads from disk is small and
	// read in one go: a YAML configuration document, a .vsfo container, a
	// typeface. A stream API
	// would be machinery nobody uses, so it is not here.
	//
	// Nothing throws: every failure is logged where it happens and reported as
	// false (or as 0 bytes), and an output value is left EMPTY rather than
	// half-filled - a caller never has to guess how much of a file it got.
	// -------------------------------------------------------------------------
	class RUNTIME_API FileSystem
	{
	public:
		// Reads a whole file into bytes, replacing what outBytes held. False (with
		// outBytes empty) when the file cannot be read.
		static bool ReadFileBytes(const VspString& sFilePath, std::vector<uint8>& outBytes);

		// Reads a whole file as UTF-8 text. The bytes are taken exactly as they are:
		// no BOM is stripped and nothing is transcoded, because every text file the
		// engine reads is UTF-8 without one.
		static bool ReadFileText(const VspString& sFilePath, std::string& outText);

		// Writes bytes to a file, replacing it. False when it cannot be opened or the
		// write did not complete.
		static bool WriteFileBytes(const VspString& sFilePath, const void* pBytes, size_t nByteCount);

		// Writes text to a file as its UTF-8 bytes.
		static bool WriteFileText(const VspString& sFilePath, const std::string& sText);

		// Removes a file; false when it was not there or the platform refused.
		static bool DeleteFile(const VspString& sFilePath);

		// Makes sure a directory exists, creating every missing parent on the way
		// ("C:\a\b\c" makes "C:\a", then "C:\a\b", then "C:\a\b\c"). True
		// when the directory is there afterwards.
		static bool CreateDirectory(const VspString& sDirectoryPath);

		// Size of a file in bytes, or 0 when it cannot be read. A ZERO IS NOT
		// "EMPTY": a caller that cares about the difference asks the platform first;
		// a reader that only wants the bytes does not have to.
		static uint64 GetFileByteSize(const VspString& sFilePath);
	};
}
