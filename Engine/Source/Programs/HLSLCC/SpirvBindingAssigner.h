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
	// THE FIXED BLOCKS. WHICH uniform block is which comes from the vocabulary: a
	// block whose name the engine fixes (CONSTANT_BUFFER(PerCamera), (PreDraw),
	// (PerMaterial), (PerFrame), (Lighting), (Shadow)) takes that name's binding,
	// so the name - never the declaration order - decides where it lands. A name
	// the engine fixes but does not bind is REFUSED: compiling it would produce a
	// module against a binding the engine will never fill. The table of fixed
	// names below is what answers "is this name one of the engine's?".
	//
	// THE BINDING SLOT POOL. A block whose name is NOT one of the six fixed names
	// is not an error any more: it is a block of the PASS'S OWN, and it takes the
	// next free slot of the pool - bindings k_nUserBlockBindingBase (8) to
	// k_nMaxBindingSlotCount - 1 (1023) - in DECLARATION ORDER. The first such
	// block of a pass is slot 0 (binding 8), the next slot 1 (binding 9), and so
	// on. The slot is what the pipeline binds the block with, so the order is part
	// of the contract between this tool and the engine, and a pass that declares
	// more blocks of its own than the pool has slots is REFUSED here.
	//
	// The numbering runs over the WHOLE PASS, not over one stage: the vertex and
	// the fragment stage of a pass share one descriptor set, so a resource both
	// stages use gets one binding, and a pass's own blocks are numbered in one
	// order across both stages. Resources are matched by kind and name, which is
	// exactly how the two stages refer to the same resource.
	//
	// More than one resource of one numbered kind is numbered on from that kind's
	// binding, so a shader that declares two sampled images puts them at 2 and 3.
	// The engine only ever provides one of each, which is what the runtime check
	// on load is for.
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
