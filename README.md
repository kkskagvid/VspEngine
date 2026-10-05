# VspEngine

A small experimental game engine: a **3D** Vulkan 1.3 bindless renderer, a
Unity-style managed object model and a **programmable render pipeline written in
C#**, hosted by a native C++20 application that embeds the .NET CoreCLR runtime
through the CoreCLR Hosting API (nethost + hostfxr). Shaders live in **.vsf**
files - one file that carries its properties, its settings, its variants and its
HLSL - and are compiled to SPIR-V with **HLSLCC**: the game Assembly owns the
shaders of its own scene, and the engine owns the one that paints its sky. The
runtime never compiles HLSL: it only loads the compiled modules.

Scene objects carry **local** and **world** coordinates, cameras project
orthographically, perspectively or through a real lens, and everything is drawn in
3D with a depth buffer - **there is no separate 2D path**: 2D content is 3D
content on a plane, seen through the same camera.

The managed side is split into two assemblies: **VspEngine.dll** (the engine's
managed runtime: script base types, the object model, the input/time facades, the
interop bridge and the render-pipeline framework) and **Assembly.dll** (the game
Assembly: the user scripts, the render pipeline and the shaders of its scene).

The engine ships **no GAME pipeline of its own** - the flow of a frame is a game's
to write - and the one pipeline it does own is the FALLBACK:
`VspEngine.Rendering.BuiltinRenderPipeline`, which draws the frame's own draw list
through the engine's `Vsp/SceneView` shader from the scene's MAIN camera when no
project installed a pipeline of its own. The editor is the caller that relies on
that rule: `VspEditor` has no rendering pipeline of its own, so it renders with the
PROJECT's pipeline and with the built-in one when the project brings none. The
engine also owns the FRAME that flow runs inside: it opens the frame's
render pass, clears it and paints the **sky** into it before the game's first pass
runs, and it is what a skybox is configured through (a material in
`RenderSettings.Skybox`, replaced like any other material).

## Architecture

Three rules shape the whole engine.

### 1. Managed engine classes are reference handles; the data lives natively

`VspEngine.Object` and everything derived from it (`GameObject`, `Component`,
`Transform`, `ScriptBehaviour`) store **nothing but a 32-bit
`NativeHandle`**. Every property getter and setter forwards to the native object
the handle addresses.

The native side of that contract is `Classes/`:

| Native type            | Owns                                                                    |
| ---------------------- | ----------------------------------------------------------------------- |
| `NativeObject`        | the handle, the kind tag and the name every object carries              |
| `GameObject`          | activation state, layer, transform handle, attached component handles   |
| `Transform`           | local position / rotation / scale, the parent link and children, and the world matrix derived from them |
| `Component`           | owner game object, component kind, enable state, render state           |
| `Camera`              | projection mode, clip planes, the lens of a physical camera, and the view / projection / view-projection matrices that follow from its transform |
| `Rigidbody`           | mass, velocity, angular velocity, gravity scale, drag and the resting state of an object that moves |
| `Collider`            | the shape the simulation tests (box, sphere or mesh), its offset, its restitution and its friction |
| `Scene` (singleton)   | the object tables, slot recycling and handle validation                 |
| `Time` (singleton)    | the frame clock: delta / elapsed time, the frame count, the frame rate, the time scale and the fixed-step policy |

A handle packs the object kind (bits 28..31), a slot generation (bits 20..27) and
the 1-based slot index (bits 0..19). Released slots are recycled with a bumped
generation, so **a stale handle simply stops resolving** instead of silently
addressing whichever object took the slot over. Destroying a game object also
releases its transform and every component attached to it.

Creating a script instance therefore creates real native data: a `GameObject`
with its own `Transform` plus the script `Component`, whose handles the host
hands to the managed instance through the bridge.

### 2. A frame is opened by the engine and filled by C#; the native layer only exports a wrapped graphics API

The native layer never lets a game open a frame of its own. It exposes three
things:

- **the frame itself** — `Core/EngineFrame` opens one engine frame and closes it
  (`BeginFrame` / `EndFrame`), which is what empties the frame's command list and
  opens and closes the window in which the frame accumulates input;
- **resource creation** — `IGraphics` / `GraphicsSystem` create buffers,
  shader modules, bindless textures and graphics pipelines on request
  (`VspRhi_*` in `Scripting/RhiExport.cpp`);
- **a recorded command list** — `Graphics/RenderCore` collects one frame's
  commands (begin/end render pass, viewport, scissor, bind pipeline, bind vertex
  buffer, per-draw constants, draw) and the backend plays them back while it
  records
  the swapchain command buffer.

The C# side of that frame is `VspEngine.Rendering.RenderFrameDriver`: the host
calls its `RenderFrame()` once per frame, and it is what opens the render pass,
clears it, paints the engine's sky, runs the active pipeline's passes inside it,
draws the engine's interface and submits.

The native layer never builds a frame on its own:

- **resource creation** — `IGraphics` / `GraphicsSystem` create buffers,
  shader modules, bindless textures and graphics pipelines on request
  (`VspRhi_*` in `Scripting/RhiExport.cpp`);
- **a recorded command list** — `Graphics/RenderCore` collects one frame's
  commands (begin/end render pass, viewport, scissor, bind pipeline, bind vertex
  buffer, per-draw constants, draw) and the backend plays them back while it
  records
  the swapchain command buffer.

No managed code ever sees a `VkBuffer`, `VkPipeline` or `VkRenderPass`. The
managed side reaches this API through `Rendering/RhiApi.cs` and the thin wrappers
around it (`Shader`, `VertexBuffer`, `Texture2D`, `GraphicsPipeline`,
`CommandBuffer`).

### 3. The render pipeline is programmable from C#

`Rendering/` implements a small Scriptable-Render-Pipeline model:

| Type                          | Role                                                            |
| ----------------------------- | --------------------------------------------------------------- |
| `RenderPipeline`             | abstract base: `Camera`, `Render(ScriptableRenderContext)` + `Dispose()` |
| `RenderPipelineManager`       | gathers the draw list, opens the frame, runs the active pipeline |
| `ScriptableRenderContext`     | the command buffer, the draw list and the target size            |
| `CommandBuffer`               | records the frame through the wrapped graphics API               |
| `IGameModule`                 | what a game assembly implements to take over at startup          |

**The engine installs no pipeline.** Until a game installs one, a frame is opened
and closed with no pass of the game's in it - it shows the engine's sky and
nothing else, and no shader of the game's is ever read. A game takes over from its
`IGameModule`:

```csharp
public sealed class Game : IGameModule
{
    public void OnGameLoad() => RenderPipelineManager.ActivePipeline = new LitCubeRenderPipeline();
    public void OnGameUnload() => RenderPipelineManager.ActivePipeline = null;
}
```

The engine calls `OnGameLoad` once, right after it loaded the game assembly.
`Assembly/Assets/Scripts/Rendering/LitCubeRenderPipeline.cs` is the worked example: it is
ordinary game code that loads its shader (`Shader.Load`), builds one graphics
pipeline per shader variant, assembles the frame as a **render graph** (see
"8. A frame is a render graph") and draws the demo's lit cube plus its flat
interface.

### 4. Shaders are .vsf files compiled by HLSLCC; the engine only loads the SPIR-V

`Engine/Source/Programs/HLSLCC` is the engine's HLSL cross compiler: a command line
tool (`HLSLCC.exe`) plus the static library it is built from. **The runtime holds no
HLSL compiler.** VspCore neither includes nor links HLSLCC - it reads the files the
compiler wrote:

```
Assembly/Assets/Shaders/LitCube.vsf    the shaders the GAME ships
Assembly/Assets/Shaders/UiQuad.vsf
Engine/Shaders/Runtime/Skybox.vsf      the shader the ENGINE ships (the sky)
        |  HLSLCC (during each project's build)
        v
<run directory>/Shaders/               everything the ENGINE loads
        LitCube.vsfo                   ONE container per shader: every module + its reflection
        LitCube.<Pass>.vert.spv ...    the modules on their own (debugger food)
        LitCube.shader.json            the manifest, for tools
        LitCube.reflection.json        the reflection, for tools
```

Shaders are content, and each side compiles its own: `Assembly.csproj` runs
`Engine/Tools/Build/CompileShaders.ps1` over `Assembly/Assets/Shaders`, and
`VspEngine.csproj` runs the same step over `Engine/Shaders/Runtime` for the
shaders the engine ships - the one that paints the sky. Both write into the same
folder: the run directory's `Shaders`, which is the one place `ShaderLibrary`
loads a container from **when someone asks for one by name**. The engine asks for
its sky shader the first time it draws a frame; nothing else is loaded until a game
asks.

**The `.vsfo` container is what the engine reads.** One file holds every SPIR-V
module of the shader - all passes, all kept variants, both stages - together with
the reflection of each of them. Its layout is an **index table** followed by a
**data segment** (`Engine/Source/Shared/VsfoFormat.h` is the single definition
that the writer in HLSLCC and the reader in VspCore both compile):

```
+----------------+  Vsfo::Header        where the sections are, how many modules exist
|    Header      |
+----------------+
|  Index table   |  Vsfo::IndexEntry[]  WHICH STAGE each module is, HOW BIG it is,
|                |                      WHERE it sits and WHAT its reflection
|                |                      summarises to (inputs, outputs, resources,
|                |                      uniform blocks)
+----------------+
|  Data segment  |  the SPIR-V modules, each followed by its reflection record
|                |  (variables, resources with set/binding, uniform-block members)
+----------------+
|   Metadata     |  UTF-8 JSON: the shader's name, render queue, properties,
|                |  keyword groups and its variants' keyword states
+----------------+
```

A reader therefore finds a stage without parsing anything: the index entry names
the stage, its entry point, its pass, its variant, the byte range of its module and
the reflection summary the engine checks its descriptor set against
(`Graphics/ShaderBindings.h`). A container that disagrees with the engine's table,
or that points outside its own bytes, is refused while loading, by name, instead of
failing inside the driver. The loose `.spv` files stay next to it for a graphics
debugger, and `Compiler.cpp`/`ShaderLibrary.cpp` never need them.

**The HLSL builtin library** ships with the compiler (`Engine/Shaders/Builtin`,
staged next to `HLSLCC.exe`) and is reached from a shader with an angle-bracket
include:

```hlsl
#include <Vsp/Builtin.hlsl>      // everything
#include <Vsp/Lighting.hlsl>     // or just what a shader needs
```

| Header | What it offers |
| ------ | -------------- |
| `Vsp/Common.hlsl`    | constants, `SafeNormalize`, `Remap`, `SmoothHermite`, sRGB <-> linear, ACES tonemap |
| `Vsp/Transform.hlsl` | Euler/TRS matrices, point/direction/normal transforms, view direction |
| `Vsp/Texture.hlsl`   | the bindless array and sampler, sampling by slot (with LOD, gradients, texel fetch), packed-map readers |
| `Vsp/Normal.hlsl`    | normal-map unpacking, tangent frames from derivatives, world-space normals, normal blending |
| `Vsp/Lighting.hlsl`  | `VspLight`/`VspSurface`, Lambert, Blinn-Phong and metallic/roughness GGX, attenuation, light loops |

**The builtin FUNCTIONS carry no `Vsp` prefix** (`SafeNormalize`, `TransformPoint`,
`ShadeLambert`, ...); the library's TYPES still do (`VspLight`, `VspSurface`) so a
shader's own `Light` or `Surface` cannot collide with them. Two functions are the
exception, and the reason is the language: HLSL identifiers are CASE-INSENSITIVE,
so a function called `SmoothStep` or `FaceForward` would collide with the
intrinsics `smoothstep`/`faceforward`. They are named `SmoothHermite` and
`OrientNormalToViewer` instead - which also says what they do, because neither is
quite the intrinsic (the first guards a zero-width range, the second takes the two
vectors a surface actually has). The bare wrappers around `saturate`, `reflect`
and `refract` were REMOVED rather than renamed: a shader calls the intrinsic.

The library declares the engine's bindless resources by their canonical names
(`BindlessTextures`, `BindlessSampler`) and **no bindings**: like any other
shader source, it is numbered by the engine rule. `--builtin-directory` points the
lookup somewhere else.

**One file holds everything.** A shader is a single `.vsf` file, and its `Pass`
blocks live **inside** the `Shader` block - a `Shader` block may hold several of
them:

```hlsl
Properties
{
    _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
    _Ambient ("Ambient", Float) = 0.35
}

Shader "Assembly/LitCube"
{
    Queue = "Geometry"
    Variant _TINT_ENABLED              // strippable keyword group

    Pass                               // one or more Pass blocks, inside Shader
    {
        #pragma vertex PassVertex       // the entry points live in the file
        #pragma fragment PassFragment
        #pragma multi_variant_local _FLAT_COLOR

        #include "LitCubeCommon.hlsl" // Pass blocks may include HLSL

        PassVertexOutput PassVertex(PassVertexInput input) { ... }
        float4 PassFragment(PassFragmentInput input) : SV_Target0 { ... }
    }

    Pass "Second"                      // every Pass is compiled on its own
    {
        #pragma vertex PassVertex
        #pragma fragment PassFragment
        ...
    }
}
```

- **`Properties`** (top level) declares the values the editor shows; a material
  starts from their defaults.
- **`Shader`** is the shader itself: its settings (the render queue and the
  keyword groups) and its `Pass` blocks.
- **`Pass`** holds the shader code: HLSL, with `#include` and with the entry
  points named by `#pragma vertex` / `#pragma fragment`. A `Pass` written
  outside the `Shader` block is reported as a mistake.

**Variants.** Four pragmas declare keyword groups, and the difference between them
is what the build does with the variants nobody uses:

| Pragma                        | Keywords | Unused variants          |
| ----------------------------- | -------- | ------------------------ |
| `#pragma variant`             | global   | **stripped** from the build |
| `#pragma variant_local`       | local    | **stripped** from the build |
| `#pragma multi_variant`       | global   | **always compiled and kept** |
| `#pragma multi_variant_local` | local    | **always compiled and kept** |

A strippable group keeps the states the build reports with `--used-variant`
(`_` names the "no keyword" state) and only its default state when none is
reported; a group declared with the `multi_variant` pragmas keeps every state.
The same declarations can be written in the `Shader` block (`Variant`,
`VariantLocal`, `MultiVariant`, `MultiVariantLocal`).

**HLSLCC writes** (the Assembly's build runs exactly this)

```
HLSLCC.exe Assembly/Assets/Shaders/LitCube.vsf --output-directory <run>\Shaders [--used-variant _UNLIT]
  -> out/LitCube.vsfo                                     the container the ENGINE loads
  -> out/LitCube.<pass>.vert.spv / .frag.spv              the default variant
  -> out/LitCube.<keywords>.vert.spv / .frag.spv          the other kept variants
  -> out/<name>.<pass>.vert.spv / .frag.spv               one module pair per Pass
  -> out/LitCube.shader.json                              the manifest, for tools
  -> out/LitCube.reflection.json                          full reflection of the default variant
```

**The engine loads what HLSLCC wrote.** `Graphics/ShaderLibrary` reads a
container into a native `Classes/Shader`, and `Classes/Material` pairs one of
those shaders with the values a component draws with. That is the engine's whole
involvement with shaders: it has no HLSL front end, no DirectX Shader Compiler
dependency and no runtime compile path.

**The Vulkan HLSL namespace is injected automatically.** HLSLCC prepends the
Vulkan `vk::` namespace (`#include <vk/spirv.h>`, with the include directory that
provides it) plus a comment describing the engine's uniform-block rules in front
of the shader's first `#include`. The uniform-block VOCABULARY is **not**
injected: it belongs to the builtin library (`<Vsp/ConstantBuffer.hlsl>`), so a
shader that opens a block includes it and its own source says what a block is.
The namespace injection is idempotent and can be switched off per file with
`#define VSP_NO_VULKAN_NAMESPACE` or per run with `--no-vulkan-namespace`.

**The interface is declared by HLSL semantic.** A vertex input, a value
interpolated to the fragment stage and a render target each carry their semantic
(`POSITION`, `NORMAL`, `COLOR`, `TEXCOORD0`, `SV_Target0`, ...) and the compiler
derives the location from it, so a shader never writes a location - there is no
`VSP_LOCATION`-style shorthand.

**One uniform-block vocabulary, and the engine owns the layout.** A block is opened
with `CONSTANT_BUFFER(Name)` and closed with a bare `CONSTANT_BUFFER_END`, both
defined by the builtin header `<Vsp/ConstantBuffer.hlsl>` -
the same shape as Unity's `CBUFFER_START(name)` / `CBUFFER_END` - and the ENGINE
decides where that block lives, so a shader never writes `[[vk::push_constant]]`,
never declares one, and never packs a member with a byte offset. **The engine has
no push constants at all**: every block a shader declares is a uniform buffer the
engine binds, and its members are read by their own names:

| Fixed name | What it carries | Where the engine puts it |
| ---------- | --------------- | ------------------------ |
| `PerCamera` | the frame's camera | binding 0 of set 0, filled once per frame |
| `PreDraw` | every value the ENGINE supplies to a draw (world matrix, light, the draw's own tint) | binding 1 of set 0, filled per draw and bound with a dynamic offset |
| `PerMaterial` | every material property of a draw | binding 4 of set 0, filled per draw |
| `PerFrame` | frame globals (time, frame index) | binding 5 of set 0, filled once per frame |
| `Lighting` | the lights the frame is lit by | binding 6 of set 0, filled once per frame |
| `Shadow` | the shadow matrices a frame draws with | binding 7 of set 0, filled once per frame |

Which block is which is decided by its NAME (the vocabulary prefixes it with the
engine's `Vsp`, so `CONSTANT_BUFFER(PerCamera)` opens `cbuffer VspPerCamera`): a
block whose name is one of the six is placed **by its name, never by the order a
stage declares it in**. Any OTHER name is a block of the pass's OWN, and it is not
an error: it takes the next free slot of the engine's binding **slot pool** -
bindings 8 through 15, in declaration order, so the first own block of a pass is
binding 8, the next 9, and so on - which a pipeline fills by slot. A pass that
declares more blocks of its own than the pool has slots is refused.

A Pass therefore declares at most one block per fixed name, and the engine checks
on load that each block sits at the binding its NAME belongs to (a container built
against an older vocabulary is refused by name, not read as a different block). A
block is laid out by **natural
alignment** (a `float4`/`float4x4` member is 16-byte aligned, and the block is a
whole number of 16-byte rows), which is what makes it byte-identical to the
managed struct a pipeline fills it with. Every block has to fit the range the
engine binds one with (256 bytes - what every device guarantees), which the
engine checks while loading the shader.

**THE RENDER BATCHER** is what keeps a frame's recorded list short and its material
data resident, and it is two rules in `Graphics/Rhi/RenderCore`, applied where the
commands are RECORDED:

- **the same state is not set twice** - binding the pipeline, the vertex buffer or
  the index buffer that is already bound is not a state change, so no command is
  recorded for it (the handles are forgotten wherever the backend resets its own
  binding, i.e. at a render-pass boundary and at a new frame, so nothing is skipped
  that a pass boundary made necessary);
- **the same material is not uploaded twice** - a `SetMaterialConstants` block
  whose bytes are already in the slot the draws are reading re-uses that slot: no
  command and no copy, so material data stays in video memory. This is the half
  that needs the material block to be its OWN block (`VspPerMaterial`, binding 4)
  instead of a member of the per-draw block, and it is why the engine only ever
  compares material data - never the draw's own transform, which is different for
  every draw by definition.

A run reports what it saved, so "the batcher is on" is a measurement and not a
claim: `Render batcher: N redundant state change(s) skipped and M material
block(s) reused over K frame(s).` The demo's 640-frame acceptance run reports 640
and 640 - one of each per frame, from the two 3D passes sharing one material.

**The engine decides where a resource lives, the shader only names it.** A shader
never writes `[[vk::binding]]`, `[[vk::descriptor_set]]` or `register(...)`: it
declares the camera block, its per-draw block, the bindless texture array and the
sampler, and HLSLCC numbers them to match the engine's descriptor sets
(`VspCore/Graphics/ShaderBindings.h`). THERE ARE TWO SETS, because the bindless
array is a **variable-count binding** and Vulkan requires such a binding to be the
last one of its set:

| Set | Binding | Kind | What the engine binds there | Constant |
| --- | ------- | ---- | --------------------------- | -------- |
| 0 | 0 | uniform buffer (dynamic) | `VspPerCamera`: the frame's camera | `k_nCameraUniformBuffer` |
| 0 | 1 | uniform buffer (dynamic) | `VspPreDraw`: the engine's per-draw block | `k_nDrawConstantBuffer` |
| 0 | 3 | sampler | the sampler those images are read with | `k_nBindlessSampler` |
| 0 | 4 | uniform buffer (dynamic) | `VspPerMaterial`: a material's properties | `k_nPerMaterialUniformBuffer` |
| 0 | 5 | uniform buffer | `VspPerFrame`: the frame's index and clock | `k_nPerFrameUniformBuffer` |
| 0 | 6 | uniform buffer | `VspLighting`: the lights the frame is lit by | `k_nLightingUniformBuffer` |
| 0 | 7 | uniform buffer | `VspShadow`: the shadow matrices | `k_nShadowUniformBuffer` |
| 0 | 8-15 | uniform buffer | the binding slot pool a shader's OWN blocks land in | `k_nUserBlockBindingBase` |
| 1 | 0 | sampled image (variable) | the bindless texture array | `k_nBindlessTextures` |

Binding 2 of set 0 is **not declared**: it used to hold the bindless array, and a
binding number is a contract with every compiled shader, so the number is left
empty rather than re-pointed at another resource.

**THE BINDLESS ARRAY IS ALLOCATED PER SET.** Its set's layout declares ONE binding
with the ceiling `65535` - the largest a Vulkan descriptor array may be - and the
size a set actually gets is stated when it is ALLOCATED
(`VkDescriptorSetVariableDescriptorCountAllocateInfo`): the largest of the engine's
three capacities (4096, 8192 or 65535) the device's own limits can hold. The layout
is therefore always as wide as the engine could ever need, while the memory a
device pays for is the size it was asked for.

The rule that picks one of the three lives in `ShaderBindings.h`
(`ChooseBindlessTextureCapacity`) rather than in the Vulkan backend, because a
capacity is a property of the array the engine DECLARES; the backend asks the
engine for it. `ShaderBindings.cpp` holds the self-test of that rule, which the
engine runs while it starts: the interesting branches are the ones a LARGE device
never takes - a device that holds 8192 is allocated 8192, one that holds 4096 is
allocated 4096, and one that cannot hold 4096 is refused rather than under-sized -
so they are answered by arithmetic instead of being left to a machine nobody has.
A run can also CAP the choice through `graphics.bindlessTextureCapacity` in
`engine.json` (0 is the default: measure the device), which is how the acceptance
run forces the 4096 and 8192 allocations onto a device that would always be given
the ceiling.

Bindings 4-7 are the four blocks beside the camera, and they sit AFTER the
textures on purpose: a binding belongs to a resource, and the name map is what
places a block, so nothing that already worked had to move.

`VspPerFrame` and `VspLighting` are FILLED BY THE ENGINE: the first carries the
frame's index and clock (elapsed, delta and unscaled delta time), and the second
carries the frame's light - which is why a draw no longer hands a light to its
shader. `VspLighting` is the frame's and it is RESOLVED FROM THE SCENE: the engine
reads the scene's MAIN `VspEngine.DirectionalLight` once per frame
(`RenderPipelineManager.ResolveFrameLight`) and writes its direction and intensity
into the block's first row (xyz = the direction the light travels, w = intensity)
and its colour into the second (`float4 LightColor`), so two draws of one frame
cannot be lit differently and a scene with NO directional light is drawn unlit
rather than handed a default sun. `RenderSettings.FrameLight` / `FrameLightColor`
are the readout of what the frame is being lit by. The demo's shader reads the block
by declaring `CONSTANT_BUFFER(Lighting)`, and its per-draw block became 96 bytes of
what is genuinely the DRAW's own (world matrix, colour, ambient fill).

`VspPerMaterial` is FILLED PER DRAW: a pipeline sets what a draw is made of with
`CommandBuffer.SetMaterialConstants`, the engine copies it into that draw's own
256-byte slot of the frame's material buffer and binds binding 4 with the draw's
dynamic offset - so a material's data no longer travels in the block that carries
the draw's transform, and two draws of one material are two slots of the same
bytes. The demo's shader reads its colour from it (`CONSTANT_BUFFER(PerMaterial)`),
which left its per-draw block 80 bytes of what is genuinely the draw's own (world
matrix and ambient fill).

`VspShadow` holds the frame's LIGHT-SPACE MATRICES: the engine builds a light view
and a light view-projection fitted to the frame's camera (the light looks along the
direction it travels, the box is centred on the camera and as deep as its far
plane) and writes both into binding 7. They are ARITHMETIC, so they are verified by
arithmetic: `RenderCore::RunShadowSelfTest` answers six questions about them at
startup (a frame with no camera builds nothing; both matrices are finite; the box
is centred on the camera and inside the depth range; and the light's direction
really is the box's depth axis, in the right direction) and the engine logs the
report.

What this is NOT is a shadow MAP: a depth target rendered from the light and
sampled by the draws is a pass of its own (a render target, a depth-only pipeline,
a comparison sampler) and does not exist yet. The matrices are the transform that
pass would use - and filling the block is what lets a shader declare
`CONSTANT_BUFFER(Shadow)` today.

Both blocks are bound with a **dynamic offset**: one buffer holds the block of
every draw of a frame, and the offset the draw binds selects its own - which is
what a push constant used to do. The numbering is by **resource, matched across
the whole Pass**, so both stages of a Pass agree on one number for a block they
share. A container whose reflection disagrees with the engine's table - an unknown
kind, or a binding the engine does not provide - is rejected while loading, by
name, instead of failing inside the driver.

A Pass that does write its own bindings keeps them. The test is made on the whole
compiled source, so a `[[vk::binding]]` or `register(...)` written in an included
`.hlsl` file counts just as much as one written in the Pass block itself, and
`--keep-explicit-bindings` turns the automatic assignment off for a whole run.

**Reflection comes from the SPIR-V itself.** HLSLCC reads the compiled module back
and reports the entry point, the interface variables with their locations and
types, the descriptor bindings with set/binding/kind, and the member layout of
every uniform block it declares
- into the container's index table and reflection records, as
`<name>.reflection.json`, and as a console summary. The runtime keeps what it read
in `Classes/Shader` so a pipeline can size its draw block and check itself
against the shader it loaded.

### 5. A transform has two coordinate spaces; a camera turns them into pixels

**Local and world.** A `Transform` stores the LOCAL position, rotation and scale
a script writes, plus the parent link and the children that make up the scene
graph. The WORLD transform is derived from that chain and cached, so a child that
follows its parent pays for one matrix multiply, not for a walk up the graph:

```csharp
Transform child = someObject.Transform;
child.SetParent(parentTransform, keepWorldPosition: true);   // stays where it is
Vector3 local = child.LocalPosition;      // relative to the parent
Vector3 world = child.Position;           // where the scene says it is
Matrix4x4 toWorld = child.LocalToWorldMatrix;
```

`VspEngine/SceneSerializer` records a whole scene to JSON with BOTH spaces -
local is what a file stores, world is what that put in the scene - and reads it
back:

```json
{ "name": "DemoCube", "parentGameObjectHandle": 268435460,
  "localPosition": { "x": 0, "y": 0, "z": 0 },
  "worldPosition": { "x": 0, "y": 0, "z": -3 } }
```

**Cameras.** A `Camera` belongs to a game object, so its transform is where it is
and which way it looks (down its local -Z, Y up). Three projection modes:

| Mode | Described by | Use |
| ---- | ------------ | --- |
| `Orthographic` | `OrthographicSize` (half height in world units) | flat content: a world unit stays the same size however far away it is |
| `Perspective` | `FieldOfView` (vertical, degrees) | the usual 3D camera |
| `Physical` | `FocalLength`, `SensorWidth`/`SensorHeight`, `Aperture`, `FocusDistance` | a real lens: a 50 mm lens on a full-frame sensor is 27 degrees, and the aperture and focus distance travel to the shader |

A pipeline renders from a camera by handing it to the frame:

```csharp
commandBuffer.SetCamera(camera);   // fills the engine's camera uniform buffer
```

The engine writes that buffer from the camera - view-projection, view, projection,
camera-to-world, the camera position, the aperture and the focus distance - so a
shader reads the camera the pipeline chose without managing a buffer of its own.

### 6. Everything is drawn in 3D

The render pass has a **color and a depth attachment** (one depth image per
swapchain image), and a pipeline states whether it tests and writes depth:

```csharp
builder.SetCullMode(CullMode.Back)
       .SetDepthTest(true, true, CompareOperation.LessOrEqual);
```

Meshes are drawn through a vertex buffer and an **index buffer**
(DrawIndexed), each draw carrying its own world matrix in its own per-draw
uniform block, and the camera block supplies the view-projection. There is no 2D
pipeline, no 2D render pass and no 2D shader convention: the demo's interface is a
mesh in the same scene as the cube, drawn through the same camera, culled and
depth-tested exactly like it.

A pipeline does not even need a mesh. The **sky** is one fullscreen triangle whose
three corners come from `SV_VertexID`: its pipeline states no vertex stride and
no vertex attribute at all, its draw binds no vertex buffer, and its depth test
always passes without ever writing depth - which is exactly what lets it be drawn
first and still leave the depth buffer untouched for the scene to fill.

### 7. Materials drive what is drawn

A renderable component points at a **material**; the material points at a
**shader** and carries that shader's property values and keywords:

| Layer | Type | Role |
| ----- | ---- | ---- |
| Native | `Classes/Shader`   | the compiled modules of every variant, the queue, the properties, the keyword groups |
| Native | `Classes/Material` | one shader plus the values and keywords a draw uses |
| C#     | `VspEngine.Shader`  | reference handle: `Shader.Load("LitCube")` reads the compiled shader |
| C#     | `VspEngine.Material` | reference handle: `SetFloat`, `SetVector`, `SetKeywordEnabled`, `ResolveVariantIndex` |

`Assembly/Assets/Scripts/Rendering/LitCubeRenderPipeline.cs` builds **one graphics pipeline per
shader variant** and picks between them from each drawable's material, so a variant
is only paid for when something actually selects it. The engine names no shader
property: `_BaseColor` and `_Ambient` live in `Assembly/Assets/Scripts/Rendering/LitCubeMaterial.cs`,
next to the shader that declares them.

### 8. A frame is a render graph - inside a frame the engine owns

The engine frames every frame: the frame driver (`RenderPipelineManager`) gathers
the draw list, asks the pipeline for its `Camera`, hands that camera to the frame,
opens the render pass with the colour a game set in `RenderSettings.BackgroundColor`
and paints the sky into it - all before a single pass of the game's runs. A pipeline
records passes INSIDE that frame and neither opens nor closes it, which is what makes
the sky, the clear and the camera properties of the frame rather than of any pass.

A pipeline that draws more than one thing stops being a list of calls and becomes a
graph of passes. `VspEngine.Rendering.RenderGraph` is that graph:

```csharp
frameGraph.Reset();
RenderGraphTextureHandle fontAtlas = frameGraph.CreateTexture("UiFontAtlas", 1024, 1024, slot);

frameGraph.AddPass("Cube").WriteBackBuffer().SetExecute(DrawCubePass).Done();
frameGraph.AddPass("Interface").WriteBackBuffer()
          .ReadTexture(fontAtlas).SetExecute(DrawInterfacePass).Done();
frameGraph.AddPass("DiagnosticsOverlay").WriteBackBuffer()
          .SetEnabled(false).SetExecute(DrawOverlayPass).Done();   // culled

if (frameGraph.Compile())
{
    frameGraph.Execute(context);      // the surviving passes, in dependency order
}
```

`Compile()` culls every pass that cannot reach the back buffer, orders what is left
with a stable topological sort (so independent passes keep the order they were added
in), refuses a graph with no back-buffer pass and reports a cycle by name instead of
hanging. It also tracks each resource's first and last use - its lifetime - and the
peak number of live resources. Logging in a graph that is compiled once per frame
would bury the log, so nothing is written on the success path: a pipeline that wants
the details asks for `GetDebugSummary()`.

### 9. The interface: the engine draws it, from data or from code

**The interface is the engine's, like the sky.** `VspEngine.UI.UiSystem` owns the
frame's UI - its renderer (the shader, one pipeline, one dynamic vertex and index
buffer per frame, the 1x1 white texture solid fills sample) and the canvases it
draws - and `RenderPipelineManager` calls it in every frame, after the active
pipeline's passes and before the render pass is closed:

```
engine: gather the draw list, set the camera, open the render pass, paint the sky
game:   the active pipeline records its own passes
ENGINE: UiSystem.RenderFrame(...)      <- the interface, on top of them
engine: close the render pass, submit
```

The UI is therefore recorded into the same command buffer, the same render pass
and the same depth buffer as the scene, through the same wrapped graphics API -
being the engine's does not mean bypassing the engine's render flow, it means
being part of it. A game shows an interface by publishing a canvas, not by
recording draws, and a game that publishes none still gets one if its layout file
is loaded.

**Two layout sources, one job each.** They are drawn in one frame, the layout
first and the code canvas on top of it, so a game binds behaviour onto a layout
instead of re-describing it:

| Source | What it says | Where it lives |
| ------ | ------------ | -------------- |
| **JSON layout** | *what the interface IS*: which elements exist, where they sit, how they look, which localisation key a static label shows. Data, read once, changed by editing a file | `<executable>\Ui\<name>.json`, loaded by `UiSystem.LoadLayoutFromJson` |
| **Code (IMGUI)** | *what the interface SHOWS NOW*: a live readout, an element that exists only in some state, the pointer marker, what a click does. Behaviour, updated every frame | a `Canvas` the game builds in code and publishes as `UiSystem.ImmediateCanvas` |

The two meet by NAME: the document names its elements (`"name": "SpinButton"`)
and code finds them again with `UiSystem.FindElement<Button>("SpinButton")`, which
is what lets a layout own the structure while the game owns the reactions.

The document is read by the engine's own JSON reader (`Core/Json/JsonReader`,
through `VspJson_*`), so a layout, a locale catalog, a scene file and a shader
manifest all go through one parser and one set of errors:

```json
{
  "name": "DemoHudLayout",
  "theme":  { "PanelColor": "#1C1F26EB" },
  "elements": [
    { "type": "Image", "name": "HudPanel", "rect": [18, 18, 330, 214],
      "color": "PanelColor", "borderColor": "BorderColor",
      "children": [
        { "type": "Text", "name": "Title", "rect": [16, 16, 298, 26],
          "key": "demo.title", "pixelSize": 22, "color": "TextColor",
          "verticalAlignment": "Middle" },
        { "type": "Button", "name": "SpinButton", "rect": [16, 84, 294, 34],
          "key": "demo.button.spin", "labelColor": "TextColor" }
      ] }
  ]
}
```

A colour is a theme role by name (`"PanelColor"`, `"AccentColor"`, ...) or a
literal `#RRGGBB`/`#RRGGBBAA`; a text is a localisation `key` or a literal
`text`; every field has a default, and a member that is missing or wrong keeps it
and is reported. `Assembly/Assets/Resource/Ui/DemoHud.json` is the worked example: the demo's
panel, accent bar, divider, title and three buttons are data, and its status line,
camera hint and pointer marker are code.

**THE EDITOR** (`Engine/Source/Runtime/Editor`) is what the immediate-mode layer is
for. `EditorUI.html` in the repository root is its design document - the one file that
says what the editor looks like - and the code is SEVEN FILES, and each of them owns one thing - which is what "the
views are windows whose drawing lives in OnGUI" means in code:

- **Why there is no separate look.** The editor's colours and marks live in ONE place
  (`EditorColors` and `EditorIcon`, in `EditorWindow.cs`) and the views draw their rows
  with the ENGINE'S own immediate-mode controls (`IMGUIUtility`: a tree node, a list row,
  a button, a number field, a toggle, a drop-down, a scrollbar). There is no second
  interface to keep in step with the engine's, and a control that changes its look changes
  the editor's too.
- **The chrome is the application's.** `EditorApplication` draws the menu bar (File, Edit,
  GameObject, View, Play), the toolbar (the play controls and what creates a scene object)
  and the status bar with `IMGUIUtility.MenuBarControl`, `ButtonControl` and `Label`.
  `EditorUI.html` in the repository root remains the design document.
- **`EditorWindow`** - THE BASE CLASS OF EVERY EDITOR WINDOW, and the one thing in an
  immediate-mode editor that cannot be immediate: a rectangle that survives the frame,
  the window's NAME in a title bar at its top-left, a CLOSE BOX at its top-right, a
  corner grip that resizes it, free movement by dragging the bar, and a content
  rectangle derived from its own bounds every frame so the window adapts to whatever
  size it is given. A subclass overrides ONE method - `void OnGUI()` - which the base
  calls once per frame after the chrome is drawn, with `Ui`, `Font` and
  `ContentBounds` already in hand, so code written there IS the window's drawing and
  runs automatically. A press that lands in a window raises it (`ZOrder`), so the
  window a person clicked is the one in front. `EditorDockWindow` derives from it and
  adds DOCKING: a window is docked to an edge of the workspace or floating over it,
  and pulling a docked window's title bar away from its dock floats it.
- **`HierarchyWindow`** - every game object the scene holds, read EVERY frame from the
  scene record the application captured, as a tree of carets and kind marks, with its own
  search field (a match keeps the path to it), a collapse per parent, a wheel scroll and a
  click that SELECTS the object the inspector then shows. The drawing is `OnGUI`.
- **`InspectorWindow`** - the selected object as the COMPONENTS it is made of, AND THE ONE
  VIEW THAT EDITS: its name, its active flag and its layer; a Transform of editable vector
  fields; a Camera whose projection, field of view (or orthographic size), clipping planes
  and "Main Camera" flag are editable; a Mesh Filter whose mesh can be assigned one of the
  engine's primitives; a Directional Light with its direction, colour, intensity and main
  flag; and every collider and rigidbody the object carries. A number is committed on Enter
  or when the field loses the focus - never on every keystroke - and **Add Component**
  really adds what the engine has (a mesh filter, a mesh renderer, a camera, a directional
  light, a box or sphere collider, a rigidbody), each addition logged. The drawing is
  `OnGUI`.
- **`ProjectWindow`** - the asset browser: the project's folders beside the assets of the
  selected one, with a search, a refresh and the create/delete actions a browser needs. The
  project itself is this file's other half: `Project` (the identity, paths, build, resource
  and packaging members of `Project/Config.json`), `ProjectFile` (which reads it and never
  writes it) and `ProjectAssets` (list, create and delete). The drawing is `OnGUI`.
- **`EditorApplication`** - the entry point and the shell: the overlay, the chrome, the
  three windows' layout and z-order, the selection, the scene file
  (`SceneSerializer`), the play state (its nested `PlayMode`, what **F5**/**F6** drive) and
  the SHADER BUILD: when the scene changes or a play session starts, it runs
  `VspBuildTool.exe --shaders` for the project, which is what "VspEditor works in
  coordination with VspBuildTool" means in code. **F2** saves the scene through the same
  call the menu's Save Scene makes.
- **`EditorGameModule`** - the `IGameModule` that starts the editor when the run names
  `VspEditor.dll` as its application, seeds an empty project scene (a camera, a sun, a
  stage and the cube parented to it), installs the engine's built-in pipeline when the
  project brought none, and releases both when the run ends.

It is an OVERLAY
of the engine's UI frame, not part of a game's interface: `UiSystem.ImmediateOverlay`
is called once per frame with the frame's own draw list, input and projection, so the
editor's quads are recorded on top of whatever interface the run published, in the same
buffer and the same render pass. There is ONE way to ask for it: `--editor` makes
`VspEditor.dll` the run's application, so the editor IS what the window shows rather
than an overlay on a game - a game has no way to open the editor over its own frame.

**THE ASSET LAYER IS THE ENGINE'S** (`VspEngine/Assets`, `VspEngine/Serialization`):
the `.vmeta` codec, the `.assets` document, the scene codec that writes one, the YAML
reader and writer both are written in, and `AssetDatabase`, which walks the asset
directory and lists every asset with its metadata (or the reason its metadata could not
be used). It sits beside `SceneSerializer` because a run that never opens the editor
still has to READ the files a project ships; the editor only decides WHEN to look.

**TWO WAYS TO BUILD AN INTERFACE, in one frame.** The retained-mode layer lives in
`VspEngine/UI/GUI` (`Canvas`, `UiElement` and the widgets): a widget is created
once, it holds its own state, and a frame walks the tree twice - resolving
positions and hit-testing, then drawing - which is what a JSON layout needs and
what the demo's HUD uses. `VspEngine/UI/IMGUI` is the other paradigm:
`IMGUIUtility` (a `partial` class, ONE FILE PER CONTROL) keeps NOTHING, a frame
calls the widgets it wants and what each call draws is the whole of a widget's life,
so a widget's identity is an `id` argument rather than an object. Its controls are a
label, a button, an IMAGE button, an image, a panel, a toggle, a horizontal and a
VERTICAL slider, a scrollbar, an input field, INTEGER and FLOATING-POINT numeric
fields, a TREE NODE, a LIST BOX, a DROP-DOWN, a MENU BAR with menu items, a TAB BAR,
a COLOUR PICKER and a COLOUR EDITOR (a hex field beside it) - and WINDOW FOCUS, which
is what a window layer raises a window by. The two share the frame's draw list, its captured input and
the theme (`UI/UiTypes`, `UI/UiTheme`, `UI/UiRenderer` stay in `UI/` for exactly
that reason), so one panel can come from a layout document and the next be drawn
immediately, both landing in one draw list in submission order.

**The widgets.** `VspEngine.UI` is a small flat-style framework: `Canvas` is the
root and owns the theme, the fonts and the render-target size; `Image` is a filled
rectangle (or a textured one) with an optional hairline border; `Text` is a run of
text; `Button` is the state machine - rest, hover, press, release - with a click
that fires only when the release lands inside it. `Toggle` IS a button: it inherits
that state machine and adds the box it draws and the boolean a click flips.
`Scrollbar` draws a track and a thumb for a `Value` in [0, 1]; dragging the thumb
keeps the pixel the pointer grabbed and pressing the track centres the thumb
under it, while the widget's `ThumbFraction` says how much of the content is
visible. `Image.ShowRawTexture` shows any `Texture2D` as it is - no tint, the whole
UV range - fitted inside the element at the texture's own proportions unless asked
not to, so a layout never has to know the texture's size. `InputField` is the one
widget that consumes typed characters, and it does so only while it has FOCUS: a
press inside takes it, a press outside gives it up, because the typed queue is
drained when the frame's input is captured (`UiInputState.Capture`) and two fields
that both read it would split one keystroke. Its value is a literal; only its
placeholder is a translation key. `Dropdown` is a `Button` header with the option
rows as its own children - they hit-test and hover correctly even though they are
drawn below the element's rectangle, and a caller therefore adds the drop-down
after the elements its open list must cover. `UiRenderer` owns what the
widgets do not: the shader, the pipeline, the per-frame buffers and the solid-fill
texture - and it draws EVERY canvas of the frame in ONE buffer upload, because two
uploads into the same dynamic buffer would overwrite each other.

Text does not come from a bitmap font baked into the engine. `Core/Text` rasterizes
a real face with **FreeType** into a 1024x1024 coverage atlas (white RGB, coverage in
alpha) on demand, and lays a UTF-8 run out into one glyph quad per code point, with
kerning from the face's `kern` table. A shader samples the atlas' alpha and
multiplies it by the vertex colour, which is why a solid panel, a glyph and an icon
are all the same draw.

Every string a player reads goes through **`Core/String/I18N`**, whose text is an
**ICU `UnicodeString`** and whose locales are **ICU `Locale`** objects:

- a `UnicodeString` is a length-counted UTF-16 string that already knows the Unicode
  rules the engine would otherwise have to write itself - code point access that never
  splits a surrogate pair, substring, search and comparison in code point order, and
  UTF-8 conversion that always produces well-formed text;
- an `ic::Locale` parses `"zh-CN"`, `"zh_Hans_CN"` and `"zh-CN-u-nu-latn"` itself,
  and `Locale::getDefault()` is what tells the engine what the machine is set to;
- a translation crosses the C ABI as **UTF-16 code units** - the encoding the native
  string already holds and the one a .NET `string` is made of - so the managed side
  gets the text with no conversion in between. The engine's own `VspString` stays the
  UTF-8 type of the file system, the log line and the C ABI; `I18N::FromUtf8` and
  `I18N::ToUtf8` are the only two places the encodings meet.

A key (`demo.title`) is resolved in the current locale, then in the fallback locale,
and finally resolves to the key itself - so a half-translated interface shows something
a developer can act on instead of a blank label. Catalogs are JSON files, one per
locale, staged next to the executable. `Text` takes a `TranslationKey` or a
`Literal`, and the widgets never see a hardcoded string.

### 10. Errors, and how the engine reports them

The runtime is built with `/EHs-c-` and `_HAS_EXCEPTIONS=0`, so **nothing throws**
and every failure travels through a return value. There are exactly two kinds, and
each has one prescribed reaction (`Core/Diagnostics/ErrorHandling.h`):

| Kind | Reaction |
| ---- | -------- |
| **Non-fatal** - the engine can keep running | log the reason, then return the EMPTY value (`nullptr`, 0, `false`, an invalid handle, an empty `VspString`); a void function just returns. `VSP_RETURN_EMPTY` / `VSP_RETURN_VOID` |
| **Fatal** - the engine cannot continue | log the reason, then call `ProcessFailedExit`, which writes the fatal entry with the collected log history, flushes every backend, shows the crash prompt when prompts are enabled and terminates with a non-zero exit code |

`ProcessFailedExit` is declared `[[noreturn]]`, so every call site reads as "the
engine stops here", and `Log` itself no longer terminates: writing a fatal entry
collects the crash report, killing the process is the exit path's job.

### 11. A frame is simulated, then drawn

`Physics/` is a simulation over the scene, not a world of its own:

| Type | Role |
| ---- | ---- |
| `Classes/Rigidbody` | the MOTION of an object: velocity, angular velocity, mass, gravity, drag, and whether it is resting |
| `Classes/Collider`  | the SHAPE of an object - box, sphere or triangle mesh - its offset, its restitution and its friction |
| `Physics/CollisionDetection` | the narrowphase: shape against shape, and rays against shapes, as pure functions on world-space shapes |
| `Physics/PhysicsWorld` | the step: gather, integrate, broadphase, narrowphase, solve, sleep - plus the raycasts a game asks for |

Two rules make it a simulation rather than a replay. **A collider says what an
object is; a rigidbody says that it moves** - so an object with a collider and no
body is the level, and every body collides with it without anything having to be
marked "static". And **the scene is the only state**: bodies and shapes are read
from the scene at the start of a step and written back at the end, so a destroyed
object, a disabled object or a re-parented one is handled by the code that already
handles it everywhere else.

The engine advances the world once per frame, between the scripts and the frame:

```
window messages -> input -> scripts OnUpdate -> PhysicsWorld::Step(dt) -> the frame driver renders the frame
```

so a script that sets a velocity or an impulse belongs to THIS frame's step, and
the frame draws where the bodies ended up. A game that wants the step itself - a
fixed-step accumulator, a replay, a paused editor - sets `Physics.AutoSimulation`
to false and calls `Physics.Step`.

A **mesh collider** is built from the same vertices and indices a mesh is drawn
with, which is what makes "what you see" and "what you collide with" one thing
rather than two that can drift apart. Its triangles are placed in the world once
per step; the box-against-triangle test separates with the usual separating-axis
tests but measures its depth along the triangle's own plane, because a triangle
has no thickness and a plane is the only thing that can answer "how far in" for
it.

**Documented simplifications of this first simulation step**, so a reader knows
where the model ends: contacts are resolved with linear impulses only (a contact
never torques a body, so an object turns through its angular velocity alone);
mesh-against-mesh pairs have no narrowphase and are reported as skipped; and the
broadphase is a plain sweep over all pairs, which is right for the scenes this
engine renders and wants a spatial partition beyond that.

### 12. What renders the scene, what lights it and what looks at it

Three rules the roadmap work settled, each answered in ONE place:

- **THE PIPELINE IS THE PROJECT'S, WITH A BUILT-IN FALLBACK.**
  `RenderPipelineManager.ActivePipeline` is the project's pipeline if its assembly
  installed one. When none did, the run is framed by
  `Rendering/BuiltinRenderPipeline`: it records no pass of its own - the engine has
  already cleared the frame, painted its sky and handed it the camera - and draws
  every draw item the engine gathered through the engine's `Vsp/SceneView` shader at
  its world matrix. `VspEditor` installs that fallback ONLY when
  `ActivePipeline` is null (`EditorGameModule`), which is what "the editor has no
  pipeline of its own" means in code.

- **THE SCENE'S MAIN CAMERA IS A SELECTION.** `Camera.Main` (and
  `Camera.IsMain`) select the ONE camera a scene is rendered through;
  `Scene::SetMainCamera` clears the flag on the previous one, so a scene can hold a
  second camera (a tool's own view) without two of them claiming the frame.
  `Camera.GetMainCamera()` answers the selected camera or NULL, and a scene with no
  main camera is a frame nobody looks at: the built-in pipeline draws nothing, and the
  editor's Inspector is where a camera is selected (its "Main Camera" toggle). The
  editor owns no camera of its own: its windows ARE the interface, and the scene behind
  them is the run's own frame.

- **THE SCENE'S SUN IS A `DirectionalLight` COMPONENT.** Every ray of it travels
  the same direction, nothing about it attenuates with distance and where its object
  stands changes nothing - there is no position in its data at all
  (`Classes/DirectionalLight`). It is aimed by the rotation of the object it belongs
  to while `UseTransformRotation` is on, or by the direction it was given when it is
  not. A scene has at most ONE main directional light (the first one created, or the
  one `IsMain` selected) and the ENGINE resolves that light into the frame's
  `VspLighting` block every frame - so **a scene with no DirectionalLight is drawn
  unlit**, and adding one is the whole of "this scene has a sun". The native
  self-test the engine runs while it starts answers the arithmetic of it: unit-length
  directions, the owner's rotation aiming the light, position independence and no
  attenuation.

## Features

- **Vulkan 1.3 bindless renderer (no 1.2 fallback)**
  - Device reports **Vulkan < 1.3** or lacks bindless descriptor-indexing features
    (descriptorBindingPartiallyBound / runtimeDescriptorArray /
    shaderSampledImageArrayNonUniformIndexing / descriptorBindingVariableDescriptorCount)
    -> startup error: "Unsupported device".
  - The **only** implementation is the bindless one: a sampled-image array of **4096,
    8192 or 65535 slots** - the largest the device's own limits can hold - allocated
    per descriptor set, whose layout declares the 65535 ceiling and whose per-set size
    is stated at allocation, indexed with `nonuniformEXT`. Texture slots are filled on
    demand by `CreateTexture`, so no texture is created unless a pipeline asks for
    one.
  - **Multiview**: a render target may have more than one view, which makes one render
    pass write the same geometry into several array layers of its attachments. The
    engine keeps one offscreen render pass per view count - a view mask is part of
    render pass compatibility - and a pipeline states the view count it is built for.
    The engine's multiview self-test creates a target at the DEVICE's own view limit
    (up to the engine cap of 8), records a real pass into it, and then reads one pixel
    of EVERY view back (`RenderTarget.TryReadViewPixel`, a one-texel image-to-buffer
    copy) and checks that each layer carries the value the probe shader computed from
    its own view index.
  - **Per-view shader vocabulary**: a stage reads `SV_ViewID`, which the compiler
    maps onto SPIR-V's `ViewIndex` builtin (and declares the `MultiView` capability
    for). HLSLCC therefore compiles every shader at **shader model 6.1** - the lowest
    model that has the semantic; 6.0 refuses it outright. `Engine/Shaders/Runtime/
    MultiviewProbe.vsf` is the engine's own probe: it writes `(viewIndex + 1) / 16`
    as a grey, which is what the acceptance run reads back out of each layer.
  - All Vulkan classes log their own errors through the engine Log module - there are
    no `VspString& outErrorText` out-parameters anywhere in `Graphics/Vulkan`.
  - Images and the sampler are separate descriptors, which is the layout HLSL
    `Texture2D` + `SamplerState` compiles to: the sampler is set 0 binding 3 and the
    images are the variable-count binding of set 1.
- **.vsf shader pipeline (HLSLCC, build time)** (`Programs/HLSLCC` +
  `Assembly/Assets/Shaders` + `Graphics/ShaderLibrary`):
  - one `.vsf` file per shader with its `Properties` block and its `Shader`
    block, which holds one or more `Pass` blocks,
  - entry points named in the file (`#pragma vertex` / `#pragma fragment`),
  - `#include` inside a Pass block, resolved against the shader's own directory,
  - four variant pragmas with the strip rules described above,
  - automatic injection of the Vulkan HLSL namespace and the engine's
    uniform-block rules comment (the `CONSTANT_BUFFER` vocabulary itself is part
    of the builtin library),
  - SPIR-V compilation through the DirectX Shader Compiler (loaded dynamically from
    the Vulkan SDK, `VSP_DXC_ROOT` or the executable's directory),
  - reflection read straight out of the produced SPIR-V: interface variables,
    descriptor bindings and the layout of every uniform block,
  - **one `.vsfo` container per shader**: an index table (which stage, how big,
    what it reflects) plus a data segment (the modules and their reflection
    records), which is the single file the engine loads,
  - an **HLSL builtin library** (`Vsp/Common`, `Vsp/Transform`, `Vsp/Texture`,
    `Vsp/Normal`, `Vsp/Lighting`) that a shader reaches with
    `#include <Vsp/Builtin.hlsl>`; HLSLCC resolves it against its own directory
    (`--builtin-directory` overrides that),
  - every stage is compiled at **shader model 6.1** (a language floor, not a second
    target): it is the lowest model that has `SV_ViewID`, which is how a stage of a
    MULTIVIEW pass knows which array layer it is filling,
  - a pass that declares **more blocks of its own than the binding slot pool has
    slots** (eight, bindings 8-15) is refused BY NAME while it compiles, naming the
    limit and the bindings it covers, so nothing is ever compiled against a binding
    outside the engine's descriptor set,
  - the shader BELONGS to the game Assembly, which compiles it while it builds;
    the engine only loads the resulting container.
- **The game owns rendering** (`Assembly/Assets/Scripts/Rendering` + `VspEngine.IGameModule`):
  the engine ships no pipeline and no shader. `Game.OnGameLoad` installs the
  game's pipeline, which loads its shader with `Shader.Load` and draws with it -
  everything a renderer does lives in the game Assembly, one `RenderPipeline`
  class and a couple of helpers next to the scripts.
- **Materials** (`Classes/Material` + `VspEngine.Material`): a component draws with
  a material, the material owns the shader plus its property values and keywords,
  and the pipeline keeps one graphics pipeline per shader variant.
- **A render graph in C#** (`VspEngine.Rendering.RenderGraph`): passes declare what
  they read and write, the graph culls what cannot reach the back buffer, orders the
  rest by dependency with a stable topological sort, refuses a graph with no
  back-buffer pass or with a cycle, and reports resource lifetimes and the peak
  number of live resources.
- **Native vector and matrix maths** (`VspCore/Math`): `Vector2`, `Vector3`,
  `Vector4`, `Matrix4x4` (column-major, the engine's Euler convention and Vulkan
  clip space) and `Quaternion`, exported to managed code as `VspMath_*` and wrapped
  by `VspEngine.NativeMath` - so the engine has one implementation of its own
  conventions instead of two that can drift apart.
- **A UI framework** (`VspEngine.UI`): `Canvas`, `Image`, `Text`, `Button`,
  `Toggle` and `Scrollbar` in a
  flat, minimal style - solid fills, one accent colour, hairline borders, no
  gradients and no shadows - drawn through the same camera and the same render pass
  as the 3D scene.
- **Real text, localised** (`Core/Text` + `Core/String/I18N`): FreeType rasterizes
  the face into a coverage atlas on demand, text is laid out one glyph quad per code
  point, and every string is a key resolved against a JSON catalog per locale with a
  fallback locale and the key itself as the last resort. The localisation service holds
  its text as **ICU `UnicodeString`** and its locales as **ICU `Locale`**, and hands a
  translation to managed code as UTF-16 code units - the encoding both sides already
  use.
- **The engine's error rule** (`Core/Diagnostics/ErrorHandling.h`): a non-fatal
  failure logs and returns the empty value, a fatal one logs and calls
  `ProcessFailedExit`, which reports the collected log history and terminates with a
  non-zero exit code. `Log` itself never terminates the process.
- **Complete keyboard + mouse input** (`Core/Input/InputManager`): held/pressed/released
  edge state, mouse position/delta/wheel, typed characters. Window messages flow
  Win32 -> events -> InputManager -> scripts. The per-frame edges are cleared by
  the ENGINE FRAME, not by the game and not by the input system on its own:
  `GameEngine::BeginFrame` opens the frame's input window
  (`InputManager::BeginInputFrame`) and `GameEngine::EndFrame` closes it
  (`InputManager::EndInputFrame`), so "a frame" has exactly one owner and a game
  cannot forget to end one. The three frame-ish pairs the engine used to mix up -
  the engine's frame, `RenderCore`'s command list and `InputManager`'s input
  window - now say which of the three they are.
- **Modifier keys, both ways** (`Core/Input/KeyCode.h`, `Classes/Input.h`):
  `Input.IsModifierDown(InputModifier.Shift)` answers for the modifier as a whole,
  while `LeftShift` / `RightShift` (and Control, Alt, Super) answer per SIDE. The
  window resolves the generic virtual key Windows reports to the side that
  produced it - from the scan code and the extended flag - and Windows' system
  keys (the Alt modifiers) now reach the input state at all, which is what used to
  make Alt invisible to a game.
- **Raw input** (`Input.SetRawInputEnabled`): what a mouse look wants - the
  movement of the DEVICE, with the cursor, the screen edges and the pointer's
  acceleration left out of it. The engine registers a raw mouse and keyboard for
  its window on request, reports the capability (`Input.IsRawInputAvailable`) and
  falls back to the cursor-derived delta where a platform has none, so
  `Input.RawMouseDelta` always reads a movement - and says which one it is.
- **One owner for a frame** (`GameEngine`, `Core/Engine.h`): `BeginFrame` empties
  the frame's command list and opens its input window, `EndFrame` clears the input
  the frame accumulated and recentres a locked cursor once. The ENGINE owns the
  frame, the graphics system owns the command list of that frame and the backend
  that plays it back, and a render pipeline records INTO the frame it is handed
  rather than opening one of its own.
- **Explicit service lifetime** (`Core/EngineServices`): the engine's process-wide
  services (scene, clock, input, graphics front end, render core, shader library,
  physics world, text service, localisation, output devices, script host)
  are created on first use through one registry, which records WHICH THREAD created
  each of them and reports a use from any other one, and which destroys them - in
  reverse creation order - when the host asks (`EngineServices::ShutdownAll`).
  Teardown is therefore explicit and ordered instead of depending on the
  static-destruction order at process exit, and a service used after that point is
  reported and re-created rather than dereferenced.
- **A pointer a game owns** (`Cursor`): `Visible`, `Confined` or `Locked`. A locked
  cursor is HIDDEN and put back at the centre of the window after every frame, so
  the movement a script reads is a movement of the hand and never runs out of
  screen - which is the whole of a mouse look. The engine takes the pointer only
  while the window is the one the player's input goes to (alt-tabbing gives it
  back), gives it back when the game ends, and refuses to take it at all in a run
  that asked not to (`--no-cursor-lock`).
- **Output devices** (`Core/Output/OutputDevice.h`): `DebugOutputDevice`,
  `ConsoleOutputDevice`, `FileOutputDevice` plus an `OutputDeviceRegistry` that
  enumerates ("gets") the available devices and looks them up by name.
- **Engine formatter with custom type support** (`Core/String/VspStringFormat.h`):
  `VspFormat::Format(...)` supports `{}`, `{n}`, `{:x}`, `{:#x}`, `{:X}`, `{:f}`
  placeholders. Custom types opt in by specializing the **`VspFormatter<Type>`**
  template struct and implementing its **`Parse`** (interprets the ":spec" text) and
  **`Format`** (appends the formatted value) static methods - see the
  `VspFormatter<Position2D>` specialization in `Scripting/ScriptTypes.h` (the
  ":p" / ":P" specifiers).
- **Pluggable logging** (`Core/Logging`): the `Log` facade formats each entry once
  and forwards it to replaceable `LogBackend`s (any `OutputDevice` adapts via
  `OutputDeviceLogBackend`). `Log` also keeps a bounded history of recent entries;
  a **Fatal** entry collects that history into a crash report, shows a crash prompt
  (unless disabled) and aborts the process.
- **Assembly loading** (`Scripting/ScriptEngine`): the engine resolves the interop
  bridge (`VspEngine.NativeBridge`) from **VspEngine.dll** and then loads the game
  **Assembly.dll** - the assembly that stores the user scripts - through the bridge.
  Script type enumeration and instantiation operate on the loaded game Assembly.
- **C# scripting via CoreCLR Hosting API** (`Scripting/ScriptEngine`):
  - `nethost.dll` -> `get_hostfxr_path` -> `hostfxr_initialize_for_runtime_config` ->
    `load_assembly_and_get_function_pointer`.
  - The **C++ host generates the non-negative InstanceID** (0 = invalid, 1-based),
    enumerates the managed script types itself (GetScriptTypeCount / GetScriptTypeName)
    and creates the native scene objects each instance is attached to.
  - Every managed `ScriptBehaviour` holds its own `IntPtr` (`NativePtr`, the object's
    GCHandle); the host passes that pointer back on every lifecycle call, so
    `NativeBridge` keeps **no instances Dictionary**.
  - Managed code calls back into the native core through `DllImport("VspCore")`
    (`Input`, `Time`, the scene object model, the wrapped graphics API), so interop is
    fully bidirectional.
- **A physics simulation** (`Physics/`): `Rigidbody` (the motion of an object),
  `Collider` (its shape: box, sphere or triangle mesh) and `PhysicsWorld` (the step,
  the broadphase, the narrowphase, the resolver and the raycasts). A body and a
  collider are native scene objects like a camera - they belong to a game object,
  whose transform places them - so the simulation owns no objects of its own and a
  destroyed object simply stops being gathered.
  - **Rigid bodies**: semi-implicit Euler for the integration and a SEQUENTIAL
    IMPULSE solver for the contacts (restitution, friction, `SolverIterationCount`
    passes, a stall guard), advanced in **fixed steps**: a frame accumulates its
    own length and runs as many whole steps of `Physics.FixedTimeStep` (1/60 s by
    default, 0 = one step per frame) as it holds - so a stack settles the same way
    on a fast machine and on a slow one, and a frame that owed the simulation two
    steps runs two. A game that wants to drive the step itself sets
    `Physics.AutoSimulation = false` and calls `Physics.Step`.
  - **Cloth, hair, rope and soft bodies** (`Physics/SoftBodySolver`): a Verlet
    integrator with XPBD distance constraints - gravity and damping into the
    velocity, a Verlet prediction, `SubstepCount` constraint-projection passes with
    a per-constraint Lagrange multiplier and a compliance, then the velocity read
    back out of the position change, a ground plane with friction and pinned
    particles. `BuildRope` and `BuildCloth` lay out a chain and a patch; a game
    reaches them through `VspEngine.SoftBody`.
  - **Particles** (`Physics/ParticleSystem`): a fixed-capacity pool stepped with
    SEMI-IMPLICIT EULER - emitter shape, rate, speed and lifetime ranges, gravity,
    drag, a colour and a size over the life - with an engine-owned LCG (never
    `rand()`) so a run is reproducible, and refusals counted (`DroppedCount`)
    instead of silently lost. `VspEngine.Particles` is the script side.
  - Both report a **self-test** the demo runs at startup (`SoftBody.RunSelfTest`):
    a rope that hangs to its analytic length, a cloth whose longest constraint stays
    inside its stretch limit, particles resting on the ground, exactly
    `rate x time` emissions and a cap that holds.
- **One engine clock** (`Classes/Time`): the single owner of frame timing. The host
  MEASURES a frame (`Common/PlatformMisc`'s high-resolution timer) and hands the raw
  seconds to `Time::AdvanceFrame`, which applies the frame-step mode, the time scale
  and the stall guard, and publishes delta time, elapsed time, the frame count and a
  smoothed frame rate. `--fixed-delta-time=MS` configures the fixed step, so frame N
  always happens at N * step of engine time and a scheduled run is reproducible on
  any machine; `VspEngine.Time` is the managed view of the same instance, so a
  script, the render pipeline and the engine's diagnostics can never disagree about
  when "now" is.
- **An RHI layer with the platform below it** (`Graphics/` + `Platforms/`): the
  engine talks to ONE interface - `Graphics/GraphicsSystem` (the front end the
  managed side calls), `Graphics/Rhi/IGraphics.h` (what a backend implements),
  `Graphics/Rhi/RhiTypes.h` (the handles and descriptors that cross it) and
  `Graphics/Rhi/RenderCore` (the recorded command list of a frame) - and the
  implementation sits UNDER `Platforms/`: `Platforms/Vulkan` decomposes the
  renderer into functional units - `VulkanInstance` (instance + surface),
  `VulkanDevice` (device + queues + helpers), `VulkanBuffer`, `VulkanImage`,
  `VulkanPipeline`, `VulkanDescriptors` (bindless), `VulkanSwapChain` and
  `VulkanRenderer` (the backend that owns them and plays the recorded frame back)
  behind a thin `VulkanContext` facade. Nothing above `Platforms/` names a Vulkan
  type: a second backend implements the same four headers. `VulkanRenderer` is the
  engine's ONE renderer - `VulkanRenderer2D` was a historical name for something
  that was never a 2D path: the engine draws everything, the scene and the
  interface alike, in 3D through the same render pass, depth buffer and camera.
- **Windows-only code encapsulated in Common** (`Common/PlatformMisc`,
  `Common/PlatformWindow`, `Common/PlatformDllMain`): every platform-specific
  call (window creation, dynamic library loading, environment variables, the
  high-resolution timer, window message injection, the debug output and the crash
  prompt) lives in Common behind `#if VSP_PLATFORM_WINDOWS`; the rest of the
  engine never includes a platform header. Only the executable entry point
  (`wWinMain` + the GPU-selection exports) stays in Launch, because Windows
  requires those in the .exe module.
- **Lightweight build system** (`VspBuildTool`): stages the built executables
  (Launch.exe, VspCore.dll, VspEngine.dll, Assembly.dll) and the necessary
  companion files (runtimeconfig, Vulkan loader, debug symbols) into the run
  directory - following the `Intermediate\Binaries\Debug_x64` layout - and
  makes the C# runtime reachable from it. It can also invoke MSBuild first.
- **Unity-style scripting model** (`VspEngine`): `GameObject` / `Component` /
  `ScriptBehaviour` with a lifecycle whose every hook has ONE meaning:
  `OnInit` (once, after every object of the scene exists), `OnStart` (once,
  immediately before that instance's first `OnUpdate`), `OnUpdate` (per rendered
  frame), `OnLateUpdate` (per rendered frame, at its END - after the frame was
  recorded and presented), `OnPhysicsUpdate(fixedDeltaTime)` (once per FIXED
  physics step, so a long frame runs it several times and a short one not at all)
  and `OnDestroy` (before the object stops existing). Plus `Input.GetKey(...)`,
  `Input.GetModifier(...)`, `Time.DeltaTime`, `Transform.Position`.
- **Engine-side meshes** (`Classes/Mesh`, `MeshFilter`, `MeshRenderer`): a `Mesh`
  holds positions, normals, texture coordinates and triangles as ARRAYS and can be
  built by hand (`AddVertex` / `AddTriangle`), generated (`CreateCube`,
  `CreatePlane`, `CreateSphere`) or edited field by field; `MeshFilter` attaches a
  mesh to a game object and `MeshRenderer` draws it with a material. A
  `MeshRenderer` is gathered by the engine like any other renderable, and the mesh
  it draws is the one its filter names.
- C++20, MSVC, **no C++ exceptions** (`/EHs-c-`, `_HAS_EXCEPTIONS=0`). Function names are
  PascalCase; class fields use Hungarian notation (`m_pDevice`, `m_nFrameIndex`,
  `m_fDeltaTime`, ...). The precompiled header (`Common/RuntimePCH.h`) contains **no
  standard-library includes**: every translation unit and header declares the headers
  it actually uses.

## Demo (acceptance test)

`Assembly/CubeController.cs` (the game Assembly loaded by the engine) drives the
demo: a **grey cube that is a physics object** - a `Rigidbody` carrying its
velocity and its spin, and a `BoxCollider` that is its shape - dropped onto a
ground plate whose `MeshCollider` is built from the plate's own triangles, under
the **engine's sky**, seen through a **third-person camera that follows it**, plus a
flat interface drawn on top of the scene.

The camera opens 45 degrees above the horizon, behind the cube, and always looks AT
it: it is placed along the direction its own angles give, one "distance" from the
cube, so the cube is centred by construction rather than by a second aiming step.
The pointer turns it and tilts it:

| Input | Action                                                          |
| ----- | --------------------------------------------------------------- |
| W / A / S / D | push the cube over the ground, relative to the camera    |
| Mouse left / right | swing the camera around the cube - a full 360 degrees, wrapping rather than stopping |
| Mouse up / down    | raise or lower the camera. The tilt is about the camera's OWN right axis, so "up and down" means the same thing at every yaw; the range is 178 of the 180 degrees a vertical view has |
| Mouse wheel   | move the camera closer to / further from the cube        |
| (the pointer) | hidden while the demo runs, and held at the centre of the window after every frame, so one movement of the hand can turn the view as far as the player keeps moving |
| T             | flip the spin: clockwise about Y, or counter-clockwise   |
| R             | drop the cube again from its starting height             |

The cube falls, bounces (restitution 0.4 against the plate's 0) and comes to rest
ON the plate - at exactly the height the collision resolution allows, which is what
the acceptance test asserts on. W/A/S/D set the cube's horizontal VELOCITY rather
than its position, so releasing the keys lets friction bring it to a stop. The spin
is the body's angular velocity, so a contact can never fight a script over the
rotation. The camera looks past the cube's own collider (a ray towards it leaves
the cube from the inside) and stops in front of whatever the physics world finds
between the cube and where it wants to be - which is what keeps the view out of the
ground when the cube is watched from below.

The **sky** is not the demo's at all: the engine paints it into the frame before
the demo's first pass runs, out of the shader it ships
(`Engine/Shaders/Runtime/Skybox.vsf`), and the demo's render graph has no sky pass
in it. What a game changes is the MATERIAL - one line puts a sky of its own in
`RenderSettings.Skybox`, which the demo does partway through a run so the
acceptance can watch the sky change from the engine's blue to the game's dusk.
`RenderSettings.CreateSkyboxMaterial()` is how that material is made, and a game
wanting a wholly different sky writes its own shader for it and hands over a
material of that.

The sky itself is one fullscreen triangle: three vertices and no vertex buffer,
whose fragment stage turns every pixel back into the world direction it looks along
through the camera block of the frame. The colour is a pure function of that
direction - a gradient from the zenith, past the horizon, plus the sun's disc and
glow - so it never moves with the camera, only with where the camera looks.

Every static string the interface shows is a localisation KEY
(`demo.title`, `demo.hint`, ...) resolved by the engine's native
`Core/String/I18N` service from `Assembly/Assets/Resource/Locales/<locale>.json`, so the same
build reads correctly in English and in Chinese.

The script owns no render state: it writes velocities, turn rates and a drop
request into the native scene, and the game's render pipeline reads the result
while it builds the frame.

`Assembly/Assets/Scripts/Rendering/PhysicsSelfTest.cs` asks the collision code four questions whose
answers are arithmetic - a ray into a sphere, into a box, into the same box turned
45 degrees about Y, and into a triangle mesh - before the demo relies on it for
anything. It is the demo's own check, not the engine's: the shapes the demo's scene
does not use are exactly where an error would hide.

## Building

Requirements: Visual Studio 2026 (v145 toolset), .NET SDK 10 and a Vulkan SDK
(the project looks for `Engine/Source/Thirdparty/Vulkan` first, then the
`VULKAN_SDK` environment variable).

The runtime links two **static** third-party libraries, and each ships BOTH CRT
flavours because the linker refuses to mix a release-built static library into a
`/MDd` image (`LNK2038`):

| Library | Release | Debug | Source |
| ------- | ------- | ----- | ------ |
| FreeType 2.14.3 | `Engine/Binaries/freetype/freetype.lib` | `freetyped.lib` | `Engine/Source/Thirdparty/FreeType2` |
| ICU 77.1 (common + i18n, data stubbed) | `Engine/Binaries/ICU/icu.lib` | `icud.lib` | `Engine/Source/Thirdparty/ICU/icu4c-77_1` |

ICU's debug library is built from the recipe the repository already carries, with
the CMake that ships with Visual Studio:

```
cmake -S Engine/Source/Thirdparty/ICU/icu4c-77_1/BuildToStaticLibrary ^
      -B Engine/Intermediate/ICU/build -G "Visual Studio 18 2026" -A x64 ^
      -DCMAKE_CXX_STANDARD=17 ^
      -DCMAKE_ARCHIVE_OUTPUT_DIRECTORY=Engine/Intermediate/ICU/lib
cmake --build Engine/Intermediate/ICU/build --config Debug --parallel
copy Engine\Intermediate\ICU\lib\Debug\icu.lib Engine\Binaries\ICU\icud.lib
```

It needs no ICU data files: the runtime uses `UnicodeString` and `Locale`, and
neither reads locale data, which is why the recipe builds ICU with
`UCONFIG_NO_FILE_IO` and `stubdata.cpp`.

Shaders are `.vsf` files and are compiled to SPIR-V by **HLSLCC**, which needs the
DirectX Shader Compiler (`dxcompiler.dll`). It is loaded at runtime from, in
order: the directory of the executable, `%VSP_DXC_ROOT%\bin`, `%DXC_ROOT%\bin`,
`%VULKAN_SDK%\Bin` (the Vulkan SDK ships DXC), and the repository's own
`Engine/Source/Thirdparty/dxc`. No import library is needed.

The game Assembly's build step runs `Engine/Tools/Build/CompileShaders.ps1`, which
compiles every `Assembly/Assets/Shaders/*.vsf` into the `Shaders` folder next to the
executable - the folder the engine loads from. The step skips itself while
`HLSLCC.exe` is not built yet, and the acceptance run always recompiles the shaders
itself.

```
msbuild VspEngine.slnx /restore /p:Configuration=Debug /p:Platform=x64
```

### VspBuildTool (lightweight build system / stager)

`Engine\Intermediate\Binaries\Debug_x64\VspBuildTool.exe` builds (optionally)
and stages everything the host needs into the run directory, which follows the
`Intermediate\Binaries\Debug_x64` layout (everything flat next to Launch.exe):

```
VspBuildTool.exe --build                 # msbuild the solution, then stage
VspBuildTool.exe --list                  # print the staging plan (no writes)
VspBuildTool.exe --config Release        # stage the Release binaries
VspBuildTool.exe --output Run\Debug_x64  # stage into a custom run directory
VspBuildTool.exe --clean                 # delete the run directory first
VspBuildTool.exe --shaders               # compile the project's shaders and exit
VspBuildTool.exe --shaders --shader-source Assembly\Assets\Shaders \
                 --output <run directory> --hlslcc <run directory>\HLSLCC.exe
```

`--shaders` is the mode the EDITOR runs (VspEditor's `ShaderBuild`): it compiles every
`.vsf` of the shader source directory with HLSLCC into `<output>\Shaders`, copies the
`.hlsl`/`.vsf` sources next to the results and exits without staging anything - which is
what lets an editor recompile while a run of its own is alive. The source directory, the
compiler's file name and the output folder's name all come from `Config/VspPaths.json`
(`shaderSourceRelativePaths`, `shaderCompilerFileName`, `shaderOutputDirectoryName`), and
`--shader-source`/`--hlslcc` override them. A source directory the configuration names but
the repository does not have is a note rather than a failure (a build may run in any
order); a `--shader-source` that is not there, a missing compiler or a shader that fails
to compile is an error and a non-zero exit.

The stager copies Launch.exe/.pdb, VspCore.dll/.pdb, VspEngine.dll/.pdb,
Assembly.dll/.pdb, the .deps.json files, Launch.runtimeconfig.json, VspPaths.json
and vulkan-1.dll (from `%VULKAN_SDK%\Bin`), stages the compiled shaders and the
game's asset folders, and makes the shipped C# runtime reachable. MSBuild is
located automatically (--msbuild override, MSBUILD environment variable, vswhere,
the configured installation paths).

**WHERE a run looks is configuration, not code** (`Config/VspPaths.json`). One
file names the .NET roots, the managed assemblies, the shader/locale/layout/font
directories, the log directory, the Vulkan loader and everything the HLSL cross
compiler has to find (the DXC include roots, dxcompiler.dll, the builtin library).
A relative value is resolved against the directory the executable lives in, so the
same file describes a run started out of the build tree and a self-contained run
directory; the executable loads the copy staged next to it, and falls back to
walking up for `Config/VspPaths.json`. Every component - Launch, the script host,
the shader library, the text service, the localisation service, HLSLCC
(`--paths`), VspBuildTool (`--paths`) and the managed engine
(`Application.GetPath`) - asks that one configuration instead of spelling a path
itself; a member that is missing or wrong keeps its built-in default and is
reported.

Standard layout: every build artifact (binaries, obj/, NuGet restore caches,
generated headers) lives under `Engine/Intermediate` (or `Engine/Binaries` for
third-party libraries) - nothing is ever written into `Engine/Source`. The shipped
.NET runtime lives in `Engine/Binaries/dotnet/runtime/10.0.10`; the engine probes the
known layouts at startup, so it runs both from a staged run directory and straight
out of the repository.

## Running

```
Engine\Intermediate\Binaries\Debug_x64\Launch.exe
```

Useful flags (see `LaunchLoop.cpp`):

| Flag                       | Meaning                                                    |
| -------------------------- | ---------------------------------------------------------- |
| `--frames N`               | exit after N frames (smoke tests)                          |
| `--fixed-delta-time=MS`    | advance the engine clock by a fixed step per frame          |
| `--silent`                 | errors go to the log; fatal crash prompt disabled           |
| `--no-cursor-lock`        | never take the user's pointer, even if the game asks for it |
| `--key VK:MS`              | post synthetic WM_KEYDOWN/KEYUP to the engine window        |
| `--capture N:path.bmp`     | save the framebuffer after frame N (BMP)                    |

Environment switches: `VSP_NO_VALIDATION=1` disables the Vulkan validation layer;
`VK_LAYER_PATH=<sdk>\Bin` makes an SDK that was never registered machine-wide
visible to the loader; `VSP_DXC_ROOT=<dir>` points HLSLCC at a DirectX Shader
Compiler installation.

### HLSLCC (shader compiler)

```
Engine\Intermediate\Binaries\Debug_x64\HLSLCC.exe <shader.vsf> [options]

  --output-directory <dir>   where the .vsfo/.spv/.json files go (created on demand)
  --builtin-directory <dir>  where the HLSL builtin library (<Vsp/...>) lives
                             (default: <exe dir>\Builtin; the build stages it)
  --used-variant <state>     keyword state the build uses; repeatable.
                             Strippable groups keep only these states, and their
                             default state when none is reported ("_" = none)
  --vertex-entry <name>      entry point for passes without a '#pragma vertex'
  --fragment-entry <name>    entry point for passes without a '#pragma fragment'
  --target-env <env>         SPIR-V target environment (default: vulkan1.3)
  -I <dir>                   extra include directory
  -D <name>[=value]          preprocessor definition
  --no-vulkan-namespace      keep the injected Vulkan HLSL namespace out
  --no-attribute-shorthands  keep the VSP_VK_* shorthands out
  --keep-explicit-bindings   keep the bindings a shader names itself
  --reflection-only          write only the reflection document
  --debug-info               compile unoptimised with debug information
  --quiet                    report failures only
```

## Acceptance test

**One project, one script.** Every project has its own acceptance runner, so a
change to one project is checked without paying for every other project's tests:

```
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.HLSLCC.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspCore.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspEngine.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.Assembly.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspEditor.ps1
```

| Script | Builds | Checks |
| ------ | ------ | ------ |
| `RunAcceptance.HLSLCC.ps1` | `HLSLCC.exe` + `HLSLCCLib` | every `.vsf` the run ships compiles - the game's two, the engine's four and the editor's `SceneView.vsf` - and every container, reflection record and binding is well formed (634 checks) |
| `RunAcceptance.VspCore.ps1` | `VspCore.vcxproj` | the native runtime answers for itself: the resource round trip, the mesh generator, the collision code, the physics world and the editor launch policy |
| `RunAcceptance.VspEngine.ps1` | `VspEngine.csproj` (+ the engine shaders) | what a FRAME shows: the engine's sky, the engine's interface drawn from its own JSON layout, the clock, the render graph, the localisation, and the engine's own self-tests |
| `RunAcceptance.Assembly.ps1` | `Assembly.csproj` (+ the game shaders) | what the GAME does: the cube falls, bounces and rests, the keys push it, the camera follows it, the pointer turns it |
| `RunAcceptance.VspEditor.ps1` | `VspTests.csproj` (+ the editor shader) | the editor codecs and project operations, its views, windows, tabbed centre column, menu bar and toolbar, its chrome and view state (the tools, the menus, the layer filter, the 2D switch, the world-to-picture projection and the gizmo's axes, the editor's widget theme, and the inspector's component rows), its play controls - including the one-frame Step - and transform toolbar, and the scene file round trip |

The **self-tests live in their own assembly**, `VspTests.dll`
(`Engine/Source/Runtime/Tests`). The editor, the engine and the game are therefore
compiled with no test code in them; the tests reference those assemblies, never the
other way round, and they say what they can answer for through
`VspEngine.SelfTestRegistry`. A run that stages no `VspTests.dll` simply reports no
suites and carries on.

**The full run** is still the thing to run before a release - one solution build,
every shader, the whole demo and every check:

```
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.ps1 -Configuration Release
```

The script runs both halves of the acceptance test:

1. **Shader compilation** (`VerifyShaderCompilation.ps1`) runs `HLSLCC.exe` over
   the seven shaders a run loads - the game's two, `Assembly/Assets/Shaders/LitCube.vsf`
   (the grey cube) and `Assembly/Assets/Shaders/UiQuad.vsf` (the flat interface), and
   the engine's five, `Engine/Shaders/Runtime/Skybox.vsf` (the sky) among them - and
   checks that

   - the `Properties` block, the `Shader` block, the `Pass` block nested inside
     it, the entry-point pragmas and the `#include` of the Pass block are all
     read out of the file,
   - one SPIR-V binary per stage of the default variant is written, each starting
     with the SPIR-V magic number and carrying the entry point of its stage,
   - `spirv-val` accepts both modules (when the SDK ships it),
   - the reflection document describes both stages, the vertex attributes, the
     resources and every uniform block, and **every resource sits on the
     engine's own binding**: the camera block on `k_nCameraUniformBuffer`, the
     per-draw block on `k_nDrawConstantBuffer`, a sampled image on
     `k_nBindlessTextures`, a sampler on `k_nBindlessSampler`.
     That check is what fails when a shader that declares FEWER resources than the
     engine provides is numbered as if the missing kinds were still there,
   - **the `.vsfo` container** the engine loads is well formed: the magic number,
     the version, the section table inside the file, one index entry per module of
     every variant, the stage/entry-point/pass/variant each entry names, the
     modules byte-identical to the loose `.spv` files, and the reflection the
     entries summarise and point at,
   - the manifest names the shader, its queue, its properties, its keyword groups
     and the module file of every stage - and every module it names exists,
   - the strip rules hold: without `--used-variant` a strippable group ships only
     its default state, reporting a keyword swaps which state ships, and reporting
     every state keeps every state,
   - a `Shader` block with **two** `Pass` blocks compiles both of them
     (`MultiPassTest.Forward.*.spv` and `MultiPassTest.Tinted.*.spv`), and a
     `Pass` written outside the `Shader` block is rejected with a clear error,
   - no shader source writes a binding itself, while a shader that DOES
     (`ExplicitBindingTest`, with the binding inside an included file) keeps its
     own numbers,
   - a shader that uses the **HLSL builtin library**
     (`BuiltinLibraryTest.vsf`, `#include <Vsp/Builtin.hlsl>`) compiles and its
     bindless resources land on the engine's bindings.

   The compiled output goes into the run directory's `Shaders` folder, so the
   same command compiles the shader the demo then loads.

2. **Engine behaviour** builds the solution, enables the Vulkan validation layer
   when an SDK is present, runs the demo with
   `--fixed-delta-time=16.6667 --frames=640` together with the scheduled key
   presses, mouse moves and captures below, **fails on any `[ERROR]`, `[WARNING]`
   or `[FATAL]` entry in the engine log**, and checks the captured frames with
   `AnalyzeShots.ps1`:

   - **the ENGINE's sky is drawn**: the band above the ground plate is bright and
     coloured where the clear colour would be nearly black - so the sky is there
     even though the demo's render graph has no sky pass at all,
   - **the cube is on screen in every capture** - the camera follows it, so it can
     never leave the frame however far it moves,
   - it is **grey**: the pixels of it carry no hue worth speaking of - a per-face
     palette would show as a saturation near 0.5 instead of 0.1, and would fail the
     check above first, because that counts exactly these neutral pixels,
   - **the sky material was replaced and the sky changed with it**: the first
     capture's band is the engine's blue and the last one's is the dusk the demo put
     in `RenderSettings.Skybox` - nothing else about the frame changed, no pass was
     added and no shader was touched,
   - the **light comes from straight above**: the upper part of the cube is far
     brighter than the lower part - with one colour on every face, that shading is
     the only thing that makes the shape read,
   - the **interface is drawn on top** of the scene, in the corner its panel is
     pinned to - and it is the ENGINE that draws it, from a JSON layout it read
     itself (the panel, its title and its buttons) and from the canvas the demo
     builds in code (the status line, the camera hint, the pointer marker), which
     is why the demo's render graph holds no interface pass either.

   The frames the pixel checks analyse are all taken with the camera where the demo
   opens, above the cube: the two extremes of the orbit are captured as `view`
   frames instead, and what they show is asserted on from the log, because a cube
   seen from straight below has no lit top face to measure.

   What a still frame cannot show is read out of the demo's twice-a-second state
   lines, out of the physics world's own reports and out of the engine clock's
   records:

   - **the engine loaded its own sky** (`Loaded shader 'Vsp/Skybox'`) and the
     demo's render graph has **no sky pass** in it, which is what proves the sky is
     the engine's and not a pass of the game's,
   - the **engine loaded and read the interface**: its UI renderer loaded
     `Assembly/UiQuad`, its own JSON reader parsed the demo's layout
     (`[JsonExports] JSON document '...\Ui\DemoHud.json' parsed`), the layout is
     drawn by the engine (`UiSystem: the layout '...' is loaded (11 element(s)) and
     is drawn by the engine`) and the demo's render graph holds **no interface pass**
     either - the interface is the frame's, like the sky, and not a pass of the
     game's,
   - the **collision code answered four known-answer checks** the demo runs when it
     starts: a ray into a sphere, into a box, into the same box turned 45 degrees
     about Y and into a triangle mesh each have to come back with the distance and
     the surface normal arithmetic says they must - which is what covers the shapes
     the demo's own scene does not use,
   - **the cube was dropped**: the first state line has it high above the plate and
     falling, and it reports itself **grounded** within the first second,
   - it **bounced** - the physics world's answer, logged as an impact speed, a
     rebound speed and a count - and then **came to rest on the plate at exactly
     y = 0.00** with no velocity at all, which is the height the collision
     resolution against the plate's two triangles produces,
   - **R dropped it again** and it landed a second time,
   - **W / D / A pushed it** the way the camera's frame says they should, and
     **T flipped the spin** to counter-clockwise, then back, while the cube kept
     spinning the whole time,
   - the **camera always looked at the cube**: the check recomputes, from every
     state line, that the camera sits exactly `distance` away from the cube and
     exactly as high above it as its pitch asks for - a rig that lost the cube, or
     one whose maths drifted from its own angles, breaks one of the two,
   - the **yaw covers a full turn** (it wraps past 180 degrees instead of growing)
     and the **pitch reaches both of its 89-degree stops**, which is the whole 178
     of the 180 degrees a vertical view has,
   - a horizontal mouse move leaves the pitch alone and a vertical one leaves the
     yaw alone,
   - **the ground stops the camera, not only the cube**: looking up from below, the
     camera is pulled in front of the plate and stays above it,
   - **the clock (`Classes/Time`) agreed with the frames**: every capture reports an
     elapsed time of exactly `(frame + 1) * 16.6667 ms`, which is what a fixed step
     that the clock itself accumulates has to produce,
   - the **localisation catalog was read** (`Locales/<locale>.json`, staged next to
     the executable by the Assembly's build), and all three shaders, the physics
     world and the render graph reported themselves ready,
   - **the pointer was asked for and not taken**: the demo asks for a locked cursor
     (it turns the camera with the mouse), and this run refuses it with
     `--no-cursor-lock` - an automated run happens on someone's desktop and must
     not hide their pointer or move it to the middle of a window. The engine says
     so, and the scheduled pointer positions therefore mean exactly what they say:
     a recentred pointer would measure every move from the centre.

   A third, short run is made WITHOUT that flag, because what the cursor does when
   it IS allowed has to be checked too: the engine has to report that it hid the
   pointer and held it at the centre of the window, and that it gave the pointer
   back when the window closed - a cursor left hidden would follow the user out of
   the engine.

   It then patches the binding of the camera block **inside the container** and
   runs the engine once more: the load must be refused, by name, with
   "the shader 'LitCube' reads 'CameraUniformBuffer' ... at set 0 binding 5, but
   the engine provides it at set 0 binding 0". That closes the loop from the bytes
   on disk to the error message.

The shader half can be run on its own:

```
powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\VerifyShaderCompilation.ps1
```

The equivalent command line:

```
Launch.exe --silent --frames=640 --fixed-delta-time=16.6667 --no-cursor-lock ^
  --key 0x54:0 --key 0x57:1500 --key 0x44:1500 --key 0x41:1500 ^
  --key 0x54:0 --key 0x52:0 ^
  --mouse 400:300:6300 --mouse 700:300:6400 --mouse 700:667:7800 ^
  --mouse 1900:667:8300 --mouse 1900:1900:8800 --mouse 1900:0:9300 ^
  --capture 40:shot0_initial.bmp --capture 60:shot1_after_T.bmp ^
  --capture 150:shot2_after_W.bmp --capture 235:shot3_after_D.bmp ^
  --capture 350:shot4_after_A.bmp --capture 430:shot5_after_reset.bmp ^
  --capture 460:shot6_at_rest.bmp ^
  --capture 500:view_looking_up.bmp --capture 560:view_pitch_up.bmp ^
  --capture 620:view_pitch_down.bmp
```

## Layout

- `Engine/Source/Runtime/VspCore`    - the native engine DLL. `Classes/` owns the object model, `Graphics/` the wrapped graphics API and the backends, `Scripting/` the CoreCLR host and every export managed code P/Invokes (the scene, the wrapped graphics API, the localisation and the JSON reader - `VspJson_*`). `Core/EngineFrame` owns one engine frame, `Core/EngineServices` owns the lifetime of every engine service, and all Windows-only code is encapsulated in its `Common/` folder behind `#if VSP_PLATFORM_WINDOWS`.
- `Engine/Source/Runtime/VspEngine`  - the engine's managed runtime assembly (VspEngine.dll): the object model reference handles, the Input/Time facades, the interop bridge, the RHI wrappers, the render-pipeline framework with the render graph and the frame driver (`Rendering/`), the UI framework the ENGINE draws every frame with (`UI/UiSystem`, `UI/UiRenderer`, `UI/UiLayoutLoader` and the widgets), the localisation facade (`I18N.cs`), the JSON facade over the native reader (`JsonDocument.cs`) and the native-maths facade (`NativeMath.cs`).
- `Assembly`                          - the game Assembly (Assembly.dll). Everything the project OWNS is under `Assets`, and it is grouped by what it IS: the CODE is `Assets/Scripts` (`Game` and the demo `CubeController`, the render pipeline the game installs under `Assets/Scripts/Rendering/` - including its render graph and the third-person camera rig - and the interface the game owns, `Assets/Scripts/UI/DemoHud.cs`); the SHADERS it ships are `Assets/Shaders/*.vsf`, which HLSLCC compiles during its build; and the RESOURCES are `Assets/Resource/` - `Config/DemoProject.json` (the project parameters the game reads), `Locales/*.json` (the translation catalogs) and `Ui/*.json` (the UI layout it ships as data). The build stages the engine's runtime folders next to the executable (`Shaders/`, `Config/`, `Locales/`, `Ui/`) and the whole `Assets` tree under `<run>/Assets`, which is the directory `Assembly.vproject` names as the project's asset directory.
- `Engine/Source/Runtime/Launch`     - the host executable: parses the command line, runs `GameEngine`.
- `Engine/Source/Programs/HLSLCC`  - the HLSL cross compiler `HLSLCC.exe`: the .vsf parser, Vulkan namespace injection, the DXC backend, the engine's binding rules, SPIR-V reflection and the `.vsfo` container writer. Nothing links it into the runtime.
- `Engine/Source/Shared`            - `VsfoFormat.h`, the one definition of the shader-container format that both HLSLCC (writer) and VspCore (reader) compile.
- `Engine/Shaders/Builtin`          - the HLSL builtin library (`Vsp/Common`, `Transform`, `Texture`, `Normal`, `Lighting`, `Builtin`), staged next to HLSLCC.exe and included by shaders as `<Vsp/...>`.
- `Engine/Shaders/Runtime`          - the shaders the ENGINE ships and loads at run time: `Skybox.vsf` (the sky every frame is painted with) and the HLSL it includes. `VspEngine.csproj` compiles them with HLSLCC into the run directory's `Shaders` folder, next to the game's.
- `Engine/Source/Programs/VspBuildTool` - the lightweight build system / stager described above.
- `Engine/Source/Thirdparty`  - imported third-party SDKs (Vulkan, dxc, glm, fmt, ...). Read-only: never modified.
- `Engine/Binaries`           - third-party binaries (dotnet runtime, Vulkan import lib, ...).
- `Engine/Intermediate`       - all build outputs: binaries, obj/, NuGet restore caches, generated shader header.
- `Engine/Tools/Build`        - the build steps: `CompileShaders.ps1` compiles a game's `.vsf` shaders into the run directory's `Shaders` folder.
- `Engine/Tools/Acceptance`   - the acceptance runner, the shader-compilation verifier and the captured-frame analyzer.
- `Engine/Source/Runtime/VspEngine/Impl` - the managed side's INTEROP, one file per feature named `<Feature>Impl.cs` (`InputImpl`, `SceneImpl`, `PhysicsImpl`, `CameraImpl`, `MaterialImpl`, `ShaderImpl`, `ResourceImpl`, `TimeImpl`, `ApplicationImpl`, `PlatformImpl`, `LogImpl`). EACH FILE DECLARES ITS OWN CLASS, named after the file (`CameraImpl`, `SceneImpl`, `InputImpl`, ...), so a call site reads `CameraImpl.VspCamera_...` and a feature's whole interop surface (233 declarations in all) is read in one place instead of looked up in a list that long. There is no shared `NativeApi` class: a module is read - and compiled - on its own, and each one names the library its declarations bind to (`VspCore`) itself. The rule the files follow is the same everywhere: one declaration per native export, same name, same argument order.
- `Engine/Source/Runtime/VspCore/Classes/Application` - THE RUN ITSELF, as a game reaches it: the window it draws into (size, aspect ratio, title) and whether the run is still going. It has two halves and the names say which is which - the ENGINE PUBLISHES (`PublishWindowSize`/`PublishWindowTitle`, called by `GameEngine` when the window is created and whenever it is resized, because the engine is the only thing that sees the platform window) and a GAME READS (and may `RequestExit`, which shares one flag with `GameEngine::RequestExit` so the two ways of asking for the run to end cannot disagree). It owns NO window: `Core/WindowHost` does - that class was called `Core/Application` and was renamed because it is the window's host, and because the name `Application` belongs to the game-facing concept the roadmap names.
- `Engine/Source/Runtime/VspCore/Graphics/ShaderBindings` - WHERE a resource lives, as the engine's own contract: the binding table (two descriptor sets, the engine's fixed blocks, the user block pool at bindings 8-15) and the bindless texture array's ceiling and three capacities. It is a header and a small .cpp, and the .cpp is the CAPACITY self-test: which of 4096, 8192 or 65535 a device is allocated is decided by two numbers the device reports, so the branches a large device never takes are answered by arithmetic while the engine starts rather than left to a machine nobody has. Both files know nothing about Vulkan: the backend asks THEM for the numbers.
- `Engine/Source/Runtime/VspCore/Classes/Resource` - the engine's FILES by resource name: a ROOT a relative name resolves against (an absolute name is left alone), and the read/write pair over the engine's own JSON tree. `LoadJson`/`SaveJson` are what "save an object" means here - a scene, a material, a configuration file - and `CreateJsonDocument` makes a document only when the name is not there yet (overwriting one because someone asked to create it would throw their work away). It holds NO cache: when a file is stale is a policy the caller owns. `RunSelfTest` writes a document, reads it back and compares the two texts, so the writer's quoting and escaping are answered by the code that has to be right about them.
- `Engine/Source/Runtime/VspCore/Core/Json/JsonWriter` - the half of the JSON module that was missing: a document could be READ and never WRITTEN, which is why saving anything meant hand-printing JSON in managed code and writing it with `System.IO`, past the engine's own file service. It is `JsonReader`'s twin - same tree, same "report through the return value" rule - and it keeps MEMBER ORDER (insertion order), so a document that is read, edited and written back keeps its shape and a diff shows only what changed. Numbers round-trip: a whole value is written without a decimal point, anything else with enough digits that reading it gives the same double. A value nested deeper than `k_nMaximumDepth` is written as `null` with the reason logged rather than recursing until the stack ends.
- `Engine/Source/Runtime/VspCore/Classes/Cursor` - the pointer, as a game reaches it: `GetMode`/`SetMode` is what the game ASKED FOR (re-applied every frame, so it survives the window losing focus), `IsPointerTaken` is what is ACTUALLY happening (the request, if the run allows it AND the window is the player's). An interface that draws its own pointer asks the second one. The vocabulary itself (`CursorMode`) lives in `Core/Input/CursorMode.h` beside `KeyCode.h`, because the input manager, this facade and the managed `VspEngine.CursorMode` all mirror it.
- `Engine/Source/Runtime/VspCore/Classes/SoftBody` and `Classes/Particles` - OWNERSHIP for the two standalone simulations: a fixed table of live objects, a 1-based handle per slot (`0` means "no object"), and `Resolve` - the one call every operation goes through, which refuses (and logs) a handle that was never issued or was destroyed. The simulations themselves are `Physics/SoftBodySolver` (Verlet/XPBD) and `Physics/ParticleSystem`, and `Scripting/SoftBodyExport.cpp` now only converts arguments for C#: it holds no state and no table. (The solver class was renamed `SoftBody` -> `SoftBodySolver` to match its file and to free the name for this manager.)
- `Engine/Source/Runtime/VspCore/Classes/Physics` - the SCENE-FACING physics API: gravity, the fixed step, the solver's iteration count, `Step`, the contacts and statistics of the last step, and `Raycast`. It forwards to `Physics/PhysicsWorld` and exists so a caller (a script, or the scripting exports that convert arguments for C#) never has to include the solver and never reaches into it. The two are different roles on purpose: this is the vocabulary, `PhysicsWorld` is the simulation.
- `Engine/Source/Runtime/VspCore/Physics` - the collision and simulation code: `CollisionDetection` (the shape and ray tests, as pure functions on world-space shapes), `PhysicsTypes.h` (contacts, ray hits and the limits a step works within) and `PhysicsWorld` (the step: gather, integrate, broadphase, narrowphase, solve, sleep, raycast). Nothing there knows about the renderer or the platform.
- `Engine/Source/Runtime/VspCore/Classes/Time` - the engine clock: the frame-step policy, the time scale, the stall guard and everything the engine reads about time. The platform part of timing (the high-resolution timer) stays in `Common/PlatformMisc`, so the clock itself is platform independent.
- `Engine/Source/Runtime/VspCore/Math` - the engine's own vector and matrix maths (`Vector2/3/4`, `Matrix4x4`, `Quaternion`), exported to managed code as `VspMath_*`. `Math/Simd.h` holds the four-lane float kernels the types are built on: SSE2 where the build has it (`IsSimdAvailable()`), plain loops otherwise, chosen at compile time by `VSP_SIMD_SSE2` and disabled altogether with `VSP_NO_SIMD`. The two paths compute the same values - the kernels are elementwise and a dot product's lanes are summed left to right, the order the scalar expressions are written in - so the vector operators stay `constexpr` and pick a path with `std::is_constant_evaluated()`: a constant expression never enters the SIMD branch. A `Vector3` (12 bytes) or `Vector2` (8 bytes) copies into a padded four-lane local before a kernel reads it, because a 16-byte load of the object itself would read past it; `Vector4` is exactly 16 and is read in place.
- `Engine/Source/Runtime/VspCore/Core/Text` - the native text service (`Font`, `TextSystem`): FreeType rasterization into a coverage atlas, laid out into glyph quads.
- `Engine/Source/Runtime/VspCore/Core/String/I18N` - the localisation service: locales, JSON catalogs, fallback and lookup.
- `Engine/Source/Runtime/VspCore/Core/Diagnostics/ErrorHandling.h` - the engine's error rule and `ProcessFailedExit`.
- `Engine/Source/Runtime/VspCore/Core/EngineFrame.h` - the single owner of one engine frame: `BeginFrame`/`EndFrame` for the host, and the two subsystem calls they stand for (the frame's command list and the frame's input window).
- `Engine/Source/Runtime/VspCore/Core/EngineServices.h` - the registry that owns every engine service: creation on first use, the thread that created each one, and an explicit, ordered `ShutdownAll`.
- `Engine/Source/Runtime/Launch/Windows/LaunchPlatformWindows.cpp` - the Windows half of the host's environment (`DOTNET_ROOT`), next to `wWinMain`.
- `Engine/Intermediate/Binaries/<config>/Locales` - the game's translation catalogs, staged next to the executable.
- `Engine/Intermediate/Binaries/<config>/Ui` - the game's UI layouts, staged next to the executable; `UiSystem.LoadLayoutFromJson` resolves a layout name against this folder.
- `Engine/Intermediate/Binaries/<config>/Config` - the game's PROJECT PARAMETERS, staged next to the executable from `Assembly/Assets/Resource/Config`; `Game.OnGameLoad` reads `DemoProject.json` through the engine's own JSON reader, so which shader the scene is drawn with, the light, the ground, the camera and the cube the script drives are data rather than code.
- `Engine/Intermediate/Binaries/<config>/Project` - the PROJECT CONFIGURATION (`Config.json`), staged from `Assembly/Project` and read - never written - by the editor. It names the project's asset directory, how its content is built (target platform, target configuration, compile-at-build) and which format its resources are saved in. It replaced the `.vproject` the editor used to create, generate and save.
- `Engine/Intermediate/Binaries/<config>/Assets` - the PROJECT'S CONTENT, staged with its folder structure kept (`Assets/Scripts`, `Assets/Shaders`, `Assets/Resource/...`). `Project/Config.json` names this directory as the project's asset directory, so the editor's Project panel browses the same tree the game shipped.
- `Engine/Source/Runtime/VspCore/Common/FileSystem` - reading and writing WHOLE files in one place. The loop that opens a file, reads it completely and closes it used to live in two readers (Core/Json, Graphics/ShaderContainer); it lives here now. (Core/Text's typeface loader keeps its own `OpenFileForReading`, because it hands the stream to FreeType, which reads it itself.) The platform part (opening, deleting, creating a directory, asking for a size) stays in `Common/PlatformMisc`. A read error is NOT treated as the end of the file: a caller is never handed a prefix of a document it asked for whole. `CreateDirectory` is the one place that walks the parent chain, because the platform creates a single level.
- `Config/VspPaths.json` - WHERE a run looks, as data: the .NET roots, the managed assemblies, the asset directories, the log directory, the Vulkan loader and everything the HLSL cross compiler has to find. The executable reads the copy staged next to it (`Engine/Intermediate/Binaries/<config>/VspPaths.json`) and otherwise walks up for this one; `VspCore/Common/VspPaths.h` is the loader and `VspCore/Common/VspPathBuilder.h` is what folds a relative value into an absolute path.
- `Engine/Intermediate/Binaries/<config>/Shaders` - the compiled shaders the engine loads: the `.vsfo` container per shader, next to the loose SPIR-V modules and the JSON documents the tools read.
- `Engine/Intermediate/Binaries/<config>/Builtin` - the HLSL builtin library staged next to HLSLCC.exe.
