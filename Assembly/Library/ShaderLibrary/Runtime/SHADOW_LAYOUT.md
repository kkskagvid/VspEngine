# VspShadow - the constant-buffer layout Shadow.hlsl relies on

This file is the CONTRACT between the engine (which writes the block) and
`Assembly/Library/ShaderLibrary/Vsp/Shadow.hlsl` (which reads it). The two must agree
byte for byte; `Shadow.hlsl` repeats the same table in its header.

## The block

`VspShadow` is one of the engine's six FIXED block names, so HLSLCC places it on
**descriptor set 0, binding 7** whatever order a Pass declares its blocks in (see
`Engine/Source/Programs/HLSLCC/SpirvBindingAssigner.cpp`). It is laid out by
natural alignment: every member is 16-byte aligned, so a member's offset is the
sum of the sizes before it.

| byte offset | size | member | what it holds |
| ----------- | ---- | ------ | ------------- |
| 0  | 64 | `column_major float4x4 LightViewProjectionMatrix` | the light's orthographic view-projection, fitted to the frame's camera |
| 64 | 64 | `column_major float4x4 LightViewMatrix` | the light's view |
| 128 | 16 | `uint4 ShadowParameters` | `.x` = bindless texture slot of the shadow map; `0xFFFFFFFFu` = no map; `.y` = the map's width in texels; `.z` = the map's height in texels; `.w` reserved (write 0) |
| 144 | 16 | `float4 ShadowBias` | `.x` = constant depth bias in light-space [0,1] units; `.y` = normal (slope) bias in world units; `.z` = how deep the light's box is, in world units; `.w` reserved (write 0) |

Total used: **160 bytes** of the 256-byte block the engine binds with a dynamic
offset. Bytes 160..255 must be zero.

### Why the matrix is first

The first member is the light's view-projection matrix because that is what the
block is for (and what `VulkanRenderer.cpp` already copies at offset 0:
`shadowMatrixData[0..15]` = light view-projection, `[16..31]` = light view). The
shadow-map **slot is the first uint of the parameter row at offset 128**, not byte
0: byte 0 is the matrix.

### Why the map's SIZE is in the block

The map's width and height travel with its slot (`.y` and `.z`) instead of being
asked of the texture. The map is a DEPTH image reached through the same bindless
sampled-image array the colour textures use, and that array is declared
`Texture2D<float4> BindlessTextures[]`, so a dimension query on the depth view goes
through a colour-typed handle. The frame knows the size it rendered the map at, so
it states it: the shader reads the size from here and never queries the texture.

A map whose size is zero is treated as **fully lit**, the same as a frame with no
map at all - so a size that fails to arrive shows up as a frame that is plainly
unshadowed rather than as undefined sampling.

### The empty value

`ShadowParameters.x == 0xFFFFFFFFu` means "no shadow map this frame" and
`GetShadowAttenuation` returns 1 (fully lit). **Zero is not the empty value** -
slot 0 is a legal texture slot - so a frame without a shadow map must write
`0xFFFFFFFFu`.

## The shadow map

* It is a **bindless texture slot** in the engine's existing sampled-image array:
  `Texture2D<float4> BindlessTextures[]` at set 0 binding 2, read with
  `SamplerState BindlessSampler` at set 0 binding 3 (see
  `Assembly/Library/ShaderLibrary/Vsp/Texture.hlsl` and
  `VspCore/Graphics/ShaderBindings.h`).
* The map is read with a **TEXEL FETCH**, never with a sampler:
  `BindlessTextures[slot].Load(int3(texel, 0))` (wrapped as `Vsp/Texture.hlsl`'s
  `FetchTexture(slot, texel, mip)`). The reason is hardware: the map is a DEPTH
  image and the engine's ONE shared sampler is created with **LINEAR** filtering
  (a font atlas and every UI texture need it), while most GPUs - the AMD RX 580
  this runs on among them - do not support linear filtering of a depth format, so
  sampling through it is a validation error. A `Load` needs no sampler at all.
* There is **no comparison sampler** and no second sampler binding. The stored
  light-space depth is read from the fetched texel's **`.r`** channel and the
  comparison is done in the shader:
  `(fragmentDepth - ShadowBias.x) <= storedDepth` means lit.
* The depth image must be created with **SAMPLED** usage and a **sampled
  (non-comparison) image view**, so `.r` returns the depth in [0, 1]. The engine
  binds no `VkSamplerCompare`.
* Texel size comes from `GetDimensions` on the bindless texture
  (`Vsp/Texture.hlsl`'s `GetTextureSize`), so the block carries no dimensions.
* Filtering is a 3x3 PCF over +/-1 texel.

## Who reads it

`Shadow.hlsl` exposes `HasShadowMap()`, `TransformWorldToShadowCoord()`,
`SampleShadow()` and `GetShadowAttenuation()`. The demo's lit shader uses it
behind the local keyword `_SHADOWS_ENABLED`
(`Assembly/Assets/Shaders/LitCube.vsf`), which is off by default, so a build that has
not enabled shadows never reads the block.
