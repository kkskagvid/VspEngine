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
	// Pass opens with VSP_CONSTANT_BUFFER(Camera) always lands on 0 and its one
	// per-draw block on 1, whatever they are called and in whatever order the two
	// stages declare them.
	// -------------------------------------------------------------------------
	struct RUNTIME_API ShaderBindings
	{
		// Descriptor set every engine resource lives in. The bindings are
		// declared for BOTH programmable stages, so a shader may read any of them
		// from whichever stage it needs (a vertex stage transforming by the camera
		// and a fragment stage taking the camera position from it are both fine).
		static constexpr uint32 k_nDescriptorSet = 0;

		// Binding of the per-frame camera block (a uniform buffer).
		static constexpr uint32 k_nCameraUniformBuffer = 0;

		// Binding of the per-draw block (a uniform buffer bound with a dynamic
		// offset: one buffer holds the block of every draw of the frame).
		static constexpr uint32 k_nDrawConstantBuffer = 1;

		// Binding of the bindless sampled-image array.
		static constexpr uint32 k_nBindlessTextures = 2;

		// Binding of the sampler those images are read with.
		static constexpr uint32 k_nBindlessSampler = 3;

		// Number of bindings the engine's descriptor set layout declares.
		static constexpr uint32 k_nBindingCount = 4;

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
