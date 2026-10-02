#pragma once

#include <cstdint>
#include <string>
#include <vector>

#include "Result.h"
#include "ShaderReflection.h"

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// SpirvBindingAssigner
	// -------------------------------------------------------------------------
	// Assigns the descriptor bindings of a compiled shader. A shader never writes
	// [[vk::binding]] itself: the ENGINE decides where its resources live, and
	// this is where that decision is applied to the compiled SPIR-V.
	//
	// The engine's set is descriptor set 0, and each RESOURCE the engine provides
	// has its own binding there (VspCore/Graphics/ShaderBindings.h):
	//
	//   the camera block  -> 0    the per-draw block -> 1
	//   sampled images    -> 2    samplers           -> 3
	//
	// so the camera block lands on binding 0, the per-draw block on binding 1,
	// the bindless texture array on binding 2 and the shared sampler on binding 3,
	// whatever a shader calls them and in whatever order it declares them. A
	// shader that declares no resource of some kind does NOT shift the resources
	// after it: a shader that only samples textures still reads them at binding 2.
	// Kinds the engine does not number (storage buffers, storage images, combined
	// image samplers) keep the binding the HLSL compiler gave them.
	//
	// WHICH uniform block is which comes from the vocabulary: the block a Pass
	// declares with CONSTANT_BUFFER(PerCamera) compiles to the cbuffer this file
	// knows by name (k_sCameraBlockName) and takes binding 0; every other uniform
	// block is the per-draw block and takes binding 1. The engine binds ONE
	// per-draw block per draw, so a Pass that declares more than one is refused
	// here instead of producing a module the engine cannot draw with.
	//
	// More than one resource of one numbered kind is numbered on from that kind's
	// binding, so a shader that declares two sampled images puts them at 2 and 3.
	// The engine only ever provides one of each, which is what the runtime check
	// on load is for.
	//
	// The numbering runs over the WHOLE PASS, not over one stage: the vertex and
	// the fragment stage of a pass share one descriptor set, so a resource both
	// stages use gets one binding. Resources are matched by kind and name, which
	// is exactly how the two stages refer to the same resource.
	//
	// Nothing throws: a module that cannot be read is reported through a
	// HlslccResult and a message.
	// -------------------------------------------------------------------------
	class SpirvBindingAssigner
	{
	public:
		// Rewrites the descriptor set and binding of every resource of a pass in
		// place. Either module may be empty (a pass that only defines one stage).
		// Returns FailReflection when a module cannot be read, or when a resource
		// carries no binding decoration at all (which no compiler produces, so it
		// means the module is not a shader module).
		static HlslccResult AssignPassBindings(
			std::vector<uint32_t>& vertexSpirvWords,
			std::vector<uint32_t>& fragmentSpirvWords,
			std::string& outErrorText);

		// Number of kind groups the engine numbers in; exposed so the rule can be
		// reported and tested.
		static uint32_t GetKindCount();

		// The kind numbered at the given position of the engine's order.
		static ShaderResourceKind GetKindAt(uint32_t uKindIndex);
	};
}
