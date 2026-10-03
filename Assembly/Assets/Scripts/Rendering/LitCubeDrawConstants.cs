using System.Numerics;
using System.Runtime.InteropServices;

namespace Assembly.Rendering
{
	/// <summary>
	/// The per-draw constant block the demo's 3D shader declares: where THIS draw
	/// is. Neither the light nor the material is here - the light is the frame's
	/// (<see cref="VspEngine.Rendering.RenderSettings.LightDirection"/>, the
	/// VspLighting block) and the material travels in its own block
	/// (<see cref="LitCubeMaterialConstants"/>, the VspPerMaterial block), which the
	/// engine binds with the draw's own offset.
	///
	/// The layout must stay identical to the VspPreDraw block in
	/// Assembly/Assets/Shaders/LitCubeCommon.hlsl - the reflection HLSLCC produced for
	/// that block is what the engine checks the block it binds against.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	internal struct LitCubeDrawConstants
	{
		public Matrix4x4 WorldMatrix;    // offset 0   (row_major in the shader)
		public Vector4 AmbientColor;     // offset 64  (rgb = ambient fill, a = unused)
	}

	/// <summary>
	/// The material block of one draw: what it is made of, as the shader's
	/// VspPerMaterial block declares it. The engine gives every draw its own slot in
	/// the frame's material buffer and binds it with that draw's dynamic offset, so
	/// the same material set for two draws is two slots of the same bytes.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	internal struct LitCubeMaterialConstants
	{
		public Vector4 BaseColor;        // the material's colour
	}
}
