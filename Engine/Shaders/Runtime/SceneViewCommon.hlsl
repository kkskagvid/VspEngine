// ---------------------------------------------------------------------------
// SceneViewCommon.hlsl - what the ENGINE'S SCENE-VIEW pass declares.
//
// The engine ships this shader for the EDITOR's views: the Game and Scene views
// show the scene's meshes in a colour, and this is the pass that draws them. It
// is an editor shader, not a game's: an editor shows a scene before any game
// pipeline exists, so the engine has to be able to draw a mesh on its own.
//
// WHAT IT DRAWS WITH. A draw is one mesh at its world matrix, in one flat colour:
// the editor supplies BOTH, so the block is the engine's own per-draw block
// (PreDraw - "every value the engine itself supplies to a draw"), and the camera
// comes from the frame's PerCamera block. A block of the pass's OWN is not needed
// and is not declared: a shader that can be drawn with the engine's blocks should
// be, because then nothing has to be bound outside them.
//
// THE INTERFACE IS DECLARED BY SEMANTIC: a POSITION in, a NORMAL in, the clip
// position out and the world normal passed to the fragment stage - the compiler
// derives every location from the semantic.
//
// NOTE: no resource names a binding and none is a push constant. The ENGINE
// decides where every resource lives (VspCore/Graphics/ShaderBindings.h) and
// HLSLCC applies that decision to the compiled SPIR-V.
// ---------------------------------------------------------------------------

#ifndef VSP_SCENE_VIEW_COMMON_INCLUDED
#define VSP_SCENE_VIEW_COMMON_INCLUDED

struct SceneViewVertexInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
};

struct SceneViewVertexOutput
{
    float4 Position : SV_Position;
    float3 Normal   : NORMAL;
};

// The engine's uniform-block vocabulary (CONSTANT_BUFFER / CONSTANT_BUFFER_END)
// is part of the builtin library, so it is included before the first block.
#include <Vsp/ConstantBuffer.hlsl>

// Per-draw constants: where the draw is and what colour it is drawn in. The block
// is naturally aligned (a float4x4 is 64 bytes, a float4 16), and WorldMatrix is
// row_major because the managed side uploads a System.Numerics.Matrix4x4, which
// stores its rows the way HLSL's row_major layout expects.
CONSTANT_BUFFER(PreDraw)
    row_major float4x4 WorldMatrix;    // offset 0   (local -> world for this draw)
    float4 DiffuseColor;               // offset 64  (the flat colour of the draw)
CONSTANT_BUFFER_END

// The frame's camera block, opened with the engine's own name so it lands on the
// frame's binding rather than on the draw's.
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END

// The direction the editor's own light comes FROM, in world space. It is a
// constant of the PASS rather than a frame value: an editor's view is a reading
// aid, and a scene lit the same way every time is what makes two views of it
// comparable. A game lights its own scene through the lighting blocks.
static const float3 k_vEditorViewLightDirection = float3(0.35f, 0.82f, 0.45f);

#endif // VSP_SCENE_VIEW_COMMON_INCLUDED
