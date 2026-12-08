using System;
using System.Runtime.InteropServices;

namespace VspEngine.UI.Native
{
	/// <summary>
	/// The P/Invoke declarations of the native UI module. They live in
	/// Engine.Managed because this assembly is the SOLE P/Invoke exit of the
	/// project; Engine.Managed.UI (the UI wrapper) calls them through the
	/// internal bridge below and declares no DllImport of its own.
	///
	/// The native side owns the retained widget tree (LayoutHandle = uint64 with
	/// a generation counter), the layout engine, the DrawList and the event
	/// queue. Strings cross the boundary as UTF-8 bytes in a native character
	/// pool addressed by offset+length - never as managed strings or STL - and
	/// every entry point is C ABI + POD.
	/// </summary>
	internal static class UiNativeApi
	{

		// -------- Retained layout ----------------------------------------
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern ulong VspLayout_Create(ulong parent, uint widgetType);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_Destroy(ulong handle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_IsValid(ulong handle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern ulong VspLayout_GetRoot();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_GetWidgetCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern ulong VspLayout_GetWidgetAt(int index);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspLayout_Clear();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_AppendText(byte[] utf8, int byteCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_SetPropertyFloat(ulong handle, uint propertyId, float value);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_SetPropertyInt(ulong handle, uint propertyId, int value);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_SetPropertyColor(ulong handle, float r, float g, float b, float a);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_SetPropertyText(ulong handle, uint textOffset, uint textLength);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_ApplyUpdates();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_Layout(float width, float height);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_GetBounds(ulong handle, [Out] float[] outXywh);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspLayout_HitTest(float x, float y, out ulong outHandle);

		// -------- Immediate mode / frame --------------------------------
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_BeginFrame(float width, float height);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_SubmitFrame();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspUI_PushRect(
			float x, float y, float width, float height,
			float r, float g, float b, float a, float cornerRadius);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_PushText(
			uint fontHandle, float x, float y, float width, float height,
			float r, float g, float b, float a, byte[] utf8, int byteCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspUI_PushTexture(
			uint textureId, float x, float y, float width, float height,
			float r, float g, float b, float a,
			float u0, float v0, float u1, float v1);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspUI_PushClipRect(float x, float y, float width, float height);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspUI_PopClipRect();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern IntPtr VspUI_GetDrawList();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_GetDrawListCommandCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspUI_SetBuildLayoutDrawList(int enabled);

		// -------- Events -------------------------------------------------
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_PushPointerEvent(uint eventType, float x, float y, uint button);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_PopEvent(out NativeUiEvent outEvent);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspUI_GetPendingEventCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern ulong VspUI_GetHoveredWidget();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern ulong VspUI_GetPressedWidget();

		// -------- POD layouts (must match Interop/Src/UiExport.cpp) ------
		[StructLayout(LayoutKind.Sequential)]
		internal struct NativeUiEvent
		{
			public uint EventType;
			public uint Button;
			public ulong Widget;
			public float X;
			public float Y;
		}

		[StructLayout(LayoutKind.Sequential)]
		internal struct NativeUiDrawList
		{
			public IntPtr Commands;
			public uint CommandCount;
			public uint ClipDepth;
			public IntPtr TextPool;
			public uint TextPoolByteCount;
			public uint Reserved;
		}

		internal static NativeUiDrawList ReadDrawList()
		{
			IntPtr pointer = VspUI_GetDrawList();
			return pointer == IntPtr.Zero
				? default
				: Marshal.PtrToStructure<NativeUiDrawList>(pointer);
		}
	}
}
