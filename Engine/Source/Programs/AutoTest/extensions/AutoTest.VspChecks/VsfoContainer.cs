#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Text;
using System.Text.Json;

namespace AutoTest.VspChecks;

/// <summary>The .vsfo container reads, mirroring the removed legacy PowerShell reader (Shared/VsfoFormat.h layout).</summary>
internal static class VsfoContainer
{
    public sealed class Entry
    {
        public int Index;
        public uint StageIndex, VariantIndex, PassIndex, SpirvOffset, SpirvSize, ReflectionOffset, ReflectionSize;
        public uint InputCount, OutputCount, ResourceCount, ConstantBufferCount, ConstantBufferMemberCount, LargestConstantBufferByteSize;
        public string StageName = "", EntryPointName = "", PassName = "", VariantKey = "";
    }

    public sealed class Resource
    {
        public string Name = "";
        public uint Kind, Set, Binding;
    }

    public sealed class Block
    {
        public string Name = "";
        public uint Binding, ByteSize, MemberCount;
    }

    public static uint ReadUInt32(byte[] bytes, int offset) => BitConverter.ToUInt32(bytes, offset);

    public static string ReadName(byte[] bytes, int offset, int byteSize)
    {
        int end = offset;
        while (end < offset + byteSize && bytes[end] != 0) end++;
        return Encoding.UTF8.GetString(bytes, offset, end - offset);
    }

    public static List<Entry> ReadEntries(byte[] bytes)
    {
        uint entryCount = ReadUInt32(bytes, 12);
        uint indexOffset = ReadUInt32(bytes, 16);
        var entries = new List<Entry>();
        for (int entryIndex = 0; entryIndex < entryCount; entryIndex++)
        {
            int entryOffset = (int)indexOffset + entryIndex * 324;
            entries.Add(new Entry
            {
                Index = entryIndex,
                StageIndex = ReadUInt32(bytes, entryOffset + 0),
                VariantIndex = ReadUInt32(bytes, entryOffset + 4),
                PassIndex = ReadUInt32(bytes, entryOffset + 8),
                SpirvOffset = ReadUInt32(bytes, entryOffset + 12),
                SpirvSize = ReadUInt32(bytes, entryOffset + 16),
                ReflectionOffset = ReadUInt32(bytes, entryOffset + 20),
                ReflectionSize = ReadUInt32(bytes, entryOffset + 24),
                InputCount = ReadUInt32(bytes, entryOffset + 28),
                OutputCount = ReadUInt32(bytes, entryOffset + 32),
                ResourceCount = ReadUInt32(bytes, entryOffset + 36),
                ConstantBufferCount = ReadUInt32(bytes, entryOffset + 40),
                ConstantBufferMemberCount = ReadUInt32(bytes, entryOffset + 44),
                LargestConstantBufferByteSize = ReadUInt32(bytes, entryOffset + 48),
                StageName = ReadName(bytes, entryOffset + 52, 16),
                EntryPointName = ReadName(bytes, entryOffset + 68, 64),
                PassName = ReadName(bytes, entryOffset + 132, 64),
                VariantKey = ReadName(bytes, entryOffset + 196, 128),
            });
        }
        return entries;
    }

    public static Resource ReadResource(byte[] bytes, int dataSegmentOffset, Entry entry, int resourceIndex)
    {
        int recordOffset = dataSegmentOffset + (int)entry.ReflectionOffset;
        int resourceOffset = recordOffset + 24 + (int)(entry.InputCount + entry.OutputCount + resourceIndex) * 84;
        return new Resource
        {
            Name = ReadName(bytes, resourceOffset, 64),
            Kind = ReadUInt32(bytes, resourceOffset + 64),
            Set = ReadUInt32(bytes, resourceOffset + 68),
            Binding = ReadUInt32(bytes, resourceOffset + 72),
        };
    }

    public static Block ReadBlock(byte[] bytes, int dataSegmentOffset, Entry entry, int blockIndex)
    {
        int recordOffset = dataSegmentOffset + (int)entry.ReflectionOffset;
        int blockOffset = recordOffset + 24
            + (int)(entry.InputCount + entry.OutputCount) * 84
            + (int)entry.ResourceCount * 84
            + blockIndex * 76;
        return new Block
        {
            Name = ReadName(bytes, blockOffset, 64),
            Binding = ReadUInt32(bytes, blockOffset + 64),
            ByteSize = ReadUInt32(bytes, blockOffset + 68),
            MemberCount = ReadUInt32(bytes, blockOffset + 72),
        };
    }

    public struct Summary
    {
        public uint InputCount, OutputCount, ResourceCount, ConstantBufferCount, ConstantBufferMemberCount, LargestConstantBufferByteSize;
    }

    public static Summary ReadSummary(byte[] bytes, int dataSegmentOffset, Entry entry)
    {
        int recordOffset = dataSegmentOffset + (int)entry.ReflectionOffset;
        return new Summary
        {
            InputCount = ReadUInt32(bytes, recordOffset + 0),
            OutputCount = ReadUInt32(bytes, recordOffset + 4),
            ResourceCount = ReadUInt32(bytes, recordOffset + 8),
            ConstantBufferCount = ReadUInt32(bytes, recordOffset + 12),
            ConstantBufferMemberCount = ReadUInt32(bytes, recordOffset + 16),
            LargestConstantBufferByteSize = ReadUInt32(bytes, recordOffset + 20),
        };
    }

    public static JsonDocument ParseMetadata(byte[] bytes, out int metadataOffset, out int metadataSize)
    {
        metadataOffset = (int)ReadUInt32(bytes, 32);
        metadataSize = (int)ReadUInt32(bytes, 36);
        return JsonDocument.Parse(Encoding.UTF8.GetString(bytes, metadataOffset, metadataSize));
    }
}
