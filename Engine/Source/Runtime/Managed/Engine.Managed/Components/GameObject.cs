using System;

namespace VspEngine
{
	/// <summary>
	/// A scene object. The managed instance is a reference handle: the object's
	/// name, activation state, layer, transform and components all live in the
	/// native scene, and every property here forwards to them.
	///
	/// Objects form a hierarchy through their transforms
	/// (<see cref="Transform.SetParent(Transform?, bool)"/>), which is what turns
	/// local coordinates into world coordinates.
	/// </summary>
	public class GameObject : Object
	{
		private Transform? cachedTransform;

		internal GameObject(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>Creates a new native scene object and wraps its handle.</summary>
		public static GameObject? Create(string name)
		{
			uint nativeHandle = SceneImpl.VspGameObject_Create(name);
			return nativeHandle != 0 ? new GameObject(nativeHandle) : null;
		}

		/// <summary>
		/// The object a scene handle names, or null when there is none: 0 is "no
		/// object", and a handle whose transform is gone names an object that no
		/// longer exists.
		///
		/// A handle is what a scene walk, the hierarchy and a selection carry, and
		/// the editor is a SEPARATE assembly - it cannot reach the engine's internal
		/// constructor - so this is how a caller turns a selection back into
		/// something it can read and edit.
		/// </summary>
		public static GameObject? FromHandle(uint nativeHandle)
		{
			if (nativeHandle == 0u || SceneImpl.VspGameObject_GetTransform(nativeHandle) == 0u)
			{
				return null;
			}
			return new GameObject(nativeHandle);
		}

		/// <summary>Whether this object itself is active (ignores its parents).</summary>
		public bool ActiveSelf
		{
			get => SceneImpl.VspGameObject_GetActiveSelf(NativeHandle) != 0;
			set => SceneImpl.VspGameObject_SetActiveSelf(NativeHandle, value ? 1 : 0);
		}

		/// <summary>Layer index the object belongs to (used for filtering).</summary>
		public int Layer
		{
			get => SceneImpl.VspGameObject_GetLayer(NativeHandle);
			set => SceneImpl.VspGameObject_SetLayer(NativeHandle, value);
		}

		/// <summary>The transform every game object owns.</summary>
		public Transform Transform
		{
			get
			{
				if (cachedTransform == null)
				{
					cachedTransform = new Transform(SceneImpl.VspGameObject_GetTransform(NativeHandle));
				}
				return cachedTransform;
			}
		}

		/// <summary>True while the object still owns a live transform.</summary>
		public bool HasValidTransform => SceneImpl.VspGameObject_GetTransform(NativeHandle) != 0;

		/// <summary>
		/// The game object this one is parented to, or null when it is a scene
		/// root. The link lives on the transform, so this follows it.
		/// </summary>
		public GameObject? Parent
		{
			get
			{
				uint transformHandle = SceneImpl.VspGameObject_GetTransform(NativeHandle);
				if (transformHandle == 0)
				{
					return null;
				}

				uint parentTransformHandle = SceneImpl.VspTransform_GetParent(transformHandle);
				if (parentTransformHandle == 0)
				{
					return null;
				}

				uint parentGameObjectHandle = SceneImpl.VspTransform_GetOwnerGameObject(parentTransformHandle);
				return parentGameObjectHandle != 0 ? new GameObject(parentGameObjectHandle) : null;
			}
		}

		/// <summary>The object's mesh renderer, if present.</summary>
		public MeshRenderer? Renderer
		{
			get
			{
				uint handle = SceneImpl.VspGameObject_FindComponent(NativeHandle, 3, 0);
				return handle == 0 ? null : new MeshRenderer(handle);
			}
		}

		/// <summary>The attached light, including lights on inactive objects.</summary>
		public DirectionalLight? DirectionalLight
		{
			get
			{
				uint handle = SceneImpl.VspGameObject_FindComponent(NativeHandle, 4, 0);
				return handle == 0 ? null : new DirectionalLight(handle);
			}
		}

		public bool AttachScript(string typeName, bool enabled = true)
		{
			if (string.IsNullOrWhiteSpace(typeName) || typeName.Contains('\0')) return false;
			uint handle = SceneImpl.VspGameObject_AttachScript(NativeHandle, typeName);
			if (handle == 0) return false;
			SceneImpl.VspComponent_SetEnabled(handle, enabled ? 1 : 0);
			return true;
		}

		/// <summary>Removes one script in the order shown in the scene record.</summary>
		public bool DetachScript(uint index) => SceneImpl.VspGameObject_DetachScript(NativeHandle, index) != 0;

		public bool SetAttachedScriptEnabled(uint index, bool enabled)
		{
			uint handle = SceneImpl.VspGameObject_FindComponent(NativeHandle, 1, index);
			if (handle == 0) return false;
			SceneImpl.VspComponent_SetEnabled(handle, enabled ? 1 : 0);
			return true;
		}

		internal void CaptureScripts(SceneObjectRecord record)
		{
			for (uint i = 0; ; ++i)
			{
				uint handle = SceneImpl.VspGameObject_FindComponent(NativeHandle, 1, i);
				if (handle == 0) return;
				int length = SceneImpl.VspComponent_GetScriptType(handle, null, 0);
				byte[] name = new byte[length + 1];
				SceneImpl.VspComponent_GetScriptType(handle, name, name.Length);
				record.Components.Add(new SceneComponentRecord
				{
					ComponentType = SceneComponentRecord.ScriptType,
					ScriptTypeName = System.Text.Encoding.UTF8.GetString(name, 0, length),
					Enabled = SceneImpl.VspComponent_IsEnabled(handle) != 0
				});
			}
		}

		public void Destroy()
		{
			SceneImpl.VspGameObject_Destroy(NativeHandle);
			NativeHandle = 0;
			cachedTransform = null;
		}
	}
}
