#include "Core/RuntimePCH.h"

#include <cstdio>
#include <vector>

#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "FileSystem";

	// The chunk a whole-file read pulls at a time. 8 KiB is what the readers this
	// replaces used, and it keeps a large file from needing a buffer as large as
	// itself before the first byte arrives.
	static constexpr size_t k_nReadChunkByteCount = 8192;

	bool FileSystem::ReadFileBytes(const VspString& sFilePath, std::vector<uint8>& outBytes)
	{
		outBytes.clear();

		FILE* pFile = PlatformMisc::OpenFileForReading(sFilePath);
		if (pFile == nullptr)
		{
			// PlatformMisc logged the reason it could name (an empty path). A file
			// that is simply not there is the caller's answer to report, not a
			// separate error here.
			return false;
		}

		uint8 aChunk[k_nReadChunkByteCount];
		size_t nReadByteCount = 0;
		while ((nReadByteCount = fread(aChunk, 1, sizeof(aChunk), pFile)) > 0)
		{
			outBytes.insert(outBytes.end(), aChunk, aChunk + nReadByteCount);
		}

		// A read error is NOT the end of the file. Handing a caller a prefix of a
		// document it asked for whole is how a corrupt container turns into a
		// confusing parse error far from the disk.
		const bool bReadFailed = ferror(pFile) != 0;
		fclose(pFile);

		if (bReadFailed)
		{
			LOG_ERROR(kLogTag, "Reading '{}' failed part-way through; the file is not usable.", sFilePath.GetData());
			outBytes.clear();
			return false;
		}

		return true;
	}

	bool FileSystem::ReadFileText(const VspString& sFilePath, std::string& outText)
	{
		outText.clear();

		std::vector<uint8> aBytes;
		if (!ReadFileBytes(sFilePath, aBytes))
		{
			return false;
		}

		outText.assign(reinterpret_cast<const char*>(aBytes.data()), aBytes.size());
		return true;
	}

	bool FileSystem::WriteFileBytes(const VspString& sFilePath, const void* pBytes, size_t nByteCount)
	{
		if (sFilePath.IsEmpty())
		{
			LOG_ERROR(kLogTag, "WriteFileBytes was given an empty path.");
			return false;
		}
		if (pBytes == nullptr && nByteCount > 0)
		{
			LOG_ERROR(kLogTag, "WriteFileBytes was given {} byte(s) and no buffer.", nByteCount);
			return false;
		}

#if defined(_MSC_VER)
		// fopen_s is MSVC/Annex K only, which is why the spelling is chosen here
		// rather than at every call site.
		FILE* pFile = nullptr;
		if (fopen_s(&pFile, sFilePath.GetData(), "wb") != 0)
		{
			pFile = nullptr;
		}
#else
		FILE* pFile = fopen(sFilePath.GetData(), "wb");
#endif
		if (pFile == nullptr)
		{
			LOG_ERROR(kLogTag, "The file '{}' could not be opened for writing.", sFilePath.GetData());
			return false;
		}

		const bool bWriteFailed = (nByteCount > 0) && (fwrite(pBytes, 1, nByteCount, pFile) != nByteCount);
		fclose(pFile);

		if (bWriteFailed)
		{
			LOG_ERROR(kLogTag, "Writing '{}' failed part-way through; the file is incomplete.", sFilePath.GetData());
			return false;
		}
		return true;
	}

	bool FileSystem::WriteFileText(const VspString& sFilePath, const std::string& sText)
	{
		return WriteFileBytes(sFilePath, sText.data(), sText.size());
	}

	bool FileSystem::DeleteFile(const VspString& sFilePath)
	{
		return PlatformMisc::DeleteFilePath(sFilePath);
	}

	bool FileSystem::CreateDirectory(const VspString& sDirectoryPath)
	{
		if (sDirectoryPath.IsEmpty())
		{
			LOG_ERROR(kLogTag, "CreateDirectory was given an empty path.");
			return false;
		}
		if (PlatformMisc::DoesDirectoryExist(sDirectoryPath))
		{
			return true;
		}

		// The platform makes ONE directory level, so the chain is walked here, once.
		const VspString sParentDirectory = PlatformMisc::GetParentDirectoryPath(sDirectoryPath);
		if (!sParentDirectory.IsEmpty() && !PlatformMisc::DoesDirectoryExist(sParentDirectory))
		{
			if (!CreateDirectory(sParentDirectory))
			{
				return false;
			}
		}

		return PlatformMisc::CreateDirectoryPath(sDirectoryPath);
	}

	uint64 FileSystem::GetFileByteSize(const VspString& sFilePath)
	{
		return PlatformMisc::GetFileByteSize(sFilePath);
	}
}
