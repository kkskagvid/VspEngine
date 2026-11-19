#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ShaderBindings
	// -------------------------------------------------------------------------
	// Where the resources a shader uses live. THE ENGINE DECIDES THIS, not the
	// shader: a .vsf shader declares which resources it reads (a camera block, a
	// per-draw block, the bindless texture array, the shared sampler, its own
	// blocks) and never writes [[vk::binding]] and never declares a push constant.
	// HLSLCC applies these numbers to the compiled SPIR-V (see its
	// SpirvBindingAssigner) and reports them in the shader manifest, so the engine
	// can check that a shader it loads really uses the set it provides.
	//
	// THERE ARE TWO DESCRIPTOR SETS, because one of the resources answers to a
	// rule the others do not: the bindless texture array is a VARIABLE-COUNT
	// binding, and Vulkan requires such a binding to be the LAST binding of the
	// set that declares it.
	//
	// ---- SET 0 (k_nDescriptorSet): the ENGINE'S OWN RESOURCES ----
	// They sit at fixed bindings, whatever a shader declares:
	//
	//   0  the per-frame camera block        a uniform buffer the engine fills once
	//                                        per frame from the camera the render
	//                                        pipeline handed over
	//   1  the per-draw block                a uniform buffer the pipeline fills per
	//                                        draw, bound with a DYNAMIC OFFSET so a
	//                                        frame's draws share one buffer
	//   3  the shared sampler                 the sampler those images are read with
	//   4  the material block                 a uniform buffer the pipeline fills per
	//                                        draw, bound with a dynamic offset
	//
	// plus the frame's own three blocks at 5, 6 and 7. Binding 2 is NOT DECLARED:
	// it used to hold the bindless array, and a binding number is a contract with
	// every compiled shader, so the number is left empty rather than re-used.
	//
	// ---- SET 1 (k_nBindlessDescriptorSet): THE BINDLESS TEXTURE ARRAY ----
	// ONE binding - the array (k_nBindlessTextures = 0) - and its layout declares
	// the 65535 ceiling a variable-count binding may have. The count a SET really
	// has is stated when it is ALLOCATED (4096, 8192 or 65535, chosen from the
	// device's own limits), so the layout is as wide as the engine could ever need
	// while the memory a device pays for is the size it was asked for.
	//
	// THE BINDING SLOT POOL is what the rest of SET 0 is: bindings 8 .. 15
	// (USER_BLOCK_BINDING_BASE .. k_nMaxBindingSlotCount - 1) are the slots a
	// shader's OWN constant buffers are placed in. A block the engine does not
	// know by name - CONSTANT_BUFFER(MyOwnThing) - is a SLOT, not an error: HLSLCC
	// gives it the next free slot of the pass, and the engine binds that slot with
	// the buffer and the dynamic offset a pipeline hands over through
	// GraphicsPipeline::SetUserBlock. The count is 16 as a whole, so the set has
	// 16 binding slots of which the engine owns the first 8.
	//
	// The pool is DELIBERATELY SMALL. A binding slot is a real descriptor: a set
	// with a thousand of them is a set desktop drivers handle badly, and the
	// engine's own resources are what need the room. A shader that declares more
	// of its own constant buffers than the pool has slots is refused BY NAME
	// while it loads, which is the honest answer.
	//
	// The numbering is by RESOURCE, not by declaration order: the camera block a
	// Pass opens with CONSTANT_BUFFER(PerCamera) always lands on 0 and its
	// per-draw block - CONSTANT_BUFFER(PreDraw) - on 1, whatever order the two
	// stages declare them in: the NAME decides, not the declaration order. A block
	// whose name is not one of the engine's fixed names is placed by SLOT instead,
	// which is why a shader can declare a block of its own at all.
	// -------------------------------------------------------------------------
	struct RUNTIME_API ShaderBindings
	{
		// The set every engine resource EXCEPT the bindless texture array lives in.
		// Its bindings are declared for BOTH programmable stages, so a shader may
		// read any of them from whichever stage it needs (a vertex stage
		// transforming by the camera and a fragment stage taking the camera
		// position from it are both fine).
		static constexpr uint32 k_nDescriptorSet = 0;

		// THE BINDLESS TEXTURE ARRAY HAS A SET OF ITS OWN. It is the one resource
		// whose SIZE is not a fact of the engine but of the device and of the
		// allocation, so it lives in a descriptor set whose ONLY binding is the
		// array - and Vulkan requires a variable-count binding to be the LAST (and
		// here the only) binding of its set. A layout is therefore declared for it
		// whose single binding carries the 65535 ceiling, and each SET that layout
		// allocates states the count it really has (4096, 8192 or 65535). A shader
		// declares its textures the way it always did; HLSLCC numbers them here.
		static constexpr uint32 k_nBindlessDescriptorSet = 1;

		// -------- The engine's FIXED block names --------
		// A shader declares a constant buffer by NAME - CONSTANT_BUFFER(PerCamera)
		// - and the ENGINE decides where it lands. The name IS the contract: the
		// same name means the same binding in every shader, whatever order the
		// stages happen to declare their blocks in. HLSLCC applies the table below
		// when it compiles a shader (SpirvBindingAssigner), and this engine checks,
		// when it LOADS one, that the shader really uses it - a name is never
		// silently read as a different block.
		//
		// Fixed name            what it carries                             binding
		//   VspPerCamera        the camera the frame renders from          0 (filled from the frame)
		//   VspPreDraw          the engine's per-draw block                1 (filled per draw)
		//   VspPerMaterial      every property of a material               4 (bound; the engine zero-fills it until a material's data is written through it)
		//   VspPerFrame         frame globals (time, frame index)          5 (filled from the frame)
		//   VspLighting         the lights the frame is lit by             6 (bound; zero-filled until the frame has lights)
		//   VspShadow           the shadow matrices the frame draws with   7 (bound; zero-filled until shadows exist)
		//
		// Bindings 2 and 3 are the bindless texture array and the sampler, so the
		// blocks are NOT contiguous: a binding belongs to a RESOURCE, and the name
		// map below is what a shader is placed by. A block that is bound but not
		// filled yet reads ZEROS, which is the honest answer while the engine has
		// nothing to put there.
		static constexpr const char* k_pPerCameraBlockName = "VspPerCamera";
		static constexpr const char* k_pPreDrawBlockName = "VspPreDraw";
		static constexpr const char* k_pPerMaterialBlockName = "VspPerMaterial";
		static constexpr const char* k_pPerFrameBlockName = "VspPerFrame";
		static constexpr const char* k_pLightingBlockName = "VspLighting";
		static constexpr const char* k_pShadowBlockName = "VspShadow";

		// The fixed name of the block the engine binds at a binding, or nullptr
		// when the engine binds no fixed block there (the texture array, the
		// sampler, and every slot of the user block pool, which a pipeline fills
		// itself). It is what turns "which block is this?" from a guess about
		// declaration order into a lookup.
		static const char* GetProvidedBlockName(uint32 uBinding)
		{
			switch (uBinding)
			{
			case k_nCameraUniformBuffer:     return k_pPerCameraBlockName;
			case k_nDrawConstantBuffer:      return k_pPreDrawBlockName;
			case k_nPerMaterialUniformBuffer: return k_pPerMaterialBlockName;
			case k_nPerFrameUniformBuffer:   return k_pPerFrameBlockName;
			case k_nLightingUniformBuffer:   return k_pLightingBlockName;
			case k_nShadowUniformBuffer:     return k_pShadowBlockName;
			default:                         return nullptr;
			}
		}

		// True when the engine binds a fixed uniform block at a binding - i.e.
		// when the binding is one of the six fixed blocks (2 and 3 are the texture
		// array and the sampler, and a user block slot is a block the PIPELINE
		// fills, not one the engine does).
		static bool IsUniformBlockBinding(uint32 uBinding)
		{
			return GetProvidedBlockName(uBinding) != nullptr;
		}

		// Binding of the per-frame camera block (a uniform buffer) - the block a
		// shader declares as CONSTANT_BUFFER(PerCamera).
		static constexpr uint32 k_nCameraUniformBuffer = 0;

		// Binding of the per-draw block (a uniform buffer bound with a dynamic
		// offset: one buffer holds the block of every draw of the frame) - the
		// block a shader declares as CONSTANT_BUFFER(PreDraw). It is where the
		// engine's own per-draw properties go, ALL of them in this ONE block.
		static constexpr uint32 k_nDrawConstantBuffer = 1;

		// Binding of the bindless sampled-image array INSIDE k_nBindlessDescriptorSet.
		// The array is the only binding that set has, so its binding is 0 and it is
		// the set's variable-count binding.
		static constexpr uint32 k_nBindlessTextures = 0;

		// Binding of the sampler those images are read with.
		static constexpr uint32 k_nBindlessSampler = 3;

		// Binding of the material block: every property of a material, so that a
		// draw's material data does not have to travel in the per-draw block. The
		// engine binds it with a dynamic offset (one slot per draw), and zero-fills
		// a slot until something writes it.
		static constexpr uint32 k_nPerMaterialUniformBuffer = 4;

		// Binding of the frame globals: what every draw of a frame shares and no
		// draw owns - the frame's index and its clock.
		static constexpr uint32 k_nPerFrameUniformBuffer = 5;

		// Binding of the frame's lighting: the lights every draw is lit by.
		static constexpr uint32 k_nLightingUniformBuffer = 6;

		// Binding of the frame's shadow data: the matrices a frame draws its
		// shadows with.
		static constexpr uint32 k_nShadowUniformBuffer = 7;

		// -------- The binding slot pool --------
		// The first binding a shader's OWN block may land on. Everything from here
		// to k_nMaxBindingSlotCount - 1 is a slot a pipeline fills, so a shader can
		// declare as many blocks of its own as the set has room for instead of
		// being refused for naming something the engine does not know.
		static constexpr uint32 k_nUserBlockBindingBase = 8;

		// Number of binding slots the engine's descriptor set has - the WHOLE set,
		// engine resources and user block slots together. It is the number the
		// Vulkan descriptor set layout declares bindings for: a shader can place a
		// block anywhere inside it, and nothing outside it is ever read.
		static constexpr uint32 k_nMaxBindingSlotCount = 16;

		// Number of binding slots a shader's own blocks may use:
		// k_nUserBlockBindingBase .. k_nMaxBindingSlotCount - 1.
		static constexpr uint32 k_nMaxUserBlockSlotCount = k_nMaxBindingSlotCount - k_nUserBlockBindingBase;

		// -------- The bindless texture array: ceiling, sizes, chooser --------
		// The array's LAYOUT declares one variable-count binding whose descriptor
		// count is the ceiling a Vulkan binding may have (65535 - the largest a
		// 16-bit descriptor count can express, and the value the roadmap asks for).
		// The count a SET is really ALLOCATED with is one of the three capacities
		// below, and WHICH one is not a fact of the engine but of the device: a
		// device that can hold only 4096 sampled images must not be handed a set of
		// 65535. The layout is therefore as wide as the engine could ever need while
		// the memory a device pays for is the size it was asked for.
		//
		// The CEILING is a layout contract (an array descriptor count of 65535 is
		// the largest a Vulkan binding may declare). The three SIZES below are the
		// DEFAULT LADDER this header documents and the self-test verifies; the
		// ladder a RUN allocates with is configuration (engine.yaml
		// graphics.bindlessCapacities), so a device with a different memory budget
		// can be described without recompiling. They stay here because the
		// self-test and the shader-contract checks are compiled against them - and
		// because a caller that wants to name one of the historical sizes without
		// including a rendering backend still can.
		static constexpr uint32 k_nMaxBindlessTextureCount = 65535;

		static constexpr uint32 k_nBindlessTextureCapacitySmall = 4096;
		static constexpr uint32 k_nBindlessTextureCapacityMedium = 8192;
		static constexpr uint32 k_nBindlessTextureCapacityLarge = k_nMaxBindlessTextureCount;

		// True when a number is one of the three DEFAULT sizes. The run-time
		// check is against the configured ladder (engine.yaml
		// graphics.bindlessCapacities); this one exists for the self-test and for
		// diagnostics code that names a historical size.
		static bool IsBindlessTextureCapacity(uint32 uCapacity);

		// The capacity a device can actually hold: the LARGEST of the three that fits
		// BOTH limits the device reports, and 0 when even the smallest does not fit -
		// which is a device this bindless-only engine refuses rather than one it
		// silently under-sizes.
		static uint32 ChooseBindlessTextureCapacity(
			uint32 uMaxPerStageSampledImages,
			uint32 uMaxDescriptorSetSampledImages);

		// The self-test of the numbers above: the three capacities, the ceiling they
		// fit under, and every branch of the chooser - INCLUDING the two branches a
		// device that reports an unbounded limit never takes. It is arithmetic over
		// this header alone, so it runs before a device exists and answers for the
		// sizes a run would allocate. Returns the number of failed checks; the
		// report (one line per check and a SUMMARY line) is written into pOutUtf8.
		static int32 RunSelfTest(char* pOutUtf8, int32 nCapacityBytes);

		// Number of bindings the engine's own resources occupy - below
		// k_nUserBlockBindingBase, which is what every other number here is.
		static constexpr uint32 k_nEngineResourceBindingCount = k_nUserBlockBindingBase;

		// Kept for the callers that describe the set as a whole: it is the number
		// of BINDING SLOTS the layout declares.
		static constexpr uint32 k_nBindingCount = k_nMaxBindingSlotCount;

		// True when the binding is one of the slots a shader's own block may take.
		static bool IsUserBlockSlot(uint32 uBinding)
		{
			return uBinding >= k_nUserBlockBindingBase && uBinding < k_nMaxBindingSlotCount;
		}

		// The binding slot a shader's own block index lives at, or
		// k_nMaxBindingSlotCount when the index does not fit the pool. HLSLCC
		// places a block the engine does not know by name with the SAME rule, so a
		// shader and the engine agree about where "the pass's block 0" is.
		static uint32 GetUserBlockBinding(uint32 uUserBlockSlotIndex)
		{
			return (uUserBlockSlotIndex < k_nMaxUserBlockSlotCount)
				? (k_nUserBlockBindingBase + uUserBlockSlotIndex)
				: k_nMaxBindingSlotCount;
		}

		// Range one binding of a per-draw block covers, in bytes: the whole block
		// of one draw. A shader whose block is larger than this cannot be drawn -
		// the uniform buffer the engine binds is 256-byte aligned, which Vulkan
		// guarantees for a dynamic offset on every device.
		static constexpr uint32 k_nDrawConstantBufferByteSize = 256;

		// Per-draw blocks one frame may set. It matches the command list's own
		// limit, so a frame that is recordable is also bindable; the buffer that
		// holds them is k_nMaxDrawConstantBufferCount * k_nDrawConstantBufferByteSize
		// bytes per frame in flight.
		static constexpr uint32 k_nMaxDrawConstantBufferCount = 4096;

		// User block slots one frame may bind. The buffer that holds them is
		// k_nMaxUserBlockBindingCount * k_nDrawConstantBufferByteSize bytes per
		// frame in flight, written once per frame and read through the dynamic
		// offset a pipeline passes for the slot it filled.
		static constexpr uint32 k_nMaxUserBlockBindingCount = 64;
	};
}
