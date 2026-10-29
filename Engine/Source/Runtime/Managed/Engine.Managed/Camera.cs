using System;
using System.Numerics;

namespace VspEngine
{
	/// <summary>How a camera turns the scene into clip space.</summary>
	public enum CameraProjectionMode
	{
		/// <summary>A box: things keep their size however far away they are.</summary>
		Orthographic = 0,

		/// <summary>A pyramid described by a vertical field of view.</summary>
		Perspective = 1,

		/// <summary>A pyramid described by a real lens: focal length and sensor.</summary>
		Physical = 2,
	}

	/// <summary>
	/// Reference handle for a native camera. A camera belongs to a game object,
	/// and that object's transform is where the camera is and which way it looks
	/// (down its local -Z, with +Y up).
	///
	/// The projection settings - and the lens a <see cref="CameraProjectionMode.Physical"/>
	/// camera is described by - live in the native scene; the matrices follow from
	/// them and from the transform, so nothing here can go stale.
	///
	/// A render pipeline renders from a camera by handing it to the frame:
	/// <c>context.SetCamera(camera)</c>, which is what fills the engine's camera
	/// uniform buffer (the block a shader reads as "CameraUniformBuffer").
	/// </summary>
	public sealed class Camera : Object
	{
		private readonly float[] xyzScratch = new float[3];
		private readonly float[] matrixScratch = new float[16];

		internal Camera(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>
		/// Creates a camera on a game object. Returns null - with the reason in the
		/// engine log - when no game object was given or the object is gone.
		/// </summary>
		public static Camera? Create(GameObject gameObject)
		{
			if (gameObject == null)
			{
				Debug.LogError("Camera.Create: no game object was given.");
				return null;
			}

			uint nativeHandle = CameraImpl.VspCamera_Create(gameObject.NativeHandle);
			return nativeHandle != 0 ? new Camera(nativeHandle) : null;
		}

		/// <summary>Every camera of the scene, in the order the scene stores them.</summary>
		public static Camera[] All()
		{
			int cameraCount = (int)SceneImpl.VspScene_GetLiveCameraCount();
			System.Collections.Generic.List<Camera> cameras = new System.Collections.Generic.List<Camera>(cameraCount);
			for (uint cameraIndex = 0; cameraIndex < cameraCount; ++cameraIndex)
			{
				uint cameraHandle = SceneImpl.VspScene_GetCameraHandle(cameraIndex);
				if (cameraHandle != 0)
				{
					cameras.Add(new Camera(cameraHandle));
				}
			}
			return cameras.ToArray();
		}

		/// <summary>
		/// The scene's MAIN camera, or null while none was selected.
		///
		/// It is a SELECTION and not "the first camera the scene happens to hold": a
		/// scene can have several cameras (a surveillance view, a mirror, a tool's own
		/// view) and only one of them is what the scene is rendered through. A scene
		/// with no main camera is a frame nobody looks at, which is a real state
		/// rather than an error - the editor's Game view draws nothing in it.
		/// </summary>
		public static Camera? GetMainCamera()
		{
			uint mainCameraHandle = CameraImpl.VspScene_GetMainCamera();
			return mainCameraHandle != 0 ? new Camera(mainCameraHandle) : null;
		}

		/// <summary>
		/// The scene's main camera. Setting null clears the selection (the scene then
		/// renders nothing); setting a camera makes it the only main one, because one
		/// frame is looked at through one camera.
		/// </summary>
		public static Camera? Main
		{
			get => GetMainCamera();
			set
			{
				if (value == null)
				{
					CameraImpl.VspScene_SetMainCamera(0u);
					return;
				}

				if (CameraImpl.VspScene_SetMainCamera(value.NativeHandle) == 0)
				{
					Debug.LogError("Camera.Main: the camera could not be made the scene's main camera.");
				}
			}
		}

		/// <summary>
		/// Whether this camera is the scene's main camera. Setting it true makes this
		/// camera the main one; setting it false clears the selection only when this
		/// camera is the one that holds it.
		/// </summary>
		public bool IsMain
		{
			get => CameraImpl.VspCamera_IsMain(NativeHandle) != 0;
			set => CameraImpl.VspCamera_SetIsMain(NativeHandle, value ? 1 : 0);
		}

		/// <summary>The game object the camera belongs to (its transform is the view).</summary>
		public GameObject? OwnerGameObject
		{
			get
			{
				uint gameObjectHandle = CameraImpl.VspCamera_GetGameObject(NativeHandle);
				return gameObjectHandle != 0 ? new GameObject(gameObjectHandle) : null;
			}
		}

		/// <summary>How the camera projects the scene.</summary>
		public CameraProjectionMode ProjectionMode
		{
			get => (CameraProjectionMode)CameraImpl.VspCamera_GetProjectionMode(NativeHandle);
			set => CameraImpl.VspCamera_SetProjectionMode(NativeHandle, (int)value);
		}

		/// <summary>Vertical field of view in degrees (perspective cameras).</summary>
		public float FieldOfView
		{
			get => CameraImpl.VspCamera_GetFieldOfView(NativeHandle);
			set => CameraImpl.VspCamera_SetFieldOfView(NativeHandle, value);
		}

		/// <summary>
		/// The vertical field of view the camera actually works out to: the
		/// configured one, or the one a physical camera's lens produces.
		/// </summary>
		public float EffectiveFieldOfView => CameraImpl.VspCamera_GetEffectiveFieldOfView(NativeHandle);

		/// <summary>Half the height the camera sees, in world units (orthographic).</summary>
		public float OrthographicSize
		{
			get => CameraImpl.VspCamera_GetOrthographicSize(NativeHandle);
			set => CameraImpl.VspCamera_SetOrthographicSize(NativeHandle, value);
		}

		public float NearClipPlane
		{
			get => CameraImpl.VspCamera_GetNearClipPlane(NativeHandle);
			set => CameraImpl.VspCamera_SetNearClipPlane(NativeHandle, value);
		}

		public float FarClipPlane
		{
			get => CameraImpl.VspCamera_GetFarClipPlane(NativeHandle);
			set => CameraImpl.VspCamera_SetFarClipPlane(NativeHandle, value);
		}

		/// <summary>Width / height of the viewport; 0 follows the render target.</summary>
		public float Aspect
		{
			get => CameraImpl.VspCamera_GetAspect(NativeHandle);
			set => CameraImpl.VspCamera_SetAspect(NativeHandle, value);
		}

		// -------- The lens, for a physical camera --------

		/// <summary>Focal length of the lens, in millimetres.</summary>
		public float FocalLength
		{
			get => CameraImpl.VspCamera_GetFocalLength(NativeHandle);
			set => CameraImpl.VspCamera_SetFocalLength(NativeHandle, value);
		}

		/// <summary>Width of the film back, in millimetres (36 for full frame).</summary>
		public float SensorWidth
		{
			get => CameraImpl.VspCamera_GetSensorWidth(NativeHandle);
			set => CameraImpl.VspCamera_SetSensorWidth(NativeHandle, value);
		}

		/// <summary>Height of the film back, in millimetres (24 for full frame).</summary>
		public float SensorHeight
		{
			get => CameraImpl.VspCamera_GetSensorHeight(NativeHandle);
			set => CameraImpl.VspCamera_SetSensorHeight(NativeHandle, value);
		}

		/// <summary>Aperture as an f-number; 0 means "no depth of field".</summary>
		public float Aperture
		{
			get => CameraImpl.VspCamera_GetAperture(NativeHandle);
			set => CameraImpl.VspCamera_SetAperture(NativeHandle, value);
		}

		/// <summary>Distance the lens is focused at, in world units.</summary>
		public float FocusDistance
		{
			get => CameraImpl.VspCamera_GetFocusDistance(NativeHandle);
			set => CameraImpl.VspCamera_SetFocusDistance(NativeHandle, value);
		}

		// -------- Matrices --------

		/// <summary>Takes a world point into the camera's view space.</summary>
		public Matrix4x4 ViewMatrix
		{
			get
			{
				CameraImpl.VspCamera_GetViewMatrix(NativeHandle, matrixScratch);
				return ToMatrix4x4(matrixScratch);
			}
		}

		/// <summary>Takes a view point into Vulkan clip space.</summary>
		public Matrix4x4 ProjectionMatrix
		{
			get
			{
				CameraImpl.VspCamera_GetProjectionMatrix(NativeHandle, matrixScratch);
				return ToMatrix4x4(matrixScratch);
			}
		}

		/// <summary>Takes a world point into Vulkan clip space.</summary>
		public Matrix4x4 ViewProjectionMatrix
		{
			get
			{
				CameraImpl.VspCamera_GetViewProjectionMatrix(NativeHandle, matrixScratch);
				return ToMatrix4x4(matrixScratch);
			}
		}

		/// <summary>Where the camera is, in world space.</summary>
		public Vector3 Position
		{
			get
			{
				CameraImpl.VspCamera_GetPosition(NativeHandle, xyzScratch);
				return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
			}
		}

		public void Destroy()
		{
			CameraImpl.VspCamera_Destroy(NativeHandle);
			NativeHandle = 0;
		}

		/// <summary>
		/// Turns the native column-major array into a <see cref="Matrix4x4"/>
		/// (which stores rows): element (row, column) sits at column * 4 + row.
		/// </summary>
		private static Matrix4x4 ToMatrix4x4(float[] columnMajorValues)
		{
			return new Matrix4x4(
				columnMajorValues[0], columnMajorValues[4], columnMajorValues[8], columnMajorValues[12],
				columnMajorValues[1], columnMajorValues[5], columnMajorValues[9], columnMajorValues[13],
				columnMajorValues[2], columnMajorValues[6], columnMajorValues[10], columnMajorValues[14],
				columnMajorValues[3], columnMajorValues[7], columnMajorValues[11], columnMajorValues[15]);
		}
	}
}