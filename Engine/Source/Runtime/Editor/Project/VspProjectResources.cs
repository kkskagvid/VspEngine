namespace VspEditor.Project
{
	/// <summary>
	/// HOW THE PROJECT'S RESOURCES ARE SAVED: the format every resource document
	/// the editor writes is written in.
	///
	/// The engine reads and writes two resource formats - YAML for an asset's
	/// sidecar metadata (<c>.vmeta</c>) and JSON for an asset document and a
	/// scene (<c>.assets</c>) - so which one a project SAVES in is a project
	/// decision, and it is a member of <c>Project/Config.json</c> rather than a
	/// constant compiled into the engine. The name is the format a person would
	/// say ("Json", "Yaml"); a name the engine does not know keeps the default and
	/// is counted, exactly like every other member of the file.
	/// </summary>
	public sealed class VspProjectResources
	{
		/// <summary>Format resource documents are saved in ("Json" or "Yaml").</summary>
		public string SaveFormat { get; set; } = "Json";

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public VspProjectResources Clone() => new VspProjectResources
		{
			SaveFormat = SaveFormat,
		};
	}
}
