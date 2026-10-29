#include "Core/RuntimePCH.h"

#include "Physics/SoftBody.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "SoftBody";

	namespace
	{
		// The handle table. A slot is either empty (nullptr) or holds one body, and
		// the handle a caller sees is the slot index plus one.
		//
		// It is a FUNCTION-LOCAL static, so it exists when the first handle is asked
		// for rather than at some static-initialization order nobody chose.
		SoftBodySolver** GetTable()
		{
			static SoftBodySolver* s_pSoftBodies[SoftBody::k_nMaxCount] = {};
			return s_pSoftBodies;
		}
	}

	uint32 SoftBody::Create()
	{
		SoftBodySolver** pTable = GetTable();
		for (uint32 uSlotIndex = 0u; uSlotIndex < k_nMaxCount; ++uSlotIndex)
		{
			if (pTable[uSlotIndex] == nullptr)
			{
				pTable[uSlotIndex] = new SoftBodySolver();
				return uSlotIndex + 1u;
			}
		}

		VSP_LOG_ERROR(kLogTag, "Create: all {} soft body slot(s) are in use.", k_nMaxCount);
		return 0u;
	}

	bool SoftBody::Destroy(uint32 uSoftBodyHandle)
	{
		SoftBodySolver* pSoftBody = Resolve(uSoftBodyHandle, "Destroy");
		if (pSoftBody == nullptr)
		{
			return false;
		}

		delete pSoftBody;
		GetTable()[uSoftBodyHandle - 1u] = nullptr;
		return true;
	}

	SoftBodySolver* SoftBody::Resolve(uint32 uSoftBodyHandle, const char* pCallerName)
	{
		if (uSoftBodyHandle == 0u || uSoftBodyHandle > k_nMaxCount)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the soft body handle {} is outside the 1..{} range.",
				pCallerName, uSoftBodyHandle, k_nMaxCount);
			return nullptr;
		}

		SoftBodySolver* pSoftBody = GetTable()[uSoftBodyHandle - 1u];
		if (pSoftBody == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the soft body handle {} was destroyed or never created.",
				pCallerName, uSoftBodyHandle);
		}
		return pSoftBody;
	}

	uint32 SoftBody::GetLiveCount()
	{
		SoftBodySolver** pTable = GetTable();
		uint32 uLiveCount = 0u;
		for (uint32 uSlotIndex = 0u; uSlotIndex < k_nMaxCount; ++uSlotIndex)
		{
			if (pTable[uSlotIndex] != nullptr)
			{
				++uLiveCount;
			}
		}
		return uLiveCount;
	}
}
