using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// PLATFORM AND PATHS (the executable's directory, the engine's configured paths), as the managed side calls it.
	///
	/// A PARTIAL declaration of <see cref="NativeApi"/>: the class is one entry point
	/// - every feature calls the native engine as <c>NativeApi.Vsp&lt;Feature&gt;_...</c> -
	/// and its declarations are split one file per feature so that a feature's whole
	/// interop surface is read in one place instead of looked up in a list hundreds
	/// of entries long. Each declaration mirrors ONE native export
	/// (<c>Scripting/&lt;Feature&gt;Export.cpp</c>) with the same name and the same
	/// argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static partial class NativeApi
	{
		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspPlatform_GetExecutableDirectoryUtf8(byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspPaths_GetPathUtf8(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string pathNameUtf8,
			byte[] bufferUtf8,
			int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspPaths_GetConfigurationFilePathUtf8(byte[] bufferUtf8, int bufferCapacityBytes);
	}
}
