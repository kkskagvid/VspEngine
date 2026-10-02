// ---------------------------------------------------------------------------
// Vsp/ConstantBuffer.hlsl - the engine's uniform-block vocabulary.
//
//     #include <Vsp/ConstantBuffer.hlsl>
//
// A shader says WHAT it reads; the ENGINE says WHERE that lives. Every block is a
// cbuffer - there are no push constants anywhere in the engine - and the engine
// numbers the bindings (VspCore/Graphics/ShaderBindings.h):
//
//     cbuffer VspPerCamera   set 0, binding 0   the frame's camera block
//     every other block      set 0, binding 1   the per-draw block, bound with the
//                                               offset of THIS draw
//
// A block is opened and closed by NAME, and the name becomes the cbuffer's:
//
//     CONSTANT_BUFFER(PerCamera)
//         column_major float4x4 ViewProjectionMatrix;
//         column_major float4x4 ViewMatrix;
//     CONSTANT_BUFFER_END(PerCamera)
//
// opens "cbuffer VspPerCamera". The names the ENGINE fills are FIXED so a pass
// and the engine agree without a second document:
//
//     PerMaterial   every material property of a pass, in ONE block
//     PreDraw       every value the engine itself supplies to a draw
//     PerCamera     the frame's camera
//     PerFrame      the frame's non-camera values
//     Lighting      the lighting model's values
//     Shadow        the shadow-caster values
//
// and a pass may still open a block of its own by any other name (the engine
// treats an unknown name as a per-draw block, like the fixed ones).
//
// LAYOUT is natural alignment: a float4 or a float4x4 member is 16-byte aligned
// and a block is a whole number of 16-byte rows, so a member sits at the sum of
// the sizes before it. A block has to fit the range the engine binds one with
// (256 bytes), which it checks while loading the shader.
//
// These macros live HERE, in the builtin library, and NOT in the prologue HLSLCC
// injects: a shader that opens a block includes this file first, so what a block
// IS is part of the shader's own source instead of part of the compiler's
// injection.
// ---------------------------------------------------------------------------

#ifndef VSP_CONSTANT_BUFFER_INCLUDED
#define VSP_CONSTANT_BUFFER_INCLUDED

// The cbuffer is named Vsp<Name>, so a shader's own identifiers can never collide
// with a block's. The trailing brace of CONSTANT_BUFFER_END closes it.
#define CONSTANT_BUFFER(Name)       cbuffer Vsp##Name {
#define CONSTANT_BUFFER_END(Name)   };

#endif // VSP_CONSTANT_BUFFER_INCLUDED
