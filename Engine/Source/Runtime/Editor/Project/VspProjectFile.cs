using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

using VspEngine;

// The engine's own reader wins over System.Text.Json's type of the same name.
using JsonDocument = VspEngine.JsonDocument;

namespace VspEditor.Project
{
	/// <summary>
	/// READS AND WRITES the .vproject file.
	///
	/// Reading goes through the ENGINE's own JSON reader
	/// (<see cref="JsonDocument"/>), so a project file, a scene file and a UI
	/// layout are all read by the one JSON implementation the engine has - and a
	/// member that is missing or of the wrong type keeps its built-in default and
	/// is COUNTED, then reported in one summary warning. That is the same contract
	/// the game's own project parameters follow: a half-written file produces a
	/// running editor and a log line, never a crash and never a silent zero.
	///
	/// Writing goes through <see cref="Utf8JsonWriter"/> (the engine's reader is
	/// read-only), indented and in a stable member order, so a file the editor
	/// wrote is a file a person can diff and the editor can read back unchanged.
	///
	/// Nothing throws: every file failure is caught where it happens and reported
	/// through <c>errorText</c> or a false return. NOTHING IS PRINTED HERE EITHER:
	/// a "Try" call answers whether it worked and why not, and the CALLER decides
	/// whether that reason is an error worth a log line. That split is what lets a
	/// negative self-test prove a corrupt file is refused - it reads the reason out
	/// of <c>errorText</c> and passes - without printing an error the run would
	/// then have to explain away as deliberate.
	/// </summary>
	public static class VspProjectFile
	{
		// -----------------------------------------------------------------
		// Reading
		// -----------------------------------------------------------------

		/// <summary>
		/// Reads a project file into a fresh project. A missing or malformed member
		/// keeps its default; the count of them is reported once. Returns false only
		/// when the file itself could not be read.
		/// </summary>
		public static bool TryLoad(string filePath, out VspProject project, out string errorText)
		{
			project = VspProject.Defaults.Clone();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no project file path was given";
				return false;
			}

			using JsonDocument document = JsonDocument.Load(filePath);
			if (!document.IsValid)
			{
				errorText = "the project file '" + filePath + "' could not be read";
				return false;
			}

			JsonNode root = document.Root;
			if (!root.IsObject)
			{
				errorText = "the project file '" + filePath + "' is not a JSON object";
				return false;
			}

			int mismatchedMemberCount = 0;

			JsonNode identity = root.GetMember("project");
			project.ProjectName = ReadString(identity, "name", project.ProjectName, ref mismatchedMemberCount);
			project.ProjectVersion = ReadString(identity, "version", project.ProjectVersion, ref mismatchedMemberCount);
			project.GameAssemblyFileName = ReadString(identity, "gameAssembly", project.GameAssemblyFileName, ref mismatchedMemberCount);
			project.DefaultSceneAssetPath = ReadString(identity, "defaultScene", project.DefaultSceneAssetPath, ref mismatchedMemberCount);

			JsonNode paths = root.GetMember("paths");
			project.ShaderSourceDirectory = ReadString(paths, "shaderSourceDirectory", project.ShaderSourceDirectory, ref mismatchedMemberCount);
			project.AssetDirectory = ReadString(paths, "assetDirectory", project.AssetDirectory, ref mismatchedMemberCount);
			project.SourceDirectory = ReadString(paths, "sourceDirectory", project.SourceDirectory, ref mismatchedMemberCount);
			project.OutputDirectory = ReadString(paths, "outputDirectory", project.OutputDirectory, ref mismatchedMemberCount);

			JsonNode generation = root.GetMember("generation");
			project.Generation.TargetPlatform = ReadString(generation, "targetPlatform", project.Generation.TargetPlatform, ref mismatchedMemberCount);
			project.Generation.TargetConfiguration = ReadString(generation, "targetConfiguration", project.Generation.TargetConfiguration, ref mismatchedMemberCount);
			project.Generation.CompileShadersAtBuild = ReadBoolean(generation, "compileShadersAtBuild", project.Generation.CompileShadersAtBuild, ref mismatchedMemberCount);
			project.Generation.EditorEnabledByDefault = ReadBoolean(generation, "editorEnabledByDefault", project.Generation.EditorEnabledByDefault, ref mismatchedMemberCount);

			JsonNode packaging = root.GetMember("packaging");
			project.Packaging.OutputDirectory = ReadString(packaging, "outputDirectory", project.Packaging.OutputDirectory, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "directories", project.Packaging.Directories, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "files", project.Packaging.Files, ref mismatchedMemberCount);

			project.FilePath = filePath;

			if (mismatchedMemberCount > 0)
			{
				Debug.LogWarning("VspProject: " + mismatchedMemberCount + " member(s) of '" + filePath
					+ "' are missing or are not of the type they should be; those keep their built-in default.");
			}

			Debug.Log("VspProject: project '" + project.ProjectName + "' v" + project.ProjectVersion
				+ " read from '" + filePath + "' (assembly '" + project.GameAssemblyFileName
				+ "', assets '" + project.AssetDirectory + "', default scene '"
				+ project.DefaultSceneAssetPath + "').");
			return true;
		}

		/// <summary>Reads a project file and publishes it as the session's current project.</summary>
		public static bool Load(string filePath)
		{
			if (TryLoad(filePath, out VspProject project, out string _))
			{
				VspProject.Publish(project);
				return true;
			}

			VspProject.Publish(VspProject.Defaults);
			return false;
		}

		private static void ReadPackagingEntries(JsonNode parent, string memberName, List<PackagingEntry> target, ref int mismatchedMemberCount)
		{
			JsonNode array = parent.GetMember(memberName);
			if (!parent.IsObject || !array.IsArray)
			{
				++mismatchedMemberCount;
				return;
			}

			for (int elementIndex = 0; elementIndex < array.ElementCount; ++elementIndex)
			{
				JsonNode element = array.GetElement(elementIndex);
				if (!element.IsObject)
				{
					++mismatchedMemberCount;
					continue;
				}

				string source = element.GetMemberString("source", string.Empty);
				string destination = element.GetMemberString("destination", string.Empty);
				if (source.Length == 0)
				{
					++mismatchedMemberCount;
					continue;
				}

				target.Add(new PackagingEntry(source, destination.Length > 0 ? destination : source));
			}
		}

		private static string ReadString(JsonNode parent, string memberName, string fallback, ref int mismatchedMemberCount)
		{
			if (!parent.IsObject || parent.GetMember(memberName).Type != JsonValueType.String)
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return parent.GetMemberString(memberName, fallback);
		}

		private static bool ReadBoolean(JsonNode parent, string memberName, bool fallback, ref int mismatchedMemberCount)
		{
			if (!parent.IsObject || parent.GetMember(memberName).Type != JsonValueType.Boolean)
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return parent.GetMemberBool(memberName, fallback);
		}

		// -----------------------------------------------------------------
		// Writing
		// -----------------------------------------------------------------

		/// <summary>Renders a project as indented, stable JSON.</summary>
		public static string ToJson(VspProject project)
		{
			using MemoryStream stream = new MemoryStream();
			using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
			{
				writer.WriteStartObject();

				writer.WriteStartObject("project");
				writer.WriteString("name", project.ProjectName);
				writer.WriteString("version", project.ProjectVersion);
				writer.WriteString("gameAssembly", project.GameAssemblyFileName);
				writer.WriteString("defaultScene", project.DefaultSceneAssetPath);
				writer.WriteEndObject();

				writer.WriteStartObject("paths");
				writer.WriteString("shaderSourceDirectory", project.ShaderSourceDirectory);
				writer.WriteString("assetDirectory", project.AssetDirectory);
				writer.WriteString("sourceDirectory", project.SourceDirectory);
				writer.WriteString("outputDirectory", project.OutputDirectory);
				writer.WriteEndObject();

				writer.WriteStartObject("generation");
				writer.WriteString("targetPlatform", project.Generation.TargetPlatform);
				writer.WriteString("targetConfiguration", project.Generation.TargetConfiguration);
				writer.WriteBoolean("compileShadersAtBuild", project.Generation.CompileShadersAtBuild);
				writer.WriteBoolean("editorEnabledByDefault", project.Generation.EditorEnabledByDefault);
				writer.WriteEndObject();

				writer.WriteStartObject("packaging");
				writer.WriteString("outputDirectory", project.Packaging.OutputDirectory);
				WritePackagingEntries(writer, "directories", project.Packaging.Directories);
				WritePackagingEntries(writer, "files", project.Packaging.Files);
				writer.WriteEndObject();

				writer.WriteEndObject();
			}

			return Encoding.UTF8.GetString(stream.ToArray());
		}

		private static void WritePackagingEntries(Utf8JsonWriter writer, string memberName, List<PackagingEntry> entries)
		{
			writer.WriteStartArray(memberName);
			foreach (PackagingEntry entry in entries)
			{
				writer.WriteStartObject();
				writer.WriteString("source", entry.Source);
				writer.WriteString("destination", entry.Destination);
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
		}

		/// <summary>
		/// Writes a project to a file (creating its directory when it does not
		/// exist). Returns false, with the reason in <c>errorText</c>, when the file
		/// cannot be written.
		/// </summary>
		public static bool Save(string filePath, VspProject project, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no project file path was given";
				return false;
			}
			if (project == null)
			{
				errorText = "there is no project to write";
				return false;
			}

			try
			{
				string? directory = Path.GetDirectoryName(filePath);
				if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
				{
					Directory.CreateDirectory(directory);
				}

				File.WriteAllText(filePath, ToJson(project));
				project.FilePath = filePath;
				Debug.Log("VspProject: the project '" + project.ProjectName + "' was written to '" + filePath + "'.");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the project file '" + filePath + "': " + exception.Message;
				return false;
			}
		}
	}
}
