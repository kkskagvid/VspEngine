#include "SpirvBindingAssigner.h"

#include <cstring>

#include "ShaderSourceInjector.h"
#include "SpirvReflectionReader.h"

namespace Hlslcc
{
	namespace
	{
		// The engine's kind order. A resource of a kind that is not listed keeps the
		// binding the HLSL compiler gave it and is not renumbered.
		const ShaderResourceKind k_eKindOrder[] =
		{
			ShaderResourceKind::UniformBuffer,
			ShaderResourceKind::SampledImage,
			ShaderResourceKind::Sampler,
			ShaderResourceKind::StorageBuffer,
			ShaderResourceKind::StorageImage,
			ShaderResourceKind::CombinedImageSampler,
		};
		constexpr uint32_t k_nKindCount = sizeof(k_eKindOrder) / sizeof(k_eKindOrder[0]);

		// Descriptor set every engine resource EXCEPT the bindless texture array
		// lives in, and the set the array has to itself.
		//
		// The array is the engine's ONE variable-count binding, and Vulkan requires
		// such a binding to be the last (here: the only) binding of its set. It is
		// therefore a set of its own rather than a binding of the engine's set.
		constexpr uint32_t k_nEngineDescriptorSet = 0;
		constexpr uint32_t k_nBindlessDescriptorSet = 1;

		// -------- The binding slot pool --------
		// The binding slots a shader's OWN block may take, in declaration order.
		// They MUST match VspCore/Graphics/ShaderBindings.h
		// (k_nUserBlockBindingBase / k_nMaxBindingSlotCount): HLSLCC is a standalone
		// tool and does not link the engine, so the pool is repeated here the way
		// the fixed table is - the two numbers are one contract.
		constexpr uint32_t k_nUserBlockBindingBase = 8;
		constexpr uint32_t k_nMaxUserBlockSlotCount = 8;      // 16 binding slots - 8 engine ones

		// Where each kind starts inside that set. The numbers MUST match
		// VspCore/Graphics/ShaderBindings.h: the engine's set has ONE binding per
		// resource the engine provides, and a shader that happens to declare no
		// resource of some kind must not shift the kinds that follow it. A shader
		// that declares only a sampled image therefore still reads it at the
		// engine's sampled-image binding instead of at binding 0.
		struct KindBindingBase
		{
			ShaderResourceKind eKind;
			uint32_t uDescriptorSet;
			uint32_t uBindingBase;
		};

		const KindBindingBase k_KindBindingBases[] =
		{
			// The engine's own set: the fixed blocks and the shared sampler.
			{ ShaderResourceKind::UniformBuffer, k_nEngineDescriptorSet,   0 },
			{ ShaderResourceKind::Sampler,       k_nEngineDescriptorSet,   3 },   // k_nBindlessSampler
			// The bindless array has a SET of its own, and its binding is 0.
			{ ShaderResourceKind::SampledImage,  k_nBindlessDescriptorSet, 0 },   // k_nBindlessTextures
		};
		constexpr uint32_t k_nKindBindingBaseCount = sizeof(k_KindBindingBases) / sizeof(k_KindBindingBases[0]);

		// The binding a kind starts at, or -1 when the engine does not number
		// that kind at all (it then keeps the binding HLSL gave it).
		int32_t GetKindBindingBase(ShaderResourceKind eKind)
		{
			for (uint32_t uBaseIndex = 0; uBaseIndex < k_nKindBindingBaseCount; ++uBaseIndex)
			{
				if (k_KindBindingBases[uBaseIndex].eKind == eKind)
				{
					return static_cast<int32_t>(k_KindBindingBases[uBaseIndex].uBindingBase);
				}
			}
			return -1;
		}

		// The DESCRIPTOR SET a kind's resources live in. Every kind the engine
		// numbers has one, so a shader's own set number is never kept either.
		uint32_t GetKindDescriptorSet(ShaderResourceKind eKind)
		{
			for (uint32_t uBaseIndex = 0; uBaseIndex < k_nKindBindingBaseCount; ++uBaseIndex)
			{
				if (k_KindBindingBases[uBaseIndex].eKind == eKind)
				{
					return k_KindBindingBases[uBaseIndex].uDescriptorSet;
				}
			}
			return k_nEngineDescriptorSet;
		}

		// THE ENGINE'S FIXED BLOCK NAMES: the NAME of a constant buffer decides the
		// binding it gets, never the order a stage happens to declare it in. The
		// numbers and the names MUST match VspCore/Graphics/ShaderBindings.h -
		// HLSLCC is a standalone tool and does not link the engine.
		//
		// A name the engine fixes but does not bind yet is listed so that the
		// tool can REFUSE it by name, instead of compiling a shader against a
		// binding the engine will never fill.
		struct FixedBlockBinding
		{
			const char* pName;
			uint32_t uBinding;
			bool bIsProvided;
		};

		const FixedBlockBinding k_FixedBlockBindings[] =
		{
			{ "VspPerCamera",   0u, true },
			{ "VspPreDraw",     1u, true },
			{ "VspPerMaterial", 4u, true },
			{ "VspPerFrame",    5u, true },
			{ "VspLighting",    6u, true },
			{ "VspShadow",      7u, true },
		};
		constexpr uint32_t k_nFixedBlockBindingCount = sizeof(k_FixedBlockBindings) / sizeof(k_FixedBlockBindings[0]);

		// The fixed block a name belongs to, or nullptr when the name is not one of
		// the engine's blocks at all.
		const FixedBlockBinding* FindFixedBlockBinding(const char* pBlockName)
		{
			for (uint32_t uBlockIndex = 0; uBlockIndex < k_nFixedBlockBindingCount; ++uBlockIndex)
			{
				if (std::strcmp(k_FixedBlockBindings[uBlockIndex].pName, pBlockName) == 0)
				{
					return &k_FixedBlockBindings[uBlockIndex];
				}
			}
			return nullptr;
		}

		// The names the engine FIXES and binds, in one list. It is what the failure
		// of a fixed name the engine does not fill yet reports, and what the pool
		// error points a shader author at: any OTHER name is a slot of the pass's
		// own, which is why the list no longer ends a refusal.
		const char* k_pFixedBlockNameList =
			"CONSTANT_BUFFER(PerCamera), CONSTANT_BUFFER(PreDraw), CONSTANT_BUFFER(PerMaterial), "
			"CONSTANT_BUFFER(PerFrame), CONSTANT_BUFFER(Lighting) and CONSTANT_BUFFER(Shadow)";

		// The fixed block NAMES as the cbuffers they compile to: what the refusal of
		// a fixed name the engine does not bind yet lists.
		const char* k_pProvidedBlockNameList =
			"VspPerCamera, VspPreDraw, VspPerMaterial, VspPerFrame, VspLighting and VspShadow";

		// One resource of the pass: what it is, what it is called and every place
		// the module(s) describe it.
		struct PassResource
		{
			ShaderResourceKind eKind = ShaderResourceKind::Unknown;
			char Name[k_nMaxShaderVariableNameLength] = {};
			uint32_t uDescriptorSet = 0;
			uint32_t uBinding = 0;

			// True once the engine's rules gave this resource a binding. A kind the
			// engine does not number keeps the binding HLSL gave it, and is never
			// patched, which is what this flag says.
			bool bHasEngineBinding = false;

			// Where the two stages describe this resource, so both can be patched.
			SpirvResourceVariable StageResources[k_nShaderStageCount];
			bool bHasStageResource[k_nShaderStageCount] = { false, false };
		};

		// Finds the pass resource a stage's resource belongs to, adding it the
		// first time it is seen.
		PassResource* FindOrAddPassResource(
			std::vector<PassResource>& passResources,
			ShaderResourceKind eKind,
			const char* pName)
		{
			for (PassResource& passResource : passResources)
			{
				if (passResource.eKind == eKind && std::strcmp(passResource.Name, pName) == 0)
				{
					return &passResource;
				}
			}

			PassResource passResource;
			passResource.eKind = eKind;
			std::strncpy(passResource.Name, pName, k_nMaxShaderVariableNameLength - 1u);
			passResources.push_back(passResource);
			return &passResources.back();
		}
	}

	uint32_t SpirvBindingAssigner::GetKindCount()
	{
		return k_nKindCount;
	}

	ShaderResourceKind SpirvBindingAssigner::GetKindAt(uint32_t uKindIndex)
	{
		return (uKindIndex < k_nKindCount) ? k_eKindOrder[uKindIndex] : ShaderResourceKind::Unknown;
	}

	HlslccResult SpirvBindingAssigner::AssignPassBindings(
		std::vector<uint32_t>& vertexSpirvWords,
		std::vector<uint32_t>& fragmentSpirvWords,
		std::string& outErrorText)
	{
		outErrorText.clear();

		std::vector<uint32_t>* pStageWords[k_nShaderStageCount] = { &vertexSpirvWords, &fragmentSpirvWords };

		// ---- Read what every stage declares ----
		std::vector<PassResource> passResources;

		for (uint32_t uStageIndex = 0; uStageIndex < k_nShaderStageCount; ++uStageIndex)
		{
			if (pStageWords[uStageIndex]->size() < 5)
			{
				continue;   // The pass does not define this stage.
			}

			std::vector<SpirvResourceVariable> stageResources;
			const HlslccResult eCollectResult =
				SpirvReflectionReader::CollectResources(*pStageWords[uStageIndex], stageResources, outErrorText);
			if (eCollectResult != HlslccResult::Success)
			{
				return eCollectResult;
			}

			for (const SpirvResourceVariable& stageResource : stageResources)
			{
				PassResource* pPassResource =
					FindOrAddPassResource(passResources, stageResource.eKind, stageResource.Name);
				pPassResource->StageResources[uStageIndex] = stageResource;
				pPassResource->bHasStageResource[uStageIndex] = true;
			}
		}

		// ---- Number them by kind, in the engine's order ----
		// Every kind starts at the binding the engine reserves for it, so the
		// numbers depend on WHICH KINDS a shader declares, never on HOW MANY
		// resources of the other kinds it happens to use. Within one kind the
		// resources keep declaration order.
		for (uint32_t uKindIndex = 0; uKindIndex < k_nKindCount; ++uKindIndex)
		{
			const int32_t nBindingBase = GetKindBindingBase(k_eKindOrder[uKindIndex]);
			if (nBindingBase < 0)
			{
				continue;   // A kind the engine does not number keeps its binding.
			}

			// A constant buffer is placed BY ITS NAME when the name is one of the
			// engine's fixed blocks, and BY SLOT otherwise: a fixed name maps to its
			// own binding (so two fixed blocks can never collide - the name map IS
			// the collision check), and every other name is a block of the PASS'S
			// OWN that takes the next free slot of the pool in DECLARATION ORDER.
			// The slot is what a pipeline binds the block with, so the order is the
			// contract, and a pass that declares more of its own blocks than the
			// pool has slots is refused here instead of being compiled against a
			// binding outside the engine's descriptor set.
			if (k_eKindOrder[uKindIndex] == ShaderResourceKind::UniformBuffer)
			{
				uint32_t uUserBlockSlotIndex = 0;

				for (PassResource& passResource : passResources)
				{
					if (passResource.eKind != ShaderResourceKind::UniformBuffer)
					{
						continue;
					}

					const FixedBlockBinding* pFixedBlock = FindFixedBlockBinding(passResource.Name);
					if (pFixedBlock != nullptr)
					{
						// A fixed name the engine does not bind yet is still refused:
						// compiling it would produce a module against a binding the
						// engine will never fill. Only a name OUTSIDE the table is a
						// slot of the pool.
						if (!pFixedBlock->bIsProvided)
						{
							outErrorText = std::string("the constant buffer '") + passResource.Name +
								"' is a fixed engine block the engine does not bind yet; the blocks it binds are " +
								k_pProvidedBlockNameList;
							return HlslccResult::FailReflection;
						}

						passResource.uDescriptorSet = k_nEngineDescriptorSet;
						passResource.uBinding = pFixedBlock->uBinding;
						passResource.bHasEngineBinding = true;
						continue;
					}

					if (uUserBlockSlotIndex >= k_nMaxUserBlockSlotCount)
					{
						outErrorText = std::string("pass declares more than ") +
							std::to_string(k_nMaxUserBlockSlotCount) +
							" constant buffer(s) of its own, and the engine's set has only that many binding "
							"SLOTS for them (bindings " + std::to_string(k_nUserBlockBindingBase) + " to " +
							std::to_string(k_nUserBlockBindingBase + k_nMaxUserBlockSlotCount - 1u) +
							"). Every name that is NOT one of the engine's fixed ones (" +
							k_pFixedBlockNameList + ") takes the next free slot of that pool, so a pass cannot "
							"declare more of them; one of the fixed names does not take a slot";
						return HlslccResult::FailReflection;
					}

					passResource.uDescriptorSet = k_nEngineDescriptorSet;
					passResource.uBinding = k_nUserBlockBindingBase + uUserBlockSlotIndex;
					passResource.bHasEngineBinding = true;
					++uUserBlockSlotIndex;
				}
				continue;
			}

			uint32_t uKindBinding = static_cast<uint32_t>(nBindingBase);
			const uint32_t uKindDescriptorSet = GetKindDescriptorSet(k_eKindOrder[uKindIndex]);
			for (PassResource& passResource : passResources)
			{
				if (passResource.eKind != k_eKindOrder[uKindIndex])
				{
					continue;
				}

				passResource.uDescriptorSet = uKindDescriptorSet;
				passResource.uBinding = uKindBinding;
				passResource.bHasEngineBinding = true;
				++uKindBinding;
			}
		}

		// ---- Patch both stages ----
		for (uint32_t uStageIndex = 0; uStageIndex < k_nShaderStageCount; ++uStageIndex)
		{
			std::vector<uint32_t>& stageWords = *pStageWords[uStageIndex];

			for (const PassResource& passResource : passResources)
			{
				if (!passResource.bHasStageResource[uStageIndex])
				{
					continue;
				}
				if (!passResource.bHasEngineBinding)
				{
					continue;   // A kind the engine does not number keeps its binding.
				}

				const SpirvResourceVariable& stageResource = passResource.StageResources[uStageIndex];
				if (stageResource.uBindingWordIndex == k_nNoDecorationWordIndex ||
					stageResource.uDescriptorSetWordIndex == k_nNoDecorationWordIndex)
				{
					outErrorText = std::string("the resource '") + passResource.Name +
						"' carries no descriptor set or binding decoration, so the engine's bindings "
						"cannot be assigned to it";
					return HlslccResult::FailReflection;
				}

				stageWords[stageResource.uDescriptorSetWordIndex] = passResource.uDescriptorSet;
				stageWords[stageResource.uBindingWordIndex] = passResource.uBinding;
			}
		}

		return HlslccResult::Success;
	}
}
