using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// PLATFORM AND PATHS (the executable's directory, the engine's configured paths), as the managed side calls it.
	///
	/// ONE MODULE PER FILE, NAMED AFTER THE FILE: this class is the whole INTEROP
	/// SURFACE of the feature, read in one place instead of looked up in a list
	/// hundreds of entries long. A caller names the MODULE - <c>PlatformImpl.Vsp...</c> -
	/// rather than the one class every feature of the engine used to declare into.
	/// Each declaration mirrors ONE native export
	/// (<c>Interop/&lt;Feature&gt;Export.cpp</c>, part of the script backend's C ABI) with the same name and the same
	/// argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static class PlatformImpl
	{
		/// <summary>
		/// The native library every declaration below binds to. Each module names it
		/// itself, so a module is read - and compiled - on its own.
		/// </summary>
		private const string LibraryName = "EngineHost";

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