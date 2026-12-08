using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// TURNS A STAGED RUN DIRECTORY INTO A PACKAGE: the payload the project's
	/// descriptor says it ships, plus a manifest that states exactly what is in it.
	///
	/// THE DESCRIPTOR DECIDES THE PAYLOAD (packaging.directories and
	/// packaging.files); this class only copies it. The sources are relative to
	/// the RUN directory, because that is the directory whose layout the packaged
	/// game reproduces.
	///
	/// THE MANIFEST IS THE POINT OF A PACKAGE: PackageManifest.yaml states the
	/// project's name and version and, for every file, its relative path, its size
	/// and its SHA-256. A deployment can therefore verify what it received without
	/// trusting the directory it received it in. The manifest is YAML like every
	/// other authored document (docs/Yaml-Configuration.md).
	///
	/// THE WRITE IS ATOMIC-ISH: the package is built in a temporary directory and
	/// only moved into place when it is complete, so an interrupted run cannot
	/// leave a half package that looks finished. A missing REQUIRED file fails the
	/// run; a missing optional DIRECTORY is reported and skipped, because a project
	/// that ships no layouts is not a broken project.
	///
	/// Nothing throws: every failure is a <see cref="PackResult"/>.
	/// </summary>
	public static class Packager
	{
		/// <summary>The manifest's file name inside a package.</summary>
		public const string ManifestFileName = "PackageManifest.yaml";

		private const string ManifestGeneratorName = "VspBuildTool";

		/// <summary>Writes a package from a run directory and a project descriptor.</summary>
		public static PackResult Pack(
			string runDirectory,
			string projectConfigPath,
			string? outputDirectoryOverride,
			bool dryRun,
			Action<string>? log = null)
		{
			PackResult result = new PackResult { DryRun = dryRun };

			string normalizedRunDirectory = PathUtilities.Normalize(runDirectory);
			if (normalizedRunDirectory.Length == 0 || !Directory.Exists(normalizedRunDirectory))
			{
				return FailPack(result, normalizedRunDirectory.Length == 0
					? "no run directory was named"
					: "the run directory '" + normalizedRunDirectory + "' does not exist");
			}

			string descriptorPath = string.IsNullOrWhiteSpace(projectConfigPath)
				? Path.Combine(normalizedRunDirectory, ProjectDescriptor.ProjectDirectoryName, ProjectDescriptor.ConfigFileName)
				: PathUtilities.Normalize(projectConfigPath);

			if (!ProjectDescriptor.TryLoad(descriptorPath, out ProjectDescriptor descriptor, out string descriptorError))
			{
				return FailPack(result, descriptorError);
			}

			string outputDirectory = ResolveOutputDirectory(normalizedRunDirectory, descriptor, outputDirectoryOverride);
			if (outputDirectory.Length == 0)
			{
				return FailPack(result, "the project descriptor names no packaging output directory and no override was given");
			}

			if (PathUtilities.IsSamePath(outputDirectory, normalizedRunDirectory))
			{
				return FailPack(result, "the packaging output directory must not be the run directory itself");
			}

			result.OutputDirectory = outputDirectory;
			result.ManifestPath = Path.Combine(outputDirectory, ManifestFileName);

			if (dryRun)
			{
				CountWouldBePayload(normalizedRunDirectory, descriptor, result, log);
				result.Success = true;
				log?.Invoke("Packager: would write " + result.FileCount + " file(s) ("
					+ result.TotalBytes.ToString(CultureInfo.InvariantCulture) + " bytes) into '" + outputDirectory
					+ "' (dry run: nothing was written).");
				return result;
			}

			string? parentDirectory = Path.GetDirectoryName(outputDirectory);
			string parentError = string.Empty;
			if (string.IsNullOrEmpty(parentDirectory) ||
				!PathUtilities.EnsureDirectory(parentDirectory, out parentError))
			{
				return FailPack(result, string.IsNullOrEmpty(parentDirectory)
					? "the package directory '" + outputDirectory + "' has no parent directory"
					: parentError);
			}

			string temporaryDirectory = Path.Combine(parentDirectory,
				"." + Path.GetFileName(outputDirectory) + ".packaging-" + Guid.NewGuid().ToString("N"));

			try
			{
				if (!PathUtilities.EnsureDirectory(temporaryDirectory, out string temporaryError))
				{
					return FailPack(result, temporaryError);
				}

				if (!CopyPayload(normalizedRunDirectory, temporaryDirectory, descriptor, result, log))
				{
					PathUtilities.RemoveDirectoryTree(temporaryDirectory, out string _);
					return FailPack(result, "the package could not be written; see the log");
				}

				if (!WriteManifest(temporaryDirectory, descriptor, result, out string manifestError))
				{
					PathUtilities.RemoveDirectoryTree(temporaryDirectory, out string _);
					return FailPack(result, manifestError);
				}

				// Swap the finished package into place. The previous package is deleted
				// only once the new one is complete, so a failure cannot cost both.
				if (Directory.Exists(outputDirectory) &&
					!PathUtilities.RemoveDirectoryTree(outputDirectory, out string removeError))
				{
					PathUtilities.RemoveDirectoryTree(temporaryDirectory, out string _);
					return FailPack(result, removeError);
				}

				try
				{
					Directory.Move(temporaryDirectory, outputDirectory);
				}
				catch (Exception exception)
				{
					return FailPack(result,
						"cannot move the finished package into '" + outputDirectory + "' (it is left at '"
						+ temporaryDirectory + "'): " + exception.Message);
				}

				result.Success = true;
				log?.Invoke("Packager: wrote " + result.FileCount + " file(s) ("
					+ result.TotalBytes.ToString(CultureInfo.InvariantCulture) + " bytes) into '" + outputDirectory + "'.");
				return result;
			}
			catch (Exception exception)
			{
				PathUtilities.RemoveDirectoryTree(temporaryDirectory, out string _);
				return FailPack(result, "the package could not be written: " + exception.Message);
			}
		}

		/// <summary>Writes a package from the options a command line was given.</summary>
		public static PackResult Pack(BuildToolOptions options, BuildToolPaths paths, Action<string>? log = null)
		{
			if (options == null)
			{
				return FailPack(new PackResult(), "no build options were given");
			}

			string runDirectory = options.ResolveRunDirectory(paths);
			if (runDirectory.Length == 0)
			{
				return FailPack(new PackResult(), "no run directory was named and the path configuration names none");
			}

			return Pack(runDirectory, options.ProjectConfigPath, options.PackageOutputDirectory, options.DryRun, log);
		}

		private static string ResolveOutputDirectory(
			string runDirectory,
			ProjectDescriptor descriptor,
			string? outputDirectoryOverride)
		{
			string configured = !string.IsNullOrWhiteSpace(outputDirectoryOverride)
				? outputDirectoryOverride
				: descriptor.PackagingOutputDirectory;
			if (string.IsNullOrWhiteSpace(configured))
			{
				return string.Empty;
			}

			return PathUtilities.CombineNormalized(runDirectory, configured);
		}

		private static bool CopyPayload(
			string runDirectory,
			string packageDirectory,
			ProjectDescriptor descriptor,
			PackResult result,
			Action<string>? log)
		{
			bool allSucceeded = true;

			foreach (PackagingEntry entry in descriptor.PackagingDirectories)
			{
				string sourceDirectory = PathUtilities.CombineNormalized(runDirectory, entry.Source);
				string destinationDirectory = Path.Combine(packageDirectory, entry.Destination);
				if (!Directory.Exists(sourceDirectory))
				{
					// Optional content: a project that ships no layouts has none.
					++result.Skipped;
					log?.Invoke("Packager: '" + entry.Source + "' is not in the run directory; skipped.");
					continue;
				}

				string[] filePaths = Directory.GetFiles(sourceDirectory, "*", SearchOption.AllDirectories);
				Array.Sort(filePaths, StringComparer.OrdinalIgnoreCase);
				foreach (string filePath in filePaths)
				{
					string relativePath = Path.GetRelativePath(sourceDirectory, filePath);
					string destinationPath = Path.Combine(destinationDirectory, relativePath);
					if (!CopyIntoPackage(filePath, destinationPath, out string copyError))
					{
						log?.Invoke("Packager: error: " + copyError + ".");
						allSucceeded = false;
					}
				}
			}

			foreach (PackagingEntry entry in descriptor.PackagingFiles)
			{
				string sourcePath = PathUtilities.CombineNormalized(runDirectory, entry.Source);
				if (!File.Exists(sourcePath))
				{
					log?.Invoke("Packager: error: the packaged file '" + entry.Source + "' is not in the run directory.");
					allSucceeded = false;
					continue;
				}

				string destinationPath = Path.Combine(packageDirectory, entry.Destination);
				if (!CopyIntoPackage(sourcePath, destinationPath, out string copyError))
				{
					log?.Invoke("Packager: error: " + copyError + ".");
					allSucceeded = false;
				}
			}

			return allSucceeded;
		}

		private static bool CopyIntoPackage(string sourcePath, string destinationPath, out string errorText)
		{
			errorText = string.Empty;
			try
			{
				string? destinationDirectory = Path.GetDirectoryName(destinationPath);
				if (!string.IsNullOrEmpty(destinationDirectory))
				{
					Directory.CreateDirectory(destinationDirectory);
				}
				File.Copy(sourcePath, destinationPath, true);
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot copy '" + sourcePath + "' into the package: " + exception.Message;
				return false;
			}
		}

		private static void CountWouldBePayload(
			string runDirectory,
			ProjectDescriptor descriptor,
			PackResult result,
			Action<string>? log)
		{
			foreach (PackagingEntry entry in descriptor.PackagingDirectories)
			{
				string sourceDirectory = PathUtilities.CombineNormalized(runDirectory, entry.Source);
				if (!Directory.Exists(sourceDirectory))
				{
					++result.Skipped;
					log?.Invoke("Packager: '" + entry.Source + "' is not in the run directory; skipped.");
					continue;
				}

				string[] filePaths = Directory.GetFiles(sourceDirectory, "*", SearchOption.AllDirectories);
				foreach (string filePath in filePaths)
				{
					++result.FileCount;
					result.TotalBytes += new FileInfo(filePath).Length;
				}
			}

			foreach (PackagingEntry entry in descriptor.PackagingFiles)
			{
				string sourcePath = PathUtilities.CombineNormalized(runDirectory, entry.Source);
				if (!File.Exists(sourcePath))
				{
					log?.Invoke("Packager: error: the packaged file '" + entry.Source + "' is not in the run directory.");
					continue;
				}

				++result.FileCount;
				result.TotalBytes += new FileInfo(sourcePath).Length;
			}
		}

		private static bool WriteManifest(
			string packageDirectory,
			ProjectDescriptor descriptor,
			PackResult result,
			out string errorText)
		{
			errorText = string.Empty;

			// The manifest states the payload's HASHES, so it is written from the
			// package directory rather than from what was counted while copying.
			List<ManifestFileEntry> hashedEntries = new List<ManifestFileEntry>();
			foreach (string filePath in Directory.GetFiles(packageDirectory, "*", SearchOption.AllDirectories))
			{
				hashedEntries.Add(new ManifestFileEntry
				{
					Path = Path.GetRelativePath(packageDirectory, filePath).Replace('\\', '/'),
					Bytes = new FileInfo(filePath).Length,
					Sha256 = ComputeSha256(filePath),
				});
			}
			hashedEntries.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));

			long totalBytes = 0;
			foreach (ManifestFileEntry entry in hashedEntries)
			{
				totalBytes += entry.Bytes;
			}
			result.FileCount = hashedEntries.Count;
			result.TotalBytes = totalBytes;

			YamlNode project = YamlNode.NewMapping()
				.Set("name", YamlNode.NewString(descriptor.ProjectName))
				.Set("version", YamlNode.NewString(descriptor.ProjectVersion));

			YamlNode files = YamlNode.NewSequence();
			foreach (ManifestFileEntry entry in hashedEntries)
			{
				files.Add(YamlNode.NewMapping()
					.Set("path", YamlNode.NewString(entry.Path))
					.Set("bytes", YamlNode.NewInteger(entry.Bytes))
					.Set("sha256", YamlNode.NewString(entry.Sha256)));
			}

			YamlNode manifest = YamlNode.NewMapping()
				.Set("project", project)
				.Set("generator", YamlNode.NewString(ManifestGeneratorName))
				.Set("generatedAtUtc", YamlNode.NewString(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)))
				.Set("fileCount", YamlNode.NewInteger(hashedEntries.Count))
				.Set("totalBytes", YamlNode.NewInteger(totalBytes))
				.Set("files", files);

			try
			{
				File.WriteAllText(Path.Combine(packageDirectory, ManifestFileName), YamlSubset.ToYaml(manifest));
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the package manifest: " + exception.Message;
				return false;
			}
		}

		private static string ComputeSha256(string filePath)
		{
			using (FileStream stream = File.OpenRead(filePath))
			using (SHA256 sha256 = SHA256.Create())
			{
				byte[] hash = sha256.ComputeHash(stream);
				StringBuilder builder = new StringBuilder(hash.Length * 2);
				foreach (byte value in hash)
				{
					builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
				}
				return builder.ToString();
			}
		}

		private static PackResult FailPack(PackResult result, string errorText)
		{
			result.Success = false;
			result.ErrorText = errorText;
			return result;
		}

		/// <summary>One payload file as the manifest states it.</summary>
		private sealed class ManifestFileEntry
		{
			public string Path { get; init; } = string.Empty;

			public long Bytes { get; init; }

			public string Sha256 { get; init; } = string.Empty;
		}
	}
}
