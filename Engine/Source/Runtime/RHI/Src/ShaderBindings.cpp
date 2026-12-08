#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Logging/Log.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "RHI/ShaderBindings.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ShaderBindings";

	bool ShaderBindings::IsBindlessTextureCapacity(uint32 uCapacity)
	{
		return uCapacity == k_nBindlessTextureCapacitySmall ||
			uCapacity == k_nBindlessTextureCapacityMedium ||
			uCapacity == k_nBindlessTextureCapacityLarge;
	}

	uint32 ShaderBindings::ChooseBindlessTextureCapacity(
		uint32 uMaxPerStageSampledImages,
		uint32 uMaxDescriptorSetSampledImages)
	{
		// The device answers twice - how many sampled images ONE STAGE may read and
		// how many ONE SET may hold - and a set has to satisfy both, so the smaller
		// of the two answers is the number the capacities are compared against.
		const uint32 uDeviceLimit = (uMaxPerStageSampledImages < uMaxDescriptorSetSampledImages)
			? uMaxPerStageSampledImages
			: uMaxDescriptorSetSampledImages;

		if (uDeviceLimit >= k_nBindlessTextureCapacityLarge)
		{
			return k_nBindlessTextureCapacityLarge;
		}
		if (uDeviceLimit >= k_nBindlessTextureCapacityMedium)
		{
			return k_nBindlessTextureCapacityMedium;
		}
		if (uDeviceLimit >= k_nBindlessTextureCapacitySmall)
		{
			return k_nBindlessTextureCapacitySmall;
		}
		return 0u;
	}
}
