using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// RESOURCES (Classes/Resource: files by resource name), as the managed side calls it.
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
		internal static extern void VspResource_SetRoot(string rootUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspResource_Exists(string resourceNameUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern ulong VspResource_GetByteSize(string resourceNameUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspResource_Delete(string resourceNameUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspResource_CreateDirectory(string resourceNameUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspResource_LoadText(string resourceNameUtf8, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspResource_SaveText(string resourceNameUtf8, string textUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspResource_RunSelfTest(byte[] bufferUtf8, int bufferCapacityBytes);
	}
}
