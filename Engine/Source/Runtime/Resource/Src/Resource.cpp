#include "Core/RuntimePCH.h"

#include <cstring>

#include "Resource/Resource.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include <filesystem>
#include <fstream>
#include "Yaml/YamlReader.h"
#include "Yaml/YamlWriter.h"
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
		std::vector<Resource::UAsset>& GetUAssetStorage()
		{
			static std::vector<Resource::UAsset> s_Assets;
			return s_Assets;
		}

	}

	void Resource::SetRoot(const String& sRootDirectory)
	{
		GetRootStorage() = sRootDirectory;
		RefreshUAssets();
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

	bool Resource::LoadUAsset(const String& sResourceName, UAsset& outAsset)
	{
		outAsset = UAsset();
		std::vector<uint8> bytes;
		if (!FileSystem::ReadFileBytes(ResolvePath(sResourceName), bytes) || bytes.size() < sizeof(UAssetsHeader)) return false;
		UAssetsHeader header{};
		std::memcpy(&header, bytes.data(), sizeof(header));
		if (std::memcmp(header.Magic, UAssetsMagic, sizeof(header.Magic)) != 0 ||
			std::memcmp(header.Version, UAssetsVersion, sizeof(header.Version)) != 0 ||
			header.HeaderSize != sizeof(UAssetsHeader) ||
			header.MetadataSize > bytes.size() - sizeof(UAssetsHeader)) return false;
		std::string metadata(reinterpret_cast<const char*>(bytes.data() + sizeof(UAssetsHeader)),
			static_cast<size_t>(header.MetadataSize));
		String error;
		if (!YamlReader::Parse(metadata.c_str(), outAsset.Metadata, error)) return false;
		outAsset.Name = sResourceName;
		outAsset.Type = static_cast<UAssetsFileType>(header.FileType);
		return true;
	}

	bool Resource::SaveUAsset(const String& sResourceName, UAssetsFileType Type, const YamlValue& Metadata)
	{
		const String path = ResolvePath(sResourceName);
		const String temporary = path + String(".tmp");
		String yaml;
		YamlWriter::Write(Metadata, yaml);
		UAssetsHeader header{};
		std::memcpy(header.Magic, UAssetsMagic, sizeof(header.Magic));
		std::memcpy(header.Version, UAssetsVersion, sizeof(header.Version));
		header.FileType = static_cast<uint32_t>(Type);
		header.HeaderSize = sizeof(UAssetsHeader);
		header.MetadataSize = yaml.GetByteLength();
		std::ofstream stream(temporary.ToWideText().GetData(), std::ios::binary | std::ios::trunc);
		if (!stream) return false;
		stream.write(reinterpret_cast<const char*>(&header), sizeof(header));
		stream.write(yaml.GetData(), static_cast<std::streamsize>(yaml.GetByteLength()));
		stream.close();
		if (!stream) return false;
		std::error_code error;
		std::filesystem::rename(temporary.ToWideText().GetData(), path.ToWideText().GetData(), error);
		if (error)
		{
			std::filesystem::remove(path.ToWideText().GetData(), error);
			error.clear();
			std::filesystem::rename(temporary.ToWideText().GetData(), path.ToWideText().GetData(), error);
		}
		return !error;
	}

	void Resource::RefreshUAssets()
	{
		GetUAssetStorage().clear();
		const String& root = GetRootStorage();
		if (root.IsEmpty()) return;
		std::error_code error;
		for (const auto& entry : std::filesystem::recursive_directory_iterator(root.ToWideText().GetData(), error))
		{
			if (error || !entry.is_regular_file()) continue;
			if (entry.path().extension() != L".uassets") continue;
			UAsset asset;
			const String relative(entry.path().lexically_relative(root.ToWideText().GetData()).c_str());
			if (LoadUAsset(relative, asset)) GetUAssetStorage().push_back(std::move(asset));
		}
	}

	const std::vector<Resource::UAsset>& Resource::GetUAssets()
	{
		return GetUAssetStorage();
	}
}
