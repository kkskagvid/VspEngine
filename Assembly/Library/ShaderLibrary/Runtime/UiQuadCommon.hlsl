// ---------------------------------------------------------------------------
// Shared declarations of the engine's interface shader.
//
// The UI is drawn the same way everything else is - a mesh through the same
// camera, culled and depth-tested in the same pass - but its vertices are
// already in CLIP SPACE: the managed layout transforms every pixel-space corner
// with the engine's NATIVE pixel-space projection on the CPU, so this shader
// has no matrix to multiply and the whole interface is one buffer upload.
//
// The fragment stage multiplies the vertex colour by the sampled texture's
// RGBA. White textures and glyph atlases preserve the vertex tint.
//   * a solid panel samples the engine's 1x1 white texture, whose alpha is 1,
//     so the colour comes through untouched;
//   * a glyph samples the font's coverage atlas, which stores the glyph
//     coverage in the alpha channel and white in the colour channels, so the
//     glyph takes the colour it was asked to draw with.
//   * images and viewport textures supply their own colour.
//
// THE INTERFACE IS DECLARED BY SEMANTIC: each vertex input and each value the
// fragment stage reads carries its HLSL semantic, and the location follows from
// it - the shader never writes one.
//
// NOTE: no resource names a binding - the ENGINE decides where every resource
// lives and HLSLCC applies that decision to the compiled SPIR-V. The Vulkan HLSL
// namespace is injected by HLSLCC before this file is preprocessed; the engine's
// uniform-block vocabulary is NOT injected, so the builtin header included below
// brings CONSTANT_BUFFER / CONSTANT_BUFFER_END in before the first block.
// ---------------------------------------------------------------------------

// One UI vertex; the layout matches VspEngine.UI.UiVertex.
struct UiVertexInput
{
    float2 Position : POSITION;    // already in clip space
    float2 Uv       : TEXCOORD0;
    float4 Color    : COLOR;
};

struct UiVertexOutput
{
    float4 Position : SV_Position;
    float2 Uv       : TEXCOORD0;
    float4 Color    : COLOR;
};

struct UiFragmentInput
{
    float2 Uv    : TEXCOORD0;
    float4 Color : COLOR;
};

// The engine's uniform-block vocabulary (CONSTANT_BUFFER / CONSTANT_BUFFER_END)
// is part of the builtin library, so it is included before the first block.
#include <Vsp/ConstantBuffer.hlsl>

// Per-draw constants: the engine's Ui block, the ONE uniform block this Pass
// declares besides the camera - so the engine puts it on its per-draw binding and
// binds it with the offset of THIS draw.
//
// The block is NATURALLY ALIGNED, so no offset is written: TintColor is a float4
// at 0 and DrawParameters is a uint4 at 16, which is 32 bytes in total - exactly
// the managed VspEngine.UI.UiDrawConstants struct (a Vector4, then the bindless
// slot and its three padding words). A scalar that used to be packed next to the
// colour is a COMPONENT of the uint4 now, because the engine lays a block out by
// natural alignment:
//
//     TintColor       0    (multiplies the vertex colour)
//     DrawParameters 16    (x = the bindless slot this draw samples)
//                    32 bytes in total
CONSTANT_BUFFER(PreDraw)
    float4 TintColor;       // offset 0   (multiplies the vertex colour)
    uint4  DrawParameters;  // offset 16  (x = the bindless slot this draw samples)
CONSTANT_BUFFER_END

// The bindless array and its sampling helpers.
#include <Vsp/Texture.hlsl>
