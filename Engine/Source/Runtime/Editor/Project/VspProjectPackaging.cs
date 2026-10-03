using System.Collections.Generic;

namespace VspEditor.Project
{
	/// <summary>One thing a build ships, and where it lands.</summary>
	public sealed class PackagingEntry
	{
		public string Source { get; set; } = string.Empty;
		public string Destination { get; set; } = string.Empty;

		public PackagingEntry()
		{
		}

		public PackagingEntry(string source, string destination)
		{
			Source = source;
			Destination = destination;
		}

		public PackagingEntry Clone() => new PackagingEntry(Source, Destination);
	}

	/// <summary>
	/// WHAT A BUILD SHIPS AND WHERE IT GOES: a destination directory, the
	/// directories whose contents are copied into it, and the single files that
	/// travel with them (the assemblies the launcher hosts, the project file).
	///
	/// The editor only READS and WRITES this; the packaging itself belongs to the
	/// build, which is what keeps a project file a description instead of a script.
	/// </summary>
	public sealed class VspProjectPackaging
	{
		/// <summary>Directory the packaged project is written to.</summary>
		public string OutputDirectory { get; set; } = "Package";

		/// <summary>Directories copied whole, each into its destination.</summary>
		public List<PackagingEntry> Directories { get; } = new List<PackagingEntry>();

		/// <summary>Single files copied into their destination.</summary>
		public List<PackagingEntry> Files { get; } = new List<PackagingEntry>();

		public VspProjectPackaging Clone()
		{
			VspProjectPackaging clone = new VspProjectPackaging { OutputDirectory = OutputDirectory };
			foreach (PackagingEntry entry in Directories)
			{
				clone.Directories.Add(entry.Clone());
			}
			foreach (PackagingEntry entry in Files)
			{
				clone.Files.Add(entry.Clone());
			}
			return clone;
		}
	}
}
