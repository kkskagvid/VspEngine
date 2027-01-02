// ---------------------------------------------------------------------------
// DepthPassCommon.hlsl - what the engine's depth passes declare.
//
// The engine ships two depth shaders, and they share exactly this file:
//
//   Assembly/Library/ShaderLibrary/Runtime/ShadowMap.vsf   a caster's depth, rendered FROM THE LIGHT
//   Assembly/Library/ShaderLibrary/Runtime/DepthOnly.vsf   the scene's depth, rendered from the camera
//
// What differs between them - the transform and the entry points - stays in the
// .vsf file, which is what makes them two shaders instead of one.
//
// THE INTERFACE IS DECLARED BY SEMANTIC. A depth pass has no colour output at
// all, so its whole interface is one POSITION in and SV_Position out, and the
// compiler derives the location from the semantic.
//
// NOTE: no resource names a binding and none is a push constant. The ENGINE
// decides where every resource lives (VspCore/Graphics/ShaderBindings.h) and
// HLSLCC applies that decision to the compiled SPIR-V.
// ---------------------------------------------------------------------------

#ifndef VSP_DEPTH_PASS_COMMON_INCLUDED
#define VSP_DEPTH_PASS_COMMON_INCLUDED

struct DepthPassVertexInput
{
    float3 Position : POSITION;
};

struct DepthPassVertexOutput
{
    float4 Position : SV_Position;
};

// The engine's uniform-block vocabulary (CONSTANT_BUFFER / CONSTANT_BUFFER_END)
// is part of the builtin library, so it is included before the first block.
#include <Vsp/ConstantBuffer.hlsl>

// Per-draw constants: where the draw is. The block is naturally aligned (one
// float4x4 is 64 bytes) and WorldMatrix is row_major because the managed side
// uploads a System.Numerics.Matrix4x4, which stores its rows the way HLSL's
// row_major layout expects - exactly like the demo's LitCubeDrawConstants.
CONSTANT_BUFFER(PreDraw)
    row_major float4x4 WorldMatrix;   // offset 0   (local -> world for this draw)
CONSTANT_BUFFER_END

// The frame's camera block, opened with the engine's own name so it lands on the
// frame's binding rather than on the draw's. DepthOnly transforms by
// ViewProjectionMatrix; ShadowMap keeps it beside the light's own matrix as the
// fallback transform.
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END

#endif // VSP_DEPTH_PASS_COMMON_INCLUDED
