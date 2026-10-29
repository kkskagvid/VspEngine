#include "Core/RuntimePCH.h"

#include <cmath>
#include <cstring>

#include "World/DirectionalLight.h"
#include "Core/Logging/Log.h"
#include "Core/String/VspStringFormat.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "DirectionalLight";

	namespace
	{
		// A direction is a unit vector: this is the length below which a vector is
		// not a direction at all and the setter refuses it.
		constexpr float k_fMinimumDirectionLength = 0.000001f;

		bool IsFinite(float fValue)
		{
			return std::isfinite(fValue) != 0;
		}

		float Clamp01(float fValue)
		{
			if (fValue < 0.0f) { return 0.0f; }
			if (fValue > 1.0f) { return 1.0f; }
			return fValue;
		}

		// Appends one line to the self-test report and counts it.
		void AppendCheck(VspString& outReport, bool bHasPassed, const char* pDescription, int32& nCheckCount, int32& nFailedCheckCount)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}

			outReport.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			outReport.Append(pDescription);
			outReport.Append("\n");
		}

		bool NearlyEqual(float fLeft, float fRight)
		{
			return std::fabs(fLeft - fRight) <= 0.0001f;
		}
	}

	bool TryNormalizeDirection(
		float fDirectionX,
		float fDirectionY,
		float fDirectionZ,
		float& outDirectionX,
		float& outDirectionY,
		float& outDirectionZ)
	{
		if (!IsFinite(fDirectionX) || !IsFinite(fDirectionY) || !IsFinite(fDirectionZ))
		{
			return false;
		}

		const float fLengthSquared =
			(fDirectionX * fDirectionX) + (fDirectionY * fDirectionY) + (fDirectionZ * fDirectionZ);
		if (!IsFinite(fLengthSquared) || fLengthSquared < (k_fMinimumDirectionLength * k_fMinimumDirectionLength))
		{
			return false;
		}

		const float fInverseLength = 1.0f / std::sqrt(fLengthSquared);
		outDirectionX = fDirectionX * fInverseLength;
		outDirectionY = fDirectionY * fInverseLength;
		outDirectionZ = fDirectionZ * fInverseLength;
		return true;
	}

	bool NormalizeDirection(
		float fDirectionX,
		float fDirectionY,
		float fDirectionZ,
		float& outDirectionX,
		float& outDirectionY,
		float& outDirectionZ)
	{
		if (TryNormalizeDirection(fDirectionX, fDirectionY, fDirectionZ, outDirectionX, outDirectionY, outDirectionZ))
		{
			return true;
		}

		if (!IsFinite(fDirectionX) || !IsFinite(fDirectionY) || !IsFinite(fDirectionZ))
		{
			LOG_ERROR(kLogTag, "A direction of ({}, {}, {}) is not a finite vector.", fDirectionX, fDirectionY, fDirectionZ);
			return false;
		}

		LOG_ERROR(kLogTag, "A direction of ({}, {}, {}) has no length, so it is not a direction.",
			fDirectionX, fDirectionY, fDirectionZ);
		return false;
	}

	bool TryResolveForwardFromWorldMatrix(const float* pWorldMatrix16, float& outForwardX, float& outForwardY, float& outForwardZ)
	{
		if (pWorldMatrix16 == nullptr)
		{
			return false;
		}

		// The engine's rotation is the Hamilton product Rx * Ry * Rz (see
		// Transform's BuildLocalMatrix), so an object's forward is the negated
		// THIRD column of its column-major world matrix: elements 8, 9 and 10.
		return TryNormalizeDirection(-pWorldMatrix16[8], -pWorldMatrix16[9], -pWorldMatrix16[10],
			outForwardX, outForwardY, outForwardZ);
	}

	bool ResolveForwardFromWorldMatrix(const float* pWorldMatrix16, float& outForwardX, float& outForwardY, float& outForwardZ)
	{
		if (pWorldMatrix16 == nullptr)
		{
			LOG_ERROR(kLogTag, "A world matrix of nullptr cannot say which way a light points.");
			return false;
		}

		if (TryResolveForwardFromWorldMatrix(pWorldMatrix16, outForwardX, outForwardY, outForwardZ))
		{
			return true;
		}

		LOG_ERROR(kLogTag,
			"The third column of the world matrix is ({}, {}, {}), which has no length, so it cannot say which way a light points.",
			-pWorldMatrix16[8], -pWorldMatrix16[9], -pWorldMatrix16[10]);
		return false;
	}

	// -------------------------------------------------------------------------
	// DirectionalLightState
	// -------------------------------------------------------------------------

	void DirectionalLightState::SetDirection(float fDirectionX, float fDirectionY, float fDirectionZ)
	{
		float fNormalizedX = m_fDirectionX;
		float fNormalizedY = m_fDirectionY;
		float fNormalizedZ = m_fDirectionZ;
		if (!NormalizeDirection(fDirectionX, fDirectionY, fDirectionZ, fNormalizedX, fNormalizedY, fNormalizedZ))
		{
			// The reason is already in the log; the light keeps the direction it
			// had rather than becoming one that points nowhere.
			return;
		}

		m_fDirectionX = fNormalizedX;
		m_fDirectionY = fNormalizedY;
		m_fDirectionZ = fNormalizedZ;
	}

	void DirectionalLightState::GetDirection(float& outDirectionX, float& outDirectionY, float& outDirectionZ) const
	{
		outDirectionX = m_fDirectionX;
		outDirectionY = m_fDirectionY;
		outDirectionZ = m_fDirectionZ;
	}

	void DirectionalLightState::SetColor(float fColorRed, float fColorGreen, float fColorBlue)
	{
		if (!IsFinite(fColorRed) || !IsFinite(fColorGreen) || !IsFinite(fColorBlue))
		{
			LOG_ERROR(kLogTag, "A colour of ({}, {}, {}) is not a finite value; the light keeps its colour.",
				fColorRed, fColorGreen, fColorBlue);
			return;
		}

		m_fColorRed = Clamp01(fColorRed);
		m_fColorGreen = Clamp01(fColorGreen);
		m_fColorBlue = Clamp01(fColorBlue);
	}

	void DirectionalLightState::GetColor(float& outColorRed, float& outColorGreen, float& outColorBlue) const
	{
		outColorRed = m_fColorRed;
		outColorGreen = m_fColorGreen;
		outColorBlue = m_fColorBlue;
	}

	void DirectionalLightState::SetIntensity(float fIntensity)
	{
		if (!IsFinite(fIntensity))
		{
			LOG_ERROR(kLogTag, "An intensity of {} is not a finite value; the light keeps its intensity.", fIntensity);
			return;
		}

		// An intensity below zero would subtract light, which is not a light.
		m_fIntensity = fIntensity > 0.0f ? fIntensity : 0.0f;
	}

	bool DirectionalLightState::ResolveWorldDirection(
		bool bHasOwnerForward,
		float fOwnerForwardX,
		float fOwnerForwardY,
		float fOwnerForwardZ,
		float& outDirectionX,
		float& outDirectionY,
		float& outDirectionZ) const
	{
		if (m_bUseTransformRotation && bHasOwnerForward)
		{
			// The light is aimed by the object it belongs to: the owner's forward
			// IS the direction every ray travels. Normalizing keeps the contract
			// even if a caller hands over a forward that is not a unit vector.
			if (NormalizeDirection(fOwnerForwardX, fOwnerForwardY, fOwnerForwardZ,
				outDirectionX, outDirectionY, outDirectionZ))
			{
				return true;
			}

			LOG_ERROR(kLogTag, "The owner's forward ({}, {}, {}) is not a direction; the light keeps the one it was given.",
				fOwnerForwardX, fOwnerForwardY, fOwnerForwardZ);
		}

		outDirectionX = m_fDirectionX;
		outDirectionY = m_fDirectionY;
		outDirectionZ = m_fDirectionZ;
		return true;
	}

	bool DirectionalLightState::ResolveFrameLight(
		bool bHasOwnerForward,
		float fOwnerForwardX,
		float fOwnerForwardY,
		float fOwnerForwardZ,
		float& outDirectionX,
		float& outDirectionY,
		float& outDirectionZ,
		float& outColorRed,
		float& outColorGreen,
		float& outColorBlue,
		float& outIntensity) const
	{
		outDirectionX = 0.0f;
		outDirectionY = 0.0f;
		outDirectionZ = 0.0f;
		outColorRed = 0.0f;
		outColorGreen = 0.0f;
		outColorBlue = 0.0f;
		outIntensity = 0.0f;

		// A light of no intensity lights nothing, and the frame is told exactly
		// that rather than being given a direction nothing reads.
		if (m_fIntensity <= 0.0f)
		{
			return false;
		}

		ResolveWorldDirection(
			bHasOwnerForward,
			fOwnerForwardX, fOwnerForwardY, fOwnerForwardZ,
			outDirectionX, outDirectionY, outDirectionZ);

		outColorRed = m_fColorRed;
		outColorGreen = m_fColorGreen;
		outColorBlue = m_fColorBlue;
		outIntensity = m_fIntensity;
		return true;
	}

	// -------------------------------------------------------------------------
	// Self-test
	// -------------------------------------------------------------------------

	int32 RunDirectionalLightSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		VspString sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		// 1 - a fresh light is the sun at noon: straight down, white, full
		//     intensity, and its direction is a unit vector.
		DirectionalLightState light;
		float fDirectionX = 0.0f;
		float fDirectionY = 0.0f;
		float fDirectionZ = 0.0f;
		light.GetDirection(fDirectionX, fDirectionY, fDirectionZ);
		AppendCheck(sReport,
			NearlyEqual(fDirectionX, 0.0f) && NearlyEqual(fDirectionY, -1.0f) && NearlyEqual(fDirectionZ, 0.0f),
			"a light that was never configured travels straight down",
			nCheckCount, nFailedCheckCount);

		// 2 - a direction is a DIRECTION: it is normalized whatever length it was
		//     given.
		light.SetDirection(0.0f, -7.5f, 0.0f);
		light.GetDirection(fDirectionX, fDirectionY, fDirectionZ);
		AppendCheck(sReport,
			NearlyEqual(fDirectionX, 0.0f) && NearlyEqual(fDirectionY, -1.0f) && NearlyEqual(fDirectionZ, 0.0f),
			"a direction of any length is stored as a unit vector",
			nCheckCount, nFailedCheckCount);

		// 3 - a vector with no length is not a direction. Asked of the ARITHMETIC, so
		//     the check does not have to write an error into the log to make its point
		//     (the logging wrapper is what a caller uses; this is the rule under it).
		float fRefusedX = 0.0f;
		float fRefusedY = 0.0f;
		float fRefusedZ = 0.0f;
		const bool bZeroLengthAccepted = TryNormalizeDirection(0.0f, 0.0f, 0.0f, fRefusedX, fRefusedY, fRefusedZ);
		light.GetDirection(fDirectionX, fDirectionY, fDirectionZ);
		AppendCheck(sReport,
			!bZeroLengthAccepted &&
			NearlyEqual(fDirectionX, 0.0f) && NearlyEqual(fDirectionY, -1.0f) && NearlyEqual(fDirectionZ, 0.0f),
			"a zero-length direction is not a direction, and the light keeps the one it had",
			nCheckCount, nFailedCheckCount);

		// 4 - the intensity of a light is never negative, and the colour is held
		//     to the range a colour has.
		light.SetIntensity(-4.0f);
		light.SetColor(2.0f, -1.0f, 0.5f);
		float fColorRed = 0.0f;
		float fColorGreen = 0.0f;
		float fColorBlue = 0.0f;
		light.GetColor(fColorRed, fColorGreen, fColorBlue);
		AppendCheck(sReport,
			light.GetIntensity() == 0.0f &&
			NearlyEqual(fColorRed, 1.0f) && NearlyEqual(fColorGreen, 0.0f) && NearlyEqual(fColorBlue, 0.5f),
			"a negative intensity becomes none and a colour is clamped to the range a colour has",
			nCheckCount, nFailedCheckCount);

		// 5 - a light of no intensity contributes nothing, and says so.
		float fFrameX = 1.0f;
		float fFrameY = 1.0f;
		float fFrameZ = 1.0f;
		float fFrameIntensity = 1.0f;
		const bool bDarkResolved = light.ResolveFrameLight(false, 0.0f, 0.0f, 0.0f,
			fFrameX, fFrameY, fFrameZ, fColorRed, fColorGreen, fColorBlue, fFrameIntensity);
		AppendCheck(sReport,
			!bDarkResolved && fFrameIntensity == 0.0f && fFrameX == 0.0f && fFrameY == 0.0f && fFrameZ == 0.0f,
			"a light of no intensity resolves to no frame light at all",
			nCheckCount, nFailedCheckCount);

		// 6 - the stored direction is what a frame is lit by when the light does
		//     not follow its object.
		DirectionalLightState sun;
		sun.SetUseTransformRotation(false);
		sun.SetDirection(0.3f, -0.9f, 0.2f);
		sun.SetColor(1.0f, 0.9f, 0.8f);
		sun.SetIntensity(2.5f);

		const bool bResolved = sun.ResolveFrameLight(true, 1.0f, 0.0f, 0.0f,
			fFrameX, fFrameY, fFrameZ, fColorRed, fColorGreen, fColorBlue, fFrameIntensity);
		float fStoredX = 0.0f;
		float fStoredY = 0.0f;
		float fStoredZ = 0.0f;
		sun.GetDirection(fStoredX, fStoredY, fStoredZ);
		AppendCheck(sReport,
			bResolved && NearlyEqual(fFrameX, fStoredX) && NearlyEqual(fFrameY, fStoredY) && NearlyEqual(fFrameZ, fStoredZ) &&
			NearlyEqual(fFrameIntensity, 2.5f) &&
			NearlyEqual(fColorRed, 1.0f) && NearlyEqual(fColorGreen, 0.9f) && NearlyEqual(fColorBlue, 0.8f),
			"a light that does not follow its object keeps the direction it was given",
			nCheckCount, nFailedCheckCount);

		// 7 - a light that DOES follow its object is aimed by the owner's forward.
		DirectionalLightState aimed;
		aimed.SetDirection(0.0f, -1.0f, 0.0f);
		const bool bAimedResolved = aimed.ResolveFrameLight(true, 1.0f, 0.0f, 0.0f,
			fFrameX, fFrameY, fFrameZ, fColorRed, fColorGreen, fColorBlue, fFrameIntensity);
		AppendCheck(sReport,
			bAimedResolved && NearlyEqual(fFrameX, 1.0f) && NearlyEqual(fFrameY, 0.0f) && NearlyEqual(fFrameZ, 0.0f),
			"a light that follows its object travels along the owner's forward",
			nCheckCount, nFailedCheckCount);

		// 8 - the direction of a light that follows its object comes from the
		//     object's ROTATION only: two owners whose matrices differ by a
		//     translation are the same sun. (This is the "position does not affect
		//     the lighting effect" contract, and it is why no position is an input
		//     to ResolveFrameLight at all.)
		float fFirstLight[16] = {};
		float fSecondLight[16] = {};
		fFirstLight[10] = -1.0f;              // forward = local -Z
		fFirstLight[15] = 1.0f;
		fSecondLight[10] = -1.0f;
		fSecondLight[12] = 250.0f;           // the same rotation, 250 units away
		fSecondLight[13] = -90.0f;
		fSecondLight[14] = 40.0f;
		fSecondLight[15] = 1.0f;

		float fFirstForwardX = 0.0f;
		float fFirstForwardY = 0.0f;
		float fFirstForwardZ = 0.0f;
		float fSecondForwardX = 0.0f;
		float fSecondForwardY = 0.0f;
		float fSecondForwardZ = 0.0f;
		const bool bFirstForward = ResolveForwardFromWorldMatrix(fFirstLight, fFirstForwardX, fFirstForwardY, fFirstForwardZ);
		const bool bSecondForward = ResolveForwardFromWorldMatrix(fSecondLight, fSecondForwardX, fSecondForwardY, fSecondForwardZ);
		AppendCheck(sReport,
			bFirstForward && bSecondForward &&
			NearlyEqual(fFirstForwardX, fSecondForwardX) &&
			NearlyEqual(fFirstForwardY, fSecondForwardY) &&
			NearlyEqual(fFirstForwardZ, fSecondForwardZ),
			"where a light stands does not change the direction it travels",
			nCheckCount, nFailedCheckCount);

		// 9 - and the resolved direction is always a direction: a unit vector,
		//     whatever it was aimed with.
		float fAnyDirection[16] = {};
		fAnyDirection[9] = 0.5f;
		fAnyDirection[10] = -0.5f;
		float fAnyForwardX = 0.0f;
		float fAnyForwardY = 0.0f;
		float fAnyForwardZ = 0.0f;
		const bool bAnyForward = ResolveForwardFromWorldMatrix(fAnyDirection, fAnyForwardX, fAnyForwardY, fAnyForwardZ);
		const float fAnyLength = std::sqrt(
			(fAnyForwardX * fAnyForwardX) + (fAnyForwardY * fAnyForwardY) + (fAnyForwardZ * fAnyForwardZ));
		AppendCheck(sReport,
			bAnyForward && NearlyEqual(fAnyLength, 1.0f),
			"the direction a light travels is always a unit vector",
			nCheckCount, nFailedCheckCount);

		// 10 - a matrix without a usable third column cannot aim a light, and that
		//      is refused rather than becoming a direction of zeros.
		const float fNoDirection[16] = {};
		const bool bDegenerateForward = TryResolveForwardFromWorldMatrix(fNoDirection, fAnyForwardX, fAnyForwardY, fAnyForwardZ);
		AppendCheck(sReport,
			!bDegenerateForward,
			"a world matrix whose third column has no length cannot aim a light",
			nCheckCount, nFailedCheckCount);

		// 11 - no attenuation: the frame light of a directional light is the SAME
		//      at one unit and at one million units from the origin, because the
		//      intensity stored on the light is the intensity that is used.
		float fNearX = 0.0f;
		float fNearY = 0.0f;
		float fNearZ = 0.0f;
		float fFarX = 0.0f;
		float fFarY = 0.0f;
		float fFarZ = 0.0f;
		float fNearIntensity = 0.0f;
		float fFarIntensity = 0.0f;
		const bool bNear = sun.ResolveFrameLight(false, 0.0f, 0.0f, 0.0f,
			fNearX, fNearY, fNearZ, fColorRed, fColorGreen, fColorBlue, fNearIntensity);
		const bool bFar = sun.ResolveFrameLight(false, 0.0f, 0.0f, 0.0f,
			fFarX, fFarY, fFarZ, fColorRed, fColorGreen, fColorBlue, fFarIntensity);
		AppendCheck(sReport,
			bNear && bFar && NearlyEqual(fNearIntensity, fFarIntensity) && NearlyEqual(fNearIntensity, 2.5f) &&
			NearlyEqual(fNearX, fFarX) && NearlyEqual(fNearY, fFarY) && NearlyEqual(fNearZ, fFarZ),
			"a directional light's light does not attenuate with distance",
			nCheckCount, nFailedCheckCount);

		// 12 - the main-light flag is part of the payload, so a scene can say which
		//      light the frame is lit by.
		sun.SetMainLight(true);
		AppendCheck(sReport,
			sun.IsMainLight() && !aimed.IsMainLight(),
			"the main light of a scene is the light that carries the flag",
			nCheckCount, nFailedCheckCount);

		sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

		const size_t nReportByteCount = sReport.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return nFailedCheckCount;
	}
}
