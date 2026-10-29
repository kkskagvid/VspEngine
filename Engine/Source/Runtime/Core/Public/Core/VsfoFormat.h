#pragma once

#include <cstdint>

// -------------------------------------------------------------------------
// VSFO - the Vsp Shader Object container
// -------------------------------------------------------------------------
// The file a shader source compiles into: one .vsfo per .vsf, holding every
// SPIR-V module the build kept together with the reflection of each of them.
//
// The layout is an INDEX TABLE followed by a DATA SEGMENT, so a reader can walk
// the shader without parsing anything else:
//
//   +----------------+  Vsfo::Header
//   |    Header      |  where the three sections are, how many entries exist
//   +----------------+
//   |  Index table   |  Vsfo::IndexEntry[]  WHICH STAGE a module belongs to, HOW
//   |                |  BIG it is, WHERE it sits and WHAT its reflection
//   |                |  summarises to (inputs, outputs, resources, uniform blocks)
//   +----------------+
//   |  Data segment  |  the SPIR-V modules and, behind each of them, its full
//   |                |  reflection record (Vsfo::ReflectionHeader + arrays)
//   +----------------+
//   |   Metadata     |  UTF-8 JSON: the shader's name, render queue,
//   |                |  properties and keyword groups (see the manifest
//   |                |  HLSLCC writes next to the container)
//   +----------------+
//
// Every offset is relative to the start of the file, except the two inside an
// index entry, which are relative to the start of the data segment. All numbers
// are little-endian 32-bit values, and every section starts on a 4-byte
// boundary, which is also what a SPIR-V module needs to be read into.
//
// This header is the single definition of the format: HLSLCC (which writes it)
// and the engine (which reads it) both compile it, so writer and reader can
// never disagree about a field.
// -------------------------------------------------------------------------
namespace Vsfo
{
	// "VSFO" as a little-endian 32-bit value.
	inline constexpr uint32_t k_nMagic = 0x4F465356u;

	// The version of the container, as a MAJOR.MINOR pair.
	//
	// A MAJOR change MOVES a field: a reader refuses a container whose major it
	// does not know, because it cannot know what the moved fields mean. A MINOR
	// change only ADDS to what the format already carries - a metadata member, a
	// meaning for spare room - so a reader reads a newer minor just as well as its
	// own. That is exactly what version 2.1 is.
	//
	// Version 2:   the reflection record describes the uniform BLOCKS a stage
	//              declares (Vsfo::ConstantBuffer + their members) instead of one
	//              push-constant block, which is what the engine binds for a draw.
	// Version 2.1: the version became a MAJOR.MINOR pair whose minor half lives in
	//              the spare room the 48-byte header always had (see Header), and
	//              the container metadata gained each Pass's lightMode. No field
	//              moved, so the MAJOR stays 2 and a version-2 reader still reads
	//              every field it knows.
	inline constexpr uint32_t k_nVersionMajor = 2;
	inline constexpr uint32_t k_nVersionMinor = 1;

	// The MAJOR version alone, under the name readers used while the version was a
	// single number. It is the field a reader compares; the minor is reported
	// beside it. Kept so an existing reader keeps compiling - and keeps REFUSING a
	// major it does not know.
	inline constexpr uint32_t k_nVersion = k_nVersionMajor;

	// True when a container with this MAJOR and MINOR can be read: the major has to
	// be the one this header describes (a newer minor only adds).
	inline bool IsReadableVersion(uint32_t uFileMajor, uint32_t /*uFileMinor*/)
	{
		return uFileMajor == k_nVersionMajor;
	}

	// Stage a module belongs to. The values are the stage indices of the engine
	// and of SPIR-V's execution models for a graphics pipeline.
	inline constexpr uint32_t k_nStageVertex = 0;
	inline constexpr uint32_t k_nStageFragment = 1;
	inline constexpr uint32_t k_nStageCount = 2;

	// Field sizes of the container. A name that does not fit is refused by the
	// writer rather than silently cut off.
	inline constexpr uint32_t k_nStageNameLength = 16;
	inline constexpr uint32_t k_nEntryPointNameLength = 64;
	inline constexpr uint32_t k_nPassNameLength = 64;
	inline constexpr uint32_t k_nVariantKeyLength = 128;
	inline constexpr uint32_t k_nVariableNameLength = 64;

	// Limits the reflection record of one stage is written with.
	inline constexpr uint32_t k_nMaxVariableCount = 32;
	inline constexpr uint32_t k_nMaxResourceCount = 32;
	inline constexpr uint32_t k_nMaxConstantBufferCount = 8;
	inline constexpr uint32_t k_nMaxConstantBufferMemberCount = 32;

	// Start of the file: where every section is and how many modules exist.
	struct Header
	{
		uint32_t uMagic;                 // k_nMagic
		uint32_t uVersion;               // k_nVersionMajor
		uint32_t uHeaderByteSize;        // sizeof(Header)
		uint32_t uEntryCount;            // IndexEntry count

		uint32_t uIndexTableByteOffset;  // offset of the index table
		uint32_t uIndexTableByteSize;
		uint32_t uDataSegmentByteOffset;
		uint32_t uDataSegmentByteSize;

		uint32_t uMetadataByteOffset;    // UTF-8 JSON, not NUL terminated
		uint32_t uMetadataByteSize;
		uint32_t uTotalByteSize;

		// The MINOR half of the version, and the flags: two 16-bit fields inside the
		// 32-bit word uFlags alone used to occupy.
		//
		// This is the spare room that keeps the layout EXACTLY as version 2 wrote it.
		// uFlags only ever used bit 0, and every field above keeps its offset, so
		// adding the minor did not move a single byte and sizeof(Header) stays 48. A
		// version-2 reader reads the same fields from the same offsets; it only has to
		// read uVersionMinor back to REPORT the version as major.minor.
		uint16_t uVersionMinor;          // k_nVersionMinor
		uint16_t uFlags;                 // k_nFlagDebugInfo, ...
	};

	inline constexpr uint32_t k_nFlagDebugInfo = 1u << 0;

	// One module of the container: which stage it is, how big it is, where it
	// sits and what it reflects. Everything a reader needs to describe a shader
	// is either in this entry or addressed by it.
	struct IndexEntry
	{
		// Which module of the shader this entry describes.
		uint32_t uStageIndex;            // k_nStageVertex / k_nStageFragment
		uint32_t uVariantIndex;          // index of the variant inside the shader
		uint32_t uPassIndex;             // index of the Pass inside the variant

		// Where the module and its reflection record sit, relative to the start
		// of the data segment.
		uint32_t uSpirvByteOffset;
		uint32_t uSpirvByteSize;
		uint32_t uReflectionByteOffset;
		uint32_t uReflectionByteSize;

		// What the reflection of this module summarises to, repeated from the
		// record so that the index table alone answers "what does this stage
		// take in and what does it bind?".
		uint32_t uInputCount;
		uint32_t uOutputCount;
		uint32_t uResourceCount;
		uint32_t uConstantBufferCount;
		uint32_t uConstantBufferMemberCount;
		uint32_t uLargestConstantBufferByteSize;

		// Identification, so a container is readable without its metadata.
		char StageName[k_nStageNameLength];            // "vertex" / "fragment"
		char EntryPointName[k_nEntryPointNameLength];  // the function the stage runs
		char PassName[k_nPassNameLength];              // name of the Pass it came from
		char VariantKey[k_nVariantKeyLength];          // "" for the default variant
	};

	// Start of one stage's reflection record. The arrays follow it in this
	// order, each holding exactly the count from the header:
	//   Variable[InputCount], Variable[OutputCount],
	//   Resource[ResourceCount], ConstantBuffer[ConstantBufferCount],
	//   ConstantBufferMember[ConstantBufferMemberCount]
	//
	// The blocks own the members in declaration order: the first block's members
	// come first, then the second block's, and so on.
	struct ReflectionHeader
	{
		uint32_t uInputCount;
		uint32_t uOutputCount;
		uint32_t uResourceCount;
		uint32_t uConstantBufferCount;
		uint32_t uConstantBufferMemberCount;
		uint32_t uLargestConstantBufferByteSize;
	};

	// One interface variable of a stage (an input or an output).
	struct Variable
	{
		char Name[k_nVariableNameLength];
		uint32_t uLocation;
		uint32_t uClass;             // Hlslcc::ShaderVariableClass / Vsp::ShaderVariableClass
		uint32_t uComponentCount;    // scalars in a vector, columns in a matrix
		uint32_t uByteSize;
		uint32_t uIsBuiltIn;         // 1 for SV_Position and friends
	};

	// One descriptor the stage reads. The engine assigned these numbers (see
	// EngineHost/Graphics/ShaderBindings.h), and it checks them while loading.
	struct Resource
	{
		char Name[k_nVariableNameLength];
		uint32_t uKind;              // Hlslcc::ShaderResourceKind / Vsp::ShaderResourceKind
		uint32_t uDescriptorSet;
		uint32_t uBinding;
		uint32_t uDescriptorCount;   // 0 for an unsized runtime array
		uint32_t uElementByteSize;
	};

	// One uniform block the stage declares: where the engine binds it and how
	// many of the stage's members belong to it.
	struct ConstantBuffer
	{
		char Name[k_nVariableNameLength];
		uint32_t uBinding;
		uint32_t uByteSize;
		uint32_t uMemberCount;
	};

	// One member of a uniform block. The name says "constant buffer": the engine
	// has no push constants, so this is the only block layout a shader has.
	struct ConstantBufferMember
	{
		char Name[k_nVariableNameLength];
		uint32_t uByteOffset;
		uint32_t uByteSize;
	};

	static_assert(sizeof(Header) == 48, "the container header is 48 bytes");
	static_assert(sizeof(IndexEntry) == 324, "an index entry is 324 bytes");
	static_assert(sizeof(ReflectionHeader) == 24, "a reflection header is 24 bytes");
	static_assert(sizeof(Variable) == 84, "a reflection variable is 84 bytes");
	static_assert(sizeof(Resource) == 84, "a reflection resource is 84 bytes");
	static_assert(sizeof(ConstantBuffer) == 76, "a constant buffer is 76 bytes");
	static_assert(sizeof(ConstantBufferMember) == 72, "a constant buffer member is 72 bytes");

	// Aligns a byte offset up to the alignment a section needs (4 bytes: enough
	// for every field of the format and for a SPIR-V module).
	inline constexpr uint32_t k_nSectionAlignment = 4;

	inline uint32_t AlignUp(uint32_t uByteOffset)
	{
		return (uByteOffset + (k_nSectionAlignment - 1u)) & ~(k_nSectionAlignment - 1u);
	}

	// Name of a stage as it appears in StageName.
	inline const char* GetStageName(uint32_t uStageIndex)
	{
		return (uStageIndex == k_nStageFragment) ? "fragment" : "vertex";
	}

	// File name extension of a container.
	inline constexpr const char* k_sFileExtension = ".vsfo";
}
