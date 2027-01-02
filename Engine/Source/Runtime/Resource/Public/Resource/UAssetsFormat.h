#pragma once

#include <array>
#include <cstdint>

namespace Vsp
{
	inline constexpr char UAssetsMagic[8] = "UASSETS";
	inline constexpr uint32_t UAssetsVersion = 2;
	using AssetId = std::array<uint8_t, 16>;

	enum class UAssetsFileType : uint32_t { Unknown = 0, Mesh, Texture, Audio, Video, Scene, Text, Reference = 7 };

#pragma pack(push, 1)
	struct UAssetsHeader
	{
		char Magic[8];
		uint32_t Version, Endianness, Alignment, Platform, AssetCount, Checksum;
		uint64_t DependencyOffset;
		uint32_t DependencyCount, Reserved;
	};

	struct UAssetsEntry
	{
		AssetId Id;
		UAssetsFileType Type;
		uint32_t Checksum;
		uint64_t Offset, Length, MetadataOffset;
		uint32_t MetadataLength, DescriptorLength, FirstDependency, DependencyCount;
	};

	struct UAssetsDependency
	{
		AssetId Id;
		uint32_t Type;
		int32_t LoadOrder;
	};
#pragma pack(pop)

	static_assert(sizeof(UAssetsHeader) == 48);
	static_assert(sizeof(UAssetsEntry) == 64);
	static_assert(sizeof(UAssetsDependency) == 24);
}
