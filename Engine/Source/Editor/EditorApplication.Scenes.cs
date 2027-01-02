using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using VspEngine;
using VspEngine.Assets;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor;

public static partial class EditorApplication
{
	private static Project? activeSceneProject;
	private static string activeScenePath = string.Empty;
	private static string activeSceneGuid = string.Empty;
	private static bool hadSceneSource;
	public static string ActiveScenePath => activeSceneProject == Project.Current
		? activeScenePath : Project.Current.GetDefaultScenePath();

	private static void SetActiveScene(string path)
	{
		activeSceneProject = Project.Current;
		activeScenePath = path;
		hadSceneSource = File.Exists(path);
		activeSceneGuid = string.Empty;
		if (AssetMetaDataFile.TryFindSidecar(path, out var package) &&
			AssetMetaDataFile.TryLoad(package, out var metadata, out _))
			activeSceneGuid = metadata.AssetGuid;
	}

	internal static void OnAssetsScanned(List<AssetEntry> assets)
	{
		RefreshInspectorResources();
		if (activeSceneProject != Project.Current) return;
		var scene = Guid.TryParse(activeSceneGuid, out var id) ? AssetDatabase.Resolve(assets, id)
			: assets.Find(entry => string.Equals(entry.FilePath, activeScenePath, StringComparison.OrdinalIgnoreCase));
		if (scene?.AssetType != "Scene") return;
		activeScenePath = scene.FilePath;
		activeSceneGuid = scene.AssetGuid;
		hadSceneSource = true;
	}

	public static bool LoadDefaultScene(bool replaceExistingScene, out string errorText) =>
		LoadScene(Project.Current.GetDefaultScenePath(), replaceExistingScene, out errorText);

	private static bool LoadScene(string path, bool replace, out string error)
	{
		if (string.IsNullOrEmpty(path)) { error = "No scene path specified."; return false; }
		string readPath = !File.Exists(path) && AssetMetaDataFile.TryFindSidecar(path, out var package) ? package : path;
		if (!SceneSerializer.TryLoadScene(readPath, out var scene, out error)) return false;
		if (!replace) return true;

		var previous = SceneSerializer.CaptureScene();
		if (!SceneSerializer.RestoreScene(scene, true, out error))
		{
			if (!SceneSerializer.RestoreScene(previous, true, out var rollback))
				Debug.LogError("Could not restore the previous scene. " + rollback);
			ResetSceneSelection();
			return false;
		}
		SetActiveScene(readPath);
		ResetSceneSelection();
		Debug.Log($"Editor opened scene '{readPath}'.");
		return true;
	}

	private static void ResetSceneSelection()
	{
		selectedGameObjectHandle = 0;
		InspectAsset(null);
		hierarchyWindow?.ResetView();
		currentScene = SceneSerializer.CaptureHierarchy();
		s_bSceneView = true;
		s_pSceneCamera.CancelDrag();
	}

	public static bool SaveSceneToDefaultScene(out string errorText) =>
		SceneSerializer.SaveScene(Project.Current.GetDefaultScenePath(), out errorText);

	public static bool SaveScene()
	{
		if (PlayMode.IsActive) { Notify("Stop playing before saving"); return false; }
		string path = ActiveScenePath;
		if (path.Length == 0) { ShowSceneDialog(SceneAction.SaveAs); return false; }
		if (activeSceneProject == Project.Current && hadSceneSource && !File.Exists(path))
		{
			Notify("Scene moved or deleted. Wait for a refresh or use Save Scene As");
			return false;
		}
		if (activeSceneProject == Project.Current && activeSceneGuid.Length > 0 &&
			(!AssetMetaDataFile.TryFindSidecar(path, out var package) ||
			!AssetMetaDataFile.TryLoad(package, out var meta, out _) || meta.AssetGuid != activeSceneGuid))
		{
			Notify("Scene identity changed. Use Save Scene As");
			return false;
		}
		if (!SceneSerializer.SaveScene(path, out string error))
		{
			Notify("Save failed. See Console for details");
			Debug.LogError("Editor could not save the scene. " + error);
			return false;
		}
		SetActiveScene(path);
		projectWindow?.RequestRefresh();
		Notify("Saved " + Path.GetFileName(path));
		return true;
	}

	public static void ReloadScene()
	{
		if (PlayMode.IsActive) StopPlay();
		if (!LoadScene(ActiveScenePath, true, out string error))
		{
			Debug.LogWarning("Editor could not reload the scene. " + error);
			Notify("Reload failed. See Console");
			return;
		}
		Notify("Scene reloaded");
	}

	internal enum SceneAction { New, Open, SaveAs }
	private static SceneAction? sceneDialog;
	private static string sceneFolder = ".", sceneName = "", sceneError = "";
	private static bool focusSceneName;

	internal static bool ShowSceneDialog(SceneAction action)
	{
		if (PlayMode.IsActive) { Notify("Stop playing before switching scenes"); return false; }
		var selected = projectWindow?.SelectedAsset;
		if (action == SceneAction.Open && selected?.AssetType != "Scene") return false;
		sceneDialog = action;
		sceneFolder = action == SceneAction.Open ? selected!.Folder : projectWindow?.SelectedFolder ?? ".";
		sceneName = action == SceneAction.Open ? selected!.FileName : "";
		sceneError = "";
		focusSceneName = true;
		return true;
	}

	internal static bool TryScenePath(string folder, string name, out string path, out string error)
	{
		path = "";
		error = "Enter a scene name in the selected Assets folder.";
		string root = ProjectAssets.AssetDirectoryPath;
		name = name.Trim();
		if (root.Length == 0 || name.Length == 0 || name[0] is '.' or '~' || name.EndsWith('.') ||
			name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
		string directory = Path.GetFullPath(folder, root);
		string relative = Path.GetRelativePath(root, directory);
		if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) return false;
		path = Path.Combine(directory, name);
		error = "";
		return true;
	}

	private static bool ApplySceneDialog(SceneAction action)
	{
		if (!TryScenePath(sceneFolder, sceneName, out var path, out sceneError)) return false;
		if (action == SceneAction.Open && !File.Exists(path))
		{
			sceneError = "The selected scene has moved or was deleted.";
			return false;
		}
		if (action != SceneAction.Open) path = ProjectAssets.ScenePackagePath(path);
		if (action != SceneAction.Open && (Directory.Exists(path) || File.Exists(path)))
		{
			sceneError = "That scene already exists. Choose a different name.";
			return false;
		}
		if (action == SceneAction.SaveAs)
		{
			if (!ProjectAssets.CreateScene(path, SceneSerializer.CaptureScene(), out sceneError)) return false;
			SetActiveScene(path);
		}
		else
		{
			if (action == SceneAction.New && !ProjectAssets.CreateScene(path, new SceneRecord(), out sceneError)) return false;
			if (!LoadScene(path, true, out sceneError)) return false;
			s_pSceneCamera.Reset();
		}
		projectWindow?.RequestRefresh();
		Notify((action == SceneAction.SaveAs ? "Saved " : "Opened ") + Path.GetFileName(path));
		return true;
	}

	private static void DrawSceneDialog(IMGUIUtility ui, int width, int height)
	{
		SceneAction action = sceneDialog!.Value;
		bool open = action == SceneAction.Open;
		string title = action switch { SceneAction.New => "New Scene", SceneAction.Open => "Open Scene", _ => "Save Scene As" };
		string folder = sceneFolder == "." ? "Assets" : "Assets/" + sceneFolder;
		float w = Math.Clamp(width - 24, 280, 470);
		var box = new UiRect((width - w) / 2, (height - 196) / 2, w, 196);
		ui.Rectangle(new UiRect(0, 0, width, height), EditorColors.WithAlpha(EditorColors.InputBackground, 0.62f));
		ui.Rectangle(box, EditorColors.PopupBackground);
		ui.Border(box, EditorColors.ControlBorder, 1);
		float left = box.Left + 16;
		void Line(string text, float top, VspEngine.Rendering.Color color)
		{
			if (editorFont != null && editorFont.IsValid)
				ui.Label(editorFont, IMGUIUtility.Ellipsize(editorFont, text, w - 32), new Vector2(left, box.Top + top), color);
		}
		Line(title, 12, EditorColors.TextBright);
		Line(folder + "/", 40, EditorColors.TextDim);
		if (focusSceneName)
		{
			ui.SetFocus(open ? IMGUIUtility.InvalidId : 18600);
			focusSceneName = false;
		}
		bool enter = ui.InputFieldControl(18600, new UiRect(left, box.Top + 64, w - 32, 28),
			ref sceneName, editorFont, "Scene name", !open);
		if (action != SceneAction.SaveAs) Line("Switching scenes discards unsaved changes.", 98, EditorColors.AccentPause);
		if (sceneError.Length > 0) Line(sceneError, 121, EditorColors.AccentStop);
		else if (!open) Line("Scenes are saved as .uassets", 121, EditorColors.TextDim);
		bool cancel = EditorWidgets.IconButton(ui, 18601, new UiRect(box.Right - 238, box.Bottom - 43, 92, 28),
			EditorIcon.None, "Cancel", editorFont);
		bool confirm = EditorWidgets.IconButton(ui, 18602, new UiRect(box.Right - 138, box.Bottom - 43, 122, 28),
			open ? EditorIcon.Scene : EditorIcon.Save, open ? "Open" : action == SceneAction.New ? "Create" : "Save",
			editorFont, !string.IsNullOrWhiteSpace(sceneName), true);
		if (cancel || Input.GetKeyDown(KeyCode.Escape) || ((enter || confirm) && ApplySceneDialog(action)))
		{
			sceneDialog = null;
			ui.SetFocus(IMGUIUtility.InvalidId);
		}
	}
}
