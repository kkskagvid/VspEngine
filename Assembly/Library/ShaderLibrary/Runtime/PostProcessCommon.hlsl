// ---------------------------------------------------------------------------
// PostProcessCommon.hlsl - what the engine's post-processing passes declare.
//
// The engine ships ONE post-processing shader - Assembly/Library/ShaderLibrary/Runtime/PostProcess.vsf -
// whose Shader block holds THREE Pass blocks: a bloom prefilter, a separable
// bloom blur and the composite. All three share this file.
//
//   * THE FULLSCREEN TRIANGLE. PostVertex is the vertex entry point of all three
//     passes, and it is defined HERE, never in a Pass block: a Pass names it with
//     "#pragma vertex PostVertex". It is the same trick
//     Assembly/Library/ShaderLibrary/Runtime/Skybox.vsf uses - three vertices from SV_VertexID,
//     no vertex buffer, no index buffer - and it is what exercises the compiler's
//     rule that an entry point may live in an INCLUDED file.
//
//   * THE PER-DRAW BLOCK. VspPreDraw, the engine's fixed per-draw block at set 0
//     binding 1. THE LAYOUT IS A CONTRACT with the engine side, which writes
//     exactly these bytes through CommandBuffer.SetDrawConstants:
//
//       offset  0  float4 BloomParameters   x = threshold, y = knee,
//                                           z = intensity, w = reserved 0
//       offset 16  float4 BlurDirection     xy = the texel step to blur along, in
//                                           UV units; zw = reserved 0
//       offset 32  uint4  PostProcessSlots  x = bindless slot of the SOURCE
//                                           (scene) texture, y = bindless slot of
//                                           the bloom texture, zw = reserved 0
//       48 bytes in total - a whole number of 16-byte rows.
//
//   * THE UV. The clip position and the UV grow TOGETHER, exactly as the sky
//     pass's clip position does: vertex 0 is clip (-1,-1) at uv (0,0), which on
//     Vulkan's Y-down clip space is the TOP-LEFT of the target. The scene and the
//     bloom texture are ordinary render targets whose first texel row is uv.y = 0,
//     so this needs NO extra Y flip - the engine's projection matrices already
//     carry the Vulkan flip for the geometry that FILLED those targets.
//
// The three sources are ordinary RGBA8 COLOUR targets, so they are read with the
// ordinary bindless sampler (Vsp/Texture.hlsl). This is deliberately NOT the
// shadow-map case: a depth image cannot be filtered by the engine's one linear
// sampler, which is why <Vsp/Shadow.hlsl> fetches texels instead of sampling.
// ---------------------------------------------------------------------------

#ifndef VSP_POST_PROCESS_COMMON_INCLUDED
#define VSP_POST_PROCESS_COMMON_INCLUDED

#include <Vsp/ConstantBuffer.hlsl>
#include <Vsp/Texture.hlsl>

CONSTANT_BUFFER(PreDraw)
    float4 BloomParameters;   // offset  0  x = threshold, y = knee, z = intensity
    float4 BlurDirection;     // offset 16  xy = the texel step to blur along
    uint4  PostProcessSlots;  // offset 32  x = the scene slot, y = the bloom slot
CONSTANT_BUFFER_END

// What the vertex stage hands to the rasterizer. SV_Position is the built-in
// clip-space position; the UV is interpolated to the fragment stage.
struct PostProcessVertexOutput
{
    float4 Position : SV_Position;
    float2 Uv       : TEXCOORD0;
};

struct PostProcessFragmentInput
{
    float2 Uv : TEXCOORD0;
};

// The fullscreen triangle: (-1,-1), (3,-1), (-1,3) in clip space. It covers the
// whole viewport with three vertices and one primitive, and the two off-screen
// corners are clipped away by the rasterizer - the same three vertices the sky
// pass builds.
PostProcessVertexOutput PostVertex(uint uVertexId : SV_VertexID)
{
    PostProcessVertexOutput output;

    const float2 fClipPosition = float2((uVertexId << 1) & 2, uVertexId & 2) * 2.0f - 1.0f;
    // z = 1 is the far plane. A post-processing pass never depth-tests, but its
    // clip position still has to be inside the view volume.
    output.Position = float4(fClipPosition, 1.0f, 1.0f);
    // uv = clip * 0.5 + 0.5, written straight from the same ramp, so the two can
    // never disagree about which corner is which.
    output.Uv = (fClipPosition * 0.5f) + 0.5f;
    return output;
}

// ---- The bloom prefilter's threshold ----
// A SOFT-knee threshold: nothing below (threshold - knee) passes, everything
// above (threshold + knee) passes in full, and between the two the response rises
// quadratically - so a bright edge fades in instead of popping. The intensity is
// applied here, so a caller writes the result straight out.
float3 ApplyBloomThreshold(float3 fColor)
{
    const float fBrightness = max(fColor.r, max(fColor.g, fColor.b));
    const float fKnee = max(BloomParameters.y, 0.0f);
    const float fKneeStart = BloomParameters.x - fKnee;
    const float fKneeWidth = max(2.0f * fKnee, 0.0001f);
    const float fRamp = saturate((fBrightness - fKneeStart) / fKneeWidth);
    return fColor * fRamp * fRamp * BloomParameters.z;
}

#endif // VSP_POST_PROCESS_COMMON_INCLUDED
