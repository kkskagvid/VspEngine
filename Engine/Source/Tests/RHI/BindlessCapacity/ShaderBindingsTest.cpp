// Moved from Engine/Source/Runtime/RHI/Src/ShaderBindings.cpp so test code lives under Engine/Source/Tests.
#include <cstring>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "RHI/ShaderBindings.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ShaderBindingsTests";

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
	int32 RunShaderBindingsSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		String report;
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
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nMaxBindlessTextureCount, ShaderBindings::k_nMaxBindlessTextureCount) ==
				ShaderBindings::k_nBindlessTextureCapacityLarge &&
			ShaderBindings::ChooseBindlessTextureCapacity(65536u, 1048576u) == ShaderBindings::k_nBindlessTextureCapacityLarge,
			"a device that holds the layout's ceiling is allocated all 65535 slot(s)");

		// 2 - a device whose limit is exactly the middle capacity gets the middle
		// capacity and NOT the ceiling: the layout may declare 65535, but the set
		// cannot be larger than the device.
		AddCheck(
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nMaxBindlessTextureCount, ShaderBindings::k_nBindlessTextureCapacityMedium) ==
				ShaderBindings::k_nBindlessTextureCapacityMedium,
			"a device that holds 8192 slot(s) is allocated 8192, not the 65535 the layout declares");

		// 3 - and the smallest capacity is a real branch, not a fallback: a device
		// that reports exactly 4096 is allocated exactly 4096.
		AddCheck(
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nBindlessTextureCapacitySmall, ShaderBindings::k_nBindlessTextureCapacitySmall) ==
				ShaderBindings::k_nBindlessTextureCapacitySmall,
			"a device that holds exactly 4096 slot(s) is allocated 4096");

		// 4 - the SMALLER of the two limits the device reports decides, whichever
		// side it comes from: a set may hold no more than one stage may read, and no
		// more than the set limit allows.
		AddCheck(
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nMaxBindlessTextureCount, ShaderBindings::k_nBindlessTextureCapacitySmall) ==
				ShaderBindings::k_nBindlessTextureCapacitySmall &&
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nBindlessTextureCapacitySmall, ShaderBindings::k_nMaxBindlessTextureCount) ==
				ShaderBindings::k_nBindlessTextureCapacitySmall,
			"the smaller of the two limits the device reports decides the capacity");

		// 5 - a device that cannot hold even the smallest capacity is REFUSED (0),
		// not quietly given a set it cannot bind.
		AddCheck(
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nBindlessTextureCapacitySmall - 1u, ShaderBindings::k_nMaxBindlessTextureCount) == 0u &&
			ShaderBindings::ChooseBindlessTextureCapacity(ShaderBindings::k_nMaxBindlessTextureCount, ShaderBindings::k_nBindlessTextureCapacitySmall - 1u) == 0u &&
			ShaderBindings::ChooseBindlessTextureCapacity(0u, 0u) == 0u,
			"a device that cannot hold 4096 slot(s) is refused rather than under-sized");

		// 6 - the three capacities are the sizes a set may be ALLOCATED with, and
		// nothing else is: the value a configuration may force is one of them.
		AddCheck(
			ShaderBindings::IsBindlessTextureCapacity(ShaderBindings::k_nBindlessTextureCapacitySmall) &&
			ShaderBindings::IsBindlessTextureCapacity(ShaderBindings::k_nBindlessTextureCapacityMedium) &&
			ShaderBindings::IsBindlessTextureCapacity(ShaderBindings::k_nBindlessTextureCapacityLarge) &&
			!ShaderBindings::IsBindlessTextureCapacity(0u) &&
			!ShaderBindings::IsBindlessTextureCapacity(5000u) &&
			!ShaderBindings::IsBindlessTextureCapacity(ShaderBindings::k_nMaxBindlessTextureCount + 1u),
			"the engine has exactly three bindless capacities, and a number outside them is not one");

		// 7 - and every one of them fits the ceiling the LAYOUT declares, which is
		// what makes the layout valid for every device the engine accepts.
		AddCheck(
			ShaderBindings::k_nBindlessTextureCapacitySmall <= ShaderBindings::k_nMaxBindlessTextureCount &&
			ShaderBindings::k_nBindlessTextureCapacityMedium <= ShaderBindings::k_nMaxBindlessTextureCount &&
			ShaderBindings::k_nBindlessTextureCapacityLarge == ShaderBindings::k_nMaxBindlessTextureCount,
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
