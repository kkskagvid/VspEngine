using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// TIME (the frame clock), as the managed side calls it.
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
		internal static extern float VspTime_GetDeltaTime();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspTime_GetUnscaledDeltaTime();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspTime_GetElapsedTime();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspTime_GetUnscaledElapsedTime();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern long VspTime_GetFrameCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspTime_GetFramesPerSecond();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspTime_GetTimeScale();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTime_SetTimeScale(float timeScale);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspTime_IsFixedTimeStep();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspTime_GetFixedDeltaTime();
	}
}
