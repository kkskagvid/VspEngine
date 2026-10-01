using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// Raw P/Invoke bindings of the native mesh-filter API (VspMeshFilter_* in
	/// VspCore). <see cref="MeshFilter"/> is the managed facade meant to be used.
	/// </summary>
	internal static class MeshFilterApi
	{
		private const string LibraryName = "VspCore";

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshFilter_Create(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshFilter_Destroy(uint meshFilterHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshFilter_IsValid(uint meshFilterHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshFilter_GetMesh(uint meshFilterHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshFilter_SetMesh(uint meshFilterHandle, uint meshHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshFilter_IsEnabled(uint meshFilterHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshFilter_SetEnabled(uint meshFilterHandle, int isEnabled);
	}

	/// <summary>
	/// The mesh side of a drawable object: which geometry the object is made of.
	///
	/// A MeshFilter is a <see cref="Component"/> - it attaches to a
	/// <see cref="GameObject"/> with <see cref="Create"/> and lives in the same
	/// native component table as every other component - and it owns one thing:
	/// the <see cref="Mesh"/> it filters. The mesh itself is an object of its own,
	/// so two objects can filter the same geometry without copying it.
	///
	/// An object is drawn by a <see cref="MeshRenderer"/>, which draws THROUGH the
	/// filter of its own game object: giving an object a mesh is one line, and
	/// what draws it is the renderer next to it.
	/// </summary>
	public sealed class MeshFilter : Component
	{
		internal MeshFilter(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>
		/// Gives a game object a mesh filter (with no mesh yet). Returns null - with
		/// the reason in the engine log - when no game object was given or the object
		/// is gone; the engine's error rule is a logged empty result, not an
		/// exception.
		/// </summary>
		public static MeshFilter? Create(GameObject gameObject)
		{
			if (gameObject == null)
			{
				Debug.LogError("MeshFilter.Create: no game object was given.");
				return null;
			}

			uint nativeHandle = MeshFilterApi.VspMeshFilter_Create(gameObject.NativeHandle);
			return nativeHandle != 0 ? new MeshFilter(nativeHandle) : null;
		}

		/// <summary>True while the native component is still alive.</summary>
		public bool IsValid => MeshFilterApi.VspMeshFilter_IsValid(NativeHandle) != 0;

		/// <summary>
		/// The mesh the object is made of, or null while the filter names none. The
		/// wrapper is a reference handle: it keeps pointing at the mesh until that
		/// mesh is destroyed, at which point its own IsValid turns false.
		/// </summary>
		public Mesh? Mesh
		{
			get
			{
				uint meshHandle = MeshFilterApi.VspMeshFilter_GetMesh(NativeHandle);
				return meshHandle != 0 ? new Mesh(meshHandle) : null;
			}
			set => MeshFilterApi.VspMeshFilter_SetMesh(NativeHandle, value != null ? value.NativeHandle : 0u);
		}

		/// <summary>Releases the native component; the game object and the mesh stay.</summary>
		public void Destroy()
		{
			MeshFilterApi.VspMeshFilter_Destroy(NativeHandle);
			NativeHandle = 0;
		}
	}
}
