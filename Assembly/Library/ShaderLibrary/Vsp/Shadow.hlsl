// ---------------------------------------------------------------------------
// Vsp/Shadow.hlsl - receiving the frame's shadow.
//
//     #include <Vsp/Shadow.hlsl>
//
// A lit shader includes this file and multiplies the light by the answer of
// GetShadowAttenuation: 1 is fully lit, 0 is fully in shadow.
//
//     float fShadow = GetShadowAttenuation(input.WorldPosition, normal);
//     float3 litColor = baseColor * fLight * fShadow;
//
// THE BLOCK LAYOUT IS A CONTRACT WITH THE ENGINE. It is repeated in
// Assembly/Library/ShaderLibrary/Runtime/SHADOW_LAYOUT.md for the engine side; both must say the
// same thing. VspShadow is one of the engine's FIXED block names, so HLSLCC
// places it on set 0, binding 7 whatever order a Pass declares its blocks in
// (see SpirvBindingAssigner). It is laid out by NATURAL ALIGNMENT, so every
// member below is 16-byte aligned and the offsets are the sum of the sizes
// before it:
//
//   byte offset   member
//   -----------   -------------------------------------------------------------
//          0      column_major float4x4 LightViewProjectionMatrix
//                     the light's view-projection, ORTHOGRAPHIC
//         64      column_major float4x4 LightViewMatrix
//                     the light's view (the engine fits both to the camera)
//        128      uint4  ShadowParameters
//                     .x = BINDLESS TEXTURE SLOT of the shadow map;
//                          0xFFFFFFFFu means NO map is bound (fully lit)
//                     .y = the map's WIDTH in texels
//                     .z = the map's HEIGHT in texels
//                     .w = reserved, write 0
//
//                     THE SIZE TRAVELS WITH THE SLOT ON PURPOSE. The map is a
//                     DEPTH image reached through the same bindless array the
//                     colour textures use, and that array's textures are declared
//                     Texture2D<float4>: the frame already knows the size it
//                     rendered the map at, so it states it rather than relying on
//                     a dimension query through a colour-typed handle. It also
//                     makes the failure explicit - a map with no size is LIT, and
//                     a frame that is lit for that reason is a known state rather
//                     than a silent one.
//        144      float4 ShadowBias
//                     .x = constant depth bias, in light-space [0, 1] units
//                          (the engine derives it from a WORLD distance divided by
//                          .z, so one number serves every shadow distance)
//                     .y = normal (slope) bias, in WORLD units
//                     .z = how deep the light's box is, in WORLD units
//                     .w = reserved, write 0
//   total used 160 of the block's 256 bytes; bytes 160..255 must be zero.
//
// THE SHADOW MAP IS A BINDLESS TEXTURE SLOT, READ WITH A TEXEL FETCH. It lives in
// the SAME sampled-image array the engine already provides (Vsp/Texture.hlsl):
// Texture2D<float4> BindlessTextures[] at set 0 binding 2. It is read with
// Load()/FetchTexture - NOT through a sampler - for a hardware reason: the map is
// a DEPTH image and the engine has ONE shared sampler, created with LINEAR
// filtering because a font atlas and every UI texture need it. Most GPUs do not
// support linear filtering of a depth format, so sampling the map through that
// sampler is a validation error. A texel fetch needs no sampler at all.
//
// There is also NO comparison sampler: the stored light-space depth is read from
// the texel's .r and compared IN THIS SHADER (see SampleShadow). The depth image
// therefore only has to be created with SAMPLED usage and a sampled image view;
// the .r channel is the depth in [0, 1].
//
// A shader that defines VSP_NO_BINDLESS_DECLARATIONS before including this file
// must declare the array itself.
// ---------------------------------------------------------------------------

#ifndef VSP_SHADOW_INCLUDED
#define VSP_SHADOW_INCLUDED

#include <Vsp/ConstantBuffer.hlsl>
#include <Vsp/Texture.hlsl>

// The slot value that means "the frame has no shadow map": the engine writes it
// into ShadowParameters.x. ZERO is NOT the empty value - it is a legal texture
// slot - so a frame without a map must write this.
static const uint VSP_NO_SHADOW_MAP_SLOT = 0xFFFFFFFFu;

CONSTANT_BUFFER(Shadow)
    column_major float4x4 LightViewProjectionMatrix;  // offset 0   the light's view-projection
    column_major float4x4 LightViewMatrix;            // offset 64  the light's view
    uint4  ShadowParameters;                          // offset 128 x = bindless slot of the map
    float4 ShadowBias;                                // offset 144 x = depth bias, y = normal bias
CONSTANT_BUFFER_END

// ---- Is there a map to read? ----
bool HasShadowMap()
{
    return ShadowParameters.x != VSP_NO_SHADOW_MAP_SLOT;
}

// ---- Where a world position is in the shadow map ----
// The light's view-projection is ORTHOGRAPHIC (that is how the engine builds it),
// so there is no perspective divide: x and y in [-1, 1] become the texture
// coordinate and z in [0, 1] is the depth the map stores.
float4 TransformWorldToShadowCoord(float3 fWorldPosition)
{
    return mul(LightViewProjectionMatrix, float4(fWorldPosition, 1.0f));
}

// ---- One comparison ----
// Fetches the depth stored at one texel of the map and answers 1 when the
// fragment is LIT and 0 when the map is in front of it. nTexelOffset is in
// TEXELS, so a caller can walk a filter kernel, and the fetch is CLAMPED into the
// map, which is what a clamp-to-edge sampler would do - without a sampler.
//
// The fetch is a Load, never a Sample: the map is a depth image and the engine's
// one sampler filters linearly, which a depth format does not support on most
// GPUs. See the note in this file's header.
float SampleShadow(
    float4 fLightSpacePosition,
    int2 nTexelOffset,
    float fDepthBias)
{
    // The map's SIZE is frame state, not per-sample state, so it is read here
    // rather than passed in: the inner call then carries only what varies from
    // one sample to the next.
    const int2 nShadowMapSize = int2((int)ShadowParameters.y, (int)ShadowParameters.z);
    if (nShadowMapSize.x <= 0 || nShadowMapSize.y <= 0)
    {
        return 1.0f;
    }

    // Outside the light's box nothing can be compared, so the fragment is lit
    // rather than shadowed by a map that does not cover it.
    if (fLightSpacePosition.z < 0.0f || fLightSpacePosition.z > 1.0f)
    {
        return 1.0f;
    }

    const float2 fUv = (fLightSpacePosition.xy * 0.5f) + 0.5f;
    if (fUv.x < 0.0f || fUv.x > 1.0f || fUv.y < 0.0f || fUv.y > 1.0f)
    {
        return 1.0f;
    }

    const int2 nTexel = clamp(
        int2(fUv * float2(nShadowMapSize)) + nTexelOffset,
        int2(0, 0),
        nShadowMapSize - int2(1, 1));

    // FetchTexture (Vsp/Texture.hlsl) is the bindless texel fetch: no sampler, no
    // filtering, exactly the stored depth in the texel's .r channel.
    const float fStoredDepth = FetchTexture(ShadowParameters.x, nTexel, 0u).r;

    return ((fLightSpacePosition.z - fDepthBias) <= fStoredDepth) ? 1.0f : 0.0f;
}

// ---- Shadow of a world position, filtered 3x3 ----
// fWorldNormal is optional: when it has a direction, the world position is pushed
// along it by ShadowBias.y first, which is what keeps a surface from shadowing
// itself. The 3x3 kernel averages nine comparisons, so a map edge is a gradient
// instead of a hard stair.
float GetShadowAttenuation(float3 fWorldPosition, float3 fWorldNormal)
{
    if (!HasShadowMap())
    {
        return 1.0f;
    }

    if (HasDirection(fWorldNormal))
    {
        fWorldPosition += SafeNormalize(fWorldNormal) * ShadowBias.y;
    }

    const float4 fLightSpacePosition = TransformWorldToShadowCoord(fWorldPosition);

    float fAttenuation = 0.0f;
    for (int nOffsetY = -1; nOffsetY <= 1; ++nOffsetY)
    {
        for (int nOffsetX = -1; nOffsetX <= 1; ++nOffsetX)
        {
            fAttenuation += SampleShadow(
                fLightSpacePosition,
                int2(nOffsetX, nOffsetY),
                ShadowBias.x);
        }
    }
    return fAttenuation * (1.0f / 9.0f);
}

// The same with no normal (a shader that only has a position, or one that wants
// the constant bias alone).
float GetShadowAttenuation(float3 fWorldPosition)
{
    return GetShadowAttenuation(fWorldPosition, float3(0.0f, 0.0f, 0.0f));
}

#endif // VSP_SHADOW_INCLUDED
