using System;
using System.Collections.Generic;
using System.IO;

using VspEngine;
using VspEngine.Assets;

namespace VspEditor.Project
{
	/// <summary>
	/// THE OPERATIONS THAT MAKE THE EDITOR AN EDITOR: open the project, list its
	/// assets, create one, delete one, save the project back and save or load the
	/// project's default scene.
	///
	/// Every operation reports through a bool and an <c>errorText</c>, and each
	/// failure is LOGGED where it is detected - the same contract the rest of the
	/// managed engine follows. Nothing throws.
	///
	/// The project is the .vproject the run staged (<c>Config/Assembly.vproject</c>);
	/// the assets are what the walk under the directory it names finds. Neither is
	/// cached here: a listing is what the disk says NOW.
	/// </summary>
	public static class EditorProject
	{
		/// <summary>The project this session has open (the defaults until one is loaded).</summary>
		public static VspProject Project => VspProject.Current;

		/// <summary>True once a project file was read (or the defaults were adopted).</summary>
		public static bool IsLoaded { get; private set; }

		/// <summary>The absolute asset directory the project names, or empty.</summary>
		public static string AssetDirectoryPath => VspProject.Current.GetAssetDirectoryPath();

		/// <summary>
		/// Loads the project the run staged. A project file that is not there is a
		/// reported fallback: the editor still opens with the built-in defaults, so
		/// a developer can create the file from the editor.
		/// </summary>
		public static bool LoadDefault()
		{
			string projectPath = ResolveDefaultProjectPath(out string resolveReason);
			if (!File.Exists(projectPath))
			{
				Debug.LogWarning("EditorProject: no staged project could be opened (" + resolveReason
					+ "); the editor opens with the built-in project defaults and will write '"
					+ projectPath + "' on save.");
				VspProject fallback = VspProject.Defaults.Clone();
				fallback.FilePath = projectPath;
				VspProject.Publish(fallback);
				IsLoaded = true;
				return false;
			}

			IsLoaded = VspProjectFile.Load(projectPath);
			return IsLoaded;
		}

		/// <summary>Writes the current project back to the file it was read from.</summary>
		public static bool SaveProject(out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(Project.FilePath))
			{
				errorText = "the project has no file path, so it cannot be saved";
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}

			// The reason comes back from the file layer; printing it is this
			// caller's job, which is what keeps a failed save in the log once.
			if (!VspProjectFile.Save(Project.FilePath, Project, out errorText))
			{
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}
			return true;
		}

		/// <summary>Lists the project's assets, reading each one's metadata sidecar.</summary>
		public static List<AssetEntry> ListAssets(out string errorText) =>
			AssetDatabase.List(AssetDirectoryPath, out errorText);

		/// <summary>
		/// Creates a new asset: an .assets document of the given type plus the
		/// .vmeta that gives it an identity. The type is what the metadata records,
		/// which is what makes the new file an asset of that type rather than a
		/// nameless file.
		/// </summary>
		public static bool CreateAsset(string assetType, string fileName, out string errorText)
		{
			errorText = string.Empty;
			string assetDirectory = AssetDirectoryPath;
			if (string.IsNullOrEmpty(assetDirectory))
			{
				errorText = "the project does not name an asset directory, so an asset cannot be created";
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}

			string safeType = string.IsNullOrEmpty(assetType) ? "Unknown" : assetType;
			string safeFileName = string.IsNullOrEmpty(fileName) ? safeType + AssetDocumentFile.FileExtension : fileName;

			try
			{
				string assetPath = Path.Combine(assetDirectory, safeFileName);
				if (File.Exists(assetPath))
				{
					errorText = "the asset '" + assetPath + "' already exists";
					Debug.LogError("EditorProject: " + errorText + ".");
					return false;
				}

				AssetDocument document = new AssetDocument { Kind = safeType };
				if (!AssetDocumentFile.Save(assetPath, document, out errorText))
				{
					return false;
				}

				AssetMetaData metadata = AssetMetaData.CreateDefault(safeType);
				metadata.ImporterName = "EditorCreated";
				if (!AssetMetaDataFile.Save(assetPath + AssetMetaDataFile.FileExtension, metadata, out errorText))
				{
					return false;
				}

				Debug.Log("EditorProject: created the asset '" + safeFileName + "' of type '" + safeType
					+ "' (guid " + metadata.AssetGuid + ").");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot create the asset '" + safeFileName + "': " + exception.Message;
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}
		}

		/// <summary>Deletes an asset and the metadata sidecar that belongs to it.</summary>
		public static bool DeleteAsset(string assetFilePath, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(assetFilePath))
			{
				errorText = "no asset path was given";
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}

			try
			{
				bool didDelete = false;
				if (File.Exists(assetFilePath))
				{
					File.Delete(assetFilePath);
					didDelete = true;
				}

				string metadataPath = assetFilePath + AssetMetaDataFile.FileExtension;
				if (File.Exists(metadataPath))
				{
					File.Delete(metadataPath);
					didDelete = true;
				}

				if (!didDelete)
				{
					errorText = "the asset '" + assetFilePath + "' does not exist";
					Debug.LogError("EditorProject: " + errorText + ".");
					return false;
				}

				Debug.Log("EditorProject: deleted the asset '" + assetFilePath + "'.");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot delete the asset '" + assetFilePath + "': " + exception.Message;
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}
		}

		/// <summary>Writes the LIVE scene to the project's default scene asset.</summary>
		public static bool SaveSceneToDefaultScene(out string errorText)
		{
			errorText = string.Empty;
			string scenePath = Project.GetDefaultScenePath();
			if (string.IsNullOrEmpty(scenePath))
			{
				errorText = "the project does not name a default scene";
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}

			EnsureSceneCodec();

			// THE EDITOR'S OWN OBJECT IS NOT PART OF THE PROJECT. The camera the host
			// created for the Scene view is how the editor looks at the scene; writing it
			// into the file would put a fresh one in the scene every time the file is
			// opened again, and the scene would grow a camera per session.
			List<uint> excludedGameObjectHandles = new List<uint>();
			uint editorOwnedObjectHandle = EditorApplication.EditorOwnedObjectHandle;
			if (editorOwnedObjectHandle != 0u)
			{
				excludedGameObjectHandles.Add(editorOwnedObjectHandle);
			}

			if (!SceneSerializer.SaveSceneAssets(scenePath, excludedGameObjectHandles, out errorText))
			{
				return false;
			}

			Debug.Log("EditorProject: the live scene was saved to the project's default scene '" + scenePath + "'.");
			return true;
		}

		/// <summary>
		/// Reads the project's default scene. With <paramref name="replaceExistingScene"/>
		/// the live scene is emptied and restored from the file; without it the file
		/// is only read and reported, which is what an editor that opens on a scene
		/// the game just built must do to avoid destroying it.
		/// </summary>
		public static bool LoadDefaultScene(bool replaceExistingScene, out string errorText)
		{
			errorText = string.Empty;
			string scenePath = Project.GetDefaultScenePath();
			if (string.IsNullOrEmpty(scenePath))
			{
				errorText = "the project does not name a default scene";
				Debug.LogError("EditorProject: " + errorText + ".");
				return false;
			}

			EnsureSceneCodec();
			if (!SceneSerializer.TryLoadSceneAssets(scenePath, out SceneRecord record, out errorText))
			{
				return false;
			}

			Debug.Log("EditorProject: read the project's default scene '" + scenePath + "' (" + record.Objects.Count + " object(s)).");

			if (replaceExistingScene)
			{
				if (!SceneSerializer.RestoreScene(record, true, out errorText))
				{
					return false;
				}
				Debug.Log("EditorProject: the live scene was replaced by the project's default scene.");
			}
			else
			{
				Debug.Log("EditorProject: the live scene was left as it is (it already holds objects).");
			}
			return true;
		}

		/// <summary>Makes sure the engine has an .assets codec to write a scene through.</summary>
		public static void EnsureSceneCodec()
		{
			SceneAssetCodecs.Current ??= new SceneAssetCodec();
		}

		/// <summary>
		/// The project file the run staged, as an absolute path, FOUND by looking in the
		/// configured directory rather than by being told a name. It is where a save
		/// writes back to, so the editor edits the project the run actually shipped.
		///
		/// A directory that holds no project - or none the directory could be read from -
		/// falls back to the path a new project WOULD be written to, which is what lets a
		/// developer create one from the editor. The reason is returned through
		/// <paramref name="errorText" /> so the caller can log it once.
		/// </summary>
		public static string ResolveDefaultProjectPath(out string errorText)
		{
			if (VspProjectFile.TryFindStagedProject(out string foundPath, out errorText))
			{
				return foundPath;
			}

			string executableDirectory = Application.ExecutableDirectory;
			string fallbackName = string.IsNullOrEmpty(VspProject.Defaults.ProjectName)
				? "Project"
				: VspProject.Defaults.ProjectName;
			string fallbackRelativePath = Path.Combine(
				VspProject.ProjectDirectoryName, fallbackName + VspProject.FileExtension);
			if (string.IsNullOrEmpty(executableDirectory))
			{
				return fallbackRelativePath;
			}
			return Path.GetFullPath(Path.Combine(executableDirectory, fallbackRelativePath));
		}
	}
}
