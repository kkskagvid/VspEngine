// ---------------------------------------------------------------------------
// SkyboxCommon.hlsl - what Assembly/Library/ShaderLibrary/Runtime/Skybox.vsf declares.
//
// Each fullscreen vertex carries a world-space ray built from the projection
// and the camera axes. All three clip-space w values are 1, so interpolating
// unnormalized rays gives the direction at each pixel without camera parallax.
struct SkyboxVertexOutput
{
    float4 Position       : SV_Position;
    float3 WorldDirection : TEXCOORD0;
};

struct SkyboxFragmentInput
{
    float3 WorldDirection : TEXCOORD0;
};

// The engine's uniform-block vocabulary (CONSTANT_BUFFER / CONSTANT_BUFFER_END)
// is part of the builtin library, so it is included before the first block.
#include <Vsp/ConstantBuffer.hlsl>

// Per-draw constants: the engine's Sky block, the ONE uniform block this Pass
// declares besides the camera - so the engine puts it on its per-draw binding and
// binds it with the offset of THIS draw.
//
// Every member is a float4, so the block is naturally aligned and no offset is
// written: it is six 16-byte rows, 96 bytes in total, byte-identical to the
// managed SkyDrawConstants struct the pipeline fills it with.
//
// Every colour here is an sRGB value the shader writes straight into the
// back buffer, exactly like the demo's other shaders: the swapchain image is a
// non-linear UNORM format, so nothing converts between the two on the way out.
CONSTANT_BUFFER(PreDraw)
    float4 ZenithColor;    // offset 0   rgb = the colour overhead, a = unused
    float4 HorizonColor;   // offset 16  rgb = the colour at eye level, a = unused
    float4 GroundColor;    // offset 32  rgb = the colour below the horizon, a = unused
    float4 SunDirection;   // offset 48  xyz = the direction TOWARDS the sun, w = intensity
    float4 SunColor;       // offset 64  rgb = the sun's colour, a = cosine of its angular radius
    float4 SkyShape;       // offset 80  x = zenith falloff, y = below-horizon falloff, z = glow falloff
CONSTANT_BUFFER_END

// Keep the shared PerCamera layout. Only the view axes and projection scales
// contribute to the sky direction.
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END

// The builtin library brings the constants and the small vector helpers
// (SafeNormalize, Remap, ...).
#include <Vsp/Common.hlsl>
