#include "Core/RuntimePCH.h"

#include <cmath>
#include <cstring>

#include "Resource/Scene/DirectionalLight.h"
#include "Core/Logging/Log.h"
#include "Core/String/StringFormat.h"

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
}
