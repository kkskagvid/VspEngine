using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// CAMERAS (including the physical lens of Classes/Camera), as the managed side calls it.
	///
	/// ONE MODULE PER FILE, NAMED AFTER THE FILE: this class is the whole INTEROP
	/// SURFACE of the feature, read in one place instead of looked up in a list
	/// hundreds of entries long. A caller names the MODULE - <c>CameraImpl.Vsp...</c> -
	/// rather than the one class every feature of the engine used to declare into.
	/// Each declaration mirrors ONE native export
	/// (<c>Interop/&lt;Feature&gt;Export.cpp</c>, part of the script backend's C ABI) with the same name and the same
	/// argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static class CameraImpl
	{
		/// <summary>
		/// The native library every declaration below binds to. Each module names it
		/// itself, so a module is read - and compiled - on its own.
		/// </summary>
		private const string LibraryName = "EngineHost";

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspCamera_Create(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCamera_Destroy(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspCamera_GetGameObject(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCamera_GetProjectionMode(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetProjectionMode(uint cameraHandle, int projectionMode);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetFieldOfView(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetFieldOfView(uint cameraHandle, float fieldOfView);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetEffectiveFieldOfView(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetOrthographicSize(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetOrthographicSize(uint cameraHandle, float orthographicSize);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetNearClipPlane(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetNearClipPlane(uint cameraHandle, float nearClipPlane);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetFarClipPlane(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetFarClipPlane(uint cameraHandle, float farClipPlane);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetAspect(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetAspect(uint cameraHandle, float aspect);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetFocalLength(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetFocalLength(uint cameraHandle, float focalLength);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetSensorWidth(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetSensorWidth(uint cameraHandle, float sensorWidth);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetSensorHeight(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetSensorHeight(uint cameraHandle, float sensorHeight);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetAperture(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetAperture(uint cameraHandle, float aperture);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCamera_GetFocusDistance(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetFocusDistance(uint cameraHandle, float focusDistance);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_GetViewMatrix(uint cameraHandle, [Out] float[] outMatrix16);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_GetProjectionMatrix(uint cameraHandle, [Out] float[] outMatrix16);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_GetViewProjectionMatrix(uint cameraHandle, [Out] float[] outMatrix16);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_GetPosition(uint cameraHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCamera_IsMain(uint cameraHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCamera_SetIsMain(uint cameraHandle, int isMain);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetMainCamera();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspScene_SetMainCamera(uint cameraHandle);
	}
}