#include "Core/RuntimePCH.h"

#include <cstring>

#include "Resource/Resource.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include <filesystem>
#include <set>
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
		if (sResourceName.EndsWith(".uassets"))
		{
			std::vector<UAsset> assets;
			if (!LoadUAssets(sResourceName, assets) || assets.size() != 1 || assets[0].Type != UAssetsFileType::Text)
				return false;
			const auto& data = assets[0].Data;
			if (!data.empty()) outText = String(reinterpret_cast<const char*>(data.data()), data.size());
			return true;
		}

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

	namespace
	{
		uint32_t Checksum(const uint8* bytes, size_t length)
		{
			static const auto table = [] {
				std::array<uint32_t, 256> values{};
				for (uint32_t i = 0; i < 256; ++i)
				{
					uint32_t c = i;
					for (int bit = 0; bit < 8; ++bit)
						c = (c >> 1) ^ ((c & 1u) ? 0xedb88320u : 0u);
					values[i] = c;
				}
				return values;
			}();
			uint32_t crc = ~0u;
			for (size_t i = 0; i < length; ++i)
				crc = table[(crc ^ bytes[i]) & 255u] ^ (crc >> 8);
			return ~crc;
		}

		bool ReadPackage(const String& name, std::vector<Resource::UAsset>& output, bool includeData)
		{
			std::vector<uint8> bytes;
			UAssetsHeader h{};
			if (!FileSystem::ReadFileBytes(Resource::ResolvePath(name), bytes) || bytes.size() < sizeof(h)) return false;
			std::memcpy(&h, bytes.data(), sizeof(h));
			std::memset(bytes.data() + offsetof(UAssetsHeader, Checksum), 0, sizeof(h.Checksum));
			uint64_t metadata = sizeof(h) + uint64_t(h.AssetCount) * sizeof(UAssetsEntry);
			if (std::memcmp(h.Magic, UAssetsMagic, 8) || h.Version != UAssetsVersion ||
				h.Endianness != 0x01020304 || h.Alignment != 16 || h.Platform || h.Reserved ||
				!h.AssetCount || metadata > h.DependencyOffset || h.DependencyOffset > bytes.size() ||
				bytes.size() - h.DependencyOffset != uint64_t(h.DependencyCount) * sizeof(UAssetsDependency) ||
				h.Checksum != Checksum(bytes.data(), bytes.size())) return false;

			auto aligned = [](uint64_t n) { return (n + 15) & ~uint64_t(15); };
			uint64_t payload = 0, firstPayload = 0;
			uint32_t first = 0;
			std::vector<Resource::UAsset> assets;
			std::set<AssetId> ids;
			for (uint32_t i = 0; i < h.AssetCount; ++i)
			{
				UAssetsEntry e{};
				std::memcpy(&e, bytes.data() + sizeof(h) + i * sizeof(e), sizeof(e));
				if (!i) payload = firstPayload = e.Offset;
				if (e.Id == AssetId{} || !ids.insert(e.Id).second ||
					e.Type < UAssetsFileType::Mesh || e.Type > UAssetsFileType::Reference ||
					(e.Type == UAssetsFileType::Reference && e.Length != e.DescriptorLength) ||
					e.Offset != payload || payload % 16 || payload > h.DependencyOffset ||
					e.Length > h.DependencyOffset - payload || !e.DescriptorLength || e.DescriptorLength > e.Length ||
					e.MetadataOffset != metadata || metadata > firstPayload || !e.MetadataLength ||
					e.MetadataLength > firstPayload - metadata || e.FirstDependency != first ||
					e.DependencyCount > h.DependencyCount - first ||
					e.Checksum != Checksum(bytes.data() + payload, e.Length)) return false;

				Resource::UAsset asset;
				asset.Name = name;
				asset.Id = e.Id;
				asset.Type = e.Type;
				std::string yaml(reinterpret_cast<const char*>(bytes.data() + metadata), e.MetadataLength);
				String error;
				if (!YamlReader::Parse(yaml.c_str(), asset.Metadata, error)) return false;
				if (includeData)
				{
					const auto* begin = bytes.data() + payload;
					asset.Descriptor.assign(reinterpret_cast<const char*>(begin), e.DescriptorLength);
					asset.Data.assign(begin + e.DescriptorLength, begin + e.Length);
				}
				for (uint32_t j = 0; j < e.DependencyCount; ++j)
				{
					UAssetsDependency dep{};
					std::memcpy(&dep, bytes.data() + h.DependencyOffset + first++ * sizeof(dep), sizeof(dep));
					if (dep.Id == AssetId{} || dep.Type < 1 || dep.Type > 2 || dep.LoadOrder < 0) return false;
					asset.Dependencies.push_back(dep);
				}
				metadata += e.MetadataLength;
				payload = aligned(payload + e.Length);
				assets.push_back(std::move(asset));
			}
			if (aligned(metadata) != firstPayload || payload != h.DependencyOffset || first != h.DependencyCount) return false;
			for (auto& asset : assets) output.push_back(std::move(asset));
			return true;
		}
	}

	bool Resource::LoadUAssets(const String& name, std::vector<UAsset>& assets)
	{
		assets.clear();
		return ReadPackage(name, assets, true);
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
			const String relative(entry.path().lexically_relative(root.ToWideText().GetData()).c_str());
			if (!ReadPackage(relative, GetUAssetStorage(), false))
				LOG_WARNING(kLogTag, "Invalid UAssets package {}", relative.GetData());
		}
	}

	const std::vector<Resource::UAsset>& Resource::GetUAssets()
	{
		return GetUAssetStorage();
	}
}
