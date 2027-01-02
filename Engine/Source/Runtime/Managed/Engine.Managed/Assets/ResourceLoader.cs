using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using VspEngine.Rendering;

namespace VspEngine.Assets;

public readonly record struct AssetReference(Guid AssetId, string AssetType);
public sealed record TexturePixels(int Width, int Height, ReadOnlyMemory<byte> Rgba);
public sealed record AudioSamples(int SampleRate, int Channels, string ChannelLayout, double Timestamp, ReadOnlyMemory<byte> Pcm);
public sealed record VideoFrame(int FrameIndex, int Offset, int Length, double Pts, double Dts, double Duration);
public sealed record VideoFrames(int Width, int Height, double Fps, double Duration, VideoFrame[] Frames, ReadOnlyMemory<byte> Pixels)
{
	public ReadOnlyMemory<byte> Frame(int index) => Pixels.Slice(Frames[index].Offset, Frames[index].Length);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct MeshVertex(Vector3 Position, Vector3 Normal, Vector4 Tangent, Vector2 Uv, Vector4 Color);

public sealed record MeshData(MeshVertex[] Vertices, uint[] Indices)
{
	public Mesh CreateMesh(string name)
	{
		var mesh = Mesh.Create(name) ?? throw new InvalidOperationException("Mesh allocation failed.");
		try
		{
			foreach (var v in Vertices)
				if (mesh.AddVertex(v.Position, v.Normal, v.Uv) < 0) throw new InvalidOperationException("Vertex rejected.");
			for (int i = 0; i < Indices.Length; i += 3)
				if (!mesh.AddTriangle((int)Indices[i], (int)Indices[i + 1], (int)Indices[i + 2]))
					throw new InvalidOperationException("Triangle rejected.");
			return mesh;
		}
		catch
		{
			mesh.Destroy();
			throw;
		}
	}

	public MeshGpuBuffers CreateGpuBuffers() => new(Vertices, Indices);
}

public sealed class MeshGpuBuffers : IDisposable
{
	public VertexBuffer Vertices { get; }
	public IndexBuffer Indices { get; }
	public int IndexCount { get; }
	public int VertexCount { get; }
	public const int VertexStride = 64;

	internal MeshGpuBuffers(MeshVertex[] vertices, uint[] indices)
	{
		VertexCount = vertices.Length;
		IndexCount = indices.Length;
		Vertices = new VertexBuffer(checked((uint)vertices.Length * VertexStride));
		try
		{
			Indices = new IndexBuffer((uint)indices.Length);
			if (!Vertices.Update<MeshVertex>(vertices) || !Indices.Update(indices))
				throw new InvalidOperationException("Mesh GPU upload failed.");
		}
		catch
		{
			Vertices.Dispose();
			Indices?.Dispose();
			throw;
		}
	}

	public void Dispose()
	{
		Indices.Dispose();
		Vertices.Dispose();
	}
}

public static class ResourceLoader
{
	private static JsonElement Require(this UAsset asset, ResourceType type)
	{
		if (asset.Type != type) throw new InvalidDataException($"Expected {type}, found {asset.Type}.");
		return asset.Descriptor;
	}

	private static JsonElement Field(this JsonElement d, string key, JsonValueKind kind)
	{
		if (d.TryGetProperty(key, out var value) && value.ValueKind == kind) return value;
		throw new InvalidDataException($"Invalid {key}.");
	}

	private static string Label(this JsonElement d, string key) => d.Field(key, JsonValueKind.String).GetString()!;

	private static int Size(this JsonElement d, string key)
	{
		if (!d.Field(key, JsonValueKind.Number).TryGetInt32(out int n) || n <= 0)
			throw new InvalidDataException($"Invalid {key}.");
		return n;
	}

	public static AssetReference ReadReference(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Reference);
		string type = d.Label("assetType");
		UAssets.Require(asset.Data.IsEmpty && d.Label("format") == "Reference" && !string.IsNullOrWhiteSpace(type));
		return new(asset.AssetId, type);
	}

	public static string ReadText(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Text);
		UAssets.Require(d.Label("encoding") == "UTF-8");
		foreach (var key in new[] { "language", "textDirection", "lineEnding", "richText", "style", "localizationKey" })
			d.Label(key);
		return UAssets.Utf8.GetString(asset.Data.Span);
	}

	public static TexturePixels ReadTexture(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Texture);
		int width = d.Size("width"), height = d.Size("height");
		UAssets.Require(d.Label("pixelFormat") == "RGBA8" && d.Size("bitDepth") == 8
			&& d.Label("channelOrder") == "RGBA" && d.Size("mipLevels") == 1
			&& d.Label("colorSpace") is "sRGB" or "linear" && d.Label("alphaMode") == "straight"
			&& d.TryGetProperty("premultipliedAlpha", out var premultiplied) && premultiplied.ValueKind == JsonValueKind.False
			&& (long)width * height * 4 == asset.Data.Length);
		return new(width, height, asset.Data);
	}

	public static Texture2D CreateTexture(this UAsset asset)
	{
		var pixels = asset.ReadTexture();
		var texture = new Texture2D((uint)pixels.Width, (uint)pixels.Height, pixels.Rgba.ToArray());
		if (!texture.IsValid) throw new InvalidOperationException("Texture GPU upload failed.");
		return texture;
	}

	public static AudioSamples ReadAudio(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Audio);
		int channels = d.Size("channels");
		UAssets.Require(d.Size("bitDepth") == 16 && d.GetProperty("interleaved").GetBoolean()
			&& d.Label("sampleFormat") == "s16le"
			&& (long)d.Size("sampleFrameCount") * channels * 2 == asset.Data.Length);
		return new(d.Size("sampleRate"), channels, d.Label("channelLayout"),
			d.GetProperty("timestamp").GetDouble(), asset.Data);
	}

	public static VideoFrames ReadVideo(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Video);
		int width = d.Size("width"), height = d.Size("height"), count = d.Size("frameCount");
		double fps = d.GetProperty("fps").GetDouble(), duration = d.GetProperty("duration").GetDouble();
		long size = (long)width * height * 4;
		UAssets.Require(d.Label("pixelFormat") == "RGBA8" && fps > 0 && duration > 0
			&& size > 0 && size <= int.MaxValue && count * size == asset.Data.Length);
		var frames = d.GetProperty("frames").Deserialize<VideoFrame[]>(UAssets.Json);
		if (frames == null || frames.Length != count) throw new InvalidDataException("Invalid video frame table.");
		for (int i = 0; i < count; i++)
			UAssets.Require(frames[i] is { } f && f.FrameIndex == i && f.Offset == i * size && f.Length == size && f.Duration > 0);
		return new(width, height, fps, duration, frames, asset.Data);
	}

	public static MeshData ReadMesh(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Mesh);
		int offset = d.Size("indexOffset"), count = d.Size("vertexCount"), indices = d.Size("indexCount");
		UAssets.Require(BitConverter.IsLittleEndian && d.Size("vertexStride") == MeshGpuBuffers.VertexStride
			&& d.Label("indexFormat") == "uint32" && indices % 3 == 0
			&& (long)count * MeshGpuBuffers.VertexStride == offset && offset + (long)indices * 4 == asset.Data.Length);
		var attributes = d.Field("attributes", JsonValueKind.Object);
		UAssets.Require(attributes.GetProperty("position").GetInt32() == 0 && attributes.Size("normal") == 12
			&& attributes.Size("tangent") == 24 && attributes.Size("uv0") == 40 && attributes.Size("color") == 48);
		int covered = 0;
		int slots = d.Field("materialSlots", JsonValueKind.Array).GetArrayLength();
		foreach (var part in d.Field("submeshes", JsonValueKind.Array).EnumerateArray())
		{
			int length = part.Size("indexCount");
			UAssets.Require(part.GetProperty("firstIndex").GetInt32() == covered && length <= indices - covered
				&& length % 3 == 0 && (uint)part.GetProperty("materialSlot").GetInt32() < slots);
			covered += length;
		}
		int weights = d.Field("skinWeights", JsonValueKind.Array).GetArrayLength();
		UAssets.Require(covered == indices && weights == d.Field("jointIndices", JsonValueKind.Array).GetArrayLength()
			&& weights == d.Field("skinVertices", JsonValueKind.Array).GetArrayLength());
		var vertices = MemoryMarshal.Cast<byte, MeshVertex>(asset.Data.Span[..offset]);
		var triangles = MemoryMarshal.Cast<byte, uint>(asset.Data.Span[offset..]);
		foreach (uint index in triangles) UAssets.Require(index < count);
		foreach (float value in MemoryMarshal.Cast<byte, float>(asset.Data.Span[..offset])) UAssets.Require(float.IsFinite(value));
		return new(vertices.ToArray(), triangles.ToArray());
	}

	public static SceneRecord ReadScene(this UAsset asset)
	{
		var d = asset.Require(ResourceType.Scene);
		UAssets.Require(d.Label("format") == "Scene" && d.Label("encoding") == "UTF-8");
		if (!SceneSerializer.TryParseScene(UAssets.Utf8.GetString(asset.Data.Span), out var record, out string error))
			throw new InvalidDataException(error);
		return record;
	}

	public static void InstantiateScene(this UAsset asset, bool replaceExisting = false)
	{
		if (!SceneSerializer.RestoreScene(asset.ReadScene(), replaceExisting, out string error))
			throw new InvalidOperationException("Scene instantiation failed. " + error);
	}
}
