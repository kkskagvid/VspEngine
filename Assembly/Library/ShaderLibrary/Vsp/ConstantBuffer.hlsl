// ---------------------------------------------------------------------------
// Vsp/ConstantBuffer.hlsl - the engine's uniform-block vocabulary.
//
//     #include <Vsp/ConstantBuffer.hlsl>
//
// A shader says WHAT it reads; the ENGINE says WHERE that lives. Every block is a
// cbuffer - there are no push constants anywhere in the engine - and the engine
// numbers the bindings (VspCore/Graphics/ShaderBindings.h):
//
//     cbuffer VspPerCamera   set 0, binding 0    the frame's camera block
//     every fixed block      that name's binding the block the NAME belongs to
//     a pass's own block     set 0, binding 8+   the pass's next free pool slot
//
// A block is opened by NAME - the name becomes the cbuffer's - and closed with a
// bare CONSTANT_BUFFER_END: the closing brace needs no name, so a block's name is
// written in exactly ONE place.
//
//     CONSTANT_BUFFER(PerCamera)
//         column_major float4x4 ViewProjectionMatrix;
//         column_major float4x4 ViewMatrix;
//     CONSTANT_BUFFER_END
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
// A fixed name takes that name's binding, whatever order the stages declare
// their blocks in.
//
// A pass may still open a block of its OWN under any other name. It is not an
// error: the block takes the next free slot of the engine's binding SLOT POOL,
// in the order the pass declares it - bindings 8 through 1023, the first own
// block at binding 8, the next at 9, and so on. A pipeline binds such a block
// with the slot HLSLCC assigned it, so the slot is what a shader and the engine
// agree on without either writing a binding number.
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
// with a block's. CONSTANT_BUFFER_END takes NO name: the closing brace of the
// block it closes is all there is to write, so a block's name is never repeated.
#define CONSTANT_BUFFER(Name)       cbuffer Vsp##Name {
#define CONSTANT_BUFFER_END         };

#endif // VSP_CONSTANT_BUFFER_INCLUDED
