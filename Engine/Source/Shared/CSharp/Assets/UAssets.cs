using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace VspEngine.Assets;

public enum ResourceType : uint { Mesh = 1, Texture, Audio, Video, Scene, Text, Reference = 7 }
public enum DependencyType : uint { Required = 1, Optional }
public readonly record struct AssetDependency(Guid AssetId, DependencyType Type, int LoadOrder);

// Metadata describes the import. The descriptor and raw bytes together form the logical payload.
public sealed record UAsset(Guid AssetId, ResourceType Type, string Metadata, JsonElement Descriptor,
	ReadOnlyMemory<byte> Data, AssetDependency[] Dependencies)
{
	internal static object ReferenceDescriptor(string assetType) => new { format = "Reference", assetType };
	internal static object SceneDescriptor => new { format = "Scene", encoding = "UTF-8" };

	internal static object TextDescriptor(string text, IReadOnlyDictionary<string, string> settings) => new
	{
		encoding = "UTF-8", language = settings.GetValueOrDefault("language", "und"),
		textDirection = settings.GetValueOrDefault("textDirection", "auto"),
		lineEnding = text.Contains("\r\n") ? "CRLF" : text.Contains('\n') ? "LF" : text.Contains('\r') ? "CR" : "None",
		richText = settings.GetValueOrDefault("richText", "none"),
		style = settings.GetValueOrDefault("style", ""),
		localizationKey = settings.GetValueOrDefault("localizationKey", "")
	};

	internal static UAsset Create(Guid id, ResourceType type, string metadata, object descriptor,
		byte[] data, IEnumerable<string> references) =>
		new(id, type, metadata, JsonSerializer.SerializeToElement(descriptor, UAssets.Json), data,
			references.Select((s, i) => new AssetDependency(Guid.Parse(s), DependencyType.Required, i)).ToArray());
}

public static class UAssets
{
	internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
	internal static readonly UTF8Encoding Utf8 = new(false, true);
	private const int HeaderSize = 48, EntrySize = 64, DependencySize = 24, Alignment = 16;
	private const uint Version = 2, LittleEndian = 0x01020304, Portable = 0;
	private static ReadOnlySpan<byte> Magic => "UASSETS\0"u8;
	private static readonly uint[] CrcTable = BuildTable();

	private static uint[] BuildTable()
	{
		var table = new uint[256];
		for (uint i = 0; i < table.Length; i++)
		{
			uint c = i;
			for (int j = 0; j < 8; j++) c = (c >> 1) ^ ((c & 1) == 0 ? 0 : 0xedb88320u);
			table[i] = c;
		}
		return table;
	}

	private static uint Checksum(ReadOnlySpan<byte> bytes)
	{
		uint crc = uint.MaxValue;
		foreach (byte value in bytes) crc = CrcTable[(byte)(crc ^ value)] ^ (crc >> 8);
		return ~crc;
	}

	private static long Align(long offset) => (offset + Alignment - 1) & -Alignment;

	public static byte[] Encode(params UAsset[] assets)
	{
		Require(assets.Length > 0);
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream);
		writer.Write(Magic);
		writer.Write(Version);
		writer.Write(LittleEndian);
		writer.Write(Alignment);
		writer.Write(Portable);
		writer.Write(assets.Length);
		writer.Write(0); // CRC of the entire file with this field zeroed.
		long cursor = checked(HeaderSize + assets.Length * EntrySize);
		var ids = new HashSet<Guid>();
		for (int i = 0; i < assets.Length; i++)
		{
			var asset = assets[i];
			Require(asset.AssetId != Guid.Empty && ids.Add(asset.AssetId) && Enum.IsDefined(asset.Type));
			byte[] metadata = Utf8.GetBytes(asset.Metadata);
			Require(asset.Type != ResourceType.Reference || asset.Data.IsEmpty);
			Require(metadata.Length > 0 && asset.Descriptor.ValueKind == JsonValueKind.Object);
			stream.Position = cursor;
			writer.Write(metadata);
			stream.Position = HeaderSize + i * EntrySize + 40;
			writer.Write(cursor);
			writer.Write(metadata.Length);
			cursor += metadata.Length;
		}

		int dependencyCount = 0;
		for (int i = 0; i < assets.Length; i++)
		{
			var asset = assets[i];
			long start = Align(cursor);
			stream.Position = start;
			byte[] descriptor = Utf8.GetBytes(asset.Descriptor.GetRawText());
			writer.Write(descriptor);
			writer.Write(asset.Data.Span);
			cursor = stream.Position;
			stream.Position = HeaderSize + i * EntrySize;
			writer.Write(asset.AssetId.ToByteArray());
			writer.Write((uint)asset.Type);
			writer.Write(Checksum(stream.GetBuffer().AsSpan((int)start, (int)(cursor - start))));
			writer.Write(start);
			writer.Write(cursor - start);
			stream.Position += 12;
			writer.Write(descriptor.Length);
			writer.Write(dependencyCount);
			writer.Write(asset.Dependencies.Length);
			dependencyCount = checked(dependencyCount + asset.Dependencies.Length);
		}

		stream.Position = 32;
		writer.Write(Align(cursor));
		writer.Write(dependencyCount);
		stream.SetLength(Align(cursor));
		stream.Position = stream.Length;
		foreach (var asset in assets)
		foreach (var dependency in asset.Dependencies)
		{
			Validate(dependency);
			writer.Write(dependency.AssetId.ToByteArray());
			writer.Write((uint)dependency.Type);
			writer.Write(dependency.LoadOrder);
		}
		byte[] bytes = stream.ToArray();
		BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), Checksum(bytes));
		return bytes;
	}

	public static void Save(string path, params UAsset[] assets) => WriteAtomic(path, Encode(assets));

	internal static void WriteAtomic(string path, byte[] bytes, bool overwrite = true)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			File.WriteAllBytes(temp, bytes);
			File.Move(temp, path, overwrite);
		}
		finally { File.Delete(temp); }
	}

	// Directory scans can skip orphaned sidecars without decoding large payloads.
	// This is only a candidate check. Load still validates the complete package.
	internal static bool IsScenePackage(string path)
	{
		try
		{
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			Span<byte> header = stackalloc byte[HeaderSize + 20];
			return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
				header[..8].SequenceEqual(Magic) && BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) == Version &&
				BinaryPrimitives.ReadInt32LittleEndian(header[24..]) == 1 &&
				BinaryPrimitives.ReadUInt32LittleEndian(header[(HeaderSize + 16)..]) == (uint)ResourceType.Scene;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
	}

	public static UAsset Load(string path, Guid? id = null)
	{
		var assets = ReadAll(path);
		if (id == null && assets.Length == 1) return assets[0];
		return Array.Find(assets, a => a.AssetId == id)
			?? throw new InvalidDataException("Select an existing asset ID in this package.");
	}

	public static UAsset[] ReadAll(string path)
	{
		byte[] bytes = File.ReadAllBytes(path);
		using var stream = new MemoryStream(bytes, false);
		using var reader = new BinaryReader(stream);
		Require(bytes.Length >= HeaderSize && reader.ReadBytes(8).AsSpan().SequenceEqual(Magic)
			&& reader.ReadUInt32() == Version && reader.ReadUInt32() == LittleEndian
			&& reader.ReadInt32() == Alignment && reader.ReadUInt32() == Portable);
		int count = reader.ReadInt32();
		uint checksum = reader.ReadUInt32();
		bytes.AsSpan(28, 4).Clear();
		Require(checksum == Checksum(bytes));
		long dependencies = reader.ReadInt64();
		int total = reader.ReadInt32();
		long metadata = HeaderSize + (long)count * EntrySize;
		Require(count > 0 && total >= 0 && dependencies == bytes.Length - (long)total * DependencySize
			&& metadata <= dependencies && reader.ReadInt32() == 0);

		var assets = new UAsset[count];
		var ids = new HashSet<Guid>();
		int first = 0;
		long payload = 0, firstPayload = 0;
		for (int i = 0; i < count; i++)
		{
			stream.Position = HeaderSize + i * EntrySize;
			Guid id = new(reader.ReadBytes(16));
			ResourceType type = (ResourceType)reader.ReadUInt32();
			uint crc = reader.ReadUInt32();
			long start = reader.ReadInt64(), length = reader.ReadInt64(), metaStart = reader.ReadInt64();
			int metaSize = reader.ReadInt32(), descriptorSize = reader.ReadInt32();
			int index = reader.ReadInt32(), n = reader.ReadInt32();
			if (i == 0) firstPayload = payload = start;
			Require(id != Guid.Empty && ids.Add(id) && Enum.IsDefined(type)
				&& (type != ResourceType.Reference || length == descriptorSize)
				&& start == payload && start >= metadata && start % Alignment == 0
				&& descriptorSize > 0 && length >= descriptorSize && length <= dependencies - start
				&& metaStart == metadata && metaSize > 0 && metaSize <= firstPayload - metadata
				&& index == first && n >= 0 && n <= total - first);
			Require(crc == Checksum(bytes.AsSpan((int)start, (int)length)));
			var descriptor = JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan((int)start, descriptorSize));
			Require(descriptor.ValueKind == JsonValueKind.Object);
			var refs = new AssetDependency[n];
			stream.Position = dependencies + (long)first * DependencySize;
			for (int j = 0; j < n; j++)
			{
				refs[j] = new(new Guid(reader.ReadBytes(16)), (DependencyType)reader.ReadUInt32(), reader.ReadInt32());
				Validate(refs[j]);
			}
			assets[i] = new(id, type, Utf8.GetString(bytes, (int)metadata, metaSize), descriptor,
				bytes.AsMemory((int)start + descriptorSize, (int)length - descriptorSize), refs);
			metadata += metaSize;
			payload = Align(start + length);
			first += n;
		}
		Require(Align(metadata) == firstPayload && payload == dependencies && first == total);
		return assets;
	}

	private static void Validate(AssetDependency d) =>
		Require(d.AssetId != Guid.Empty && Enum.IsDefined(d.Type) && d.LoadOrder >= 0);

	internal static void Require(bool valid)
	{
		if (!valid) throw new InvalidDataException("Invalid UAssets structure, version or checksum.");
	}
}
