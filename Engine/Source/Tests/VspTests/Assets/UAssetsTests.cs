using System;
using System.IO;
using System.Text;
using System.Text.Json;
using VspEngine;
using VspEngine.Assets;
using VspEditor;

namespace VspTests;

public static class UAssetsTests
{
	public static int Run(out string report)
	{
		var directory = Directory.CreateTempSubdirectory("UAssets");
		string path = Path.Combine(directory.FullName, "test.uassets");
		int checks = 0;
		try
		{
			void Check(bool ok)
			{
				if (!ok) throw new InvalidDataException($"Check {checks + 1} failed.");
				checks++;
			}
			void Reject(Action read)
			{
				try { read(); }
				catch (InvalidDataException) { checks++; return; }
				throw new Exception("Accepted invalid input.");
			}

			var text = new UAsset(Guid.NewGuid(), ResourceType.Text, "type: Text\n",
				JsonSerializer.SerializeToElement(new { encoding = "UTF-8", language = "und",
					textDirection = "auto", lineEnding = "CRLF", richText = "none", style = "", localizationKey = "" }), Encoding.UTF8.GetBytes("Hello \u4e16\u754c\r\n"), []);
			var texture = new UAsset(Guid.NewGuid(), ResourceType.Texture, "type: Texture\n",
				JsonSerializer.SerializeToElement(new { width = 1, height = 1, channelOrder = "RGBA",
					pixelFormat = "RGBA8", bitDepth = 8, mipLevels = 1,
					colorSpace = "sRGB", alphaMode = "straight", premultipliedAlpha = false }), new byte[] { 1, 2, 3, 4 },
				[new(text.AssetId, DependencyType.Optional, 7)]);
			var reference = new UAsset(Guid.NewGuid(), ResourceType.Reference, "type: Script\n",
				JsonSerializer.SerializeToElement(new { format = "Reference", assetType = "Script" }), default,
				[new(text.AssetId, DependencyType.Required, 0)]);
			UAssets.Save(path, reference);
			Check((uint)ResourceType.Reference == 7 && UAssets.Load(path).ReadReference() == new AssetReference(reference.AssetId, "Script"));
			Check(UAssets.Load(path).Dependencies[0] == reference.Dependencies[0]);
			Reject(() => UAssets.Encode(reference with { Data = new byte[1] }));
			Reject(() => text.ReadReference());
			Reject(() => reference.ReadText());
			Reject(() => (reference with { Descriptor = text.Descriptor }).ReadReference());
			var entry = new AssetEntry { AssetGuid = reference.AssetId.ToString() };
			Check(AssetDatabase.Resolve([entry], reference.AssetId) == entry);
			Check(AssetDatabase.Resolve([entry, entry], reference.AssetId) == null);

			UAssets.Save(path, texture, text);
			Check(UAssets.Load(path, text.AssetId).ReadText() == "Hello \u4e16\u754c\r\n");
			var image = UAssets.Load(path, texture.AssetId);
			Check(image.ReadTexture().Rgba.Span.SequenceEqual(texture.Data.Span));
			Check(image.Dependencies[0] == texture.Dependencies[0]);
			Reject(() => UAssets.Load(path));
			Reject(() => UAssets.Encode(text, text));
			Reject(() => image.ReadMesh());
			Reject(() => (image with { Data = new byte[3] }).ReadTexture());
			var bytes = File.ReadAllBytes(path);
			foreach (int offset in new[] { 0, 8, 24, 48, bytes.Length - 32, bytes.Length - 1 })
			{
				bytes[offset] ^= 1;
				File.WriteAllBytes(path, bytes);
				Reject(() => UAssets.ReadAll(path));
				bytes[offset] ^= 1;
			}
			File.WriteAllBytes(path, bytes[..^1]);
			Reject(() => UAssets.ReadAll(path));
			report = $"SUMMARY {checks}/{checks} passed";
			return 0;
		}
		finally { directory.Delete(true); }
	}

	// Called in the initialized engine by the standalone regression manifest.
	public static void CheckScene(MeshData data, string path, string script)
	{
		var owner = GameObject.Create("Imported")!;
		var filter = MeshFilter.Create(owner)!;
		filter.Mesh = data.CreateMesh("Test");
		var renderer = MeshRenderer.Create(owner)!;
		if (Shader.Load("LitCube")?.SupportsMesh != true || !InspectorWindow.ApplyShader(renderer, "LitCube") || !owner.AttachScript(script, false))
			throw new Exception("Could not attach the scene components.");
		owner.ActiveSelf = false;
		if (!SceneSerializer.SaveScene(path, out string error)) throw new Exception(error);
		owner.Destroy();
		UAssets.Load(path).InstantiateScene(true);
		var record = SceneSerializer.CaptureScene().Objects[0];
		var restored = GameObject.FromHandle(record.GameObjectHandle)!;
		if (restored.ActiveSelf || restored.Renderer?.Material?.Shader?.FileName != "LitCube"
			|| restored.Renderer.Mesh?.VertexCount != data.Vertices.Length
			|| !record.Components.Exists(c => c.ScriptTypeName == script && !c.Enabled))
			throw new Exception("Restored scene differs from original.");
		if (!restored.SetAttachedScriptEnabled(0, true)
			|| !SceneSerializer.CaptureHierarchy().Objects[0].Components.Exists(c => c.ScriptTypeName == script && c.Enabled))
			throw new Exception("Restored script component could not be edited.");
		if (!restored.AttachScript("Assembly.PlayerController") || !restored.DetachScript(1) || restored.DetachScript(1)
			|| SceneSerializer.CaptureHierarchy().Objects[0].Components.Exists(c => c.ScriptTypeName == "Assembly.PlayerController"))
			throw new Exception("Script component could not be removed.");
		restored.ActiveSelf = true;
	}
}
