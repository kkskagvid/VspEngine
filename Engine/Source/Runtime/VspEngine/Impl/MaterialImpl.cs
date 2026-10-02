using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// MATERIALS (properties, keywords and the shader a variant is resolved against), as the managed side calls it.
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
		internal static extern uint VspMaterial_Create(uint shaderHandle, byte[] errorBufferUtf8, int errorBufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_Destroy(uint materialHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMaterial_GetShader(uint materialHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_SetShader(uint materialHandle, uint shaderHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_GetPropertyCount(uint materialHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_GetPropertyName(uint materialHandle, uint valueIndex, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_SetFloat(uint materialHandle, [MarshalAs(UnmanagedType.LPUTF8Str)] string propertyNameUtf8, float value);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_GetFloat(uint materialHandle, [MarshalAs(UnmanagedType.LPUTF8Str)] string propertyNameUtf8, [Out] float[] outValue);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_SetVector(uint materialHandle, [MarshalAs(UnmanagedType.LPUTF8Str)] string propertyNameUtf8, float valueX, float valueY, float valueZ, float valueW);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_GetVector(uint materialHandle, [MarshalAs(UnmanagedType.LPUTF8Str)] string propertyNameUtf8, [Out] float[] outValues4);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_SetKeywordEnabled(uint materialHandle, [MarshalAs(UnmanagedType.LPUTF8Str)] string keywordUtf8, int isEnabled);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_IsKeywordEnabled(uint materialHandle, [MarshalAs(UnmanagedType.LPUTF8Str)] string keywordUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMaterial_ResolveVariantIndex(uint materialHandle);
	}
}
