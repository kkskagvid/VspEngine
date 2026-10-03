using System;
using System.IO;

using VspEngine;

namespace VspEditor
{
	/// <summary>
	/// A SCRATCH DIRECTORY for the editor's self-tests.
	///
	/// The self-tests have to write real files to prove the codecs round-trip, and
	/// they must not leave them behind or touch the project. This creates a unique
	/// directory under the platform's temporary area - falling back to the run
	/// directory when the temporary area is not writable, which is a real case in a
	/// confined process - and deletes it when the test is done.
	///
	/// Nothing throws: a directory that cannot be made comes back as null with the
	/// reason logged, and a self-test that needs one reports that as its failure.
	/// </summary>
	internal static class EditorTemporaryDirectory
	{
		/// <summary>Creates a unique scratch directory, or returns null (with the reason logged).</summary>
		public static string? Create(string purpose)
		{
			string[] roots =
			{
				Path.Combine(Path.GetTempPath(), "VspEngineEditor"),
				Path.Combine(Application.ExecutableDirectory, "EditorScratch"),
			};

			foreach (string root in roots)
			{
				try
				{
					string directory = Path.Combine(root, purpose + "-" + Guid.NewGuid().ToString("N"));
					Directory.CreateDirectory(directory);
					return directory;
				}
				catch (Exception exception)
				{
					Debug.LogWarning("EditorTemporaryDirectory: '" + root + "' cannot hold the scratch directory: "
						+ exception.Message);
				}
			}

			Debug.LogError("EditorTemporaryDirectory: no writable scratch directory could be created for '" + purpose + "'.");
			return null;
		}

		/// <summary>Removes a scratch directory; a failure is logged, never thrown.</summary>
		public static void Delete(string? directory)
		{
			if (string.IsNullOrEmpty(directory))
			{
				return;
			}

			try
			{
				if (Directory.Exists(directory))
				{
					Directory.Delete(directory, true);
				}
			}
			catch (Exception exception)
			{
				Debug.LogWarning("EditorTemporaryDirectory: '" + directory + "' could not be removed: " + exception.Message);
			}
		}
	}
}
