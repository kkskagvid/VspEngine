#pragma once

#include <cstdint>

namespace Vsp
{
	// The on-disk UAssets container. The payload immediately follows this header
	// and is engine-readable YAML metadata, rather than a copy of the source file.
	static constexpr char UAssetsMagic[8] = { 'U', 'A', 'S', 'S', 'E', 'T', 'S', 0 };
	static constexpr char UAssetsVersion[8] = { '1', '.', '0', '0', '.', '0', '0', 0 };

	enum class UAssetsFileType : uint32_t
	{
		Unknown = 0,
		Model = 1,
		Image = 2,
		Audio = 3,
		Video = 4,
		Scene = 5,
		Text = 6,
	};

#pragma pack(push, 1)
	struct UAssetsHeader
	{
		char Magic[8];
		char Version[8];
		uint32_t FileType;
		uint32_t HeaderSize;
		uint64_t MetadataSize;
	};
#pragma pack(pop)

	static_assert(sizeof(UAssetsHeader) == 32, "UAssetsHeader layout is part of the file format");
}
