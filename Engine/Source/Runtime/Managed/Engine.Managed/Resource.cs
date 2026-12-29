using System;
using System.Text;

namespace VspEngine
{
	/// <summary>
	/// The engine's FILES, by resource name rather than by path.
	///
	/// The native side (<c>Classes/Resource</c>) owns the root a relative name
	/// resolves against and the read/write pair over the engine's own JSON tree.
	/// This facade is what a script or a tool calls, and it keeps the two
	/// conventions that matter visible:
	///
	///   * a name that is already an ABSOLUTE path is used as it is, so a caller
	///     that resolved one itself is never surprised by the root being prefixed;
	///   * <see cref="Root"/> is a DIRECTORY, and setting it to the empty string
	///     means "names are paths".
	/// </summary>
	public static class Resource
	{
		/// <summary>
		/// The directory a relative resource name resolves against. Empty (the
		/// default) means every name is already a path.
		/// </summary>
		public static string Root
		{
			set => ResourceImpl.VspResource_SetRoot(value ?? string.Empty);
		}

		/// <summary>True when the file a resource name addresses is there.</summary>
		public static bool Exists(string resourceName) =>
			ResourceImpl.VspResource_Exists(resourceName) != 0;

		/// <summary>Size of the resource in bytes, or 0 when it cannot be read.</summary>
		public static ulong GetByteSize(string resourceName) =>
			ResourceImpl.VspResource_GetByteSize(resourceName);

		/// <summary>Removes the resource. False when it was not there.</summary>
		public static bool Delete(string resourceName) =>
			ResourceImpl.VspResource_Delete(resourceName) != 0;

		/// <summary>Makes sure a directory exists, parents included.</summary>
		public static bool CreateDirectory(string resourceName) =>
			ResourceImpl.VspResource_CreateDirectory(resourceName) != 0;

		/// <summary>Reads UTF-8 text or a single Text entry in a UAssets package.</summary>
		public static bool TryLoadText(string resourceName, out string text)
		{
			ulong size = GetByteSize(resourceName);
			if (size >= (ulong)Array.MaxLength) { text = string.Empty; return false; }
			byte[] buffer = new byte[(int)size + 1];
			int byteCount = ResourceImpl.VspResource_LoadText(resourceName, buffer, buffer.Length);
			if (byteCount < 0)
			{
				text = string.Empty;
				return false;
			}

			text = Encoding.UTF8.GetString(buffer, 0, byteCount);
			return true;
		}

		/// <summary>Writes text to a resource, replacing it.</summary>
		public static bool SaveText(string resourceName, string text) =>
			ResourceImpl.VspResource_SaveText(resourceName, text ?? string.Empty) != 0;

	}
}