#include "Core/RuntimePCH.h"

#include <cstring>

#include "Resource/Resource.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include <filesystem>
#include "Core/Yaml/YamlReader.h"
#include "Core/Yaml/YamlWriter.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Resource";


	namespace
	{
		// The root a relative name resolves against. A function-local static, so a
		// call made from another translation unit's static initializer cannot see it
		// before it exists.
		String& GetRootStorage()
		{
			static String s_Root;
			return s_Root;
		}

	}

	void Resource::SetRoot(const String& sRootDirectory)
	{
		GetRootStorage() = sRootDirectory;
	}

	const String& Resource::GetRoot()
	{
		return GetRootStorage();
	}

	String Resource::ResolvePath(const String& sResourceName)
	{
		const String& sRoot = GetRootStorage();

		// A name that is already ABSOLUTE, or a root nobody set, is used as given:
		// turning "C:\assets\x.yaml" into "<root>\C:\assets\x.yaml" is never what
		// a caller meant.
		const bool bIsAbsolute = !sResourceName.IsEmpty() &&
			(sResourceName.GetData()[0] == '\\' || sResourceName.GetData()[0] == '/' ||
				(sResourceName.GetByteLength() > 1 && sResourceName.GetData()[1] == ':'));

		if (sRoot.IsEmpty() || bIsAbsolute)
		{
			return sResourceName;
		}

		return String((std::filesystem::path(sRoot.ToWideText().GetData()) / sResourceName.ToWideText().GetData()).lexically_normal().c_str());
	}

	bool Resource::Exists(const String& sResourceName)
	{
		return PlatformMisc::DoesFileExist(ResolvePath(sResourceName));
	}

	uint64 Resource::GetByteSize(const String& sResourceName)
	{
		return FileSystem::GetFileByteSize(ResolvePath(sResourceName));
	}

	bool Resource::Delete(const String& sResourceName)
	{
		return FileSystem::DeleteFile(ResolvePath(sResourceName));
	}

	bool Resource::CreateDirectory(const String& sResourceName)
	{
		return FileSystem::CreateDirectory(ResolvePath(sResourceName));
	}

	bool Resource::LoadText(const String& sResourceName, String& outText)
	{
		outText.Clear();

		std::string sText;
		if (!FileSystem::ReadFileText(ResolvePath(sResourceName), sText))
		{
			return false;
		}

		outText = String(sText.c_str());
		return true;
	}

	bool Resource::SaveText(const String& sResourceName, const String& sText)
	{
		const std::string sUtf8(sText.GetData(), sText.GetByteLength());
		return FileSystem::WriteFileText(ResolvePath(sResourceName), sUtf8);
	}

	bool Resource::LoadBytes(const String& sResourceName, std::vector<uint8>& outBytes)
	{
		return FileSystem::ReadFileBytes(ResolvePath(sResourceName), outBytes);
	}

	bool Resource::SaveBytes(const String& sResourceName, const void* pBytes, size_t nByteCount)
	{
		return FileSystem::WriteFileBytes(ResolvePath(sResourceName), pBytes, nByteCount);
	}

	bool Resource::LoadYaml(const String& sResourceName, YamlValue& outValue)
	{
		outValue = YamlValue();

		const String sPath = ResolvePath(sResourceName);
		String sErrorText;
		if (!YamlReader::ParseFile(sPath, outValue, sErrorText))
		{
			LOG_ERROR(kLogTag, "The document '{}' could not be parsed: {}", sPath.GetData(), sErrorText.GetData());
			outValue = YamlValue();
			return false;
		}
		return true;
	}

	bool Resource::SaveYaml(const String& sResourceName, const YamlValue& Value)
	{
		return YamlWriter::WriteFile(ResolvePath(sResourceName), Value);
	}

	bool Resource::CreateYamlDocument(const String& sResourceName)
	{
		const String sPath = ResolvePath(sResourceName);
		if (PlatformMisc::DoesFileExist(sPath))
		{
			// "Create" means "make it exist". A document that is already there is not
			// an error, but nothing is written either - overwriting it because
			// someone asked to create it would throw away their work.
			return false;
		}

		YamlValue emptyDocument;
		emptyDocument.SetObject();
		return YamlWriter::WriteFile(sPath, emptyDocument);
	}
}
