using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// SHADERS (the library and the compiled assets it hands out), as the managed side calls it.
	///
	/// ONE MODULE PER FILE, NAMED AFTER THE FILE: this class is the whole INTEROP
	/// SURFACE of the feature, read in one place instead of looked up in a list
	/// hundreds of entries long. A caller names the MODULE - <c>ShaderImpl.Vsp...</c> -
	/// rather than the one class every feature of the engine used to declare into.
	/// Each declaration mirrors ONE native export
	/// (<c>Interop/&lt;Feature&gt;Export.cpp</c>, part of the script backend's C ABI) with the same name and the same
	/// argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static class ShaderImpl
	{
		/// <summary>
		/// The native library every declaration below binds to. Each module names it
		/// itself, so a module is read - and compiled - on its own.
		/// </summary>
		private const string LibraryName = "EngineHost";

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspShaderAsset_Load(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string shaderNameUtf8,
			byte[] errorBufferUtf8,
			int errorBufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspShaderLibrary_SetShaderDirectory(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string? directoryUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetShaderName(uint shaderHandle, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetRenderQueue(uint shaderHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetVariantCount(uint shaderHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetVariantKey(uint shaderHandle, uint variantIndex, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetCompiledVariantIndex(uint shaderHandle, uint variantIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetStageReflectionSummary(uint shaderHandle, uint variantIndex, int stage, [Out] uint[] outValues);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPropertyCount(uint shaderHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetProperty(
			uint shaderHandle,
			uint propertyIndex,
			byte[] nameBufferUtf8,
			int nameBufferCapacityBytes,
			byte[] displayNameBufferUtf8,
			int displayNameBufferCapacityBytes,
			[Out] int[] outType,
			[Out] float[] outDefaults4);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetKeywordGroupCount(uint shaderHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetKeywordGroup(
			uint shaderHandle,
			uint groupIndex,
			byte[] nameBufferUtf8,
			int nameBufferCapacityBytes,
			[Out] int[] outKind,
			[Out] int[] outStrippable);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetKeywordGroupState(uint shaderHandle, uint groupIndex, uint stateIndex, byte[] bufferUtf8, int bufferCapacityBytes);

		// ---- One PASS of a shader ----
		// A shader may hold several Pass blocks and every one of them is a complete
		// pair of stages, so a pass-aware accessor is what lets a pipeline be built
		// per pass rather than only for the first one. A single-pass shader answers
		// these exactly as the pass-0 accessors above do.
		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPassCount(uint shaderHandle, uint variantIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPassName(uint shaderHandle, uint variantIndex, uint passIndex, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPassLightMode(uint shaderHandle, uint variantIndex, uint passIndex, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPassEntryPointName(uint shaderHandle, uint variantIndex, uint passIndex, int stage, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPassStageSpirvByteCount(uint shaderHandle, uint variantIndex, uint passIndex, int stage);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_CopyPassStageSpirv(uint shaderHandle, uint variantIndex, uint passIndex, int stage, [Out] byte[] buffer, uint bufferCapacity);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspShaderAsset_GetPassStageReflectionSummary(uint shaderHandle, uint variantIndex, uint passIndex, int stage, [Out] uint[] outValues);
	}
}