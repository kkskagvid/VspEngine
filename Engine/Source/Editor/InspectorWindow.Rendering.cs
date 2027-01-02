using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor;

public sealed partial class InspectorWindow
{
	private static readonly string[] Resolutions = ["Off", "128", "256", "512", "1024", "2048", "4096"];
	private string[] materialShaders = [], meshMaterials = [], skyMaterials = [], pipelineScripts = [];
	private AssetEntry? inspectedAsset;
	private MaterialAsset? editedMaterial;
	private ShaderPropertyInfo[] properties = [];
	private RenderPipelineAsset? pipeline;
	private string assetError = "";

	private void RefreshRenderingAssets(IReadOnlyList<AssetEntry> assets, string directory)
	{
		List<string> surfaces = [], skies = [];
		if (Directory.Exists(directory))
		{
			foreach (string path in Directory.EnumerateFiles(directory, "*.vsfo").Order())
			{
				string name = Path.GetFileNameWithoutExtension(path);
				var shader = Shader.Load(name);
				if (shader?.SupportsMesh == true) surfaces.Add(name);
				else if (shader?.SupportsSkybox == true) skies.Add(name);
			}
		}
		shaderNames = surfaces.Prepend("Default").ToArray();
		materialShaders = surfaces.Concat(skies).ToArray();
		List<string> meshes = ["None"], backgrounds = ["None", MaterialAsset.DefaultSkybox];
		foreach (var entry in assets.Where(ProjectAssets.IsMaterial))
		{
			try
			{
				string name = MaterialAsset.Load(entry.FilePath).ShaderName;
				if (skies.Contains(name)) backgrounds.Add(entry.RelativePath);
				else if (surfaces.Contains(name)) meshes.Add(entry.RelativePath);
			}
			catch (Exception error) { Debug.LogWarning($"Cannot list '{entry.RelativePath}'. {error.Message}"); }
		}
		meshMaterials = meshes.ToArray();
		skyMaterials = backgrounds.ToArray();
		pipelineScripts = PipelineFiles.Scripts.ToArray();
		if (inspectedAsset != null)
			Inspect(assets.FirstOrDefault(entry => entry.FilePath == inspectedAsset.FilePath && entry.AssetGuid == inspectedAsset.AssetGuid));
	}

	internal void Inspect(AssetEntry? entry)
	{
		if (entry == null && inspectedAsset == null) return;
		if (inspectedAsset?.FilePath != entry?.FilePath)
		{
			m_uScrollTarget = 0;
			m_fScroll = m_fContentHeight = 0;
			collapsedComponents.Clear();
		}
		inspectedAsset = entry;
		editedMaterial = null;
		pipeline = null;
		assetError = "";
		if (entry == null) return;
		try
		{
			if (ProjectAssets.IsPipeline(entry)) pipeline = RenderPipelineAsset.Parse(File.ReadAllText(entry.FilePath));
			else
			{
				editedMaterial = MaterialAsset.Load(entry.FilePath);
				properties = [];
				var shader = editedMaterial.ResolveShader();
				var fields = new List<ShaderPropertyInfo>();
				for (int i = 0; i < shader.PropertyCount; i++)
					if (shader.GetProperty(i) is { Type: not ShaderPropertyType.Texture } field) fields.Add(field);
				properties = fields.ToArray();
			}
		}
		catch (Exception error) { ReportAssetError(error); }
	}

	private void ReportAssetError(Exception error)
	{
		assetError = error.Message;
		Debug.LogWarning($"Inspector '{inspectedAsset?.RelativePath}'. {error.Message}");
	}

	private void DrawRenderingAsset(UiRect content)
	{
		var entry = inspectedAsset!;
		try
		{
			DrawReadOnlyRow(content, "Asset", entry.FileName);
			if (editedMaterial != null && DrawMaterial(content, ref editedMaterial))
			{
				ProjectAssets.SaveMaterial(entry.FilePath, editedMaterial);
				Inspect(entry);
			}
			if (pipeline != null) DrawPipeline(content, entry, pipeline);
		}
		catch (Exception error)
		{
			Inspect(entry);
			ReportAssetError(error);
		}
		if (assetError.Length > 0)
			Ui.LabelControl(IMGUIUtility.InvalidId, TakeRow(content, EditorColors.RowHeight),
				IMGUIUtility.Ellipsize(Font, assetError, content.Width), Font, EditorColors.AccentStop);
	}

	private bool Dropdown(UiRect content, string label, int id, string[] options, string current, out string value)
	{
		UiRect row = TakeRow(content, EditorColors.RowHeight);
		DrawFieldLabel(row, label);
		FieldCount++;
		int index = Array.IndexOf(options, current);
		bool changed = Ui.DropdownControl(id, FieldBounds(row), options, ref index, Font, current, options.Length > 0);
		value = changed ? options[index] : current;
		return changed;
	}

	private bool ColorRow(UiRect content, string label, int id, ref Color color)
	{
		UiRect row = TakeRow(content, EditorColors.RowHeight);
		DrawFieldLabel(row, label);
		FieldCount++;
		return Ui.ColorFieldControl(id, FieldBounds(row), ref color, Font);
	}

	private bool DrawMaterial(UiRect content, ref MaterialAsset asset)
	{
		if (!DrawSectionHeader(content, "Material", EditorIcon.Material)) return false;
		if (Dropdown(content, "Shader", 21000, materialShaders, asset.ShaderName, out string name))
		{
			asset = new MaterialAsset(name);
			return true;
		}
		bool changed = false;
		int id = 21010;
		foreach (var field in properties)
		{
			id += 5;
			string key = field.Name;
			string label = IMGUIUtility.Ellipsize(Font, field.DisplayName.Length == 0 ? key.TrimStart('_') : field.DisplayName,
				EditorColors.FieldNameWidth - 8);
			if (field.Type == ShaderPropertyType.Float)
			{
				float number = asset.Floats.GetValueOrDefault(key, field.DefaultValues[0]);
				if (!DrawFloatRow(content, label, id, ref number, float.MinValue, float.MaxValue)) continue;
				asset.Floats[key] = number;
			}
			else
			{
				var v = asset.Vectors.GetValueOrDefault(key, new Vector4(field.DefaultValues));
				if (field.Type == ShaderPropertyType.Color)
				{
					var color = new Color(v.X, v.Y, v.Z, v.W);
					if (!ColorRow(content, label, id, ref color)) continue;
					v = new Vector4(color.R, color.G, color.B, color.A);
				}
				else
				{
					var xyz = new Vector3(v.X, v.Y, v.Z);
					bool edited = DrawVectorRow(content, IMGUIUtility.Ellipsize(Font, label, content.Width * 0.3f - 8),
						id, ref xyz, float.MinValue, float.MaxValue);
					edited |= DrawFloatRow(content, "W", id + 3, ref v.W, float.MinValue, float.MaxValue);
					if (!edited) continue;
					v = new Vector4(xyz, v.W);
				}
				asset.Vectors[key] = v;
			}
			changed = true;
		}
		return changed;
	}

	private void DrawPipeline(UiRect content, AssetEntry entry, RenderPipelineAsset asset)
	{
		if (!DrawSectionHeader(content, "Render Pipeline Asset", EditorIcon.FileConfig)) return;
		bool changed = Dropdown(content, "Script", 22000, pipelineScripts, asset.Script, out var script);
		changed |= Dropdown(content, "Skybox", 22001, skyMaterials, asset.Skybox ?? "None", out var sky);
		var color = asset.ClearColor;
		changed |= ColorRow(content, "Clear Color", 22002, ref color);
		string size = asset.ShadowResolution == 0 ? "Off" : asset.ShadowResolution.ToString();
		changed |= Dropdown(content, "Shadow Map", 22003, Resolutions, size, out var resolution);
		float distance = asset.ShadowDistance, intensity = asset.BloomIntensity, threshold = asset.BloomThreshold;
		changed |= DrawFloatRow(content, "Shadow Dist.", 22004, ref distance, 0.01f, 10000);
		changed |= DrawFloatRow(content, "Bloom", 22005, ref intensity, 0, 8);
		changed |= DrawFloatRow(content, "Threshold", 22006, ref threshold, 0, 16);
		if (changed)
		{
			var next = new RenderPipelineAsset(script, sky == "None" ? null : sky, color,
				resolution == "Off" ? 0 : int.Parse(resolution), distance, intensity, threshold);
			PipelineFiles.Validate(next);
			AssetCompiler.SaveSource(entry.FilePath, next.ToYaml(), create: false);
			pipeline = next;
			assetError = "";
		}
		string name = Path.GetFileNameWithoutExtension(entry.FileName);
		bool selected = RenderPipelineManager.ActiveName == name;
		if (EditorWidgets.IconButton(Ui, 22007, TakeRow(content, EditorColors.RowHeight), EditorIcon.Play,
			selected ? "Active Pipeline" : "Set Active", Font, !selected, selected))
		{
			PipelineFiles.Select(name);
		}
	}
}
