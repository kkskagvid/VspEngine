#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ShaderBindings
	// -------------------------------------------------------------------------
	// Where the resources a shader uses live. THE ENGINE DECIDES THIS, not the
	// shader: a .vsf shader declares which resources it reads (a camera block, a
	// per-draw block, the bindless texture array, the shared sampler) and never
	// writes [[vk::binding]] and never declares a push constant.
	// HLSLCC applies these numbers to the compiled SPIR-V (see its
	// SpirvBindingAssigner) and reports them in the shader manifest, so the engine
	// can check that a shader it loads really uses the set it provides.
	//
	// There are exactly four bindings, whatever a shader declares:
	//
	//   0  the per-frame camera block        a uniform buffer the engine fills once
	//                                        per frame from the camera the render
	//                                        pipeline handed over
	//   1  the per-draw block                a uniform buffer the pipeline fills per
	//                                        draw, bound with a DYNAMIC OFFSET so a
	//                                        frame's draws share one buffer
	//   2  the bindless sampled-image array   the textures a draw may read
	//   3  the shared sampler                 the sampler those images are read with
	//
	// The numbering is by RESOURCE, not by declaration order: the camera block a
	// Pass opens with CONSTANT_BUFFER(PerCamera) always lands on 0 and its
	// per-draw block - CONSTANT_BUFFER(PreDraw) - on 1, whatever order the two
	// stages declare them in: the NAME decides, not the declaration order.
	// -------------------------------------------------------------------------
	struct RUNTIME_API ShaderBindings
	{
		// Descriptor set every engine resource lives in. The bindings are
		// declared for BOTH programmable stages, so a shader may read any of them
		// from whichever stage it needs (a vertex stage transforming by the camera
		// and a fragment stage taking the camera position from it are both fine).
		static constexpr uint32 k_nDescriptorSet = 0;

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
		// when the engine binds no block there. It is what turns "which block is
		// this?" from a guess about declaration order into a lookup.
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

		// True when the engine binds a uniform block at a binding - i.e. when the
		// binding is one of the six fixed blocks (2 and 3 are the texture array
		// and the sampler, which are not blocks).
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

		// Binding of the bindless sampled-image array.
		static constexpr uint32 k_nBindlessTextures = 2;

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

		// Number of bindings the engine's descriptor set layout declares: the six
		// fixed blocks, the bindless texture array and the sampler.
		static constexpr uint32 k_nBindingCount = 8;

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
	};
}
