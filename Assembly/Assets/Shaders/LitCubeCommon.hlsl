// ---------------------------------------------------------------------------
// Shared declarations of the demo's 3D shader.
//
// The Pass block of LitCube.vsf includes this file, so the entry points stay
// readable and the declarations can be shared with another pass or shader.
//
// The demo draws one lit, per-face colored cube. Every draw carries its own
// world matrix and its own material values in the engine's per-draw constant
// block, plus a single directional light shining STRAIGHT DOWN (its travel
// direction is (0, -1, 0), i.e. 90 degrees from the horizon): the top face
// catches the full light, the four sides catch the ambient term only, which is
// what makes the shape read as a solid and the spin visible.
//
// THE INTERFACE IS DECLARED BY SEMANTIC. A vertex input, a value interpolated
// to the fragment stage and a render target each carry their HLSL semantic
// (POSITION, NORMAL, COLOR, TEXCOORD0, SV_Target0, ...) and nothing else: the
// compiler derives the location from it, so the shader never writes a location.
//
// NOTE: no resource names a binding and none is a push constant. The ENGINE
// decides where every resource lives (VspCore/Graphics/ShaderBindings.h) and
// HLSLCC applies that decision to the compiled SPIR-V, so a shader only says
// WHICH resource it uses, never where it sits.
//
// The Vulkan HLSL namespace (vk::) is injected by HLSLCC before this file is
// preprocessed. The engine's uniform-block vocabulary is NOT injected: the
// builtin header included below brings CONSTANT_BUFFER / CONSTANT_BUFFER_END,
// and a block is opened with it before it is used.
// ---------------------------------------------------------------------------

// One vertex of the demo mesh: position, normal and vertex colour, each named by
// its semantic. They line up with Assembly.Rendering.DemoVertex, field for field
// - a shader declares exactly the attributes it reads, because an attribute the
// vertex stage never consumes is a pipeline/shader mismatch the validation
// layer reports.
struct LitCubeVertexInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float4 Color    : COLOR;
};

// What the vertex stage hands to the rasterizer. SV_Position is the built-in
// clip-space position; the others are interpolated to the fragment stage.
struct LitCubeVertexOutput
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float3 WorldNormal   : TEXCOORD1;
    float4 Color         : TEXCOORD2;
};

// The fragment stage reads the interpolated values; SV_Position is not needed.
struct LitCubeFragmentInput
{
    float3 WorldPosition : TEXCOORD0;
    float3 WorldNormal   : TEXCOORD1;
    float4 Color         : TEXCOORD2;
};

// The engine's uniform-block vocabulary (CONSTANT_BUFFER / CONSTANT_BUFFER_END)
// is part of the builtin library, so it is included before the first block.
#include <Vsp/ConstantBuffer.hlsl>

// Per-draw constants: the engine's Object block, which is the ONE uniform block
// this Pass declares besides the camera - so the engine puts it on its per-draw
// binding and binds it with the offset of THIS draw.
//
// The block is NATURALLY ALIGNED - a float4x4 is 64 bytes and a float4 is 16, so
// a member sits at the sum of the sizes before it and no offset is written - and
// that layout is byte-identical to the managed Assembly.Rendering.LitCubeDrawConstants
// struct, so the pipeline writes it straight into the draw's block:
//
//     WorldMatrix      0    (64 bytes)
//     AmbientColor    64    (rgb = ambient fill, a = unused)
//                     80 bytes in total
//
// Neither the LIGHT nor the MATERIAL is in this block: the light belongs to the
// frame (CONSTANT_BUFFER(Lighting)) and the material to the draw's material slot
// (CONSTANT_BUFFER(PerMaterial)), which the engine binds through its own binding
// and offset. What is left here is what is genuinely the DRAW's own - where it is
// and how much ambient fill it takes.
//
// WorldMatrix is row_major because the managed side uploads a
// System.Numerics.Matrix4x4, which stores its rows the way HLSL's row_major
// layout expects.
CONSTANT_BUFFER(PreDraw)
    row_major float4x4 WorldMatrix;   // offset 0   (local -> world for this draw)
    float4 AmbientColor;              // offset 64  (rgb = ambient fill, a = unused)
CONSTANT_BUFFER_END

// The MATERIAL of the draw: what it is made of. It is the engine's VspPerMaterial
// block, bound with the draw's own offset, so the material data of a draw lives in
// its own slot of the frame's material buffer rather than in the block that carries
// the draw's transform.
CONSTANT_BUFFER(PerMaterial)
    float4 BaseColor;                 // the material's colour
CONSTANT_BUFFER_END

// Per-frame lighting: the light every draw of the frame is lit by. It is the
// ENGINE's block (one of the six fixed names), filled from the frame's own
// settings, which is why a shader reads it by name and never receives it per draw.
CONSTANT_BUFFER(Lighting)
    float4 LightDirection;            // xyz = travel direction, w = intensity
CONSTANT_BUFFER_END

// Per-frame camera: a uniform buffer the ENGINE fills from the camera the render
// pipeline handed to the frame - its view-projection, its view, its projection,
// where it is and the lens it was configured with. A shader declares the members
// it reads; the ones it does not mention cost nothing.
//
// The block is opened with the engine's own name (Camera), which is what puts it
// on the frame's binding rather than on the draw's.
//
// It is exactly the 256 bytes the engine binds a block with - the largest range
// every device guarantees a uniform block can be bound with - so it holds the
// four matrices a shader transforms with and nothing else. They are column
// major, which is what the engine writes, so a world position becomes clip space
// with mul(matrix, vector).
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END

// The builtin library brings the constants and the small vector helpers
// (SafeNormalize, Remap, ...). <Vsp/Builtin.hlsl> would bring
// all of it at once; a lit untextured cube needs no texture helpers at all.
#include <Vsp/Common.hlsl>

// RECEIVING THE FRAME'S SHADOW. <Vsp/Shadow.hlsl> declares the engine's VspShadow
// block - the light's view-projection, the bindless slot of the shadow map and the
// biases - and the comparison the lit path reads. Its layout is the engine's
// contract and is written down in Engine/Shaders/Runtime/SHADOW_LAYOUT.md; the
// forward pass below only has to call GetShadowAttenuation, behind the
// _SHADOWS_ENABLED keyword, so a build with no shadow map pays nothing for it.
#include <Vsp/Shadow.hlsl>
