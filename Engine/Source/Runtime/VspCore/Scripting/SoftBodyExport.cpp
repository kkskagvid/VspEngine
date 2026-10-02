#include "RuntimePCH.h"

#include <cstring>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/String/VspString.h"
#include "Core/String/VspStringFormat.h"
#include "Physics/ParticleSystem.h"
#include "Physics/SoftBodySolver.h"
#include "Scripting/ScriptExport.h"

// -------------------------------------------------------------------------
// Soft body and particle system exports consumed by managed code (C# -> C++).
// VspEngine.SoftBody and VspEngine.Particles P/Invoke these exact names from
// VspCore.dll.
//
// Both simulations are STANDALONE modules (Physics/SoftBodySolver and
// Physics/ParticleSystem): they own their own data, they know nothing about the
// scene, the renderer or the rigid-body world, and a caller drives them by
// stepping them. What lives here is only the interop surface:
//
//   * a small REGISTRY of handles. A handle is a 1-based slot in this file's own
//     table (0 means "no object"), it is validated on EVERY call, and a handle
//     that was destroyed or never created is REFUSED with the reason in the
//     engine log instead of being dereferenced;
//   * plain data in and out - floats, integers and caller-owned float buffers -
//     so nothing but POD crosses the boundary;
//   * one function per operation, each logging its own failures through
//     VSP_LOG_ERROR and reporting the empty value (0, 0.0f, false) to the
//     caller. Nothing throws.
//
// Bulk queries (Copy*) write at most as many entries as the caller's buffer
// holds and RETURN HOW MANY THEY WROTE, so managed code can pass an array of any
// size and never has to make one call per particle.
// -------------------------------------------------------------------------

static constexpr const char* kLogTag = "SoftBodyExports";

namespace
{
	// Most objects managed code may hold at once. A request beyond the table is
	// refused (and logged) rather than grown: a leaked handle should be visible.
	constexpr uint32 k_nMaxSoftBodyCount = 64u;
	constexpr uint32 k_nMaxParticleSystemCount = 64u;

	// The handle tables. A slot is either empty (nullptr) or holds one object,
	// and the handle managed code sees is the slot index plus one.
	struct SoftBodyRegistry
	{
		Vsp::SoftBody* pSoftBodies[k_nMaxSoftBodyCount] = {};
		Vsp::ParticleSystem* pParticleSystems[k_nMaxParticleSystemCount] = {};
	};

	SoftBodyRegistry& GetSoftBodyRegistry()
	{
		// A function-local static: the table exists when the first handle is asked
		// for, which keeps an interop call made from another translation unit's
		// static initializer from seeing a table that was never built.
		static SoftBodyRegistry s_Registry;
		return s_Registry;
	}

	// The soft body behind a handle, or nullptr with the reason logged. Every
	// export resolves its handle through here, so no export can dereference a
	// handle it did not check.
	Vsp::SoftBody* ResolveSoftBody(uint32 uSoftBodyHandle, const char* pCallerName)
	{
		if (uSoftBodyHandle == 0u || uSoftBodyHandle > k_nMaxSoftBodyCount)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the soft body handle {} is outside the 1..{} range.",
				pCallerName, uSoftBodyHandle, k_nMaxSoftBodyCount);
			return nullptr;
		}

		Vsp::SoftBody* pSoftBody = GetSoftBodyRegistry().pSoftBodies[uSoftBodyHandle - 1u];
		if (pSoftBody == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the soft body handle {} was destroyed or never created.",
				pCallerName, uSoftBodyHandle);
		}
		return pSoftBody;
	}

	// The particle system behind a handle; the same rules as above.
	Vsp::ParticleSystem* ResolveParticleSystem(uint32 uParticleSystemHandle, const char* pCallerName)
	{
		if (uParticleSystemHandle == 0u || uParticleSystemHandle > k_nMaxParticleSystemCount)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the particle system handle {} is outside the 1..{} range.",
				pCallerName, uParticleSystemHandle, k_nMaxParticleSystemCount);
			return nullptr;
		}

		Vsp::ParticleSystem* pParticleSystem = GetSoftBodyRegistry().pParticleSystems[uParticleSystemHandle - 1u];
		if (pParticleSystem == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the particle system handle {} was destroyed or never created.",
				pCallerName, uParticleSystemHandle);
		}
		return pParticleSystem;
	}

	// Writes three floats into a caller-owned buffer. Returns 0 (with the reason
	// logged) when there is nowhere to write.
	int32 WriteVector3(const Vsp::Vector3& Value, float* pOutXyz, const char* pCallerName)
	{
		if (pOutXyz == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the destination buffer is null.", pCallerName);
			return 0;
		}

		pOutXyz[0] = Value.fX;
		pOutXyz[1] = Value.fY;
		pOutXyz[2] = Value.fZ;
		return 1;
	}

	// The same for a colour: four floats.
	int32 WriteVector4(const Vsp::Vector4& Value, float* pOutRgba, const char* pCallerName)
	{
		if (pOutRgba == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "{}: the destination buffer is null.", pCallerName);
			return 0;
		}

		pOutRgba[0] = Value.fX;
		pOutRgba[1] = Value.fY;
		pOutRgba[2] = Value.fZ;
		pOutRgba[3] = Value.fW;
		return 1;
	}

	// =====================================================================
	// The self-test
	// =====================================================================
	// One line per check, plus a summary. The numbers come from the simulation
	// itself, and every setting is a constant, so the text is the same on every
	// machine and in every build - which is what makes it worth logging.
	// =====================================================================
	struct SelfTestReport
	{
		Vsp::VspString Text;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		template <typename... ArgumentTypes>
		void AddCheck(bool bHasPassed, const char* pFormatString, const ArgumentTypes&... Arguments)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}

			Text.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			Text.Append(Vsp::VspFormat::Format(pFormatString, Arguments...));
			Text.Append("\n");
		}
	};

	// The lowest Y of every particle of a body, which is what "stays above the
	// ground plane" is measured with.
	float GetLowestParticleHeight(const Vsp::SoftBody& Body)
	{
		const uint32 uParticleCount = Body.GetParticleCount();
		if (uParticleCount == 0u)
		{
			return 0.0f;
		}

		float fLowestHeight = Body.GetParticle(0u).Position.fY;
		for (uint32 uParticleIndex = 1u; uParticleIndex < uParticleCount; ++uParticleIndex)
		{
			const float fHeight = Body.GetParticle(uParticleIndex).Position.fY;
			if (fHeight < fLowestHeight)
			{
				fLowestHeight = fHeight;
			}
		}
		return fLowestHeight;
	}

	// Builds a hanging rope and a cloth patch, steps them, emits particles, and
	// writes a PASS/FAIL line per check into the report. Returns the number of
	// checks that FAILED (0 = everything passed).
	int32 RunSoftBodySelfTest(Vsp::VspString& outReportText)
	{
		// The settings every check runs with. Fixed constants, so the numbers in
		// the report do not depend on the machine or on the frame rate.
		constexpr float k_fStepSeconds = 1.0f / 60.0f;
		constexpr uint32 k_nStepCount = 120u;             // two seconds of engine time
		constexpr uint32 k_nGroundStepCount = 60u;        // one more second, on the ground
		constexpr float k_fRopeLengthTolerance = 0.02f;   // 2% of the rope's total length
		constexpr float k_fMaximumStretchRatio = 1.15f;   // 15% of stretch is a loose cloth
		constexpr float k_fGroundHeight = 0.0f;
		constexpr float k_fGroundTolerance = 1.0e-3f;

		SelfTestReport report;
		report.Text.Append("SoftBodySolver self-test (Verlet integration + XPBD distance constraints, deterministic):\n");

		// ---- A rope hanging from one pinned end ------------------------------
		// The free end must end up exactly one rope length below the anchor: a
		// rope that is inextensible (compliance 0) hangs straight and taut, which
		// is arithmetic rather than a matter of taste.
		const Vsp::Vector3 RopeAnchor(0.0f, 4.0f, 0.0f);
		const Vsp::Vector3 RopeEnd(0.0f, 0.0f, 0.0f);
		constexpr uint32 k_nRopeSegmentCount = 8u;
		const float fRopeLength = (RopeEnd - RopeAnchor).GetLength();

		Vsp::SoftBody rope;
		if (!rope.BuildRope(RopeAnchor, RopeEnd, k_nRopeSegmentCount, 1.0f, 0.0f))
		{
			report.AddCheck(false, "rope: the rope could not be built");
		}
		else
		{
			for (uint32 uStepIndex = 0u; uStepIndex < k_nStepCount; ++uStepIndex)
			{
				rope.Step(k_fStepSeconds);
			}

			const float fHangingLength =
				(rope.GetParticle(k_nRopeSegmentCount).Position - RopeAnchor).GetLength();
			const float fLengthError = (fHangingLength - fRopeLength) / fRopeLength;

			report.AddCheck(fLengthError <= k_fRopeLengthTolerance,
				"rope: the free end hangs {:f} of {:f} (error {:f}%, tolerance {:f}%)",
				fHangingLength, fRopeLength, fLengthError * 100.0f, k_fRopeLengthTolerance * 100.0f);
		}

		// ---- The same idea, but long enough to reach a ground plane ----------
		// A rope longer than the height it hangs from piles up ON the plane, so
		// no particle may be below it afterwards.
		Vsp::SoftBody groundedRope;
		groundedRope.SetGroundPlaneHeight(k_fGroundHeight);
		if (!groundedRope.BuildRope(Vsp::Vector3(0.0f, 3.0f, 0.0f), Vsp::Vector3(0.0f, -3.0f, 0.0f), 12u, 1.0f, 0.0f))
		{
			report.AddCheck(false, "rope: the grounded rope could not be built");
		}
		else
		{
			for (uint32 uStepIndex = 0u; uStepIndex < k_nStepCount; ++uStepIndex)
			{
				groundedRope.Step(k_fStepSeconds);
			}

			const float fLowestHeight = GetLowestParticleHeight(groundedRope);
			report.AddCheck(fLowestHeight >= (k_fGroundHeight - k_fGroundTolerance),
				"rope: the lowest particle rests at {:f} on the ground plane {:f}",
				fLowestHeight, k_fGroundHeight);
		}

		// ---- A cloth patch hanging from its top row --------------------------
		const Vsp::Vector3 ClothOrigin(0.0f, 3.0f, 0.0f);
		constexpr float k_fClothWidth = 4.0f;
		constexpr float k_fClothHeight = 4.0f;
		constexpr uint32 k_nClothResolutionX = 6u;
		constexpr uint32 k_nClothResolutionY = 6u;

		Vsp::SoftBody cloth;
		cloth.SetSubstepCount(16u);
		if (!cloth.BuildCloth(ClothOrigin, k_fClothWidth, k_fClothHeight,
			k_nClothResolutionX, k_nClothResolutionY, 1.0f, 0.0f))
		{
			report.AddCheck(false, "cloth: the patch could not be built");
		}
		else
		{
			for (uint32 uStepIndex = 0u; uStepIndex < k_nStepCount; ++uStepIndex)
			{
				cloth.Step(k_fStepSeconds);
			}

			const float fMaximumStretch = cloth.GetMaximumStretchRatio();
			report.AddCheck(fMaximumStretch < k_fMaximumStretchRatio,
				"cloth: the longest constraint is stretched by a factor of {:f} (limit {:f})",
				fMaximumStretch, k_fMaximumStretchRatio);

			// Now let the same patch reach the ground: it hangs four units from a
			// height of three, so it is below the plane and has to be pushed onto
			// it.
			cloth.SetGroundPlaneHeight(k_fGroundHeight);
			for (uint32 uStepIndex = 0u; uStepIndex < k_nGroundStepCount; ++uStepIndex)
			{
				cloth.Step(k_fStepSeconds);
			}

			const float fLowestClothHeight = GetLowestParticleHeight(cloth);
			report.AddCheck(fLowestClothHeight >= (k_fGroundHeight - k_fGroundTolerance),
				"cloth: the lowest particle rests at {:f} on the ground plane {:f}",
				fLowestClothHeight, k_fGroundHeight);
		}

		// ---- Particles: the emission is rate * time --------------------------
		// The system integrates the emission in double with the fraction carried
		// into the next step, so the total is exactly the number this check
		// computes the same way.
		constexpr float k_fEmissionRate = 100.0f;
		Vsp::ParticleSystem particles;
		particles.SetCapacity(2048u);
		particles.SetSeed(20240607u);
		particles.SetEmissionRate(k_fEmissionRate);
		particles.SetLifetimeRange(10.0f, 10.0f);   // nothing dies inside this check
		particles.SetGravity(Vsp::Vector3::Zero);  // motion is not what is checked here
		particles.SetDrag(0.0f);
		particles.SetStartSize(1.0f);
		particles.SetEndSize(0.0f);

		double dExpectedEmission = 0.0;
		for (uint32 uStepIndex = 0u; uStepIndex < k_nStepCount; ++uStepIndex)
		{
			particles.Step(k_fStepSeconds);
			dExpectedEmission += static_cast<double>(k_fEmissionRate) * static_cast<double>(k_fStepSeconds);
		}

		const uint32 uExpectedParticleCount = static_cast<uint32>(dExpectedEmission);
		const bool bEmissionMatched =
			(particles.GetEmittedCount() == uExpectedParticleCount) &&
			(particles.GetAliveCount() == uExpectedParticleCount) &&
			(particles.GetAliveCount() <= particles.GetCapacity());

		report.AddCheck(bEmissionMatched,
			"particles: emitted {} of {} for {:f}/s over {:f} s ({} alive, capacity {})",
			particles.GetEmittedCount(), uExpectedParticleCount, k_fEmissionRate,
			particles.GetElapsedSeconds(), particles.GetAliveCount(), particles.GetCapacity());

		// ---- Particles: the capacity is a cap, and the drops are reported ----
		Vsp::ParticleSystem cappedParticles;
		cappedParticles.SetCapacity(16u);
		cappedParticles.SetSeed(1234u);
		cappedParticles.SetEmissionRate(1000.0f);
		cappedParticles.SetLifetimeRange(10.0f, 10.0f);

		for (uint32 uStepIndex = 0u; uStepIndex < k_nStepCount; ++uStepIndex)
		{
			cappedParticles.Step(k_fStepSeconds);
		}

		const bool bCapHeld = (cappedParticles.GetAliveCount() == cappedParticles.GetCapacity());
		const bool bDropsReported = (cappedParticles.GetDroppedCount() > 0u);

		report.AddCheck(bCapHeld && bDropsReported,
			"particles: the cap held at {} alive particle(s) with {} refused emission(s) reported",
			cappedParticles.GetAliveCount(), cappedParticles.GetDroppedCount());

		report.Text.Append(Vsp::VspFormat::Format("SUMMARY: {} of {} check(s) passed\n",
			report.nCheckCount - report.nFailedCheckCount, report.nCheckCount));

		outReportText = report.Text;
		return report.nFailedCheckCount;
	}
}

// =========================================================================
// Soft body
// =========================================================================

CSHARP_EXPORT uint32 VspSoftBody_Create()
{
	SoftBodyRegistry& registry = GetSoftBodyRegistry();
	for (uint32 uSlotIndex = 0u; uSlotIndex < k_nMaxSoftBodyCount; ++uSlotIndex)
	{
		if (registry.pSoftBodies[uSlotIndex] == nullptr)
		{
			registry.pSoftBodies[uSlotIndex] = new Vsp::SoftBody();
			return uSlotIndex + 1u;
		}
	}

	VSP_LOG_ERROR(kLogTag, "VspSoftBody_Create: all {} soft body slot(s) are in use.", k_nMaxSoftBodyCount);
	return 0u;
}

CSHARP_EXPORT int32 VspSoftBody_Destroy(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_Destroy");
	if (pSoftBody == nullptr)
	{
		return 0;
	}

	delete pSoftBody;
	GetSoftBodyRegistry().pSoftBodies[uSoftBodyHandle - 1u] = nullptr;
	return 1;
}

CSHARP_EXPORT void VspSoftBody_Clear(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_Clear");
	if (pSoftBody != nullptr)
	{
		pSoftBody->Clear();
	}
}

CSHARP_EXPORT uint32 VspSoftBody_AddParticle(uint32 uSoftBodyHandle, float fPositionX, float fPositionY, float fPositionZ, float fMass, int32 bIsPinned)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_AddParticle");
	if (pSoftBody == nullptr)
	{
		return Vsp::SoftBody::k_nInvalidIndex;
	}
	return pSoftBody->AddParticle(Vsp::Vector3(fPositionX, fPositionY, fPositionZ), fMass, bIsPinned != 0);
}

CSHARP_EXPORT uint32 VspSoftBody_AddConstraint(uint32 uSoftBodyHandle, uint32 uParticleIndexA, uint32 uParticleIndexB, float fCompliance)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_AddConstraint");
	if (pSoftBody == nullptr)
	{
		return Vsp::SoftBody::k_nInvalidIndex;
	}
	return pSoftBody->AddConstraint(uParticleIndexA, uParticleIndexB, fCompliance);
}

CSHARP_EXPORT int32 VspSoftBody_BuildRope(
	uint32 uSoftBodyHandle,
	float fStartX, float fStartY, float fStartZ,
	float fEndX, float fEndY, float fEndZ,
	uint32 uSegmentCount,
	float fTotalMass,
	float fCompliance)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_BuildRope");
	if (pSoftBody == nullptr)
	{
		return 0;
	}

	const bool bHasBuilt = pSoftBody->BuildRope(
		Vsp::Vector3(fStartX, fStartY, fStartZ),
		Vsp::Vector3(fEndX, fEndY, fEndZ),
		uSegmentCount, fTotalMass, fCompliance);
	return bHasBuilt ? 1 : 0;
}

CSHARP_EXPORT int32 VspSoftBody_BuildCloth(
	uint32 uSoftBodyHandle,
	float fOriginX, float fOriginY, float fOriginZ,
	float fWidth,
	float fHeight,
	uint32 uResolutionX,
	uint32 uResolutionY,
	float fTotalMass,
	float fCompliance)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_BuildCloth");
	if (pSoftBody == nullptr)
	{
		return 0;
	}

	const bool bHasBuilt = pSoftBody->BuildCloth(
		Vsp::Vector3(fOriginX, fOriginY, fOriginZ),
		fWidth, fHeight, uResolutionX, uResolutionY, fTotalMass, fCompliance);
	return bHasBuilt ? 1 : 0;
}

CSHARP_EXPORT int32 VspSoftBody_PinParticle(uint32 uSoftBodyHandle, uint32 uParticleIndex)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_PinParticle");
	if (pSoftBody == nullptr)
	{
		return 0;
	}
	return pSoftBody->PinParticle(uParticleIndex) ? 1 : 0;
}

CSHARP_EXPORT int32 VspSoftBody_IsParticlePinned(uint32 uSoftBodyHandle, uint32 uParticleIndex)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_IsParticlePinned");
	if (pSoftBody == nullptr)
	{
		return 0;
	}
	return pSoftBody->IsParticlePinned(uParticleIndex) ? 1 : 0;
}

CSHARP_EXPORT void VspSoftBody_SetGravity(uint32 uSoftBodyHandle, float fGravityX, float fGravityY, float fGravityZ)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_SetGravity");
	if (pSoftBody != nullptr)
	{
		pSoftBody->SetGravity(Vsp::Vector3(fGravityX, fGravityY, fGravityZ));
	}
}

CSHARP_EXPORT int32 VspSoftBody_GetGravity(uint32 uSoftBodyHandle, float* pOutXyz)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetGravity");
	if (pSoftBody == nullptr)
	{
		return 0;
	}
	return WriteVector3(pSoftBody->GetGravity(), pOutXyz, "VspSoftBody_GetGravity");
}

CSHARP_EXPORT void VspSoftBody_SetDamping(uint32 uSoftBodyHandle, float fDamping)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_SetDamping");
	if (pSoftBody != nullptr)
	{
		pSoftBody->SetDamping(fDamping);
	}
}

CSHARP_EXPORT float VspSoftBody_GetDamping(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetDamping");
	return (pSoftBody != nullptr) ? pSoftBody->GetDamping() : 0.0f;
}

CSHARP_EXPORT void VspSoftBody_SetSubstepCount(uint32 uSoftBodyHandle, uint32 uSubstepCount)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_SetSubstepCount");
	if (pSoftBody != nullptr)
	{
		pSoftBody->SetSubstepCount(uSubstepCount);
	}
}

CSHARP_EXPORT uint32 VspSoftBody_GetSubstepCount(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetSubstepCount");
	return (pSoftBody != nullptr) ? pSoftBody->GetSubstepCount() : 0u;
}

CSHARP_EXPORT void VspSoftBody_SetGroundPlaneHeight(uint32 uSoftBodyHandle, float fGroundPlaneHeight)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_SetGroundPlaneHeight");
	if (pSoftBody != nullptr)
	{
		pSoftBody->SetGroundPlaneHeight(fGroundPlaneHeight);
	}
}

CSHARP_EXPORT float VspSoftBody_GetGroundPlaneHeight(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetGroundPlaneHeight");
	return (pSoftBody != nullptr) ? pSoftBody->GetGroundPlaneHeight() : 0.0f;
}

CSHARP_EXPORT void VspSoftBody_SetGroundFriction(uint32 uSoftBodyHandle, float fGroundFriction)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_SetGroundFriction");
	if (pSoftBody != nullptr)
	{
		pSoftBody->SetGroundFriction(fGroundFriction);
	}
}

CSHARP_EXPORT float VspSoftBody_GetGroundFriction(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetGroundFriction");
	return (pSoftBody != nullptr) ? pSoftBody->GetGroundFriction() : 0.0f;
}

CSHARP_EXPORT void VspSoftBody_Step(uint32 uSoftBodyHandle, float fDeltaSeconds)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_Step");
	if (pSoftBody != nullptr)
	{
		pSoftBody->Step(fDeltaSeconds);
	}
}

CSHARP_EXPORT uint32 VspSoftBody_GetParticleCount(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetParticleCount");
	return (pSoftBody != nullptr) ? pSoftBody->GetParticleCount() : 0u;
}

CSHARP_EXPORT uint32 VspSoftBody_GetConstraintCount(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetConstraintCount");
	return (pSoftBody != nullptr) ? pSoftBody->GetConstraintCount() : 0u;
}

CSHARP_EXPORT int32 VspSoftBody_GetParticlePosition(uint32 uSoftBodyHandle, uint32 uParticleIndex, float* pOutXyz)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetParticlePosition");
	if (pSoftBody == nullptr)
	{
		return 0;
	}

	Vsp::SoftBodyParticle particle;
	if (!pSoftBody->TryGetParticle(uParticleIndex, particle))
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_GetParticlePosition: the index {} is out of the {}-particle range.",
			uParticleIndex, pSoftBody->GetParticleCount());
		return 0;
	}
	return WriteVector3(particle.Position, pOutXyz, "VspSoftBody_GetParticlePosition");
}

CSHARP_EXPORT int32 VspSoftBody_GetParticleVelocity(uint32 uSoftBodyHandle, uint32 uParticleIndex, float* pOutXyz)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetParticleVelocity");
	if (pSoftBody == nullptr)
	{
		return 0;
	}

	Vsp::SoftBodyParticle particle;
	if (!pSoftBody->TryGetParticle(uParticleIndex, particle))
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_GetParticleVelocity: the index {} is out of the {}-particle range.",
			uParticleIndex, pSoftBody->GetParticleCount());
		return 0;
	}
	return WriteVector3(particle.Velocity, pOutXyz, "VspSoftBody_GetParticleVelocity");
}

CSHARP_EXPORT float VspSoftBody_GetParticleInverseMass(uint32 uSoftBodyHandle, uint32 uParticleIndex)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetParticleInverseMass");
	if (pSoftBody == nullptr)
	{
		return 0.0f;
	}

	Vsp::SoftBodyParticle particle;
	if (!pSoftBody->TryGetParticle(uParticleIndex, particle))
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_GetParticleInverseMass: the index {} is out of the {}-particle range.",
			uParticleIndex, pSoftBody->GetParticleCount());
		return 0.0f;
	}
	return particle.fInverseMass;
}

CSHARP_EXPORT uint32 VspSoftBody_CopyParticlePositions(uint32 uSoftBodyHandle, float* pOutXyz, uint32 uMaxParticleCount)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_CopyParticlePositions");
	return (pSoftBody != nullptr) ? pSoftBody->CopyParticlePositions(pOutXyz, uMaxParticleCount) : 0u;
}

CSHARP_EXPORT uint32 VspSoftBody_CopyParticleVelocities(uint32 uSoftBodyHandle, float* pOutXyz, uint32 uMaxParticleCount)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_CopyParticleVelocities");
	return (pSoftBody != nullptr) ? pSoftBody->CopyParticleVelocities(pOutXyz, uMaxParticleCount) : 0u;
}

CSHARP_EXPORT uint32 VspSoftBody_CopyParticleStates(uint32 uSoftBodyHandle, float* pOutValues, uint32 uMaxParticleCount)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_CopyParticleStates");
	return (pSoftBody != nullptr) ? pSoftBody->CopyParticleStates(pOutValues, uMaxParticleCount) : 0u;
}

CSHARP_EXPORT float VspSoftBody_GetConstraintLength(uint32 uSoftBodyHandle, uint32 uConstraintIndex)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetConstraintLength");
	if (pSoftBody == nullptr)
	{
		return 0.0f;
	}

	Vsp::SoftBodyConstraint constraint;
	if (!pSoftBody->TryGetConstraint(uConstraintIndex, constraint))
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_GetConstraintLength: the index {} is out of the {}-constraint range.",
			uConstraintIndex, pSoftBody->GetConstraintCount());
		return 0.0f;
	}
	return pSoftBody->GetConstraintLength(uConstraintIndex);
}

CSHARP_EXPORT uint32 VspSoftBody_CopyConstraintLengths(uint32 uSoftBodyHandle, float* pOutLengths, uint32 uMaxConstraintCount)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_CopyConstraintLengths");
	return (pSoftBody != nullptr) ? pSoftBody->CopyConstraintLengths(pOutLengths, uMaxConstraintCount) : 0u;
}

CSHARP_EXPORT int32 VspSoftBody_GetConstraint(
	uint32 uSoftBodyHandle,
	uint32 uConstraintIndex,
	uint32* pOutParticleIndexA,
	uint32* pOutParticleIndexB,
	float* pOutRestLength,
	float* pOutCompliance)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetConstraint");
	if (pSoftBody == nullptr)
	{
		return 0;
	}
	if (pOutParticleIndexA == nullptr || pOutParticleIndexB == nullptr ||
		pOutRestLength == nullptr || pOutCompliance == nullptr)
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_GetConstraint: every output pointer is required.");
		return 0;
	}

	Vsp::SoftBodyConstraint constraint;
	if (!pSoftBody->TryGetConstraint(uConstraintIndex, constraint))
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_GetConstraint: the index {} is out of the {}-constraint range.",
			uConstraintIndex, pSoftBody->GetConstraintCount());
		return 0;
	}

	*pOutParticleIndexA = constraint.uParticleA;
	*pOutParticleIndexB = constraint.uParticleB;
	*pOutRestLength = constraint.fRestLength;
	*pOutCompliance = constraint.fCompliance;
	return 1;
}

CSHARP_EXPORT float VspSoftBody_GetMaximumStretchRatio(uint32 uSoftBodyHandle)
{
	Vsp::SoftBody* pSoftBody = ResolveSoftBody(uSoftBodyHandle, "VspSoftBody_GetMaximumStretchRatio");
	return (pSoftBody != nullptr) ? pSoftBody->GetMaximumStretchRatio() : 1.0f;
}

CSHARP_EXPORT int32 VspSoftBody_RunSelfTest(char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pBufferUtf8 == nullptr || nBufferCapacityBytes <= 0)
	{
		VSP_LOG_ERROR(kLogTag, "VspSoftBody_RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nBufferCapacityBytes);
		return -1;
	}

	Vsp::VspString sReportText;
	const int32 nFailedCheckCount = RunSoftBodySelfTest(sReportText);

	// The report is copied into the caller's buffer, always terminated, and
	// truncated rather than overrun when the buffer is smaller than the text.
	const size_t nTextByteCount = sReportText.GetByteLength();
	const size_t nMaximumCopyByteCount = static_cast<size_t>(nBufferCapacityBytes) - 1u;
	const size_t nCopyByteCount = (nTextByteCount < nMaximumCopyByteCount) ? nTextByteCount : nMaximumCopyByteCount;

	if (nCopyByteCount > 0u)
	{
		memcpy(pBufferUtf8, sReportText.GetData(), nCopyByteCount);
	}
	pBufferUtf8[nCopyByteCount] = '\0';

	if (nFailedCheckCount > 0)
	{
		// A failed check is an engine-level problem, so it is reported as one: the
		// report the caller received says which check, and this line is what makes
		// a run that ignores the text fail loudly.
		VSP_LOG_ERROR(kLogTag, "Soft body self-test failed: {} of the checks did not pass.", nFailedCheckCount);
	}
	else
	{
		LOG_INFO(kLogTag, "Soft body self-test passed every check.");
	}
	return nFailedCheckCount;
}

// =========================================================================
// Particle system
// =========================================================================

CSHARP_EXPORT uint32 VspParticleSystem_Create()
{
	SoftBodyRegistry& registry = GetSoftBodyRegistry();
	for (uint32 uSlotIndex = 0u; uSlotIndex < k_nMaxParticleSystemCount; ++uSlotIndex)
	{
		if (registry.pParticleSystems[uSlotIndex] == nullptr)
		{
			registry.pParticleSystems[uSlotIndex] = new Vsp::ParticleSystem();
			return uSlotIndex + 1u;
		}
	}

	VSP_LOG_ERROR(kLogTag, "VspParticleSystem_Create: all {} particle system slot(s) are in use.", k_nMaxParticleSystemCount);
	return 0u;
}

CSHARP_EXPORT int32 VspParticleSystem_Destroy(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_Destroy");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}

	delete pParticleSystem;
	GetSoftBodyRegistry().pParticleSystems[uParticleSystemHandle - 1u] = nullptr;
	return 1;
}

CSHARP_EXPORT void VspParticleSystem_SetCapacity(uint32 uParticleSystemHandle, uint32 uCapacity)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetCapacity");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetCapacity(uCapacity);
	}
}

CSHARP_EXPORT uint32 VspParticleSystem_GetCapacity(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetCapacity");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetCapacity() : 0u;
}

CSHARP_EXPORT void VspParticleSystem_SetEmissionRate(uint32 uParticleSystemHandle, float fEmissionRate)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEmissionRate");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEmissionRate(fEmissionRate);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetEmissionRate(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEmissionRate");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetEmissionRate() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetEmitterPosition(uint32 uParticleSystemHandle, float fPositionX, float fPositionY, float fPositionZ)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEmitterPosition");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEmitterPosition(Vsp::Vector3(fPositionX, fPositionY, fPositionZ));
	}
}

CSHARP_EXPORT int32 VspParticleSystem_GetEmitterPosition(uint32 uParticleSystemHandle, float* pOutXyz)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEmitterPosition");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}
	return WriteVector3(pParticleSystem->GetEmitterPosition(), pOutXyz, "VspParticleSystem_GetEmitterPosition");
}

CSHARP_EXPORT void VspParticleSystem_SetEmitterShape(uint32 uParticleSystemHandle, int32 eEmitterShape)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEmitterShape");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEmitterShape(static_cast<Vsp::ParticleEmitterShape>(eEmitterShape));
	}
}

CSHARP_EXPORT int32 VspParticleSystem_GetEmitterShape(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEmitterShape");
	return (pParticleSystem != nullptr) ? static_cast<int32>(pParticleSystem->GetEmitterShape()) : 0;
}

CSHARP_EXPORT void VspParticleSystem_SetEmitterRadius(uint32 uParticleSystemHandle, float fEmitterRadius)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEmitterRadius");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEmitterRadius(fEmitterRadius);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetEmitterRadius(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEmitterRadius");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetEmitterRadius() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetEmitterExtents(uint32 uParticleSystemHandle, float fExtentX, float fExtentY, float fExtentZ)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEmitterExtents");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEmitterExtents(Vsp::Vector3(fExtentX, fExtentY, fExtentZ));
	}
}

CSHARP_EXPORT int32 VspParticleSystem_GetEmitterExtents(uint32 uParticleSystemHandle, float* pOutXyz)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEmitterExtents");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}
	return WriteVector3(pParticleSystem->GetEmitterExtents(), pOutXyz, "VspParticleSystem_GetEmitterExtents");
}

CSHARP_EXPORT void VspParticleSystem_SetInitialSpeedRange(uint32 uParticleSystemHandle, float fMinimumSpeed, float fMaximumSpeed)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetInitialSpeedRange");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetInitialSpeedRange(fMinimumSpeed, fMaximumSpeed);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetMinimumInitialSpeed(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetMinimumInitialSpeed");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetMinimumInitialSpeed() : 0.0f;
}

CSHARP_EXPORT float VspParticleSystem_GetMaximumInitialSpeed(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetMaximumInitialSpeed");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetMaximumInitialSpeed() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetGravity(uint32 uParticleSystemHandle, float fGravityX, float fGravityY, float fGravityZ)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetGravity");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetGravity(Vsp::Vector3(fGravityX, fGravityY, fGravityZ));
	}
}

CSHARP_EXPORT int32 VspParticleSystem_GetGravity(uint32 uParticleSystemHandle, float* pOutXyz)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetGravity");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}
	return WriteVector3(pParticleSystem->GetGravity(), pOutXyz, "VspParticleSystem_GetGravity");
}

CSHARP_EXPORT void VspParticleSystem_SetDrag(uint32 uParticleSystemHandle, float fDrag)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetDrag");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetDrag(fDrag);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetDrag(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetDrag");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetDrag() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetStartColor(uint32 uParticleSystemHandle, float fRed, float fGreen, float fBlue, float fAlpha)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetStartColor");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetStartColor(Vsp::Vector4(fRed, fGreen, fBlue, fAlpha));
	}
}

CSHARP_EXPORT int32 VspParticleSystem_GetStartColor(uint32 uParticleSystemHandle, float* pOutRgba)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetStartColor");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}
	return WriteVector4(pParticleSystem->GetStartColor(), pOutRgba, "VspParticleSystem_GetStartColor");
}

CSHARP_EXPORT void VspParticleSystem_SetEndColor(uint32 uParticleSystemHandle, float fRed, float fGreen, float fBlue, float fAlpha)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEndColor");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEndColor(Vsp::Vector4(fRed, fGreen, fBlue, fAlpha));
	}
}

CSHARP_EXPORT int32 VspParticleSystem_GetEndColor(uint32 uParticleSystemHandle, float* pOutRgba)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEndColor");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}
	return WriteVector4(pParticleSystem->GetEndColor(), pOutRgba, "VspParticleSystem_GetEndColor");
}

CSHARP_EXPORT void VspParticleSystem_SetStartSize(uint32 uParticleSystemHandle, float fStartSize)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetStartSize");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetStartSize(fStartSize);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetStartSize(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetStartSize");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetStartSize() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetEndSize(uint32 uParticleSystemHandle, float fEndSize)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetEndSize");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetEndSize(fEndSize);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetEndSize(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEndSize");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetEndSize() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetLifetimeRange(uint32 uParticleSystemHandle, float fMinimumSeconds, float fMaximumSeconds)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetLifetimeRange");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetLifetimeRange(fMinimumSeconds, fMaximumSeconds);
	}
}

CSHARP_EXPORT float VspParticleSystem_GetMinimumLifetime(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetMinimumLifetime");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetMinimumLifetime() : 0.0f;
}

CSHARP_EXPORT float VspParticleSystem_GetMaximumLifetime(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetMaximumLifetime");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetMaximumLifetime() : 0.0f;
}

CSHARP_EXPORT void VspParticleSystem_SetSeed(uint32 uParticleSystemHandle, uint32 uSeed)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_SetSeed");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->SetSeed(uSeed);
	}
}

CSHARP_EXPORT uint32 VspParticleSystem_GetSeed(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetSeed");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetSeed() : 0u;
}

CSHARP_EXPORT void VspParticleSystem_Reset(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_Reset");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->Reset();
	}
}

CSHARP_EXPORT void VspParticleSystem_Step(uint32 uParticleSystemHandle, float fDeltaSeconds)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_Step");
	if (pParticleSystem != nullptr)
	{
		pParticleSystem->Step(fDeltaSeconds);
	}
}

CSHARP_EXPORT uint32 VspParticleSystem_GetAliveCount(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetAliveCount");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetAliveCount() : 0u;
}

CSHARP_EXPORT uint32 VspParticleSystem_GetEmittedCount(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetEmittedCount");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetEmittedCount() : 0u;
}

CSHARP_EXPORT uint32 VspParticleSystem_GetDroppedCount(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetDroppedCount");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetDroppedCount() : 0u;
}

CSHARP_EXPORT float VspParticleSystem_GetElapsedSeconds(uint32 uParticleSystemHandle)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetElapsedSeconds");
	return (pParticleSystem != nullptr) ? pParticleSystem->GetElapsedSeconds() : 0.0f;
}

CSHARP_EXPORT int32 VspParticleSystem_GetParticle(uint32 uParticleSystemHandle, uint32 uParticleIndex, float* pOutValues)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_GetParticle");
	if (pParticleSystem == nullptr)
	{
		return 0;
	}
	if (pOutValues == nullptr)
	{
		VSP_LOG_ERROR(kLogTag, "VspParticleSystem_GetParticle: the destination buffer is null.");
		return 0;
	}

	Vsp::Particle particle;
	if (!pParticleSystem->TryGetParticle(uParticleIndex, particle))
	{
		VSP_LOG_ERROR(kLogTag, "VspParticleSystem_GetParticle: the index {} is outside the {}-particle live range.",
			uParticleIndex, pParticleSystem->GetAliveCount());
		return 0;
	}

	pOutValues[0] = particle.Position.fX;
	pOutValues[1] = particle.Position.fY;
	pOutValues[2] = particle.Position.fZ;
	pOutValues[3] = particle.Velocity.fX;
	pOutValues[4] = particle.Velocity.fY;
	pOutValues[5] = particle.Velocity.fZ;
	pOutValues[6] = particle.Color.fX;
	pOutValues[7] = particle.Color.fY;
	pOutValues[8] = particle.Color.fZ;
	pOutValues[9] = particle.Color.fW;
	pOutValues[10] = particle.fSize;
	pOutValues[11] = particle.fAgeSeconds;
	pOutValues[12] = particle.fLifetimeSeconds;
	return 1;
}

CSHARP_EXPORT uint32 VspParticleSystem_CopyParticles(uint32 uParticleSystemHandle, float* pOutValues, uint32 uMaxParticleCount)
{
	Vsp::ParticleSystem* pParticleSystem = ResolveParticleSystem(uParticleSystemHandle, "VspParticleSystem_CopyParticles");
	return (pParticleSystem != nullptr) ? pParticleSystem->CopyAliveParticles(pOutValues, uMaxParticleCount) : 0u;
}
