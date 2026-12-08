using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>What a copy did, so a caller can report copied/up-to-date/failed counts.</summary>
	internal enum CopyOutcome
	{
		Copied = 0,
		UpToDate = 1,
		Failed = 2,
	}

	/// <summary>
	/// PATH AND FILE HELPERS the steps share: normalization, the hidden/temporary
	/// rule, and the copy that reports its outcome instead of throwing.
	///
	/// They are internal because they are not the tool's API: a caller asks for
	/// "stage this" or "import that" and gets a result object.
	/// </summary>
	internal static class PathUtilities
	{
		/// <summary>An absolute, separator-normalized path without a trailing separator.</summary>
		public static string Normalize(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
			{
				return string.Empty;
			}

			string fullPath = Path.GetFullPath(path);
			string root = Path.GetPathRoot(fullPath) ?? string.Empty;
			if (fullPath.Length > root.Length)
			{
				fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			}
			return fullPath;
		}

		/// <summary>Joins a possibly-relative path to a base directory and normalizes the result.</summary>
		public static string CombineNormalized(string baseDirectory, string path)
		{
			if (string.IsNullOrWhiteSpace(path))
			{
				return Normalize(baseDirectory);
			}

			if (Path.IsPathRooted(path))
			{
				return Normalize(path);
			}

			if (string.IsNullOrWhiteSpace(baseDirectory))
			{
				return Normalize(path);
			}

			return Normalize(Path.Combine(baseDirectory, path.Replace('\\', Path.DirectorySeparatorChar)));
		}

		/// <summary>Whether two paths name the same file or directory on this platform.</summary>
		public static bool IsSamePath(string leftPath, string rightPath)
		{
			StringComparison comparison = OperatingSystem.IsWindows()
				? StringComparison.OrdinalIgnoreCase
				: StringComparison.Ordinal;
			return string.Equals(Normalize(leftPath), Normalize(rightPath), comparison);
		}

		/// <summary>
		/// Whether a file is HIDDEN OR TEMPORARY and therefore never an asset: a
		/// leading dot or tilde (editor and shell scratch files), a .tmp/.bak/.swp
		/// suffix, or a Windows hidden attribute.
		/// </summary>
		public static bool IsHiddenOrTemporary(string filePath)
		{
			string fileName = Path.GetFileName(filePath);
			if (fileName.Length == 0 ||
				fileName[0] == '.' || fileName[0] == '~' ||
				fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
				fileName.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ||
				fileName.EndsWith(".swp", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}

			try
			{
				return (File.GetAttributes(filePath) & FileAttributes.Hidden) != 0;
			}
			catch (Exception)
			{
				// A file whose attributes cannot be read is treated as visible: the
				// importer's job is to give it metadata, not to guess it away.
				return false;
			}
		}

		/// <summary>Creates a directory and every missing parent; false with the reason on failure.</summary>
		public static bool EnsureDirectory(string directoryPath, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrWhiteSpace(directoryPath))
			{
				errorText = "no directory path was given";
				return false;
			}

			try
			{
				Directory.CreateDirectory(directoryPath);
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot create the directory '" + directoryPath + "': " + exception.Message;
				return false;
			}
		}

		/// <summary>
		/// Copies one file when the destination is missing, of another size or of
		/// another timestamp; an identical destination is left alone so staging is
		/// idempotent.
		/// </summary>
		public static CopyOutcome CopyFileIfNewer(string sourcePath, string destinationPath, out string errorText)
		{
			errorText = string.Empty;
			try
			{
				FileInfo sourceInfo = new FileInfo(sourcePath);
				if (!sourceInfo.Exists)
				{
					errorText = "the source file '" + sourcePath + "' does not exist";
					return CopyOutcome.Failed;
				}

				FileInfo destinationInfo = new FileInfo(destinationPath);
				if (destinationInfo.Exists &&
					destinationInfo.Length == sourceInfo.Length &&
					destinationInfo.LastWriteTimeUtc == sourceInfo.LastWriteTimeUtc)
				{
					return CopyOutcome.UpToDate;
				}

				string? destinationDirectory = Path.GetDirectoryName(destinationPath);
				if (!string.IsNullOrEmpty(destinationDirectory))
				{
					Directory.CreateDirectory(destinationDirectory);
				}

				File.Copy(sourcePath, destinationPath, true);
				return CopyOutcome.Copied;
			}
			catch (Exception exception)
			{
				errorText = "cannot copy '" + sourcePath + "' to '" + destinationPath + "': " + exception.Message;
				return CopyOutcome.Failed;
			}
		}

		/// <summary>
		/// Copies a whole directory tree, counting what happened to each file. A
		/// missing source directory is the caller's decision; this reports false
		/// with the reason instead.
		/// </summary>
		public static bool CopyDirectoryTree(
			string sourceDirectory,
			string destinationDirectory,
			out int copiedCount,
			out int upToDateCount,
			out int failedCount,
			out string errorText,
			Action<string>? log)
		{
			copiedCount = 0;
			upToDateCount = 0;
			failedCount = 0;
			errorText = string.Empty;

			if (!Directory.Exists(sourceDirectory))
			{
				errorText = "the source directory '" + sourceDirectory + "' does not exist";
				return false;
			}

			// Copying a tree onto itself (a run directory being re-staged in place) is
			// already done: every file is where it belongs.
			if (IsSamePath(sourceDirectory, destinationDirectory))
			{
				try
				{
					upToDateCount = Directory.GetFiles(sourceDirectory, "*", SearchOption.AllDirectories).Length;
				}
				catch (Exception)
				{
					upToDateCount = 0;
				}
				return true;
			}

			string[] filePaths;
			try
			{
				filePaths = Directory.GetFiles(sourceDirectory, "*", SearchOption.AllDirectories);
			}
			catch (Exception exception)
			{
				errorText = "cannot walk the source directory '" + sourceDirectory + "': " + exception.Message;
				return false;
			}

			Array.Sort(filePaths, StringComparer.OrdinalIgnoreCase);
			foreach (string filePath in filePaths)
			{
				string relativePath = Path.GetRelativePath(sourceDirectory, filePath);
				string destinationPath = Path.Combine(destinationDirectory, relativePath);
				CopyOutcome outcome = CopyFileIfNewer(filePath, destinationPath, out string copyError);
				switch (outcome)
				{
					case CopyOutcome.Copied:
						++copiedCount;
						log?.Invoke("  copied: " + destinationPath);
						break;
					case CopyOutcome.UpToDate:
						++upToDateCount;
						break;
					default:
						++failedCount;
						log?.Invoke("  error: " + copyError);
						break;
				}
			}

			return failedCount == 0;
		}

		/// <summary>Deletes a directory tree if it exists; a missing tree is success.</summary>
		public static bool RemoveDirectoryTree(string directoryPath, out string errorText)
		{
			errorText = string.Empty;
			try
			{
				if (Directory.Exists(directoryPath))
				{
					Directory.Delete(directoryPath, true);
				}
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot delete the directory '" + directoryPath + "': " + exception.Message;
				return false;
			}
		}

		/// <summary>Every file under a directory, sorted, as paths relative to it (forward slashes).</summary>
		public static List<string> ListFilesRelative(string directoryPath, out string errorText)
		{
			List<string> relativePaths = new List<string>();
			errorText = string.Empty;

			try
			{
				if (!Directory.Exists(directoryPath))
				{
					errorText = "the directory '" + directoryPath + "' does not exist";
					return relativePaths;
				}

				string[] filePaths = Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories);
				Array.Sort(filePaths, StringComparer.OrdinalIgnoreCase);
				foreach (string filePath in filePaths)
				{
					relativePaths.Add(Path.GetRelativePath(directoryPath, filePath).Replace('\\', '/'));
				}
			}
			catch (Exception exception)
			{
				errorText = "cannot walk the directory '" + directoryPath + "': " + exception.Message;
			}

			return relativePaths;
		}
	}
}
