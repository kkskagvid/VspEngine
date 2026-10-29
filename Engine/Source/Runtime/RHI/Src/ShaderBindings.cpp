#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Logging/Log.h"
#include "Core/String/VspString.h"
#include "Core/String/VspStringFormat.h"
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

	// -------------------------------------------------------------------------
	// The self-test of the capacities and of the chooser
	// -------------------------------------------------------------------------
	// WHY THIS IS ARITHMETIC AND NOT A DEVICE TEST. The chooser's interesting
	// branches are the ones a LARGE device never takes: a device that holds 8192
	// sampled images is allocated 8192 and one that holds 4096 is allocated 4096,
	// while the device this engine is most often run on reports no practical limit
	// at all and is therefore always allocated the ceiling. A check that went
	// through the device would exercise one branch and call it the rule; this one
	// answers for every branch, before a device exists, and the log line a run
	// prints is evidence that the sizes it would allocate were the intended ones.
	// -------------------------------------------------------------------------
	int32 ShaderBindings::RunSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		VspString report;
		int32 checkCount = 0;
		int32 failedCheckCount = 0;

		auto AddCheck = [&report, &checkCount, &failedCheckCount](bool bHasPassed, const char* pDescription)
		{
			++checkCount;
			if (!bHasPassed)
			{
				++failedCheckCount;
			}
			report.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			report.Append(pDescription);
			report.Append("\n");
		};

		// 1 - a device with room for the ceiling gets the ceiling.
		AddCheck(
			ChooseBindlessTextureCapacity(k_nMaxBindlessTextureCount, k_nMaxBindlessTextureCount) ==
				k_nBindlessTextureCapacityLarge &&
			ChooseBindlessTextureCapacity(65536u, 1048576u) == k_nBindlessTextureCapacityLarge,
			"a device that holds the layout's ceiling is allocated all 65535 slot(s)");

		// 2 - a device whose limit is exactly the middle capacity gets the middle
		// capacity and NOT the ceiling: the layout may declare 65535, but the set
		// cannot be larger than the device.
		AddCheck(
			ChooseBindlessTextureCapacity(k_nMaxBindlessTextureCount, k_nBindlessTextureCapacityMedium) ==
				k_nBindlessTextureCapacityMedium,
			"a device that holds 8192 slot(s) is allocated 8192, not the 65535 the layout declares");

		// 3 - and the smallest capacity is a real branch, not a fallback: a device
		// that reports exactly 4096 is allocated exactly 4096.
		AddCheck(
			ChooseBindlessTextureCapacity(k_nBindlessTextureCapacitySmall, k_nBindlessTextureCapacitySmall) ==
				k_nBindlessTextureCapacitySmall,
			"a device that holds exactly 4096 slot(s) is allocated 4096");

		// 4 - the SMALLER of the two limits the device reports decides, whichever
		// side it comes from: a set may hold no more than one stage may read, and no
		// more than the set limit allows.
		AddCheck(
			ChooseBindlessTextureCapacity(k_nMaxBindlessTextureCount, k_nBindlessTextureCapacitySmall) ==
				k_nBindlessTextureCapacitySmall &&
			ChooseBindlessTextureCapacity(k_nBindlessTextureCapacitySmall, k_nMaxBindlessTextureCount) ==
				k_nBindlessTextureCapacitySmall,
			"the smaller of the two limits the device reports decides the capacity");

		// 5 - a device that cannot hold even the smallest capacity is REFUSED (0),
		// not quietly given a set it cannot bind.
		AddCheck(
			ChooseBindlessTextureCapacity(k_nBindlessTextureCapacitySmall - 1u, k_nMaxBindlessTextureCount) == 0u &&
			ChooseBindlessTextureCapacity(k_nMaxBindlessTextureCount, k_nBindlessTextureCapacitySmall - 1u) == 0u &&
			ChooseBindlessTextureCapacity(0u, 0u) == 0u,
			"a device that cannot hold 4096 slot(s) is refused rather than under-sized");

		// 6 - the three capacities are the sizes a set may be ALLOCATED with, and
		// nothing else is: the value a configuration may force is one of them.
		AddCheck(
			IsBindlessTextureCapacity(k_nBindlessTextureCapacitySmall) &&
			IsBindlessTextureCapacity(k_nBindlessTextureCapacityMedium) &&
			IsBindlessTextureCapacity(k_nBindlessTextureCapacityLarge) &&
			!IsBindlessTextureCapacity(0u) &&
			!IsBindlessTextureCapacity(5000u) &&
			!IsBindlessTextureCapacity(k_nMaxBindlessTextureCount + 1u),
			"the engine has exactly three bindless capacities, and a number outside them is not one");

		// 7 - and every one of them fits the ceiling the LAYOUT declares, which is
		// what makes the layout valid for every device the engine accepts.
		AddCheck(
			k_nBindlessTextureCapacitySmall <= k_nMaxBindlessTextureCount &&
			k_nBindlessTextureCapacityMedium <= k_nMaxBindlessTextureCount &&
			k_nBindlessTextureCapacityLarge == k_nMaxBindlessTextureCount,
			"every capacity the engine allocates fits the ceiling its layout declares");

		report.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", checkCount - failedCheckCount, checkCount));

		const size_t nReportByteCount = report.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		memcpy(pOutUtf8, report.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return failedCheckCount;
	}
}
