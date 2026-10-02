// ---------------------------------------------------------------------------
// SkyboxCommon.hlsl - what Engine/Shaders/Runtime/Skybox.vsf declares.
//
// The sky needs NO geometry. A box, a sphere or a cube map would all be ways of
// answering one question - "which direction does this pixel look along?" - so
// this shader asks it directly: it draws ONE fullscreen triangle (three
// vertices, no vertex buffer, no index buffer) and every fragment reconstructs
// the world direction of the ray through its pixel from the ENGINE's camera
// block. The colour is then a pure function of that direction, which is what
// makes a sky a sky: it never moves with the camera, only with where the camera
// LOOKS.
//
//   vertex    builds the three clip-space corners of the fullscreen triangle
//             from SV_VertexID and passes the clip position on;
//   fragment  turns that clip position back into a view direction with the
//             camera's projection matrix, rotates it into the world with the
//             camera-to-world matrix, and shades the gradient and the sun.
//
// The reconstruction reads the camera the RENDER PIPELINE handed to the frame
// (CommandBuffer.SetCamera), so the sky can never disagree with the scene about
// where the camera is or which way it looks.
//
// NOTE: no resource names a binding and none is a push constant. The ENGINE
// decides where every resource lives and HLSLCC applies that decision to the
// compiled SPIR-V, so a shader only says WHICH resource it uses, never where it
// sits.
//
// The Vulkan HLSL namespace (vk::) is injected by HLSLCC before this file is
// preprocessed. The engine's uniform-block vocabulary is NOT injected: the
// builtin header included below brings CONSTANT_BUFFER / CONSTANT_BUFFER_END,
// and a block is opened with it before it is used.
// ---------------------------------------------------------------------------

// What the vertex stage hands to the rasterizer. SV_Position is the built-in
// clip-space position; the clip position travels on as an interpolated value,
// because only the FRAGMENT stage knows which pixel it is shading.
//
// A fullscreen triangle has no vertex inputs at all: the three corners come
// from the vertex index, which is why the pipeline declares no vertex
// attributes and the draw binds no vertex buffer. Its interface is therefore
// one semantic on the way out and the same one on the way in.
struct SkyboxVertexOutput
{
    float4 Position     : SV_Position;
    float2 ClipPosition : TEXCOORD0;
};

// The fragment stage reads the interpolated clip position; SV_Position is not
// needed, because the interpolated value is already the position between the
// triangle's corners.
struct SkyboxFragmentInput
{
    float2 ClipPosition : TEXCOORD0;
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
CONSTANT_BUFFER_END(PreDraw)

// Per-frame camera: a uniform buffer the ENGINE fills from the camera the render
// pipeline handed to the frame. The block is opened with the engine's own name
// (Camera), which is what puts it on the frame's binding rather than on the
// draw's, and the sky's VERTEX stage declares it too so its own triangle can be
// built without a vertex buffer.
//
// The matrices are column major, which is what the engine writes, so a world
// position becomes clip space with mul(matrix, vector).
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END(PerCamera)

// The builtin library brings the constants and the small vector helpers
// (SafeNormalize, Remap, ...).
#include <Vsp/Common.hlsl>
