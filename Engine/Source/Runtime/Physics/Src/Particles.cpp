#include "Core/RuntimePCH.h"

#include "Physics/Particles.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Particles";

	namespace
	{
		// The handle table; the same shape and the same reasoning as Classes/SoftBody.
		ParticleSystem** GetTable()
		{
			static ParticleSystem* s_pParticleSystems[Particles::k_nMaxCount] = {};
			return s_pParticleSystems;
		}
	}

	uint32 Particles::Create()
	{
		ParticleSystem** pTable = GetTable();
		for (uint32 uSlotIndex = 0u; uSlotIndex < k_nMaxCount; ++uSlotIndex)
		{
			if (pTable[uSlotIndex] == nullptr)
			{
				pTable[uSlotIndex] = new ParticleSystem();
				return uSlotIndex + 1u;
			}
		}

		VSP_LOG_ERROR(kLogTag, "Create: all {} particle system slot(s) are in use.", k_nMaxCount);
		return 0u;
	}

	bool Particles::Destroy(uint32 uParticleSystemHandle)
	{
		ParticleSystem* pParticleSystem = Resolve(uParticleSystemHandle, "Destroy");
		if (pParticleSystem == nullptr)
		{
			return false;
		}

		delete pParticleSystem;
		GetTable()[uParticleSystemHandle - 1u] = nullptr;
		return true;
	}

	ParticleSystem* Particles::Resolve(uint32 uParticleSystemHandle, const char* pCallerName)
	{
		if (uParticleSystemHandle == 0u || uParticleSystemHandle > k_nMaxCount)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the particle system handle {} is outside the 1..{} range.",
				pCallerName, uParticleSystemHandle, k_nMaxCount);
			return nullptr;
		}

		ParticleSystem* pParticleSystem = GetTable()[uParticleSystemHandle - 1u];
		if (pParticleSystem == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the particle system handle {} was destroyed or never created.",
				pCallerName, uParticleSystemHandle);
		}
		return pParticleSystem;
	}

	uint32 Particles::GetLiveCount()
	{
		ParticleSystem** pTable = GetTable();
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
