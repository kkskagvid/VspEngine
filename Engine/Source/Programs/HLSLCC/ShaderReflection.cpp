#include "ShaderReflection.h"

namespace Hlslcc
{
	// The SHADER MODEL the SPIR-V is compiled from. 6.1 is the LOWEST model that
	// has SV_ViewID, which is how a MULTIVIEW pass knows which view it is filling:
	// a fragment stage reading the view index is the whole point of multiview, and
	// 6.0 refuses the semantic with "invalid usage of semantic 'SV_ViewID'". The
	// model is otherwise a language floor - it adds no target or binding - so
	// every shader compiled at 6.1 produces the SPIR-V its 6.0 build did, plus the
	// view index for the ones that ask for it.
	const char* ToProfileName(ShaderStage eStage)
	{
		switch (eStage)
		{
		case ShaderStage::Vertex:   return "vs_6_1";
		case ShaderStage::Fragment: return "ps_6_1";
		default:                    return "vs_6_1";
		}
	}

	const char* ToStageName(ShaderStage eStage)
	{
		switch (eStage)
		{
		case ShaderStage::Vertex:   return "vertex";
		case ShaderStage::Fragment: return "fragment";
		default:                    return "unknown";
		}
	}

	const char* ToStageFileExtension(ShaderStage eStage)
	{
		switch (eStage)
		{
		case ShaderStage::Vertex:   return "vert";
		case ShaderStage::Fragment: return "frag";
		default:                    return "spv";
		}
	}

	const char* ToResourceKindName(ShaderResourceKind eKind)
	{
		switch (eKind)
		{
		case ShaderResourceKind::UniformBuffer:       return "uniformBuffer";
		case ShaderResourceKind::StorageBuffer:       return "storageBuffer";
		case ShaderResourceKind::SampledImage:        return "sampledImage";
		case ShaderResourceKind::StorageImage:        return "storageImage";
		case ShaderResourceKind::Sampler:             return "sampler";
		case ShaderResourceKind::CombinedImageSampler: return "combinedImageSampler";
		default:                                      return "unknown";
		}
	}

	void BuildReflectionSummary(const ShaderStageReflection& reflection, uint32_t* pOutValues)
	{
		if (pOutValues == nullptr)
		{
			return;
		}

		pOutValues[0] = reflection.uInputCount;
		pOutValues[1] = reflection.uOutputCount;
		pOutValues[2] = reflection.uResourceCount;
		pOutValues[3] = reflection.uConstantBufferCount;
		pOutValues[4] = reflection.uLargestConstantBufferByteSize;
		pOutValues[5] = 0;
	}
}
