using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// THE SCENE (objects, transforms, components, and the live counts and handles an editor reads), as the managed side calls it.
	///
	/// ONE MODULE PER FILE, NAMED AFTER THE FILE: this class is the whole INTEROP
	/// SURFACE of the feature, read in one place instead of looked up in a list
	/// hundreds of entries long. A caller names the MODULE - <c>SceneImpl.Vsp...</c> -
	/// rather than the one class every feature of the engine used to declare into.
	/// Each declaration mirrors ONE native export
	/// (<c>Interop/&lt;Feature&gt;Export.cpp</c>, part of the script backend's C ABI) with the same name and the same
	/// argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static class SceneImpl
	{
		/// <summary>
		/// The native library every declaration below binds to. Each module names it
		/// itself, so a module is read - and compiled - on its own.
		/// </summary>
		private const string LibraryName = "EngineHost";

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspObject_IsValid(uint handle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspObject_GetName(uint handle, byte[] bufferUtf8, int bufferCapacityBytes);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspObject_SetName(uint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string nameUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspGameObject_Create([MarshalAs(UnmanagedType.LPUTF8Str)] string nameUtf8);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspGameObject_Destroy(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspGameObject_GetTransform(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspGameObject_GetActiveSelf(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspGameObject_SetActiveSelf(uint gameObjectHandle, int isActive);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspGameObject_GetLayer(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspGameObject_SetLayer(uint gameObjectHandle, int layer);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspTransform_GetOwnerGameObject(uint transformHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetLocalPosition(uint transformHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_SetLocalPosition(uint transformHandle, float positionX, float positionY, float positionZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetLocalRotation(uint transformHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_SetLocalRotation(uint transformHandle, float rotationX, float rotationY, float rotationZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetLocalScale(uint transformHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_SetLocalScale(uint transformHandle, float scaleX, float scaleY, float scaleZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetWorldPosition(uint transformHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_SetWorldPosition(uint transformHandle, float positionX, float positionY, float positionZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetWorldRotation(uint transformHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetWorldScale(uint transformHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetLocalMatrix(uint transformHandle, [Out] float[] outMatrix16);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetWorldMatrix(uint transformHandle, [Out] float[] outMatrix16);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_GetWorldToLocalMatrix(uint transformHandle, [Out] float[] outMatrix16);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspTransform_GetParent(uint transformHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspTransform_SetParent(uint transformHandle, uint parentTransformHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspTransform_GetChildCount(uint transformHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspTransform_GetChild(uint transformHandle, int childIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspTransform_IsDirty(uint transformHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspTransform_ClearDirtyFlag(uint transformHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspComponent_GetOwnerGameObject(uint componentHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspComponent_IsEnabled(uint componentHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspComponent_SetEnabled(uint componentHandle, int isEnabled);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspComponent_IsRenderable(uint componentHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspComponent_SetRenderable(uint componentHandle, int isRenderable);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspComponent_GetRenderableCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspComponent_GetRenderableHandle(uint renderableIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveGameObjectCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetGameObjectHandle(uint gameObjectIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveTransformCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveComponentCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveCameraCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetCameraHandle(uint cameraIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveRigidbodyCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetRigidbodyHandle(uint rigidbodyIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetLiveColliderCount();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspScene_GetColliderHandle(uint colliderIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspComponent_GetMaterial(uint componentHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspComponent_SetMaterial(uint componentHandle, uint materialHandle);
	}
}