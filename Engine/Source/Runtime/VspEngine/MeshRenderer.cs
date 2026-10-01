using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// Raw P/Invoke bindings of the native mesh-renderer API (VspMeshRenderer_* in
	/// VspCore). <see cref="MeshRenderer"/> is the managed facade meant to be used.
	/// </summary>
	internal static class MeshRendererApi
	{
		private const string LibraryName = "VspCore";

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshRenderer_Create(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_Destroy(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_IsValid(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshRenderer_FindMeshFilter(uint gameObjectHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshRenderer_GetMaterial(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_SetMaterial(uint meshRendererHandle, uint materialHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshRenderer_GetMeshFilter(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_SetMeshFilter(uint meshRendererHandle, uint meshFilterHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspMeshRenderer_GetMesh(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_IsRenderable(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_SetRenderable(uint meshRendererHandle, int isRenderable);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_IsEnabled(uint meshRendererHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspMeshRenderer_SetEnabled(uint meshRendererHandle, int isEnabled);
	}

	/// <summary>
	/// The drawing side of a drawable object: the <see cref="Material"/> it is
	/// drawn with, the mesh it draws and the state the frame needs to draw it.
	///
	/// A MeshRenderer is a <see cref="Component"/> AND a renderable one: the engine
	/// marks it renderable when it is created, so the frame's draw list gathers it
	/// exactly like the engine's script components, and a render pipeline reads
	/// its material and its mesh:
	///
	///     uint materialHandle = NativeApi.VspComponent_GetMaterial(componentHandle);
	///     uint meshHandle = MeshRendererApi.VspMeshRenderer_GetMesh(componentHandle);
	///
	/// It draws THROUGH the <see cref="MeshFilter"/> of the same game object, so
	/// the object's geometry has one owner:
	///
	///     GameObject? cube = GameObject.Create("Cube");
	///     MeshFilter? filter = MeshFilter.Create(cube);
	///     filter.Mesh = Mesh.CreateCube(1.0f);
	///     MeshRenderer? renderer = MeshRenderer.Create(cube);   // binds the filter
	///     renderer.Material = Material.Create(shader);
	///
	/// A renderer whose filter names no mesh is still gathered - it simply has
	/// nothing to draw, which <see cref="Mesh"/> reports as null.
	/// </summary>
	public sealed class MeshRenderer : Component
	{
		internal MeshRenderer(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>
		/// Gives a game object a mesh renderer. A mesh filter the object already
		/// carries is bound automatically, so the usual "filter first, renderer
		/// second" order needs no extra call. Returns null - with the reason in the
		/// engine log - when no game object was given or the object is gone.
		/// </summary>
		public static MeshRenderer? Create(GameObject gameObject)
		{
			if (gameObject == null)
			{
				Debug.LogError("MeshRenderer.Create: no game object was given.");
				return null;
			}

			uint nativeHandle = MeshRendererApi.VspMeshRenderer_Create(gameObject.NativeHandle);
			return nativeHandle != 0 ? new MeshRenderer(nativeHandle) : null;
		}

		/// <summary>
		/// The mesh filter attached to a game object, or null when it has none (or
		/// when no game object was given, which is reported in the engine log).
		/// </summary>
		public static MeshFilter? FindMeshFilter(GameObject gameObject)
		{
			if (gameObject == null)
			{
				Debug.LogError("MeshRenderer.FindMeshFilter: no game object was given.");
				return null;
			}

			uint meshFilterHandle = MeshRendererApi.VspMeshRenderer_FindMeshFilter(gameObject.NativeHandle);
			return meshFilterHandle != 0 ? new MeshFilter(meshFilterHandle) : null;
		}

		/// <summary>
		/// The mesh a DRAW ITEM carries, addressed by its component handle: what a
		/// render pipeline holds after the engine gathered the frame's draw list
		/// (RenderDrawItem.ComponentHandle), rather than a MeshRenderer it built
		/// itself. Null when that component draws no mesh.
		/// </summary>
		public static Mesh? ResolveMesh(uint componentHandle)
		{
			uint meshHandle = MeshRendererApi.VspMeshRenderer_GetMesh(componentHandle);
			return meshHandle != 0 ? new Mesh(meshHandle) : null;
		}

		/// <summary>
		/// The material a DRAW ITEM carries, addressed by its component handle. This
		/// is the same value the draw item's own Material property reports
		/// (VspComponent_GetMaterial); it is here so a pipeline can read the mesh and
		/// the material of a draw item from one place.
		/// </summary>
		public static Material? ResolveMaterial(uint componentHandle)
		{
			uint materialHandle = MeshRendererApi.VspMeshRenderer_GetMaterial(componentHandle);
			return materialHandle != 0 ? new Material(materialHandle) : null;
		}

		/// <summary>True while the native component is still alive.</summary>
		public bool IsValid => MeshRendererApi.VspMeshRenderer_IsValid(NativeHandle) != 0;

		/// <summary>
		/// Material the object is drawn with, or null while it has none. This is the
		/// material a render pipeline reads for the draw.
		/// </summary>
		public Material? Material
		{
			get
			{
				uint materialHandle = MeshRendererApi.VspMeshRenderer_GetMaterial(NativeHandle);
				return materialHandle != 0 ? new Material(materialHandle) : null;
			}
			set => MeshRendererApi.VspMeshRenderer_SetMaterial(NativeHandle, value != null ? value.NativeHandle : 0u);
		}

		/// <summary>
		/// The mesh filter this renderer draws through, or null. Setting a filter of
		/// another game object is refused by the native side: a mesh is placed by
		/// the transform of the object whose filter names it.
		/// </summary>
		public MeshFilter? MeshFilter
		{
			get
			{
				uint meshFilterHandle = MeshRendererApi.VspMeshRenderer_GetMeshFilter(NativeHandle);
				return meshFilterHandle != 0 ? new MeshFilter(meshFilterHandle) : null;
			}
			set => MeshRendererApi.VspMeshRenderer_SetMeshFilter(NativeHandle, value != null ? value.NativeHandle : 0u);
		}

		/// <summary>
		/// The mesh this renderer draws: the one its filter names, or null when
		/// there is no filter or the filter names no mesh. A renderer without a mesh
		/// is still part of the draw list; a pipeline skips it.
		/// </summary>
		public Mesh? Mesh
		{
			get
			{
				uint meshHandle = MeshRendererApi.VspMeshRenderer_GetMesh(NativeHandle);
				return meshHandle != 0 ? new Mesh(meshHandle) : null;
			}
		}

		/// <summary>
		/// Whether the frame gathers this renderer. The engine sets it when the
		/// component is created; a game turns it off to keep an object alive without
		/// drawing it, and <see cref="Component.Enabled"/> is the other half of the
		/// same decision.
		/// </summary>
		public bool IsRenderable
		{
			get => MeshRendererApi.VspMeshRenderer_IsRenderable(NativeHandle) != 0;
			set => MeshRendererApi.VspMeshRenderer_SetRenderable(NativeHandle, value ? 1 : 0);
		}

		/// <summary>Releases the native component; the game object and the material stay.</summary>
		public void Destroy()
		{
			MeshRendererApi.VspMeshRenderer_Destroy(NativeHandle);
			NativeHandle = 0;
		}
	}
}
