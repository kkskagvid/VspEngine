using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// DIRECTIONAL LIGHTS (Classes/DirectionalLight in EngineHost), as the managed side calls it.
	///
	/// ONE MODULE PER FILE, NAMED AFTER THE FILE: this class is the whole INTEROP
	/// SURFACE of the feature, read in one place instead of looked up in a list
	/// hundreds of entries long. A caller names the MODULE -
	/// <c>DirectionalLightImpl.Vsp...</c> - and each declaration mirrors ONE native
	/// export (<c>Interop/DirectionalLightExport.cpp</c>, part of the script backend's C ABI) with the same name and
	/// the same argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static class DirectionalLightImpl
	{
		/// <summary>
		/// The native library every declaration below binds to. Each module names it
		/// itself, so a module is read - and compiled - on its own.
		/// </summary>
		private const string LibraryName = "EngineHost";

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspDirectionalLight_Create(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspDirectionalLight_Destroy(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspDirectionalLight_IsValid(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspDirectionalLight_GetGameObject(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspDirectionalLight_IsEnabled(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_SetEnabled(uint directionalLightHandle, int isEnabled);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_SetDirection(uint directionalLightHandle, float directionX, float directionY, float directionZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_GetDirection(uint directionalLightHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_SetUseTransformRotation(uint directionalLightHandle, int useTransformRotation);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspDirectionalLight_IsUsingTransformRotation(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_SetColor(uint directionalLightHandle, float colorRed, float colorGreen, float colorBlue);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_GetColor(uint directionalLightHandle, [Out] float[] outRgb);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_SetIntensity(uint directionalLightHandle, float intensity);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspDirectionalLight_GetIntensity(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspDirectionalLight_SetMain(uint directionalLightHandle, int isMain);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspDirectionalLight_IsMain(uint directionalLightHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspDirectionalLight_ResolveFrameLight(uint directionalLightHandle, [Out] float[] outDirectionIntensity4, [Out] float[] outColorRgb3);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveDirectionalLightCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetDirectionalLightHandle(uint lightIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetMainDirectionalLight();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspScene_SetMainDirectionalLight(uint directionalLightHandle);
	}
}