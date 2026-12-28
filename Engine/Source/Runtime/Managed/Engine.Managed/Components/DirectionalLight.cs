using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine
{
	/// <summary>
	/// A DIRECTIONAL LIGHT: the sun of a scene.
	///
	/// WHAT MAKES IT DIRECTIONAL, and what the native side (Classes/DirectionalLight)
	/// therefore stores:
	///
	///   * every ray of the light travels the SAME direction, so there is one
	///     direction and no ray origin - a light component carries no position;
	///   * nothing attenuates with distance, so there is no range and no falloff;
	///   * it illuminates the whole scene, so there is no bounds test either.
	///
	/// The light is aimed by the ROTATION of the game object it belongs to while
	/// <see cref="UseTransformRotation"/> is true - the object's forward (its local
	/// -Z) is the direction every ray travels, which is how a sun is aimed by
	/// turning a transform - and by <see cref="Direction"/> itself when it is not.
	///
	/// ONE LIGHT LIGHTS THE FRAME. The scene has at most one MAIN directional light
	/// (<see cref="Main"/>, <see cref="IsMain"/>) and it is the one the engine writes
	/// into the frame's lighting block, so two lights can never disagree about which
	/// way the sun points. The first light created becomes the main one, and a scene
	/// with no light at all is drawn unlit.
	///
	/// Nothing here throws: a call that cannot be answered is reported in the engine
	/// log and returns the empty value.
	/// </summary>
	public sealed class DirectionalLight : Component
	{
		// Scratch buffers the native getters fill; kept per instance so reading a
		// light's direction or colour allocates nothing.
		private readonly float[] xyzScratch = new float[3];
		private readonly float[] rgbScratch = new float[3];

		internal DirectionalLight(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>
		/// Gives a game object a directional light. The first light of a scene that
		/// has none becomes the scene's MAIN light, so creating one is enough to light
		/// a scene. Returns null - with the reason in the engine log - when no game
		/// object was given or the object is gone.
		/// </summary>
		public static DirectionalLight? Create(GameObject gameObject)
		{
			if (gameObject == null)
			{
				Debug.LogError("DirectionalLight.Create: no game object was given.");
				return null;
			}

			uint nativeHandle = DirectionalLightImpl.VspDirectionalLight_Create(gameObject.NativeHandle);
			return nativeHandle != 0 ? new DirectionalLight(nativeHandle) : null;
		}

		/// <summary>Every directional light of the scene that takes part in a frame, in scene order.</summary>
		public static DirectionalLight[] All()
		{
			int lightCount = (int)DirectionalLightImpl.VspScene_GetLiveDirectionalLightCount();
			DirectionalLight[] lights = new DirectionalLight[lightCount];
			int liveLightCount = 0;
			for (uint lightIndex = 0; lightIndex < (uint)lightCount; ++lightIndex)
			{
				uint lightHandle = DirectionalLightImpl.VspScene_GetDirectionalLightHandle(lightIndex);
				if (lightHandle != 0)
				{
					lights[liveLightCount] = new DirectionalLight(lightHandle);
					++liveLightCount;
				}
			}

			if (liveLightCount != lightCount)
			{
				// The scene reported one that stopped resolving between the two calls;
				// the array is trimmed rather than carrying a slot that is not a light.
				Array.Resize(ref lights, liveLightCount);
			}
			return lights;
		}

		/// <summary>
		/// The scene's MAIN directional light, or null while none is selected. A scene
		/// with no main light is lit by nothing, which is a real state rather than an
		/// error.
		/// </summary>
		public static DirectionalLight? GetMainLight()
		{
			uint lightHandle = DirectionalLightImpl.VspScene_GetMainDirectionalLight();
			return lightHandle != 0 ? new DirectionalLight(lightHandle) : null;
		}

		/// <summary>
		/// The scene's main light. Setting null clears the selection, which leaves the
		/// scene unlit; setting a light makes it the only main one, because a scene has
		/// one sun.
		/// </summary>
		public static DirectionalLight? Main
		{
			get => GetMainLight();
			set
			{
				uint lightHandle = value != null ? value.NativeHandle : 0u;
				if (DirectionalLightImpl.VspScene_SetMainDirectionalLight(lightHandle) == 0)
				{
					Debug.LogError("DirectionalLight.Main: the light could not be made the scene's main light.");
				}
			}
		}

		/// <summary>
		/// The direction the light TRAVELS in world space: the owner's forward while
		/// <see cref="UseTransformRotation"/> is true, otherwise the stored direction.
		/// Setting it stores a unit vector - a vector of no length is refused (with the
		/// reason logged) and the light keeps the direction it had.
		/// </summary>
		public Vector3 Direction
		{
			get
			{
				DirectionalLightImpl.VspDirectionalLight_GetDirection(NativeHandle, xyzScratch);
				return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
			}
			set => DirectionalLightImpl.VspDirectionalLight_SetDirection(NativeHandle, value.X, value.Y, value.Z);
		}

		/// <summary>
		/// Whether the light is aimed by the rotation of the object it belongs to. True
		/// by default: turning the object turns the sun.
		/// </summary>
		public bool UseTransformRotation
		{
			get => DirectionalLightImpl.VspDirectionalLight_IsUsingTransformRotation(NativeHandle) != 0;
			set => DirectionalLightImpl.VspDirectionalLight_SetUseTransformRotation(NativeHandle, value ? 1 : 0);
		}

		/// <summary>
		/// The light's colour, as the linear RGB a shader's lighting block reads. The
		/// alpha is not part of a light: it is stored as 1.
		/// </summary>
		public Color Color
		{
			get
			{
				DirectionalLightImpl.VspDirectionalLight_GetColor(NativeHandle, rgbScratch);
				return new Color(rgbScratch[0], rgbScratch[1], rgbScratch[2]);
			}
			set => DirectionalLightImpl.VspDirectionalLight_SetColor(NativeHandle, value.R, value.G, value.B);
		}

		/// <summary>
		/// How strong the light is. The intensity is what the frame's lighting block
		/// carries: it does NOT fall off with distance, because a directional light has
		/// no distance from anything. Zero (or less) is a light that lights nothing.
		/// </summary>
		public float Intensity
		{
			get => DirectionalLightImpl.VspDirectionalLight_GetIntensity(NativeHandle);
			set => DirectionalLightImpl.VspDirectionalLight_SetIntensity(NativeHandle, value);
		}

		/// <summary>Whether this light is the scene's main light.</summary>
		public bool IsMain
		{
			get => DirectionalLightImpl.VspDirectionalLight_IsMain(NativeHandle) != 0;
			set => DirectionalLightImpl.VspDirectionalLight_SetMain(NativeHandle, value ? 1 : 0);
		}

		/// <summary>Releases the native light component; the game object stays.</summary>
		public void Destroy()
		{
			DirectionalLightImpl.VspDirectionalLight_Destroy(NativeHandle);
			NativeHandle = 0;
		}

		/// <summary>
		/// The light a frame is lit by, resolved the way the engine's VspLighting block
		/// reads it: xyz of the direction the light travels plus its intensity in w,
		/// and the linear RGB colour. False - with both outputs zero - when the light
		/// contributes nothing (an intensity of zero) or the handle is not a live light.
		///
		/// It is the ENGINE that uses this once per frame (RenderPipelineManager); a
		/// game reads the light through the properties above.
		/// </summary>
		internal static bool TryResolveFrameLight(
			uint directionalLightHandle,
			float[] outDirectionIntensity4,
			float[] outColorRgb3)
		{
			if (directionalLightHandle == 0 || outDirectionIntensity4 == null || outColorRgb3 == null)
			{
				return false;
			}

			return DirectionalLightImpl.VspDirectionalLight_ResolveFrameLight(
				directionalLightHandle, outDirectionIntensity4, outColorRgb3) != 0;
		}
	}
}
